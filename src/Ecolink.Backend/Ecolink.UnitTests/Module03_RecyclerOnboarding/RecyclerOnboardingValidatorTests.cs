using Ecolink.Application.Dtos;
using Ecolink.Application.Validators;
using FluentAssertions;
using Xunit;
using static Ecolink.UnitTests.Common.ValidatorAssert;

namespace Ecolink.UnitTests.Module03_RecyclerOnboarding;

[Trait("Layer", "Unit")]
[Trait("Area", "Validators")]
public class RecyclerOnboardingValidatorTests
{
    // ═════════ Recycler onboarding ═════════
    private readonly ApplyRecyclerUpgradeValidator _apply = new();

    private static ApplyRecyclerUpgradeRequest Apply() => new()
    {
        FacilityName = "Co so A", RepresentativeName = "Nguyen B", BusinessAddress = "1 Le Loi",
        Latitude = 10.77, Longitude = 106.69, ContactPhone = "0912345678",
        LegalPermitUrl = "https://x/permit.jpg", BusinessPhotoUrl = "https://x/photo.jpg"
    };

    [Fact] public void ApplyUpgrade_Valid_Passes() => IsValid(_apply, Apply()).Should().BeTrue();

    [Theory]
    [InlineData(0.0, true)]          // 0 = chưa chọn tọa độ
    [InlineData(0.0001, false)]
    [InlineData(90.0, false)]
    [InlineData(90.01, true)]
    [InlineData(-90.0, false)]
    public void ApplyUpgrade_Latitude(double v, bool expectError)
    {
        var m = Apply(); m.Latitude = v;
        Has(_apply, m, nameof(m.Latitude)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(0.0, true)]
    [InlineData(180.0, false)]
    [InlineData(-180.0, false)]
    [InlineData(180.01, true)]
    public void ApplyUpgrade_Longitude(double v, bool expectError)
    {
        var m = Apply(); m.Longitude = v;
        Has(_apply, m, nameof(m.Longitude)).Should().Be(expectError);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("0912345678", false)]
    [InlineData("+84912345678", false)]
    [InlineData("091234567", false)]      // 0 + 8 chữ số: cho phép (8–10)
    [InlineData("09123456", true)]        // 0 + 7 chữ số
    [InlineData("091234567890", true)]    // 0 + 11 chữ số
    [InlineData("84912345678", true)]
    [InlineData("abc", true)]
    public void ApplyUpgrade_ContactPhone(string phone, bool expectError)
    {
        var m = Apply(); m.ContactPhone = phone;
        Has(_apply, m, nameof(m.ContactPhone)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(150, false)]
    [InlineData(151, true)]
    [InlineData(0, true)]
    public void ApplyUpgrade_FacilityName(int len, bool expectError)
    {
        var m = Apply(); m.FacilityName = Str(len);
        Has(_apply, m, nameof(m.FacilityName)).Should().Be(expectError);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("https://x/a.jpg", false)]
    public void ApplyUpgrade_Documents_Required(string url, bool expectError)
    {
        var m = Apply(); m.LegalPermitUrl = url; m.BusinessPhotoUrl = url;
        Has(_apply, m, nameof(m.LegalPermitUrl)).Should().Be(expectError);
        Has(_apply, m, nameof(m.BusinessPhotoUrl)).Should().Be(expectError);
    }

    [Fact]
    public void ApplyUpgrade_Individual_RequiresBothCccdSides_AndAllowsEmptyPermit()
    {
        var valid = Apply();
        valid.RecyclerType = "Individual";
        valid.LegalPermitUrl = "";
        valid.BusinessPhotoUrl = "";
        valid.IdentityCardFrontUrl = "https://x/cccd-front.jpg";
        valid.IdentityCardBackUrl = "https://x/cccd-back.jpg";
        IsValid(_apply, valid).Should().BeTrue();

        var missingBack = Apply();
        missingBack.RecyclerType = "Individual";
        missingBack.LegalPermitUrl = "";
        missingBack.BusinessPhotoUrl = "";
        missingBack.IdentityCardFrontUrl = "https://x/cccd-front.jpg";
        missingBack.IdentityCardBackUrl = "";
        Has(_apply, missingBack, nameof(missingBack.IdentityCardBackUrl)).Should().BeTrue();
        Has(_apply, missingBack, nameof(missingBack.LegalPermitUrl)).Should().BeFalse();
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public void ApplyUpgrade_Facility_WhenPhotoListProvided_RequiresExactFivePhotos(int photoCount, bool expectError)
    {
        var m = Apply();
        m.RecyclerType = "Facility";
        m.BusinessPhotoUrls = Enumerable.Range(1, photoCount)
            .Select(i => $"https://x/warehouse-{i}.jpg")
            .ToList();
        Has(_apply, m, nameof(m.BusinessPhotoUrls)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(true, null, true)]
    [InlineData(true, "", true)]
    [InlineData(false, null, false)]
    [InlineData(false, "", false)]
    [InlineData(false, "ngắn", false)]            // < 10 ký tự
    [InlineData(false, "123456789", false)]       // 9 ký tự
    [InlineData(false, "1234567890", true)]       // 10 ký tự
    public void VerifyRecycler_RejectionReason_RequiredWhenRejected(bool approved, string? reason, bool valid)
        => IsValid(new VerifyRecyclerApplicationValidator(), new VerifyRecyclerApplicationRequest { IsApproved = approved, RejectionReason = reason }).Should().Be(valid);
}
