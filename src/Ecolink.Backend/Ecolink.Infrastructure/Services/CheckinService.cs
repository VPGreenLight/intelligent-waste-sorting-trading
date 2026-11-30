using Ecolink.Application.Dtos;
using Ecolink.Application.Interfaces;
using Ecolink.Domain.Entities;
using Ecolink.Domain.Enums;
using Ecolink.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Ecolink.Infrastructure.Services;

/// <summary>
/// Điểm danh hằng ngày (UC U-13, BR-GAM-09, BR-GAM-02). Một lần mỗi ngày theo giờ ICT (reset 00:00), thưởng = điểm cơ bản
/// + thưởng chuỗi (tăng theo ngày liên tiếp, có trần), bỏ lỡ một ngày thì chuỗi về 1. Điểm bị cắt theo trần điểm phi giao dịch.
/// </summary>
public class CheckinService : ICheckinService
{
    private readonly ApplicationDbContext _db;
    private readonly IPointsService _points;
    private readonly IGamificationConfigService _config;

    public CheckinService(ApplicationDbContext db, IPointsService points, IGamificationConfigService config)
    {
        _db = db;
        _points = points;
        _config = config;
    }

    public async Task<CheckinStatusDto> GetStatusAsync(Guid userId, CancellationToken ct = default)
    {
        var s = await _config.GetSettingsAsync(ct);
        var today = GamTime.Today();
        var logs = await _db.DailyCheckinLogs.AsNoTracking()
            .Where(l => l.UserId == userId && l.CheckinDate >= today.AddDays(-6))
            .OrderByDescending(l => l.CheckinDate).ToListAsync(ct);
        var last = await _db.DailyCheckinLogs.AsNoTracking().Where(l => l.UserId == userId)
            .OrderByDescending(l => l.CheckinDate).FirstOrDefaultAsync(ct);

        var checkedToday = last != null && last.CheckinDate == today;
        var continuing = last != null && last.CheckinDate >= today.AddDays(-1);
        var current = last == null ? 0 : (continuing ? last.StreakCount : 0);
        var next = checkedToday ? current : (continuing ? current + 1 : 1);
        var remaining = await CapRemainingAsync(userId, s, today, ct);
        var entitlements = await GetEntitlementSummaryAsync(userId, ct);
        var multiplier = entitlements.DailyPointMultiplier > 1m ? entitlements.DailyPointMultiplier : 1m;
        var multipliedPreview = (long)Math.Round(s.CheckinReward(next) * multiplier, MidpointRounding.AwayFromZero);

        return new CheckinStatusDto
        {
            CheckedInToday = checkedToday,
            CurrentStreak = current,
            NextStreak = next,
            StreakWillReset = !checkedToday && last != null && last.CheckinDate < today.AddDays(-1),
            TodayRewardPreview = checkedToday ? 0 : Math.Min(multipliedPreview, remaining),
            DailyCapRemaining = remaining,
            WalletBalance = (await _points.GetWalletAsync(userId, ct)).Balance,
            Calendar = Enumerable.Range(0, 7).Select(i => today.AddDays(i - 6)).Select(d =>
            {
                var log = logs.FirstOrDefault(l => l.CheckinDate == d);
                return new CheckinDayDto { Date = d, CheckedIn = log != null, PointsAwarded = log?.PointsAwarded ?? 0 };
            }).ToList()
        };
    }

