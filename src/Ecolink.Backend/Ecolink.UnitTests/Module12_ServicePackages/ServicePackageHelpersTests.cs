using Ecolink.Application.Dtos;
using Ecolink.Domain.Entities;
using Ecolink.Infrastructure.Services;
using FluentAssertions;
using Xunit;

namespace Ecolink.UnitTests.Module12_ServicePackages;

[Trait("Layer", "Unit")]
[Trait("Area", "PureLogic")]
public class ServicePackageHelpersTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{not json")]
    [InlineData("null")]
    public void ParseFeatures_InvalidOrEmpty_ReturnsBasicDefaults(string? json)
    {
        var f = ServicePackageHelpers.ParseFeatures(json);
        f.TierName.Should().Be("Basic");
        f.AdFree.Should().BeFalse();
        f.DailyPointMultiplier.Should().Be(1.0m);
        f.MapPriorityBoost.Should().Be(0);
    }

    [Fact]
    public void ParseFeatures_ProSeedJson_ParsesAllFlags()
    {
        var f = ServicePackageHelpers.ParseFeatures(CanonicalServicePackages.ProFeaturesJson);
        f.TierName.Should().Be("Pro");
        f.AdFree.Should().BeTrue();
        f.VerifiedBlueBadge.Should().BeTrue();
        f.FeaturedMapMarker.Should().BeTrue();
        f.EcoPlusBadge.Should().BeTrue();
        f.DailyPointMultiplier.Should().Be(1.2m);
        f.MapPriorityBoost.Should().Be(100);
    }

    [Fact]
    public void ParseFeatures_IsCaseInsensitive()
        => ServicePackageHelpers.ParseFeatures("{\"ADFREE\":true,\"TierName\":\"X\"}").AdFree.Should().BeTrue();

    [Fact]
    public void Serialize_Then_Parse_RoundTrips()
    {
        var src = new ServicePackageFeaturesDto
        {
            TierName = "Custom", AdFree = true, DailyPointMultiplier = 1.5m, EcoPlusBadge = true,
            VerifiedBlueBadge = false, FeaturedMapMarker = true, MapPriorityBoost = 7
        };
        var back = ServicePackageHelpers.ParseFeatures(ServicePackageHelpers.SerializeFeatures(src));
        back.Should().BeEquivalentTo(src);
    }

    [Fact]
    public void SerializeFeatures_Null_WritesCamelCaseBasicDefaults()
    {
        var json = ServicePackageHelpers.SerializeFeatures(null);
        json.Should().Contain("\"tierName\":\"Basic\"").And.Contain("\"adFree\":false");
    }

    private static UserSubscription Sub(string featuresJson) => new() { FeaturesSnapshot = featuresJson };

    [Fact]
    public void Aggregate_NoSubscriptions_IsBasic()
    {
        var s = ServicePackageHelpers.AggregateEntitlements(Array.Empty<UserSubscription>());
        s.CurrentTier.Should().Be("Basic");
        s.IsAdFree.Should().BeFalse();
        s.DailyPointMultiplier.Should().Be(1.0m);
    }

    [Fact]
    public void Aggregate_Premium_IsPremium()
    {
        var s = ServicePackageHelpers.AggregateEntitlements(new[] { Sub(CanonicalServicePackages.PremiumFeaturesJson) });
        s.CurrentTier.Should().Be("Premium");
        s.IsAdFree.Should().BeTrue();
        s.HasEcoPlusBadge.Should().BeTrue();
        s.DailyPointMultiplier.Should().Be(1.2m);
        s.HasVerifiedBlueBadge.Should().BeFalse();
    }

    [Fact]
    public void Aggregate_Pro_IsPro_EvenWithPremiumToo()
    {
        var s = ServicePackageHelpers.AggregateEntitlements(new[]
        {
            Sub(CanonicalServicePackages.PremiumFeaturesJson),
            Sub(CanonicalServicePackages.ProFeaturesJson)
        });
        s.CurrentTier.Should().Be("Pro");
        s.MapPriorityBoost.Should().Be(100);
        s.IsFeaturedMapMarker.Should().BeTrue();
    }

    [Fact]
    public void Aggregate_TakesMaxMultiplierAndBoost_NotSum()
    {
        var s = ServicePackageHelpers.AggregateEntitlements(new[]
        {
            Sub("{\"dailyPointMultiplier\":1.5,\"mapPriorityBoost\":10}"),
            Sub("{\"dailyPointMultiplier\":1.2,\"mapPriorityBoost\":50}")
        });
        s.DailyPointMultiplier.Should().Be(1.5m);
        s.MapPriorityBoost.Should().Be(50);
    }

    [Fact]
    public void Aggregate_CorruptSnapshot_IsIgnored()
    {
        var s = ServicePackageHelpers.AggregateEntitlements(new[] { Sub("{{{"), Sub(CanonicalServicePackages.PremiumFeaturesJson) });
        s.CurrentTier.Should().Be("Premium");
    }

    [Theory]
    [InlineData("PRO", false, true)]
    [InlineData(" pro ", false, true)]
    [InlineData("PREMIUM", false, false)]
    [InlineData("BASIC", false, false)]
    [InlineData(null, false, false)]
    [InlineData("PREMIUM", true, true)]     // yêu cầu KYB → coi như Pro
    [InlineData(null, true, true)]
    public void IsProPackage_Rules(string? code, bool kyb, bool expected)
        => ServicePackageHelpers.IsProPackage(code, kyb).Should().Be(expected);

    [Theory]
    [InlineData("PRO", false, false, 2)]
    [InlineData("Pro", false, false, 2)]
    [InlineData("PREMIUM", false, true, 2)] // requiresKyb thắng
    [InlineData("BASIC", false, false, 0)]
    [InlineData(null, false, false, 0)]
    [InlineData("", false, false, 0)]
    [InlineData("PREMIUM", false, false, 1)]
    [InlineData("Premium", false, false, 1)]
    [InlineData("PREMIUM", true, false, 0)]  // isDefaultFree thắng nhánh còn lại
    public void GetTierRank_Rules(string? tier, bool defaultFree, bool kyb, int expected)
        => ServicePackageHelpers.GetTierRank(tier, defaultFree, kyb).Should().Be(expected);

    [Fact]
    public void GetTierRank_Ordering_Basic_LessThan_Premium_LessThan_Pro()
    {
        ServicePackageHelpers.GetTierRank("BASIC").Should().BeLessThan(ServicePackageHelpers.GetTierRank("PREMIUM"));
        ServicePackageHelpers.GetTierRank("PREMIUM").Should().BeLessThan(ServicePackageHelpers.GetTierRank("PRO"));
    }

    [Fact]
    public void ComputeSha256Hex_IsUpperCaseHex()
        => ServicePackageHelpers.ComputeSha256Hex("abc")
            .Should().Be("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD");
}
