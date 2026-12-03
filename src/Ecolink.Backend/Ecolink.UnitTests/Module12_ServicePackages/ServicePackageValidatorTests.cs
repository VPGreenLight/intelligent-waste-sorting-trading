using Ecolink.Application.Dtos;
using Ecolink.Application.Validators;
using FluentAssertions;
using Xunit;
using static Ecolink.UnitTests.Common.ValidatorAssert;

namespace Ecolink.UnitTests.Module12_ServicePackages;

[Trait("Layer", "Unit")]
[Trait("Area", "Validators")]
public class ServicePackageValidatorTests
{
    // ═════════ Service package ═════════
    private readonly UpsertServicePackageRequestValidator _pkg = new();

    private static UpsertServicePackageRequest Paid() => new()
    { PackageCode = "PREMIUM_PLUS", PackageName = "Premium Plus", TargetRole = "All", PriceVnd = 59000m, DurationDays = 30 };

    private static UpsertServicePackageRequest Basic() => new()
    { PackageCode = "BASIC", PackageName = "Basic", TargetRole = "All", PriceVnd = 0m, DurationDays = 0 };

    [Fact] public void Package_PaidValid_Passes() => IsValid(_pkg, Paid()).Should().BeTrue();
    [Fact] public void Package_BasicValid_Passes() => IsValid(_pkg, Basic()).Should().BeTrue();

    [Theory]
    [InlineData("PRO", false)]
    [InlineData("PREMIUM_30", false)]
    [InlineData("AB", true)]               // < 3
    [InlineData("pro", true)]              // chữ thường
    [InlineData("PRO-1", true)]            // dấu gạch ngang
    [InlineData("PRO 1", true)]
    [InlineData("", true)]
    public void Package_Code_Format(string code, bool expectError)
    {
        var m = Paid(); m.PackageCode = code;
        Has(_pkg, m, nameof(m.PackageCode)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(150, false)]
    [InlineData(151, true)]
    public void Package_Name_2To150(int len, bool expectError)
    {
        var m = Paid(); m.PackageName = Str(len);
        Has(_pkg, m, nameof(m.PackageName)).Should().Be(expectError);
    }

    [Theory]
    [InlineData("User", false)]
    [InlineData("recycler", false)]
    [InlineData(" All ", false)]
    [InlineData("Admin", true)]
    [InlineData("", true)]
    public void Package_TargetRole(string role, bool expectError)
    {
        var m = Paid(); m.TargetRole = role;
        Has(_pkg, m, nameof(m.TargetRole)).Should().Be(expectError);
    }

    [Theory]
    [InlineData("1999", true)]
    [InlineData("2000", false)]
    [InlineData("1000000", false)]
    public void Package_Paid_MinPrice2000(string price, bool expectError)
    {
        var m = Paid(); m.PriceVnd = decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture);
        Has(_pkg, m, nameof(m.PriceVnd)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(730, false)]
    [InlineData(731, true)]
    public void Package_Paid_Duration1To730(int days, bool expectError)
    {
        var m = Paid(); m.DurationDays = days;
        Has(_pkg, m, nameof(m.DurationDays)).Should().Be(expectError);
    }

    [Fact]
    public void Package_Basic_MustBeFreeAndPermanent()
    {
        var m = Basic(); m.PriceVnd = 1000m;
        Has(_pkg, m, nameof(m.PriceVnd)).Should().BeTrue();
        m = Basic(); m.DurationDays = 30;
        Has(_pkg, m, nameof(m.DurationDays)).Should().BeTrue();
    }

    [Fact]
    public void Package_BasicCode_IsCaseInsensitiveForPricingRules()
    {
        // "basic" vi phạm regex mã gói (chữ hoa) nhưng các rule giá vẫn coi là BASIC → không báo lỗi giá/chu kỳ.
        var m = Basic(); m.PackageCode = " basic ";
        Has(_pkg, m, nameof(m.PriceVnd)).Should().BeFalse();
        Has(_pkg, m, nameof(m.DurationDays)).Should().BeFalse();
    }

    // ───── ResolvePaymentAnomalyRequestValidator ─────
    private readonly ResolvePaymentAnomalyRequestValidator _pay = new();

    [Theory]
    [InlineData("ApproveAndActivate", null, null, true)]
    [InlineData("CloseAnomaly", null, null, true)]
    [InlineData("ManualMatchOrder", "ORD-1", null, true)]
    [InlineData("ManualMatchOrder", null, null, false)]       // thiếu targetOrderCode
    [InlineData("MarkRefunded", null, "BANKREF1", true)]
    [InlineData("MarkRefunded", null, null, false)]           // thiếu bank ref
    [InlineData("MarkExcessRefunded", null, null, false)]
    [InlineData("MarkExcessRefunded", null, "REF", true)]
    [InlineData("markrefunded", null, "REF", true)]
    [InlineData("Explode", null, null, false)]
    [InlineData("", null, null, false)]
    public void PaymentAnomaly_ActionMatrix(string action, string? targetOrder, string? bankRef, bool valid)
    {
        var m = new ResolvePaymentAnomalyRequest
        {
            Action = action, TargetOrderCode = targetOrder, ResolutionBankRef = bankRef,
            ResolutionNote = "Da doi soat xong voi ngan hang"
        };
        IsValid(_pay, m).Should().Be(valid);
    }

    [Theory]
    [InlineData(9, false)]
    [InlineData(10, true)]
    [InlineData(500, true)]
    [InlineData(501, false)]
    public void PaymentAnomaly_Note_10To500(int len, bool valid)
        => IsValid(_pay, new ResolvePaymentAnomalyRequest { Action = "CloseAnomaly", ResolutionNote = Str(len) }).Should().Be(valid);
}
