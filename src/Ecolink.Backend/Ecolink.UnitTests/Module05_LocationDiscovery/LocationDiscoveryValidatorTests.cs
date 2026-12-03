using Ecolink.Application.Dtos;
using Ecolink.Application.Validators;
using FluentAssertions;
using Xunit;
using static Ecolink.UnitTests.Common.ValidatorAssert;

namespace Ecolink.UnitTests.Module05_LocationDiscovery;

[Trait("Layer", "Unit")]
[Trait("Area", "Validators")]
public class LocationDiscoveryValidatorTests
{
    // ───── NearbyRecyclerFilterValidator ─────
    private readonly NearbyRecyclerFilterValidator _near = new();
    private static NearbyRecyclerFilterRequest Near() => new() { Lat = 10.77, Lng = 106.69, RadiusKm = 10 };

    [Fact] public void Nearby_Valid_Passes() => IsValid(_near, Near()).Should().BeTrue();

    [Theory]
    [InlineData(0.0, true)]     // chưa cấp quyền vị trí (MSG-MTH-02)
    [InlineData(10.0, false)]
    [InlineData(90.1, true)]
    public void Nearby_Lat(double v, bool expectError)
    {
        var m = Near(); m.Lat = v;
        Has(_near, m, nameof(m.Lat)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(0.0, true)]
    [InlineData(106.0, false)]
    [InlineData(-180.1, true)]
    public void Nearby_Lng(double v, bool expectError)
    {
        var m = Near(); m.Lng = v;
        Has(_near, m, nameof(m.Lng)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(0.49, true)]
    [InlineData(0.5, false)]
    [InlineData(50.0, false)]
    [InlineData(50.01, true)]
    public void Nearby_Radius_HalfKmTo50Km(double r, bool expectError)
    {
        var m = Near(); m.RadiusKm = r;
        Has(_near, m, nameof(m.RadiusKm)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("plastic", false)]
    [InlineData(" METAL ", false)]
    [InlineData("glass", false)]
    [InlineData("cardboard", false)]
    [InlineData("paper", false)]
    [InlineData("trash", true)]       // không nằm trong danh sách lọc
    [InlineData("organic", true)]
    public void Nearby_Category_Whitelist(string? cat, bool expectError)
    {
        var m = Near(); m.Category = cat;
        Has(_near, m, nameof(m.Category)).Should().Be(expectError);
    }
}
