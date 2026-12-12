using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Ecolink.Application.Dtos;
using Ecolink.Domain.Entities;
using Ecolink.Domain.Enums;

namespace Ecolink.Infrastructure.Services;

/// <summary>
/// Tạo luồng nén .zip cho tập dữ liệu chuẩn hóa theo định dạng YOLO hoặc ImageFolder (S-03).
/// </summary>
public static class AiDatasetExportBuilder
{
    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public static async Task<DatasetArchiveExportResult> BuildZipAsync(
        AiDatasetVersion version,
        IReadOnlyList<AiDatasetVersionItem> versionItems,
        string format,
        CancellationToken ct = default,
        Func<string, CancellationToken, Task<byte[]?>>? imageFetcherAsync = null)
    {
        var normalizedFormat = string.Equals(format?.Trim(), "imagefolder", StringComparison.OrdinalIgnoreCase)
            ? "imagefolder"
            : "yolo";

        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            if (normalizedFormat == "yolo")
            {
                await WriteTextEntryAsync(archive, "data.yaml", BuildDataYaml(version), ct);
            }

            var manifestEntries = new List<object>(versionItems.Count);
            foreach (var vi in versionItems)
            {
                var splitDir = vi.AssignedSplit switch
                {
                    DatasetSplitType.Train => "train",
                    DatasetSplitType.Validation => "val",
                    DatasetSplitType.Test => "test",
                    _ => "train"
                };

                var item = vi.DatasetItem;
                var categoryCode = vi.CategoryCodeSnapshot;
                var imageUrl = item?.ImageUrl ?? string.Empty;
                var ext = AiCategoryNormalizer.SanitizeFileExtension(imageUrl);
                var boxes = ParseBoxes(vi.YoloAnnotationsSnapshot);

                var imageBytes = await FetchImageBytesAsync(imageUrl, imageFetcherAsync, ct);
                var embedded = imageBytes is { Length: > 0 };

                if (normalizedFormat == "yolo")
                {
                    var labelLines = BuildYoloLabelLines(boxes, categoryCode);
                    var labelPath = $"labels/{splitDir}/{vi.DatasetItemId}.txt";
                    await WriteTextEntryAsync(archive, labelPath, labelLines, ct);

                    if (embedded)
                    {
                        var imagePath = $"images/{splitDir}/{vi.DatasetItemId}{ext}";
                        await WriteBytesEntryAsync(archive, imagePath, imageBytes!, ct);
                    }
                    else
                    {
                        var imageRefPath = $"images/{splitDir}/{vi.DatasetItemId}.url.txt";
                        await WriteTextEntryAsync(archive, imageRefPath, imageUrl, ct);
                    }
                }
                else
                {
                    if (embedded)
                    {
                        var folderEntry = $"{splitDir}/{categoryCode}/{vi.DatasetItemId}{ext}";
                        await WriteBytesEntryAsync(archive, folderEntry, imageBytes!, ct);
                    }
                    else
                    {
                        var folderEntry = $"{splitDir}/{categoryCode}/{vi.DatasetItemId}{ext}.url.txt";
                        await WriteTextEntryAsync(archive, folderEntry, imageUrl, ct);
                    }
                }

                manifestEntries.Add(new
                {
                    itemId = vi.DatasetItemId,
                    imageUrl,
                    imageSha256 = item?.ImageSha256 ?? string.Empty,
                    split = splitDir,
                    category = categoryCode,
                    embedded,
                    annotations = boxes
                });
            }

            var manifestPayload = new
            {
                versionCode = version.VersionCode,
                versionName = version.VersionName,
                format = normalizedFormat,
                ratios = new
                {
                    train = version.TrainRatio,
                    validation = version.ValRatio,
                    test = version.TestRatio
                },
                totalSamples = version.TotalSamples,
                trainCount = version.TrainCount,
                valCount = version.ValCount,
                testCount = version.TestCount,
                imbalanceRatio = version.ImbalanceRatio,
                isBalanced = version.IsBalanced,
                exportedAtUtc = DateTime.UtcNow,
                items = manifestEntries
            };

            await WriteTextEntryAsync(
                archive,
                "manifest.json",
                JsonSerializer.Serialize(manifestPayload, JsonOptions),
                ct);
        }

