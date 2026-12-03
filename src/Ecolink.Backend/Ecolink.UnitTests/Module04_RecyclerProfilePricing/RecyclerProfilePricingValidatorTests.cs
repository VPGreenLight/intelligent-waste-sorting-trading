using Ecolink.Application.Dtos;
using Ecolink.Application.Validators;
using FluentAssertions;
using Xunit;
using static Ecolink.UnitTests.Common.ValidatorAssert;

namespace Ecolink.UnitTests.Module04_RecyclerProfilePricing;

[Trait("Layer", "Unit")]
[Trait("Area", "Validators")]
public class RecyclerProfilePricingValidatorTests
{
    // ═════════ Recycler profile / pricing ═════════
    private readonly UpdateRecyclerProfileRequestValidator _prof = new();

    private static UpdateRecyclerProfileRequest Prof() => new()
    { FacilityName = "Co so A", BusinessAddress = "1 Le Loi", Latitude = 10, Longitude = 106, ContactPhone = "0912345678" };

    [Fact] public void Profile_Valid_Passes() => IsValid(_prof, Prof()).Should().BeTrue();

    [Theory]
    [InlineData(20, false)]
    [InlineData(21, true)]
    [InlineData(0, true)]
    public void Profile_ContactPhone_Max20(int len, bool expectError)
    {
        var m = Prof(); m.ContactPhone = Str(len, '1');
        Has(_prof, m, nameof(m.ContactPhone)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(100, false)]
    [InlineData(101, true)]
    public void Profile_OperatingHours_Max100(int len, bool expectError)
    {
        var m = Prof(); m.OperatingHours = Str(len);
        Has(_prof, m, nameof(m.OperatingHours)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(91, true)]
    [InlineData(-91, true)]
    [InlineData(0, false)]
    public void Profile_Latitude(double v, bool expectError)
    {
        var m = Prof(); m.Latitude = v;
        Has(_prof, m, nameof(m.Latitude)).Should().Be(expectError);
    }

    // ───── CreateRecyclerPriceRequestValidator ─────
    private readonly CreateRecyclerPriceRequestValidator _cp = new();
    private static CreateRecyclerPriceRequest CP() => new() { WasteCategoryId = Guid.NewGuid(), PricePerKg = 5000m, MinQuantityKg = 1m };

    [Fact] public void CreatePrice_Valid_Passes() => IsValid(_cp, CP()).Should().BeTrue();

    [Fact]
    public void CreatePrice_NullCategory_Fails()
    {
        var m = CP(); m.WasteCategoryId = null;
        Has(_cp, m, nameof(m.WasteCategoryId)).Should().BeTrue();
    }

    [Fact]
    public void CreatePrice_EmptyGuidCategory_Fails()
    {
        var m = CP(); m.WasteCategoryId = Guid.Empty;
        Has(_cp, m, nameof(m.WasteCategoryId)).Should().BeTrue();
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("0", true)]
    [InlineData("-5", true)]
    [InlineData("1", false)]
    [InlineData("5000", false)]
    [InlineData("5000.5", true)]     // phải là số nguyên
    [InlineData("5000.00", false)]
    public void CreatePrice_PricePerKg_PositiveInteger(string? price, bool expectError)
    {
        var m = CP();
        m.PricePerKg = price == null ? null : decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture);
        Has(_cp, m, nameof(m.PricePerKg)).Should().Be(expectError);
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("0.1", false)]
    [InlineData("-1", true)]
    public void CreatePrice_MinQuantity_GreaterThanZero(string q, bool expectError)
    {
        var m = CP(); m.MinQuantityKg = decimal.Parse(q, System.Globalization.CultureInfo.InvariantCulture);
        Has(_cp, m, nameof(m.MinQuantityKg)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(200, false)]
    [InlineData(201, true)]
    public void CreatePrice_Conditions_Max200(int len, bool expectError)
    {
        var m = CP(); m.CollectionConditions = Str(len);
        Has(_cp, m, nameof(m.CollectionConditions)).Should().Be(expectError);
    }

    // ───── UpdateRecyclerPriceRequestValidator (tất cả optional) ─────
    private readonly UpdateRecyclerPriceRequestValidator _up = new();

    [Fact] public void UpdatePrice_AllNull_Passes() => IsValid(_up, new UpdateRecyclerPriceRequest()).Should().BeTrue();

    [Theory]
    [InlineData("0", true)]
    [InlineData("-1", true)]
    [InlineData("100", false)]
    [InlineData("100.5", true)]
    public void UpdatePrice_PricePerKg_WhenProvided(string price, bool expectError)
    {
        var m = new UpdateRecyclerPriceRequest { PricePerKg = decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture) };
        Has(_up, m, nameof(m.PricePerKg)).Should().Be(expectError);
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("0.5", false)]
    public void UpdatePrice_MinQuantity_WhenProvided(string q, bool expectError)
    {
        var m = new UpdateRecyclerPriceRequest { MinQuantityKg = decimal.Parse(q, System.Globalization.CultureInfo.InvariantCulture) };
        Has(_up, m, nameof(m.MinQuantityKg)).Should().Be(expectError);
    }

    // ───── BulkSavePricesRequestValidator ─────
    private readonly BulkSavePricesRequestValidator _bulk = new();

    [Fact]
    public void Bulk_EmptyList_Fails()
        => IsValid(_bulk, new BulkSavePricesRequest { Items = new() }).Should().BeFalse();

    [Fact]
    public void Bulk_ValidItems_Pass()
        => IsValid(_bulk, new BulkSavePricesRequest
        {
            Items = new() { new() { WasteCategoryId = Guid.NewGuid(), PricePerKg = 1000, MinQuantityKg = 1 } }
        }).Should().BeTrue();

    [Fact]
    public void Bulk_InvalidSecondItem_IsReportedWithIndex()
    {
        var m = new BulkSavePricesRequest
        {
            Items = new()
            {
                new() { WasteCategoryId = Guid.NewGuid(), PricePerKg = 1000, MinQuantityKg = 1 },
                new() { WasteCategoryId = Guid.NewGuid(), PricePerKg = 0, MinQuantityKg = 1 }
            }
        };
        var r = _bulk.Validate(m);
        r.Errors.Should().Contain(e => e.PropertyName == "Items[1].PricePerKg");
        r.Errors.Should().NotContain(e => e.PropertyName.StartsWith("Items[0]"));
    }

    [Fact]
    public void Bulk_FractionalPrice_Fails()
    {
        var m = new BulkSavePricesRequest { Items = new() { new() { WasteCategoryId = Guid.NewGuid(), PricePerKg = 10.5m, MinQuantityKg = 1 } } };
        IsValid(_bulk, m).Should().BeFalse();
    }

    // ───── Availability / Schedule ─────
    [Fact]
    public void Availability_NullIsOnline_Fails()
        => IsValid(new UpdateAvailabilityRequestValidator(), new UpdateAvailabilityRequest { IsOnline = null }).Should().BeFalse();

    [Theory]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void Availability_BusyReason_Max100(int len, bool valid)
        => IsValid(new UpdateAvailabilityRequestValidator(), new UpdateAvailabilityRequest { IsOnline = false, BusyReason = Str(len) }).Should().Be(valid);

    private readonly UpdateScheduleRequestValidator _sch = new();

    private static List<ScheduleDayDto> Days(int count) =>
        Enumerable.Range(0, count).Select(i => new ScheduleDayDto { DayOfWeek = i % 7, OpenTime = "08:00", CloseTime = "17:00" }).ToList();

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(7, true)]
    [InlineData(8, false)]
    public void Schedule_DayCount_1To7(int count, bool valid)
        => IsValid(_sch, new UpdateScheduleRequest { Days = Days(count) }).Should().Be(valid);

    [Theory]
    [InlineData(0, true)]
    [InlineData(6, true)]
    [InlineData(-1, false)]
    [InlineData(7, false)]
    public void Schedule_DayOfWeek_0To6(int dow, bool valid)
        => IsValid(_sch, new UpdateScheduleRequest { Days = new() { new ScheduleDayDto { DayOfWeek = dow } } }).Should().Be(valid);

    [Fact]
    public void Schedule_NullDays_ReturnsValidationError_NotException()
    {
        var m = new UpdateScheduleRequest { Days = null! };
        var act = () => _sch.Validate(m);
        act.Should().NotThrow();
        act().IsValid.Should().BeFalse();
    }
}
