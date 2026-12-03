using Ecolink.Domain.Enums;
using Ecolink.Domain.Exceptions;
using Ecolink.Infrastructure.Services;
using FluentAssertions;
using Xunit;

namespace Ecolink.UnitTests.Module06_HandoverRequest;

[Trait("Layer", "Unit")]
[Trait("Area", "PureLogic")]
public class HandoverTradeSyncHelperTests
{
    [Fact]
    public void StatusMapping_RoundTrips_ForEveryHandoverStatus()
    {
        foreach (var s in Enum.GetValues<HandoverStatus>())
        {
            var order = HandoverTradeSyncHelper.ToOrderStatus(s);
            order.ToString().Should().Be(s.ToString(), "tên trạng thái hai enum phải tương ứng");
            HandoverTradeSyncHelper.ToHandoverStatus(order).Should().Be(s);
        }
    }

    [Fact]
    public void StatusMapping_RoundTrips_ForEveryOrderStatus()
    {
        foreach (var o in Enum.GetValues<OrderStatus>())
        {
            var h = HandoverTradeSyncHelper.ToHandoverStatus(o);
            HandoverTradeSyncHelper.ToOrderStatus(h).Should().Be(o);
        }
    }

    [Theory]
    [InlineData(2026, 12, 1, 1, 0, "2026-12-01 (08:00 - 10:00)")]     // UTC 01:00 = ICT 08:00
    [InlineData(2026, 12, 1, 17, 30, "2026-12-02 (00:30 - 02:30)")]   // qua nửa đêm ICT → sang ngày hôm sau
    [InlineData(2026, 12, 1, 15, 30, "2026-12-01 (22:30 - 23:30)")]   // giờ kết thúc bị chặn ở 23
    public void FormatSlotText_ConvertsUtcToIct_AndCapsEndHour(int y, int mo, int d, int h, int mi, string expected)
        => HandoverTradeSyncHelper.FormatSlotText(new DateTime(y, mo, d, h, mi, 0, DateTimeKind.Utc)).Should().Be(expected);

    [Theory]
    [InlineData(1, 0)]
    [InlineData(3, 15)]
    [InlineData(8, 45)]
    [InlineData(16, 0)]      // ICT 23:00
    public void FormatSlotText_Then_ParseSlotToUtc_RoundTrips(int hourUtc, int minute)
    {
        var utc = new DateTime(2026, 12, 1, hourUtc, minute, 0, DateTimeKind.Utc);
        var fallback = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        HandoverTradeSyncHelper.ParseSlotToUtc(HandoverTradeSyncHelper.FormatSlotText(utc), fallback).Should().Be(utc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("sáng mai")]          // không có ngày/giờ nhận dạng được
    public void TryParseAppointmentSlot_Unparseable_ReturnsFalse_AndFallback(string? text)
    {
        var fallback = new DateTime(2026, 12, 1, 3, 0, 0, DateTimeKind.Utc);
        HandoverTradeSyncHelper.TryParseAppointmentSlotUtc(text, fallback, out var utc, out var hasDate, out var hasTime)
            .Should().BeFalse();
        utc.Should().Be(fallback);
        hasDate.Should().BeFalse();
        hasTime.Should().BeFalse();
    }

    [Fact]
    public void ParseSlotToUtc_Unparseable_ReturnsFallbackAsUtc()
    {
        var fallback = new DateTime(2026, 12, 1, 3, 0, 0, DateTimeKind.Unspecified);
        var r = HandoverTradeSyncHelper.ParseSlotToUtc("không rõ", fallback);
        r.Kind.Should().Be(DateTimeKind.Utc);
        r.Should().Be(fallback);
    }

    // ───── ValidateAppointmentWindowUtc (phụ thuộc DateTime.UtcNow nên chỉ dùng mốc cách xa biên) ─────
    [Fact]
    public void ValidateWindow_Tomorrow_IsAllowed()
    {
        var act = () => HandoverTradeSyncHelper.ValidateAppointmentWindowUtc(DateTime.UtcNow.AddDays(1));
        act.Should().NotThrow();
    }

    [Fact]
    public void ValidateWindow_MaxAheadDays_IsAllowed()
    {
        var act = () => HandoverTradeSyncHelper.ValidateAppointmentWindowUtc(
            DateTime.UtcNow.AddDays(HandoverTradeSyncHelper.MaxAppointmentAheadDays));
        act.Should().NotThrow();
    }

    [Fact]
    public void ValidateWindow_BeyondMaxAhead_Throws_BR_NEG_04()
    {
        var act = () => HandoverTradeSyncHelper.ValidateAppointmentWindowUtc(
            DateTime.UtcNow.AddDays(HandoverTradeSyncHelper.MaxAppointmentAheadDays + 1));
        act.Should().Throw<BusinessRuleException>().Which.RuleCode.Should().Be("BR-NEG-04");
    }

    [Theory]
    [InlineData(-2, true)]
    [InlineData(-2, false)]
    [InlineData(-30, true)]
    public void ValidateWindow_PastDate_Throws_RegardlessOfCheckTime(int days, bool checkTime)
    {
        var act = () => HandoverTradeSyncHelper.ValidateAppointmentWindowUtc(DateTime.UtcNow.AddDays(days), checkTime);
        act.Should().Throw<BusinessRuleException>().Which.RuleCode.Should().Be("BR-NEG-04");
    }

    [Fact]
    public void ValidateWindow_FewMinutesAgo_Throws_WhenCheckingTime()
    {
        var act = () => HandoverTradeSyncHelper.ValidateAppointmentWindowUtc(DateTime.UtcNow.AddMinutes(-10), checkTimeToo: true);
        act.Should().Throw<BusinessRuleException>();
    }
}
