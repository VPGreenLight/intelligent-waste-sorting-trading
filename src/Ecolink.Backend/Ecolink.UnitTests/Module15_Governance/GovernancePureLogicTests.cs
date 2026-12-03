using System.IO.Compression;
using System.Text;
using Ecolink.Domain.Constants;
using Ecolink.Infrastructure.Services;
using FluentAssertions;
using Xunit;

namespace Ecolink.UnitTests.Module15_Governance;

[Trait("Layer", "Unit")]
[Trait("Area", "PureLogic")]
public class TabularReportExportHelperTests
{
    private static string CsvText(byte[] bytes) => Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');

    [Fact]
    public void Csv_StartsWithUtf8Bom()
    {
        var b = TabularReportExportHelper.BuildUtf8BomCsv(new[] { "A" }, new List<string[]>());
        b.Take(3).Should().Equal(new byte[] { 0xEF, 0xBB, 0xBF });
    }

    [Fact]
    public void Csv_HeaderOnly_WhenNoRows()
        => CsvText(TabularReportExportHelper.BuildUtf8BomCsv(new[] { "Mã", "Tên" }, new List<string[]>()))
            .Should().Be("Mã,Tên\r\n");

    [Fact]
    public void Csv_PlainRows_AreCommaSeparated_CrLf()
        => CsvText(TabularReportExportHelper.BuildUtf8BomCsv(new[] { "A", "B" },
                new List<string[]> { new[] { "1", "2" }, new[] { "3", "4" } }))
            .Should().Be("A,B\r\n1,2\r\n3,4\r\n");

    [Theory]
    [InlineData("a,b", "\"a,b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("line1\nline2", "\"line1\nline2\"")]
    [InlineData("line1\r\nline2", "\"line1\r\nline2\"")]
    [InlineData("plain", "plain")]
    [InlineData("", "")]
    public void Csv_EscapesSpecialCharacters(string cell, string expectedCell)
        => CsvText(TabularReportExportHelper.BuildUtf8BomCsv(new[] { "H" }, new List<string[]> { new[] { cell } }))
            .Should().Be("H\r\n" + expectedCell + "\r\n");

    [Fact]
    public void Csv_EscapesHeaders_TooAndKeepsVietnamese()
        => CsvText(TabularReportExportHelper.BuildUtf8BomCsv(new[] { "Tên, đầy đủ" }, new List<string[]>()))
            .Should().Be("\"Tên, đầy đủ\"\r\n");