    public async Task<CheckinResultDto> CheckInAsync(Guid userId, CancellationToken ct = default)
    {
        var s = await _config.GetSettingsAsync(ct);
        var today = GamTime.Today();

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var last = await _db.DailyCheckinLogs.AsNoTracking().Where(l => l.UserId == userId)
            .OrderByDescending(l => l.CheckinDate).FirstOrDefaultAsync(ct);
        if (last != null && last.CheckinDate == today) throw AlreadyCheckedIn();

        var streak = last != null && last.CheckinDate == today.AddDays(-1) ? last.StreakCount + 1 : 1;
        var entitlements = await GetEntitlementSummaryAsync(userId, ct);
        var multiplier = entitlements.DailyPointMultiplier > 1m ? entitlements.DailyPointMultiplier : 1m;
        var reward = (long)Math.Round(s.CheckinReward(streak) * multiplier, MidpointRounding.AwayFromZero);

        var remaining = await CapRemainingAsync(userId, s, today, ct);
        if (remaining <= 0)
            throw GamErrors.Rule("BR-GAM-02", "MSG-GAM-05", "Bạn đã đạt giới hạn điểm trong ngày.");
        var award = Math.Min(reward, remaining);

        _db.DailyCheckinLogs.Add(new DailyCheckinLog { UserId = userId, CheckinDate = today, StreakCount = streak, PointsAwarded = award });
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (GamErrors.IsUniqueViolation(ex, "ux_daily_checkin_user_date"))
        {
            throw AlreadyCheckedIn();      // bấm đúp / hai request cùng lúc: chỉ một request thắng
        }

        if (award > 0)
            await _points.CreditAsync(userId, award, PointActionType.DailyCheckin, "DailyCheckin", $"{userId}:{today:yyyy-MM-dd}",
                $"CHECKIN:{userId}:{today:yyyy-MM-dd}", $"Điểm danh ngày {today:dd/MM/yyyy} (chuỗi {streak} ngày)", ct);
        await tx.CommitAsync(ct);

        return new CheckinResultDto
        {
            PointsAwarded = award,
            StreakCount = streak,
            LimitedByDailyCap = award < reward,
            WalletBalance = (await _points.GetWalletAsync(userId, ct)).Balance
        };
    }

    /// <summary>Phần còn lại của trần điểm phi giao dịch hôm nay (BR-GAM-02: gộp Check-in + Thu hoạch Cây Ảo + Xem Ads Tài trợ).</summary>
    private Task<long> CapRemainingAsync(Guid userId, GamSettings s, DateOnly today, CancellationToken ct) =>
        TreeCareShared.ComputeNonTransactionCapRemainingAsync(_db, userId, s, today, ct);

    private static Ecolink.Domain.Exceptions.BusinessRuleException AlreadyCheckedIn() =>
        GamErrors.Rule("BR-GAM-09", "MSG-GEN-01", "Bạn đã điểm danh hôm nay rồi.");

    private const int DailyAdWatchLimit = 3;
    private const long AdWatchRewardPoints = 15L;
    private const int MinAdWatchSeconds = 10;

    public async Task<AdRewardStatusDto> GetAdRewardStatusAsync(Guid userId, CancellationToken ct = default)
    {
        var s = await _config.GetSettingsAsync(ct);
        var today = GamTime.Today();
        var startUtc = GamTime.StartOfDayUtc(today);

        var watchedToday = await _db.PointTransactions.AsNoTracking()
            .CountAsync(t => t.UserId == userId
                && t.SourceType == "SponsoredAd"
                && t.CreatedAt >= startUtc, ct);

        var remainingViews = Math.Max(0, DailyAdWatchLimit - watchedToday);
        var remainingCap = await CapRemainingAsync(userId, s, today, ct);
        var preview = remainingViews > 0 ? Math.Min(AdWatchRewardPoints, remainingCap) : 0L;
        var entitlements = await GetEntitlementSummaryAsync(userId, ct);

        return new AdRewardStatusDto
        {
            WatchedToday = watchedToday,
            DailyLimit = DailyAdWatchLimit,
            RemainingViews = remainingViews,
            PointsPerView = AdWatchRewardPoints,
            NextRewardPreview = preview,
            DailyCapRemaining = remainingCap,
            WalletBalance = (await _points.GetWalletAsync(userId, ct)).Balance,
            IsAdFree = entitlements.IsAdFree,
            CurrentTier = entitlements.CurrentTier
        };
    }

