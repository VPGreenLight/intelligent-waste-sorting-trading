using Ecolink.Application.Dtos;
using Ecolink.Application.Validators;
using FluentAssertions;
using Xunit;
using static Ecolink.UnitTests.Common.ValidatorAssert;

namespace Ecolink.UnitTests.Module02_AiClassification;

[Trait("Layer", "Unit")]
[Trait("Area", "Validators")]
public class WasteCatalogValidatorTests
{
    // ═════════ Waste catalog ═════════
    private readonly CreateWasteCategoryValidator _wc = new();
    private static CreateWasteCategoryRequest WC() => new() { Code = "plastic_bottle", Name = "Chai nhua", StandardBinColor = "Cam" };

    [Fact] public void WasteCategory_Valid_Passes() => IsValid(_wc, WC()).Should().BeTrue();

    [Theory]
    [InlineData("plastic", false)]
    [InlineData("e_waste_2", false)]
    [InlineData("Plastic", true)]       // chữ hoa
    [InlineData("nhựa", true)]          // có dấu
    [InlineData("a-b", true)]
    [InlineData("a b", true)]
    [InlineData("", true)]
    public void WasteCategory_Code_LowercaseSnake(string code, bool expectError)
    {
        var m = WC(); m.Code = code;
        Has(_wc, m, nameof(m.Code)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(50, false)]
    [InlineData(51, true)]
    public void WasteCategory_Code_Max50(int len, bool expectError)
    {
        var m = WC(); m.Code = Str(len);
        Has(_wc, m, nameof(m.Code)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(100, false)]
    [InlineData(101, true)]
    [InlineData(0, true)]
    public void WasteCategory_Name(int len, bool expectError)
    {
        var m = WC(); m.Name = Str(len);
        Has(_wc, m, nameof(m.Name)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(50, false)]
    [InlineData(51, true)]
    [InlineData(0, true)]
    public void WasteCategory_BinColor(int len, bool expectError)
    {
        var m = WC(); m.StandardBinColor = Str(len);
        Has(_wc, m, nameof(m.StandardBinColor)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(500, false)]
    [InlineData(501, true)]
    public void WasteCategory_DescriptionAndIcon_Max500(int len, bool expectError)
    {
        var m = WC(); m.Description = Str(len); m.IconUrl = Str(len);
        Has(_wc, m, nameof(m.Description)).Should().Be(expectError);
        Has(_wc, m, nameof(m.IconUrl)).Should().Be(expectError);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("Ten moi", true)]
    public void UpdateWasteCategory_Name_Required(string name, bool valid)
        => IsValid(new UpdateWasteCategoryValidator(), new UpdateWasteCategoryRequest { Name = name, StandardBinColor = "Xanh" }).Should().Be(valid);

    [Theory]
    [InlineData("Active", true)]
    [InlineData("inactive", true)]
    [InlineData(" Active ", true)]
    [InlineData("Deleted", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ToggleWasteCategory_Status(string? status, bool valid)
        => IsValid(new ToggleWasteCategoryStatusValidator(), new ToggleWasteCategoryStatusRequest { Status = status! }).Should().Be(valid);

    private readonly UpsertSortingRuleValidator _rule = new();
    private static UpsertSortingRuleRequest Rule() => new()
    { Title = "Chai nhua", PreparationSteps = "Rua sach", SortingInstruction = "Bo vao thung cam", HandlingAction = "Thu gom", ApplicableRegion = "VN" };

    [Fact] public void SortingRule_Valid_Passes() => IsValid(_rule, Rule()).Should().BeTrue();

    [Theory]
    [InlineData(150, false)]
    [InlineData(151, true)]
    [InlineData(0, true)]
    public void SortingRule_Title(int len, bool expectError)
    {
        var m = Rule(); m.Title = Str(len);
        Has(_rule, m, nameof(m.Title)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(2000, false)]
    [InlineData(2001, true)]
    public void SortingRule_PreparationAndInstruction_Max2000(int len, bool expectError)
    {
        var m = Rule(); m.PreparationSteps = Str(len); m.SortingInstruction = Str(len);
        Has(_rule, m, nameof(m.PreparationSteps)).Should().Be(expectError);
        Has(_rule, m, nameof(m.SortingInstruction)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(1000, false)]
    [InlineData(1001, true)]
    public void SortingRule_HandlingAndHazard_Max1000(int len, bool expectError)
    {
        var m = Rule(); m.HandlingAction = Str(len); m.HazardWarning = Str(len);
        Has(_rule, m, nameof(m.HandlingAction)).Should().Be(expectError);
        Has(_rule, m, nameof(m.HazardWarning)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(100, false)]
    [InlineData(101, true)]
    public void SortingRule_Region_Max100(int len, bool expectError)
    {
        var m = Rule(); m.ApplicableRegion = Str(len);
        Has(_rule, m, nameof(m.ApplicableRegion)).Should().Be(expectError);
    }
}
