using Ecolink.Application.Dtos;
using Ecolink.Application.Validators;
using FluentAssertions;
using Xunit;
using static Ecolink.UnitTests.Common.ValidatorAssert;

namespace Ecolink.UnitTests.Module10_GamificationAndBlog;

[Trait("Layer", "Unit")]
[Trait("Area", "Validators")]
public class GamificationValidatorTests
{
    // ═════════ Gift / Redeem / EcoFact ═════════
    private readonly SaveGiftRequestValidator _gift = new();
    private static SaveGiftRequest Gift() => new() { Name = "Voucher 50k", Type = "Voucher", PointsRequired = 100, StockQuantity = 10 };

    [Fact] public void Gift_Valid_Passes() => IsValid(_gift, Gift()).Should().BeTrue();

    [Theory]
    [InlineData("Physical", false)]
    [InlineData("voucher", false)]
    [InlineData(" Voucher ", false)]
    [InlineData("Coupon", true)]
    [InlineData("", true)]
    public void Gift_Type_Rules(string type, bool expectError)
    {
        var m = Gift(); m.Type = type;
        Has(_gift, m, nameof(m.Type)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(150, false)]
    [InlineData(151, true)]
    [InlineData(0, true)]
    public void Gift_Name_Length(int len, bool expectError)
    {
        var m = Gift(); m.Name = Str(len);
        Has(_gift, m, nameof(m.Name)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(-1, true)]
    public void Gift_Points_NonNegative(long pts, bool expectError)
    {
        var m = Gift(); m.PointsRequired = pts;
        Has(_gift, m, nameof(m.PointsRequired)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1_000_000, false)]
    [InlineData(1_000_001, true)]
    [InlineData(-1, true)]
    public void Gift_Stock_Range(int stock, bool expectError)
    {
        var m = Gift(); m.StockQuantity = stock;
        Has(_gift, m, nameof(m.StockQuantity)).Should().Be(expectError);
    }

    private readonly RedeemGiftRequestValidator _redeem = new();

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(10, false)]
    [InlineData(11, true)]
    public void Redeem_Quantity_1To10(int qty, bool expectError)
    {
        var m = new RedeemGiftRequest { Quantity = qty };
        Has(_redeem, m, nameof(m.Quantity)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(500, false)]
    [InlineData(501, true)]
    public void Redeem_Address_MaxLength(int len, bool expectError)
    {
        var m = new RedeemGiftRequest { Quantity = 1, DeliveryAddress = Str(len) };
        Has(_redeem, m, nameof(m.DeliveryAddress)).Should().Be(expectError);
    }

    [Fact]
    public void CreateRedemption_EmptyGiftId_Fails_AndInheritsQuantityRule()
    {
        var v = new CreateRedemptionRequestValidator();
        var m = new CreateRedemptionRequest { GiftId = Guid.Empty, Quantity = 11 };
        Has(v, m, nameof(m.GiftId)).Should().BeTrue();
        Has(v, m, nameof(m.Quantity)).Should().BeTrue();
        IsValid(v, new CreateRedemptionRequest { GiftId = Guid.NewGuid(), Quantity = 2 }).Should().BeTrue();
    }

    private readonly SaveEcoFactRequestValidator _fact = new();

    [Theory]
    [InlineData(200, false)]
    [InlineData(201, true)]
    [InlineData(0, true)]
    public void EcoFact_Title_Length(int len, bool expectError)
    {
        var m = new SaveEcoFactRequest { Title = Str(len), Content = "ok", UnlockTreeLevel = 1 };
        Has(_fact, m, nameof(m.Title)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(300, false)]
    [InlineData(301, true)]
    [InlineData(0, true)]
    public void EcoFact_Content_Length(int len, bool expectError)
    {
        var m = new SaveEcoFactRequest { Title = "t", Content = Str(len), UnlockTreeLevel = 1 };
        Has(_fact, m, nameof(m.Content)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(10, false)]
    public void EcoFact_UnlockLevel_Min1(int level, bool expectError)
    {
        var m = new SaveEcoFactRequest { Title = "t", Content = "c", UnlockTreeLevel = level };
        Has(_fact, m, nameof(m.UnlockTreeLevel)).Should().Be(expectError);
    }

    // ═════════ GamificationConfigDtoValidator ═════════
    private readonly GamificationConfigDtoValidator _cfg = new();

    private static GamificationConfigDto Cfg() => new()
    {
        DailyTreeCareLimit = 5, VoucherValidityDays = 30,
        TreeLevels = new List<TreeLevelConfigDto>
        {
            new() { Level = 1, Title = "Mầm", RequiredPoints = 0 },
            new() { Level = 2, Title = "Cây non", RequiredPoints = 100 },
            new() { Level = 3, Title = "Cây lớn", RequiredPoints = 500 }
        }
    };

    [Fact] public void GamConfig_Valid_Passes() => IsValid(_cfg, Cfg()).Should().BeTrue();

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(100, false)]
    [InlineData(101, true)]
    public void GamConfig_DailyTreeCareLimit_1To100(int v, bool expectError)
    {
        var m = Cfg(); m.DailyTreeCareLimit = v;
        Has(_cfg, m, nameof(m.DailyTreeCareLimit)).Should().Be(expectError);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(3650, false)]
    [InlineData(3651, true)]
    public void GamConfig_VoucherValidityDays_1To3650(int v, bool expectError)
    {
        var m = Cfg(); m.VoucherValidityDays = v;
        Has(_cfg, m, nameof(m.VoucherValidityDays)).Should().Be(expectError);
    }

    [Fact]
    public void GamConfig_NegativeCap_Fails()
    {
        var m = Cfg(); m.DailyNonTransactionCap = -1;
        Has(_cfg, m, nameof(m.DailyNonTransactionCap)).Should().BeTrue();
    }

    [Fact]
    public void GamConfig_EmptyTreeLevels_Fails()
    {
        var m = Cfg(); m.TreeLevels = new();
        Has(_cfg, m, nameof(m.TreeLevels)).Should().BeTrue();
    }

    [Fact]
    public void GamConfig_MoreThan10Levels_Fails()
    {
        var m = Cfg();
        m.TreeLevels = Enumerable.Range(1, 11).Select(i => new TreeLevelConfigDto { Level = i, Title = "L" + i, RequiredPoints = (i - 1) * 10 }).ToList();
        Has(_cfg, m, nameof(m.TreeLevels)).Should().BeTrue();
    }

    [Fact]
    public void GamConfig_Exactly10Levels_Passes()
    {
        var m = Cfg();
        m.TreeLevels = Enumerable.Range(1, 10).Select(i => new TreeLevelConfigDto { Level = i, Title = "L" + i, RequiredPoints = (i - 1) * 10 }).ToList();
        IsValid(_cfg, m).Should().BeTrue();
    }

    [Fact]
    public void GamConfig_Level1_MustStartAtZeroPoints()
    {
        var m = Cfg(); m.TreeLevels[0].RequiredPoints = 5;
        Has(_cfg, m, nameof(m.TreeLevels)).Should().BeTrue();
    }

    [Fact]
    public void GamConfig_LevelsMustBeContiguous()
    {
        var m = Cfg(); m.TreeLevels[2].Level = 4;       // 1,2,4 → thủng cấp 3
        Has(_cfg, m, nameof(m.TreeLevels)).Should().BeTrue();
    }

    [Fact]
    public void GamConfig_PointsMustStrictlyIncrease()
    {
        var m = Cfg(); m.TreeLevels[2].RequiredPoints = 100;   // bằng cấp 2
        Has(_cfg, m, nameof(m.TreeLevels)).Should().BeTrue();
    }

    [Fact]
    public void GamConfig_LevelsOutOfOrder_AreSortedBeforeCheck()
    {
        var m = Cfg();
        m.TreeLevels = m.TreeLevels.OrderByDescending(l => l.Level).ToList();   // 3,2,1
        IsValid(_cfg, m).Should().BeTrue();
    }

    [Theory]
    [InlineData(100, false)]
    [InlineData(101, true)]
    public void GamConfig_LevelTitle_MaxLength(int len, bool expectError)
    {
        var m = Cfg(); m.TreeLevels[1].Title = Str(len);
        Has(_cfg, m, nameof(m.TreeLevels)).Should().Be(expectError);
    }

    // ═════════ SaveLeaderboardCycleRequestValidator ═════════
    private readonly SaveLeaderboardCycleRequestValidator _lb = new();
    private static readonly DateTime T0 = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static SaveLeaderboardCycleRequest Cycle() => new()
    { Name = "Tuần 1", PeriodType = "Weekly", StartsAt = T0, EndsAt = T0.AddDays(7), Top1BonusPoints = 300, Top2BonusPoints = 200, Top3BonusPoints = 100 };

    [Fact] public void Leaderboard_Valid_Passes() => IsValid(_lb, Cycle()).Should().BeTrue();

    [Theory]
    [InlineData("Weekly", false)]
    [InlineData("monthly", false)]
    [InlineData("Quarterly", false)]
    [InlineData("week", false)]
    [InlineData("quarter", false)]
    [InlineData("Daily", true)]
    [InlineData("", true)]
    public void Leaderboard_PeriodType_Rules(string p, bool expectError)
    {
        var m = Cycle(); m.PeriodType = p;
        Has(_lb, m, nameof(m.PeriodType)).Should().Be(expectError);
    }

    [Fact]
    public void Leaderboard_EndMustBeAfterStart()
    {
        var m = Cycle(); m.EndsAt = m.StartsAt;
        Has(_lb, m, nameof(m.EndsAt)).Should().BeTrue();
        m.EndsAt = m.StartsAt.AddSeconds(1);
        Has(_lb, m, nameof(m.EndsAt)).Should().BeFalse();
    }

    [Theory]
    [InlineData(300, 200, 100, true)]
    [InlineData(100, 100, 100, true)]     // bằng nhau vẫn hợp lệ
    [InlineData(0, 0, 0, true)]
    [InlineData(100, 200, 50, false)]     // Top1 < Top2
    [InlineData(300, 100, 200, false)]    // Top2 < Top3
    [InlineData(300, 200, -1, false)]     // âm
    public void Leaderboard_Bonus_NonIncreasing(long t1, long t2, long t3, bool valid)
    {
        var m = Cycle(); m.Top1BonusPoints = t1; m.Top2BonusPoints = t2; m.Top3BonusPoints = t3;
        IsValid(_lb, m).Should().Be(valid);
    }

    [Theory]
    [InlineData(150, false)]
    [InlineData(151, true)]
    [InlineData(0, true)]
    public void Leaderboard_Name_Length(int len, bool expectError)
    {
        var m = Cycle(); m.Name = Str(len);
        Has(_lb, m, nameof(m.Name)).Should().Be(expectError);
    }
}
