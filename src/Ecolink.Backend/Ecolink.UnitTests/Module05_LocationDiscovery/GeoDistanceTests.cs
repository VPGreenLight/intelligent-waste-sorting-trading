using System.Reflection;
using Ecolink.Infrastructure.Services;
using FluentAssertions;
using Xunit;

namespace Ecolink.UnitTests.Module05_LocationDiscovery;

[Trait("Layer", "Unit")]
[Trait("Area", "PureLogic")]
public class GeoDistanceTests
{
    // CalculateDistanceKm là private static → gọi qua reflection (công thức Haversine, R = 6371 km).
    private static double Dist(double lat1, double lon1, double lat2, double lon2)
    {
        var mi = typeof(GeoMatchingService).GetMethod("CalculateDistanceKm", BindingFlags.NonPublic | BindingFlags.Static);
        mi.Should().NotBeNull("GeoMatchingService.CalculateDistanceKm đã bị đổi tên/chữ ký – cập nhật test");
        return (double)mi!.Invoke(null, new object[] { lat1, lon1, lat2, lon2 })!;
    }

    [Fact]
    public void SamePoint_IsZero() => Dist(10.77, 106.69, 10.77, 106.69).Should().BeApproximately(0, 1e-9);

    [Fact]
    public void IsSymmetric()
        => Dist(21.0285, 105.8542, 10.8231, 106.6297).Should().BeApproximately(Dist(10.8231, 106.6297, 21.0285, 105.8542), 1e-9);

    [Fact]
    public void OneDegreeOfLongitudeAtEquator_Is111Km()
        => Dist(0, 0, 0, 1).Should().BeApproximately(111.19, 0.05);

    [Fact]
    public void OneDegreeOfLatitude_Is111Km_AnywhereOnTheMeridian()
    {
        Dist(0, 100, 1, 100).Should().BeApproximately(111.19, 0.05);
        Dist(60, 100, 61, 100).Should().BeApproximately(111.19, 0.05);
    }

    [Fact]
    public void LongitudeDegreeShrinksWithLatitude()
        => Dist(60, 0, 60, 1).Should().BeApproximately(111.19 * Math.Cos(60 * Math.PI / 180), 0.1);

    [Fact]
    public void HanoiToHoChiMinh_IsAbout1138Km()
        => Dist(21.0285, 105.8542, 10.8231, 106.6297).Should().BeInRange(1130, 1146);

    [Fact]
    public void Antipodes_AreHalfTheEarthCircumference()
        => Dist(0, 0, 0, 180).Should().BeApproximately(Math.PI * 6371.0, 1.0);

    [Fact]
    public void ShortDistance_100Metres_IsAccurate()
        => Dist(10.0, 106.0, 10.0009, 106.0).Should().BeApproximately(0.1, 0.005);

    [Fact]
    public void CrossingTheDateLine_UsesShortestArc()
        => Dist(0, 179.5, 0, -179.5).Should().BeApproximately(111.19, 0.05);
}