    // ───── xlsx ─────
    private static Dictionary<string, string> Unzip(byte[] bytes)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var r = new StreamReader(e.Open(), Encoding.UTF8);
            return r.ReadToEnd();
        });
    }

    [Fact]
    public void Xlsx_ContainsRequiredOpenXmlParts()
    {
        var files = Unzip(TabularReportExportHelper.BuildMinimalOpenXmlWorkbook("Báo cáo", new[] { "A" }, new List<string[]>()));
        files.Keys.Should().Contain(new[]
        {
            "[Content_Types].xml", "_rels/.rels", "xl/workbook.xml", "xl/_rels/workbook.xml.rels", "xl/worksheets/sheet1.xml"
        });
    }

    [Fact]
    public void Xlsx_SheetContainsHeaderAndRowValues_WithCellReferences()
    {
        var files = Unzip(TabularReportExportHelper.BuildMinimalOpenXmlWorkbook("KPI", new[] { "Tên", "SL" },
            new List<string[]> { new[] { "Nguyễn A", "5" } }));
        var sheet = files["xl/worksheets/sheet1.xml"];
        sheet.Should().Contain("r=\"A1\"").And.Contain("r=\"B1\"").And.Contain("r=\"A2\"").And.Contain("r=\"B2\"");
        sheet.Should().Contain("Tên").And.Contain("Nguyễn A").And.Contain(">5<");
    }

    [Fact]
    public void Xlsx_ColumnNames_RollOverAfterZ()
    {
        var headers = Enumerable.Range(1, 28).Select(i => "H" + i).ToArray();
        var sheet = Unzip(TabularReportExportHelper.BuildMinimalOpenXmlWorkbook("T", headers, new List<string[]>()))["xl/worksheets/sheet1.xml"];
        sheet.Should().Contain("r=\"Z1\"").And.Contain("r=\"AA1\"").And.Contain("r=\"AB1\"");
    }

    [Theory]
    [InlineData("Báo cáo 2026!", "Báocáo2026")]
    [InlineData("!!!", "Report")]
    [InlineData("", "Report")]
    public void Xlsx_SheetName_IsSanitized(string title, string expected)
    {
        var wb = Unzip(TabularReportExportHelper.BuildMinimalOpenXmlWorkbook(title, new[] { "A" }, new List<string[]>()))["xl/workbook.xml"];
        wb.Should().Contain($"name=\"{expected}\"");
    }

    [Fact]
    public void Xlsx_SheetName_IsTruncatedTo25Chars()
    {
        var wb = Unzip(TabularReportExportHelper.BuildMinimalOpenXmlWorkbook(new string('a', 40), new[] { "A" }, new List<string[]>()))["xl/workbook.xml"];
        wb.Should().Contain($"name=\"{new string('a', 25)}\"").And.NotContain(new string('a', 26));
    }

    [Fact]
    public void Xlsx_XmlSpecialCharacters_AreEscaped_SoFileStaysWellFormed()
    {
        var sheet = Unzip(TabularReportExportHelper.BuildMinimalOpenXmlWorkbook("T", new[] { "A" },
            new List<string[]> { new[] { "<b>&\"x\"</b>" } }))["xl/worksheets/sheet1.xml"];
        var act = () => System.Xml.Linq.XDocument.Parse(sheet);
        act.Should().NotThrow();
        sheet.Should().Contain("&lt;b&gt;&amp;");
    }
}

[Trait("Layer", "Unit")]
[Trait("Area", "PureLogic")]
public class StaffPermissionsTests
{
    [Fact]
    public void Catalog_Has7UniqueCodes_AndUniqueAliases()
    {
        StaffPermissions.Catalog.Should().HaveCount(7);
        StaffPermissions.AllCodes.Should().OnlyHaveUniqueItems();
        StaffPermissions.Catalog.Select(c => c.LegacyAlias).Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData("REVIEW_AI", "REVIEW_AI")]
    [InlineData("review_ai", "REVIEW_AI")]
    [InlineData("ai.review", "REVIEW_AI")]
    [InlineData("  BLOG.WRITE  ", "MANAGE_BLOG")]
    [InlineData("gift.manage", "MANAGE_INVENTORY")]
    [InlineData("account.manage", "MANAGE_ACCOUNTS")]
    public void Normalize_MapsCodesAndAliases(string raw, string expected)
        => StaffPermissions.Normalize(raw).Should().Be(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Normalize_Blank_ReturnsEmpty(string? raw)
        => StaffPermissions.Normalize(raw).Should().BeEmpty();

    [Theory]
    [InlineData("unknown_perm", "UNKNOWN_PERM")]
    public void Normalize_Unknown_ReturnsUpperTrimmed(string raw, string expected)
        => StaffPermissions.Normalize(raw).Should().Be(expected);

    [Theory]
    [InlineData("REVIEW_AI", true)]
    [InlineData("ai.review", true)]
    [InlineData("manage_blog", true)]
    [InlineData("HACK", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValid_Rules(string? raw, bool expected)
        => StaffPermissions.IsValid(raw).Should().Be(expected);

    [Fact]
    public void EveryCatalogCode_And_Alias_IsValid()
    {
        foreach (var (code, alias, _, _) in StaffPermissions.Catalog)
        {
            StaffPermissions.IsValid(code).Should().BeTrue();
            StaffPermissions.IsValid(alias).Should().BeTrue();
            StaffPermissions.Normalize(alias).Should().Be(code);
        }
    }
}
