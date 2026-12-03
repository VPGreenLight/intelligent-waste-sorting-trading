using System.Text;
using Ecolink.Domain.Enums;
using Ecolink.Infrastructure.Services;
using FluentAssertions;
using Xunit;

namespace Ecolink.UnitTests.Module02_AiClassification;

[Trait("Layer", "Unit")]
[Trait("Area", "PureLogic")]
public class AiCategoryNormalizerTests
{
    [Theory]
    [InlineData("plastic", "plastic")]
    [InlineData("plastic_bottle", "plastic")]
    [InlineData("PET", "plastic")]
    [InlineData("  Nhua  ", "plastic")]
    [InlineData("hdpe", "plastic")]
    [InlineData("office-paper", "paper")]
    [InlineData("giay", "paper")]
    [InlineData("carton", "cardboard")]
    [InlineData("Corrugated", "cardboard")]
    [InlineData("aluminum", "metal")]
    [InlineData("kim_loai", "metal")]
    [InlineData("brown-glass", "glass")]
    [InlineData("thuy_tinh", "glass")]
    [InlineData("battery", "battery")]
    [InlineData("ewaste_disposal", "battery")]
    [InlineData("huu_co", "biological")]
    [InlineData("quan_ao", "clothes")]
    [InlineData("giay_dep", "shoes")]
    [InlineData("UNKNOWN_LABEL", "unknown_label")]     // không có alias → lowercase
    public void NormalizeCode_MapsAliasesToCanonical(string raw, string expected)
        => AiCategoryNormalizer.NormalizeCode(raw).Should().Be(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NormalizeCode_NullOrBlank_ReturnsEmpty(string? raw)
        => AiCategoryNormalizer.NormalizeCode(raw).Should().BeEmpty();

    [Fact]
    public void NormalizeCode_IsIdempotent_ForEveryYoloClass()
    {
        foreach (var c in AiCategoryNormalizer.YoloClassOrder)
            AiCategoryNormalizer.NormalizeCode(c).Should().Be(c);
    }

    [Theory]
    [InlineData("battery", 0)]
    [InlineData("biological", 1)]
    [InlineData("cardboard", 2)]
    [InlineData("clothes", 3)]
    [InlineData("glass", 4)]
    [InlineData("metal", 5)]
    [InlineData("paper", 6)]
    [InlineData("plastic", 7)]
    [InlineData("shoes", 8)]
    [InlineData("trash", 9)]
    [InlineData("pet", 7)]               // alias → plastic
    [InlineData("carton", 2)]            // alias → cardboard
    [InlineData("something_else", 9)]    // không biết → trash
    [InlineData(null, 9)]
    [InlineData("", 9)]
    public void GetYoloClassIndex_Matches_YoloOrder(string? code, int expected)
        => AiCategoryNormalizer.GetYoloClassIndex(code).Should().Be(expected);

    [Fact]
    public void YoloClassOrder_IsStable_ContractWithAiService()
        => AiCategoryNormalizer.YoloClassOrder.Should().Equal(
            "battery", "biological", "cardboard", "clothes", "glass",
            "metal", "paper", "plastic", "shoes", "trash");

    [Theory]
    [InlineData(FeedbackStatus.Pending, "Pending")]
    [InlineData(FeedbackStatus.Verified, "Reviewed")]    // Verified hiển thị là Reviewed
    [InlineData(FeedbackStatus.Rejected, "Rejected")]
    public void FormatFeedbackStatus_Rules(FeedbackStatus s, string expected)
        => AiCategoryNormalizer.FormatFeedbackStatus(s).Should().Be(expected);

    [Theory]
    [InlineData("Reviewed", true, FeedbackStatus.Verified)]
    [InlineData("verified", true, FeedbackStatus.Verified)]
    [InlineData("  REVIEWED ", true, FeedbackStatus.Verified)]
    [InlineData("Pending", true, FeedbackStatus.Pending)]
    [InlineData("rejected", true, FeedbackStatus.Rejected)]
    [InlineData("garbage", false, FeedbackStatus.Pending)]
    [InlineData("", false, FeedbackStatus.Pending)]
    [InlineData(null, false, FeedbackStatus.Pending)]
    public void TryParseFeedbackStatus_Rules(string? raw, bool ok, FeedbackStatus expected)
    {
        AiCategoryNormalizer.TryParseFeedbackStatus(raw, out var status).Should().Be(ok);
        if (ok) status.Should().Be(expected);   // khi parse thất bại, giá trị out không được đảm bảo
    }

    [Fact]
    public void ComputeSha256Hex_KnownVectors()
    {
        AiCategoryNormalizer.ComputeSha256Hex("abc")
            .Should().Be("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
        AiCategoryNormalizer.ComputeSha256Hex(Array.Empty<byte>())
            .Should().Be("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855");
    }

    [Fact]
    public void ComputeSha256Hex_StringAndBytesOverloads_Agree()
        => AiCategoryNormalizer.ComputeSha256Hex("xin chào")
            .Should().Be(AiCategoryNormalizer.ComputeSha256Hex(Encoding.UTF8.GetBytes("xin chào")));

    [Theory]
    [InlineData(null, ".jpg")]
    [InlineData("", ".jpg")]
    [InlineData("photo.PNG", ".png")]
    [InlineData("photo.jpeg", ".jpeg")]
    [InlineData("a.webp", ".webp")]
    [InlineData("a.bmp", ".bmp")]
    [InlineData("https://cdn.x/a/b.webp?token=1&x=2", ".webp")]
    [InlineData("virus.exe", ".jpg")]
    [InlineData("noextension", ".jpg")]
    [InlineData("a.gif", ".jpg")]
    public void SanitizeFileExtension_OnlyAllowsImageExtensions(string? name, string expected)
        => AiCategoryNormalizer.SanitizeFileExtension(name).Should().Be(expected);
}
