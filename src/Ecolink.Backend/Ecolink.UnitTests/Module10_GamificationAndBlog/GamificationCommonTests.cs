using Ecolink.Domain.Enums;
using Ecolink.Domain.Exceptions;
using Ecolink.Infrastructure.Services;
using FluentAssertions;
using Xunit;

namespace Ecolink.UnitTests.Module10_GamificationAndBlog;

[Trait("Layer", "Unit")]
[Trait("Area", "PureLogic")]
public class GamificationCommonTests
{
    [Fact]
    public void GamTime_Ict_IsPlus7()
        => GamTime.Ict.Should().Be(TimeSpan.FromHours(7));

    [Theory]
    [InlineData(2026, 1, 1, 2025, 12, 31, 17)]
    [InlineData(2026, 3, 15, 2026, 3, 14, 17)]
    public void GamTime_StartOfDayUtc_IsMidnightIct_AsUtcKind(int y, int m, int d, int ey, int em, int ed, int eh)
    {
        var r = GamTime.StartOfDayUtc(new DateOnly(y, m, d));
        r.Should().Be(new DateTime(ey, em, ed, eh, 0, 0, DateTimeKind.Utc));
        r.Kind.Should().Be(DateTimeKind.Utc, "Npgsql từ chối Kind=Unspecified với timestamptz");
    }

    [Fact]
    public void GamTime_Today_IsWithinOneDayOfUtcDate()
    {
        var utc = DateOnly.FromDateTime(DateTime.UtcNow);
        (GamTime.Today().DayNumber - utc.DayNumber).Should().BeInRange(0, 1);
    }

    [Theory]
    [InlineData("abc", "abc")]
    [InlineData("50%", "50\\%")]
    [InlineData("a_b", "a\\_b")]
    [InlineData("a\\b", "a\\\\b")]
    [InlineData("%_\\", "\\%\\_\\\\")]
    [InlineData("", "")]
    public void EscapeLike_EscapesWildcards(string input, string expected)
        => GamErrors.EscapeLike(input).Should().Be(expected);

    [Theory]
    [InlineData("  abc  ", "%abc%")]
    [InlineData("50%", "%50\\%%")]
    public void Like_TrimsAndWraps(string input, string expected)
        => GamErrors.Like(input).Should().Be(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void CleanImageUrl_Blank_ReturnsNull(string? url)
        => GamErrors.CleanImageUrl(url, "R").Should().BeNull();

    [Theory]
    [InlineData("https://cdn.x/a.jpg")]
    [InlineData("http://cdn.x/a.PNG")]
    [InlineData("https://cdn.x/a.webp?v=1")]
    [InlineData("https://cdn.x/noext")]          // không có đuôi → cho qua
    [InlineData("/assets/img/a.jpeg")]
    public void CleanImageUrl_Valid_ReturnsTrimmedUrl(string url)
        => GamErrors.CleanImageUrl("  " + url + "  ", "R").Should().Be(url);

    [Theory]
    [InlineData("https://cdn.x/a.gif", "MSG-CLS-01")]
    [InlineData("https://cdn.x/a.svg", "MSG-CLS-01")]
    [InlineData("/assets/a.gif", "MSG-CLS-01")]
    [InlineData("/assets/noext", "MSG-CLS-01")]
    [InlineData("ftp://cdn.x/a.jpg", "MSG-AUTH-02")]
    [InlineData("javascript:alert(1)", "MSG-AUTH-02")]
    [InlineData("not a url", "MSG-AUTH-02")]
    public void CleanImageUrl_Invalid_Throws_WithMessageCode(string url, string code)
    {
        var act = () => GamErrors.CleanImageUrl(url, "BR-X");
        var ex = act.Should().Throw<BusinessRuleException>().Which;
        ex.MessageCode.Should().Be(code);
        ex.RuleCode.Should().Be("BR-X");
    }

    [Fact]
    public void CleanImageUrl_TooLong_Throws_MSG_NTF_03()
    {
        var act = () => GamErrors.CleanImageUrl("https://x/" + new string('a', 1000) + ".jpg", "R");
        act.Should().Throw<BusinessRuleException>().Which.MessageCode.Should().Be("MSG-NTF-03");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void CleanHttpUrl_Blank_ReturnsNull(string? url)
        => GamErrors.CleanHttpUrl(url, "R", "Link").Should().BeNull();

    [Fact]
    public void CleanHttpUrl_Valid_ReturnsTrimmed()
        => GamErrors.CleanHttpUrl(" https://a.b/c ", "R", "Link").Should().Be("https://a.b/c");

    [Theory]
    [InlineData("ftp://a.b")]
    [InlineData("a.b/c")]
    public void CleanHttpUrl_Invalid_Throws_AndMentionsLabel(string url)
    {
        var act = () => GamErrors.CleanHttpUrl(url, "R", "Nguồn");
        var ex = act.Should().Throw<BusinessRuleException>().Which;
        ex.MessageCode.Should().Be("MSG-AUTH-02");
        ex.Message.Should().Contain("Nguồn");
    }

    [Fact]
    public void CleanHttpUrl_TooLong_Throws()
    {
        var act = () => GamErrors.CleanHttpUrl("https://x/" + new string('a', 1000), "R", "Link");
        act.Should().Throw<BusinessRuleException>().Which.MessageCode.Should().Be("MSG-NTF-03");
    }

    [Fact]
    public void Rule_BuildsBusinessRuleException()
    {
        var ex = GamErrors.Rule("BR-1", "MSG-1", "m");
        ex.RuleCode.Should().Be("BR-1");
        ex.MessageCode.Should().Be("MSG-1");
        ex.Message.Should().Be("m");
    }

    [Theory]
    [InlineData(PointActionType.HandoverReward, "Handover_Reward")]
    [InlineData(PointActionType.DailyCheckin, "Daily_Checkin")]
    [InlineData(PointActionType.RedeemGift, "Redeem_Gift")]
    [InlineData(PointActionType.TreeCare, "Tree_Care")]
    [InlineData(PointActionType.LeaderboardBonus, "Leaderboard_Bonus")]
    [InlineData(PointActionType.Adjustment, "Adjustment")]
    [InlineData((PointActionType)999, "Adjustment")]
    public void PointsService_ActionText(PointActionType a, string expected)
        => PointsService.ActionText(a).Should().Be(expected);
}
