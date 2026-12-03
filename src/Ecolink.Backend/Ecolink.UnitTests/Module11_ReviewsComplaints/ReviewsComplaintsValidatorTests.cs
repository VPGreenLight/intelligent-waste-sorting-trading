using Ecolink.Application.Dtos;
using Ecolink.Application.Validators;
using FluentAssertions;
using Xunit;
using static Ecolink.UnitTests.Common.ValidatorAssert;

namespace Ecolink.UnitTests.Module11_ReviewsComplaints;

[Trait("Layer", "Unit")]
[Trait("Area", "Validators")]
public class ReviewsComplaintsValidatorTests
{
    // ═════════ Review & Complaint ═════════
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    [InlineData(-1, false)]
    public void CreateReview_Stars_1To5(int stars, bool valid)
        => IsValid(new CreateReviewRequestValidator(), new CreateReviewRequest { RatingStars = stars }).Should().Be(valid);

    [Theory]
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    public void CreateReview_Comment_Max1000(int len, bool valid)
        => IsValid(new CreateReviewRequestValidator(), new CreateReviewRequest { RatingStars = 5, Comment = Str(len) }).Should().Be(valid);

    [Theory]
    [InlineData("", false)]
    [InlineData("    ", false)]
    [InlineData("abcd", false)]
    [InlineData("abcde", true)]
    [InlineData("  abcde  ", true)]
    public void ReportReview_Reason_Min5(string reason, bool valid)
        => IsValid(new ReportReviewRequestValidator(), new ReportReviewRequest { Reason = reason }).Should().Be(valid);

    [Theory]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public void ReportReview_Reason_Max500(int len, bool valid)
        => IsValid(new ReportReviewRequestValidator(), new ReportReviewRequest { Reason = Str(len) }).Should().Be(valid);

    [Theory]
    [InlineData("Hide", "Vi pham quy dinh", true)]
    [InlineData("restore", "Vi pham quy dinh", true)]
    [InlineData(" HIDE ", "Vi pham quy dinh", true)]
    [InlineData("Delete", "Vi pham quy dinh", false)]
    [InlineData("", "Vi pham quy dinh", false)]
    [InlineData("Hide", "abcd", false)]
    [InlineData("Hide", "", false)]
    public void ModerateReview_Matrix(string action, string reason, bool valid)
        => IsValid(new ModerateReviewRequestValidator(), new ModerateReviewRequest { Action = action, ModerationReason = reason }).Should().Be(valid);

    // ───── SubmitComplaintRequestValidator ─────
    private readonly SubmitComplaintRequestValidator _cmp = new();

    private static SubmitComplaintRequest Cmp() => new()
    {
        HandoverRequestId = Guid.NewGuid(), Category = "ScaleDiscrepancy",
        Description = "Can bi lech 2kg so voi thuc te", EvidencePhotoUrls = new() { "https://cdn/a.jpg" }
    };

    [Fact] public void Complaint_Valid_Passes() => IsValid(_cmp, Cmp()).Should().BeTrue();

    [Fact]
    public void Complaint_EmptyHandoverId_Fails()
    {
        var m = Cmp(); m.HandoverRequestId = Guid.Empty;
        Has(_cmp, m, nameof(m.HandoverRequestId)).Should().BeTrue();
    }

    [Theory]
    [InlineData("ScaleDiscrepancy", false)]
    [InlineData("paymentissue", false)]
    [InlineData("NoShow", false)]
    [InlineData("Misconduct", false)]
    [InlineData("Other", false)]
    [InlineData("Fraud", true)]
    [InlineData("", true)]
    public void Complaint_Category_MustBeEnum(string cat, bool expectError)
    {
        var m = Cmp(); m.Category = cat;
        Has(_cmp, m, nameof(m.Category)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(14, true)]
    [InlineData(15, false)]
    [InlineData(2000, false)]
    [InlineData(2001, true)]
    public void Complaint_Description_15To2000(int len, bool expectError)
    {
        var m = Cmp(); m.Description = Str(len);
        Has(_cmp, m, nameof(m.Description)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public void Complaint_Evidence_Max5(int count, bool expectError)
    {
        var m = Cmp();
        m.EvidencePhotoUrls = Enumerable.Range(0, count).Select(i => $"https://cdn/{i}.jpg").ToList();
        Has(_cmp, m, nameof(m.EvidencePhotoUrls)).Should().Be(expectError);
    }

    [Fact]
    public void Complaint_NullEvidence_IsAllowed()
    {
        var m = Cmp(); m.EvidencePhotoUrls = null;
        IsValid(_cmp, m).Should().BeTrue();
    }

    [Theory]
    [InlineData("https://cdn/a.jpg", true)]
    [InlineData("http://cdn/a.jpg", true)]
    [InlineData("ftp://cdn/a.jpg", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("/relative/path.jpg", false)]
    [InlineData("not a url", false)]
    [InlineData("", false)]
    public void Complaint_EvidenceUrl_MustBeHttpAbsolute(string url, bool valid)
    {
        var m = Cmp(); m.EvidencePhotoUrls = new() { url };
        IsValid(_cmp, m).Should().Be(valid);
    }

    [Fact]
    public void Complaint_EvidenceUrl_Over1000Chars_Fails()
    {
        var m = Cmp(); m.EvidencePhotoUrls = new() { "https://x/" + Str(995) };
        IsValid(_cmp, m).Should().BeFalse();
    }

    // ───── ResolveComplaintRequestValidator ─────
    private readonly ResolveComplaintRequestValidator _res = new();

    private static ResolveComplaintRequest Res() => new() { ResolutionOutcome = "CompensateUser", ResolutionNote = "Da doi chieu can va xu ly" };

    [Fact] public void ResolveComplaint_Valid_Passes() => IsValid(_res, Res()).Should().BeTrue();

    [Theory]
    [InlineData("ConfirmReceiptAsIs", false)]
    [InlineData("compensateuser", false)]
    [InlineData("UpholdComplainant", false)]
    [InlineData("CancelDisputedOrder", false)]
    [InlineData("Dismissed", false)]
    [InlineData("Refund", true)]
    [InlineData("", true)]
    public void ResolveComplaint_Outcome_MustBeEnum(string outcome, bool expectError)
    {
        var m = Res(); m.ResolutionOutcome = outcome;
        Has(_res, m, nameof(m.ResolutionOutcome)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(9, true)]
    [InlineData(10, false)]
    [InlineData(2000, false)]
    [InlineData(2001, true)]
    public void ResolveComplaint_Note_10To2000(int len, bool expectError)
    {
        var m = Res(); m.ResolutionNote = Str(len);
        Has(_res, m, nameof(m.ResolutionNote)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(500, false)]
    [InlineData(501, true)]
    public void ResolveComplaint_WarningReason_Max500(int len, bool expectError)
    {
        var m = Res(); m.WarningReason = Str(len);
        Has(_res, m, nameof(m.WarningReason)).Should().Be(expectError);
    }
}