    public async Task<AdRewardClaimResultDto> ClaimAdRewardAsync(
        Guid userId,
        ClaimAdRewardRequest? request = null,
        CancellationToken ct = default)
    {
        var watchedSeconds = request?.WatchedSeconds ?? MinAdWatchSeconds;
        if (watchedSeconds < MinAdWatchSeconds)
        {
            throw GamErrors.Rule("BR-GAM-02", "MSG-GEN-01",
                $"Vui lòng xem đủ thời lượng tối thiểu {MinAdWatchSeconds} giây để nhận điểm thưởng.");
        }

        var s = await _config.GetSettingsAsync(ct);
        var today = GamTime.Today();
        var startUtc = GamTime.StartOfDayUtc(today);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var watchedToday = await _db.PointTransactions.AsNoTracking()
            .CountAsync(t => t.UserId == userId
                && t.SourceType == "SponsoredAd"
                && t.CreatedAt >= startUtc, ct);

        if (watchedToday >= DailyAdWatchLimit)
        {
            throw GamErrors.Rule("BR-GAM-02", "MSG-GAM-05",
                $"Bạn đã đạt giới hạn {DailyAdWatchLimit} lượt xem video tài trợ xanh hôm nay.");
        }

        var remainingCap = await CapRemainingAsync(userId, s, today, ct);
        if (remainingCap <= 0)
        {
            throw GamErrors.Rule("BR-GAM-02", "MSG-GAM-05",
                "Bạn đã đạt trần điểm phi giao dịch trong ngày hôm nay.");
        }

        var award = Math.Min(AdWatchRewardPoints, remainingCap);
        var slot = watchedToday + 1;
        var campaignTitle = string.IsNullOrWhiteSpace(request?.CampaignTitle)
            ? "Video chiến dịch Tái chế Xanh"
            : request.CampaignTitle.Trim();

        var credited = await _points.CreditAsync(
            userId,
            award,
            PointActionType.DailyCheckin,
            "SponsoredAd",
            $"{userId}:{today:yyyy-MM-dd}:{slot}",
            $"AD_REWARD:{userId}:{today:yyyy-MM-dd}:{slot}",
            $"Xem video tài trợ xanh ({campaignTitle}) - lượt {slot}/{DailyAdWatchLimit}",
            ct);

        if (credited <= 0)
        {
            throw GamErrors.Rule("BR-GAM-02", "MSG-GAM-05",
                "Lượt xem video tài trợ này đã được ghi nhận trước đó.");
        }

        await tx.CommitAsync(ct);

        var newWatched = watchedToday + 1;
        return new AdRewardClaimResultDto
        {
            PointsAwarded = credited,
            WatchedToday = newWatched,
            DailyLimit = DailyAdWatchLimit,
            RemainingViews = Math.Max(0, DailyAdWatchLimit - newWatched),
            LimitedByDailyCap = credited < AdWatchRewardPoints,
            WalletBalance = (await _points.GetWalletAsync(userId, ct)).Balance
        };
    }

    private async Task<UserEntitlementSummaryDto> GetEntitlementSummaryAsync(Guid userId, CancellationToken ct)
    {
        var utcNow = DateTime.UtcNow;
        var activeSubs = await _db.UserSubscriptions.AsNoTracking()
            .Where(s => s.UserId == userId
                && s.Status == SubscriptionStatus.Active
                && s.StartsAt <= utcNow
                && s.ExpiresAt > utcNow)
            .ToListAsync(ct);

        return ServicePackageHelpers.AggregateEntitlements(activeSubs);
    }

    public async Task<long> ClaimBlogReadingRewardAsync(
        Guid userId,
        string slug,
        string? title = null,
        CancellationToken ct = default)
    {
        var cleanSlug = (slug ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(cleanSlug))
        {
            throw GamErrors.Rule("BR-GAM-02", "MSG-GEN-01", "Mã bài viết không hợp lệ.");
        }

        const long blogRewardPoints = 10L;
        var s = await _config.GetSettingsAsync(ct);
        var today = GamTime.Today();
        var remainingCap = await CapRemainingAsync(userId, s, today, ct);
        var award = Math.Min(blogRewardPoints, remainingCap);
        if (award <= 0) return 0L;

        var desc = string.IsNullOrWhiteSpace(title)
            ? $"Đọc hết bài viết EcoLink ({cleanSlug})"
            : $"Đọc hết bài viết: {title.Trim()}";

        return await _points.CreditAsync(
            userId,
            award,
            PointActionType.DailyCheckin,
            "BlogReading",
            cleanSlug,
            $"BLOG_READ:{userId:N}:{cleanSlug}",
            desc,
            ct);
    }
}