        return new DatasetArchiveExportResult
        {
            Content = ms.ToArray(),
            FileName = $"ecolink-dataset-{version.VersionCode}-{normalizedFormat}.zip",
            ContentType = "application/zip",
            SampleCount = versionItems.Count
        };
    }

    private static string BuildDataYaml(AiDatasetVersion version)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# EcoLink Curated Dataset {version.VersionCode} ({version.VersionName})");
        sb.AppendLine("path: .");
        sb.AppendLine("train: images/train");
        sb.AppendLine("val: images/val");
        sb.AppendLine("test: images/test");
        sb.AppendLine($"nc: {AiCategoryNormalizer.YoloClassOrder.Length}");
        sb.AppendLine("names:");
        for (var i = 0; i < AiCategoryNormalizer.YoloClassOrder.Length; i++)
        {
            sb.AppendLine($"  {i}: {AiCategoryNormalizer.YoloClassOrder[i]}");
        }

        return sb.ToString();
    }

    private static string BuildYoloLabelLines(IReadOnlyList<YoloBoundingBoxDto> boxes, string defaultCategory)
    {
        if (boxes.Count == 0)
        {
            var classId = AiCategoryNormalizer.GetYoloClassIndex(defaultCategory);
            return $"{classId} 0.500000 0.500000 1.000000 1.000000\n";
        }

        var sb = new StringBuilder();
        foreach (var box in boxes)
        {
            var classId = AiCategoryNormalizer.GetYoloClassIndex(
                string.IsNullOrWhiteSpace(box.CategoryCode) ? defaultCategory : box.CategoryCode);
            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "{0} {1:F6} {2:F6} {3:F6} {4:F6}\n",
                classId,
                box.XCenter,
                box.YCenter,
                box.Width,
                box.Height);
        }

        return sb.ToString();
    }

    private static List<YoloBoundingBoxDto> ParseBoxes(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new List<YoloBoundingBoxDto>();
        }

        try
        {
            return JsonSerializer.Deserialize<List<YoloBoundingBoxDto>>(json, JsonOptions) ?? new List<YoloBoundingBoxDto>();
        }
        catch
        {
            return new List<YoloBoundingBoxDto>();
        }
    }

    private static async Task WriteTextEntryAsync(ZipArchive archive, string entryPath, string content, CancellationToken ct)
    {
        var entry = archive.CreateEntry(entryPath, CompressionLevel.Optimal);
        await using var stream = entry.Open();
        await using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        await writer.WriteAsync(content.AsMemory(), ct);
    }

    private static async Task WriteBytesEntryAsync(ZipArchive archive, string entryPath, byte[] bytes, CancellationToken ct)
    {
        var entry = archive.CreateEntry(entryPath, CompressionLevel.NoCompression);
        await using var stream = entry.Open();
        await stream.WriteAsync(bytes, ct);
    }

    private static async Task<byte[]?> FetchImageBytesAsync(
        string imageUrl,
        Func<string, CancellationToken, Task<byte[]?>>? customFetcher,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(imageUrl))
        {
            return null;
        }

        if (customFetcher != null)
        {
            return await customFetcher(imageUrl, ct);
        }

        // Hỗ trợ ảnh lưu cục bộ (khi chạy fallback không dùng R2)
        if (imageUrl.StartsWith("/", StringComparison.Ordinal))
        {
            var relativePath = imageUrl.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
            var candidates = new[]
            {
                Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", relativePath),
                Path.Combine(Directory.GetCurrentDirectory(), relativePath)
            };

            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    return await File.ReadAllBytesAsync(candidate, ct);
                }
            }

            return null;
        }

        if (!Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        // Tránh gọi mạng tới domain mẫu trong test tự động
        if (uri.Host.Equals("example.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".example.com", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        try
        {
            using var response = await SharedHttpClient.GetAsync(uri, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return await response.Content.ReadAsByteArrayAsync(ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }
}
