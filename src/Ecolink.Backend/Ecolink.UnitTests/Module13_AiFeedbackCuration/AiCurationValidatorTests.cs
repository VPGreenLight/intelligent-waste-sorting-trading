using Ecolink.Application.Dtos;
using Ecolink.Application.Validators;
using FluentAssertions;
using Xunit;
using static Ecolink.UnitTests.Common.ValidatorAssert;

namespace Ecolink.UnitTests.Module13_AiFeedbackCuration;

[Trait("Layer", "Unit")]
[Trait("Area", "Validators")]
public class AiCurationValidatorTests
{
    // ═════════ AI feedback / curation ═════════
    private readonly SubmitFeedbackDtoValidator _fb = new();

    [Theory]
    [InlineData("", true)]
    [InlineData("plastic", false)]
    public void SubmitFeedback_UserLabel_Required(string label, bool expectError)
    {
        var m = new SubmitFeedbackDto { UserReportedLabel = label };
        Has(_fb, m, nameof(m.UserReportedLabel)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(50, false)]
    [InlineData(51, true)]
    public void SubmitFeedback_UserLabel_MaxLength(int len, bool expectError)
    {
        var m = new SubmitFeedbackDto { UserReportedLabel = Str(len) };
        Has(_fb, m, nameof(m.UserReportedLabel)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(0d, false)]      // 0 = bỏ qua rule
    [InlineData(0.5d, false)]
    [InlineData(1d, false)]
    [InlineData(1.01d, true)]
    [InlineData(-0.1d, true)]
    public void SubmitFeedback_Confidence_Range(double score, bool expectError)
    {
        var m = new SubmitFeedbackDto { UserReportedLabel = "metal", ConfidenceScore = score };
        Has(_fb, m, nameof(m.ConfidenceScore)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(500, false)]
    [InlineData(501, true)]
    public void SubmitFeedback_Note_MaxLength(int len, bool expectError)
    {
        var m = new SubmitFeedbackDto { UserReportedLabel = "metal", Note = Str(len) };
        Has(_fb, m, nameof(m.Note)).Should().Be(expectError);
    }

    // ───── YoloBoundingBoxDtoValidator ─────
    private readonly YoloBoundingBoxDtoValidator _yolo = new();
    private static YoloBoundingBoxDto Box() => new() { CategoryCode = "plastic", XCenter = .5, YCenter = .5, Width = .2, Height = .2 };

    [Fact] public void Yolo_Valid_Passes() => IsValid(_yolo, Box()).Should().BeTrue();

    [Theory]
    [InlineData(0d, false)]
    [InlineData(1d, false)]
    [InlineData(-0.001, true)]
    [InlineData(1.001, true)]
    public void Yolo_Center_Range(double v, bool expectError)
    {
        var x = Box(); x.XCenter = v;
        var y = Box(); y.YCenter = v;
        Has(_yolo, x, nameof(x.XCenter)).Should().Be(expectError);
        Has(_yolo, y, nameof(y.YCenter)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(0d, true)]          // phải > 0
    [InlineData(0.0001, false)]
    [InlineData(1d, false)]
    [InlineData(1.0001, true)]
    [InlineData(-0.5, true)]
    public void Yolo_Size_Range(double v, bool expectError)
    {
        var w = Box(); w.Width = v;
        var h = Box(); h.Height = v;
        Has(_yolo, w, nameof(w.Width)).Should().Be(expectError);
        Has(_yolo, h, nameof(h.Height)).Should().Be(expectError);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("glass", false)]
    public void Yolo_CategoryCode_Required(string code, bool expectError)
    {
        var b = Box(); b.CategoryCode = code;
        Has(_yolo, b, nameof(b.CategoryCode)).Should().Be(expectError);
    }

    // ───── ReviewAiFeedbackRequestValidator ─────
    private readonly ReviewAiFeedbackRequestValidator _review = new();

    [Theory]
    [InlineData("ApproveAndLabel", false)]
    [InlineData("approveandlabel", false)]
    [InlineData("  ApproveToQueue ", false)]
    [InlineData("Reject", false)]
    [InlineData("Delete", true)]
    [InlineData("", true)]
    [InlineData(null, true)]
    public void ReviewAi_Decision_MustBeEnumName(string? decision, bool expectError)
    {
        var m = new ReviewAiFeedbackRequest { Decision = decision!, VerifiedLabel = "plastic", ReviewNote = "ghi chu dai" };
        Has(_review, m, nameof(m.Decision)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("plastic", false)]
    public void ReviewAi_ApproveAndLabel_RequiresVerifiedLabel(string? label, bool expectError)
    {
        var m = new ReviewAiFeedbackRequest { Decision = "ApproveAndLabel", VerifiedLabel = label };
        Has(_review, m, nameof(m.VerifiedLabel)).Should().Be(expectError);
    }

    [Fact]
    public void ReviewAi_ApproveToQueue_DoesNotRequireVerifiedLabel()
    {
        var m = new ReviewAiFeedbackRequest { Decision = "ApproveToQueue" };
        Has(_review, m, nameof(m.VerifiedLabel)).Should().BeFalse();
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("   ", true)]
    [InlineData("abcd", true)]       // 4 ký tự
    [InlineData("abcde", false)]     // 5 ký tự
    [InlineData("  abcde  ", false)]
    public void ReviewAi_Reject_RequiresNoteMin5(string? note, bool expectError)
    {
        var m = new ReviewAiFeedbackRequest { Decision = "Reject", ReviewNote = note };
        Has(_review, m, nameof(m.ReviewNote)).Should().Be(expectError);
    }

    [Fact]
    public void ReviewAi_InvalidYoloBox_IsReportedWithIndex()
    {
        var m = new ReviewAiFeedbackRequest
        {
            Decision = "ApproveToQueue",
            YoloAnnotations = new List<YoloBoundingBoxDto> { Box(), new() { CategoryCode = "glass", XCenter = 2, YCenter = .5, Width = .1, Height = .1 } }
        };
        var result = _review.Validate(m);
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == "YoloAnnotations[1].XCenter");
    }

    // ───── AssignGroundTruthLabelRequestValidator ─────
    private readonly AssignGroundTruthLabelRequestValidator _assign = new();

    [Theory]
    [InlineData(false, null, true)]
    [InlineData(false, "", true)]
    [InlineData(false, "metal", false)]
    [InlineData(true, null, false)]      // loại khỏi dataset → không cần nhãn
    public void AssignLabel_Label_RequiredUnlessExcluded(bool exclude, string? label, bool expectError)
    {
        var m = new AssignGroundTruthLabelRequest { ExcludeFromDataset = exclude, GroundTruthLabel = label };
        Has(_assign, m, nameof(m.GroundTruthLabel)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(500, false)]
    [InlineData(501, true)]
    public void AssignLabel_QualityNote_MaxLength(int len, bool expectError)
    {
        var m = new AssignGroundTruthLabelRequest { GroundTruthLabel = "metal", QualityNote = Str(len) };
        Has(_assign, m, nameof(m.QualityNote)).Should().Be(expectError);
    }

    // ───── BatchAssignLabelsRequestValidator ─────
    private readonly BatchAssignLabelsRequestValidator _batch = new();

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(200, false)]
    [InlineData(201, true)]
    public void BatchAssign_ItemCount_Boundary(int count, bool expectError)
    {
        var m = new BatchAssignLabelsRequest
        {
            ItemIds = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToList(),
            GroundTruthLabel = "paper"
        };
        Has(_batch, m, nameof(m.ItemIds)).Should().Be(expectError);
    }

    [Fact]
    public void BatchAssign_EmptyLabel_Fails()
    {
        var m = new BatchAssignLabelsRequest { ItemIds = new() { Guid.NewGuid() }, GroundTruthLabel = "" };
        Has(_batch, m, nameof(m.GroundTruthLabel)).Should().BeTrue();
    }

    [Fact]
    public void BatchAssign_NullItemIds_ReturnsValidationError_NotException()
    {
        var m = new BatchAssignLabelsRequest { ItemIds = null!, GroundTruthLabel = "paper" };
        var act = () => _batch.Validate(m);
        act.Should().NotThrow();
        act().IsValid.Should().BeFalse();
    }

    // ───── CreateDatasetVersionRequestValidator ─────
    private readonly CreateDatasetVersionRequestValidator _ds = new();
    private static CreateDatasetVersionRequest Ver() => new() { VersionCode = "v1.0.0", VersionName = "Ban dau", TrainRatio = 70, ValRatio = 20, TestRatio = 10 };

    [Fact] public void Dataset_Valid_Passes() => IsValid(_ds, Ver()).Should().BeTrue();

    [Theory]
    [InlineData("v1.0.0", false)]
    [InlineData("v10.20.30", false)]
    [InlineData(" v1.0.0 ", false)]
    [InlineData("1.0.0", true)]
    [InlineData("v1.0", true)]
    [InlineData("v1.0.0.1", true)]
    [InlineData("V1.0.0", true)]
    [InlineData("v1.a.0", true)]
    [InlineData("", true)]
    public void Dataset_VersionCode_MustBeSemVer(string code, bool expectError)
    {
        var m = Ver(); m.VersionCode = code;
        Has(_ds, m, nameof(m.VersionCode)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(70, 20, 10, true)]
    [InlineData(100, 0, 0, true)]
    [InlineData(60, 20, 10, false)]      // tổng 90
    [InlineData(80, 20, 10, false)]      // tổng 110
    [InlineData(0, 50, 50, false)]       // Train phải > 0
    [InlineData(110, -5, -5, false)]     // Val/Test âm
    public void Dataset_Ratios_MustSumTo100(int train, int val, int test, bool valid)
    {
        var m = Ver(); m.TrainRatio = train; m.ValRatio = val; m.TestRatio = test;
        IsValid(_ds, m).Should().Be(valid);
    }

    [Theory]
    [InlineData(150, false)]
    [InlineData(151, true)]
    public void Dataset_VersionName_MaxLength(int len, bool expectError)
    {
        var m = Ver(); m.VersionName = Str(len);
        Has(_ds, m, nameof(m.VersionName)).Should().Be(expectError);
    }
}
