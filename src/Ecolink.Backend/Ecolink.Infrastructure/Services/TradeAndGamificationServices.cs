using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Ecolink.Application.Dtos;
using Ecolink.Application.Interfaces;
using Ecolink.Domain.Entities;
using Ecolink.Domain.Enums;
using Ecolink.Domain.Exceptions;
using Ecolink.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Ecolink.Infrastructure.Services;

public class GamificationService : IGamificationService
{
    private readonly ILogger<GamificationService> _logger;
    private readonly ApplicationDbContext? _db;
    private readonly ILeaderboardService? _leaderboard;
    private static readonly ConcurrentDictionary<Guid, EcoProfileDto> _profiles = new();

    public GamificationService(
        ILogger<GamificationService> logger,
        ApplicationDbContext? db = null,
        ILeaderboardService? leaderboard = null)
    {
        _logger = logger;
        _db = db;
        _leaderboard = leaderboard;
    }

    public async Task<EcoProfileDto> GetUserProfileAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (_db == null)
        {
            return _profiles.GetOrAdd(userId, id => new EcoProfileDto
            {
                UserId = id,
                CurrentGreenPoints = 120,
                TotalLifetimePoints = 350,
                TreeLevel = 2,
                TreeStageTitle = "Sprout",
                TreeExperience = 50,
                ExperienceToNextLevel = 100,
                TotalWasteScanned = 15,
                TotalRecycledKg = 8.5m,
                Co2SavedKg = 15.73
            });
        }

        var userExists = await _db.Users.AsNoTracking().AnyAsync(u => u.Id == userId, cancellationToken);
        if (!userExists)
            throw new NotFoundException("Không tìm thấy hồ sơ người dùng.");

        var wallet = await _db.UserPointWallets.AsNoTracking().FirstOrDefaultAsync(w => w.UserId == userId, cancellationToken);
        var tree = await _db.VirtualTreeProgresses.AsNoTracking().FirstOrDefaultAsync(t => t.UserId == userId, cancellationToken);
        var eco = await _db.UserEcoProfiles.AsNoTracking().FirstOrDefaultAsync(e => e.UserId == userId, cancellationToken);
        var thresholds = await _db.TreeLevelThresholds.AsNoTracking().OrderBy(l => l.Level).ToListAsync(cancellationToken);

        var completedRequestIds = await _db.HandoverRequests
            .AsNoTracking()
            .Where(h => h.Status == HandoverStatus.Completed && (h.UserId == userId || h.RecyclerId == userId))
            .Select(h => h.Id)
            .ToListAsync(cancellationToken);

        var receiptWeightKg = completedRequestIds.Count == 0
            ? 0m
            : await _db.HandoverReceipts
                .AsNoTracking()
                .Where(r => completedRequestIds.Contains(r.RequestId))
                .SumAsync(r => r.TotalWeightKg, cancellationToken);

        var scanCount = await _db.AiScanHistories.AsNoTracking().CountAsync(s => s.UserId == userId, cancellationToken);

        var lastCheckin = await _db.DailyCheckinLogs
            .AsNoTracking()
            .Where(l => l.UserId == userId)
            .OrderByDescending(l => l.CheckinDate)
            .Select(l => new { l.CheckinDate, l.StreakCount })
            .FirstOrDefaultAsync(cancellationToken);

        var todayIct = GamTime.Today();
        var currentStreak = lastCheckin != null &&
                            (lastCheckin.CheckinDate == todayIct || lastCheckin.CheckinDate == todayIct.AddDays(-1))
            ? lastCheckin.StreakCount
            : 0;

        var currentPoints = (int)Math.Min(int.MaxValue, wallet?.CurrentBalance ?? eco?.CurrentGreenPoints ?? 0L);
        var lifetimePoints = (int)Math.Min(int.MaxValue, Math.Max(wallet?.TotalEarned ?? 0L, eco?.TotalLifetimePoints ?? 0));
        var treeLevel = Math.Max(tree?.TreeLevel ?? 1, eco?.TreeLevel ?? 1);
        var treeExp = (int)Math.Min(int.MaxValue, Math.Max(tree?.GrowthPoints ?? 0L, eco?.TreeExperience ?? 0));

        var currentStage = thresholds.FirstOrDefault(l => l.Level == treeLevel);
        var nextStage = thresholds.FirstOrDefault(l => l.Level == treeLevel + 1);
        var expToNext = nextStage != null ? (int)Math.Min(int.MaxValue, nextStage.RequiredPoints) : 0;

        var totalRecycledKg = Math.Max(receiptWeightKg, eco?.TotalRecycledKg ?? 0m);
        var totalWasteScanned = Math.Max(scanCount, eco?.TotalWasteScanned ?? 0);

        return new EcoProfileDto
        {
            UserId = userId,
            CurrentGreenPoints = currentPoints,
            TotalLifetimePoints = lifetimePoints,
            TreeLevel = treeLevel,
            TreeStageTitle = currentStage?.Title ?? $"Cấp {treeLevel}",
            TreeExperience = treeExp,
            ExperienceToNextLevel = expToNext,
            TotalWasteScanned = totalWasteScanned,
            TotalRecycledKg = totalRecycledKg,
            CurrentStreak = currentStreak,
            Co2SavedKg = Math.Round((double)totalRecycledKg * 1.85, 2)
        };
    }

    public async Task<EcoProfileDto> AwardPointsForRecyclingAsync(Guid userId, decimal weightKg, CancellationToken cancellationToken = default)
    {
        if (weightKg <= 0)
            return await GetUserProfileAsync(userId, cancellationToken);

        if (_db == null)
        {
            var profile = _profiles.GetOrAdd(userId, id => new EcoProfileDto { UserId = id });
            profile.TotalRecycledKg += weightKg;
            _logger.LogInformation("Ghi nhận +{Weight}kg rác tái chế cho User {UserId} (không cộng Điểm Xanh từ giao dịch).", weightKg, userId);
            return profile;
        }

        // Chỉ đồng bộ khối lượng tái chế sang UserEcoProfile; không cộng Điểm Xanh khi hoàn tất giao dịch bàn giao.
        var eco = await _db.UserEcoProfiles.FirstOrDefaultAsync(e => e.UserId == userId, cancellationToken);
        if (eco != null)
        {
            eco.TotalRecycledKg += weightKg;
            eco.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);
        }

        _logger.LogInformation("Đồng bộ thống kê tái chế +{Weight}kg cho User {UserId} (0 Điểm Xanh từ giao dịch).", weightKg, userId);
        return await GetUserProfileAsync(userId, cancellationToken);
    }

    public async Task<IEnumerable<LeaderboardEntryDto>> GetLeaderboardAsync(int top = 10, CancellationToken cancellationToken = default)
    {
        if (_leaderboard != null)
        {
            var view = await _leaderboard.GetLeaderboardViewAsync(top, null, null, null, cancellationToken);
            return view.Items;
        }

        var mockBoard = new List<LeaderboardEntryDto>
        {
            new() { Rank = 1, FullName = "Nguyễn Văn Xanh", TotalPoints = 1450, TreeLevel = 5 },
            new() { Rank = 2, FullName = "Trần Thị Tươi", TotalPoints = 1200, TreeLevel = 4 },
            new() { Rank = 3, FullName = "Lê Hoàng Môi Trường", TotalPoints = 980, TreeLevel = 3 },
            new() { Rank = 4, FullName = "Phạm Tái Chế", TotalPoints = 850, TreeLevel = 3 },
            new() { Rank = 5, FullName = "Hoàng Eco", TotalPoints = 720, TreeLevel = 2 }
        };

        return mockBoard.Take(top);
    }
}

public class TradeTransactionService : ITradeTransactionService
{
    private static readonly Regex GpsTagRegex = new(
        @"\[GPS:(?<lat>-?\d+(?:\.\d+)?),(?<lng>-?\d+(?:\.\d+)?)\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex LinesTagRegex = new(
        @"\[LINES:(?<items>[^\]]+)\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ReasonTagRegex = new(
        @"\[REASON:(?<reason>[^\]]+)\]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private const string InquiryTag = "[INQUIRY]";

    private readonly ILogger<TradeTransactionService> _logger;
    private readonly IGamificationService _gamificationService;
    private readonly ApplicationDbContext? _dbContext;
    private static readonly ConcurrentDictionary<Guid, TradeOrderDto> _orders = new();

    public TradeTransactionService(
        ILogger<TradeTransactionService> logger,
        IGamificationService gamificationService,
        ApplicationDbContext? dbContext = null)
    {
        _logger = logger;
        _gamificationService = gamificationService;
        _dbContext = dbContext;
    }

    public async Task<TradeOrderDto> CreateTradeOrderAsync(CreateTradeOrderRequest request, CancellationToken cancellationToken = default)
    {
        var orderId = Guid.NewGuid();
        var effectiveUserId = request.UserId == Guid.Empty
            ? Guid.Parse("11111111-1111-1111-1111-111111111111")
            : request.UserId;
        var effectivePartnerId = request.PartnerId == Guid.Empty
            ? Guid.Parse("22222222-2222-2222-2222-222222222222")
            : request.PartnerId;

        var isInquiryOnly = request.IsInquiryDraft;
        var effectiveStatus = isInquiryOnly ? OrderStatus.Negotiating : OrderStatus.Pending;
        var effectiveCategoryCode = isInquiryOnly
            ? null
            : (!string.IsNullOrWhiteSpace(request.CategoryCode)
                ? request.CategoryCode.Trim().ToLowerInvariant()
                : request.CategoryCode);
        var effectiveEstimatedWeight = isInquiryOnly ? 0m : request.EstimatedWeightKg;
        var effectivePickupAddress = isInquiryOnly
            ? null
            : (!string.IsNullOrWhiteSpace(request.PickupAddress) ? request.PickupAddress.Trim() : request.PickupAddress);

        var proposedSlot = isInquiryOnly
            ? null
            : (!string.IsNullOrWhiteSpace(request.ProposedTimeSlot)
                ? request.ProposedTimeSlot.Trim()
                : request.ScheduledAt.ToString("yyyy-MM-dd HH:mm"));

        var sanitizedLines = isInquiryOnly
            ? null
            : request.Lines?
                .Where(l => !string.IsNullOrWhiteSpace(l.WasteId) && l.Kg > 0)
                .Select(l => new TradeOrderLineDto { WasteId = l.WasteId.Trim(), Kg = l.Kg })
                .ToList();

        var noteWithMeta = BuildStoredNote(
            request.Note,
            isInquiryOnly ? null : request.PickupLatitude,
            isInquiryOnly ? null : request.PickupLongitude,
            sanitizedLines,
            null,
            isInquiryOnly);

        var scheduledUtc = NormalizeUtc(
            request.ScheduledAt == default ? DateTime.UtcNow.AddHours(2) : request.ScheduledAt);

        if (!isInquiryOnly)
        {
            if (HandoverTradeSyncHelper.TryParseAppointmentSlotUtc(
                proposedSlot,
                scheduledUtc,
                out var parsedSlotUtc,
                out var hasExplicitDate,
                out var hasTime) && hasExplicitDate)
            {
                HandoverTradeSyncHelper.ValidateAppointmentWindowUtc(parsedSlotUtc, hasTime);
                scheduledUtc = parsedSlotUtc;
            }
            else if (request.ScheduledAt != default)
            {
                HandoverTradeSyncHelper.ValidateAppointmentWindowUtc(scheduledUtc, checkTimeToo: true);
            }
        }

        var orderDto = new TradeOrderDto
        {
            Id = orderId,
            UserId = effectiveUserId,
            PartnerId = effectivePartnerId,
            RecyclerUserId = effectivePartnerId,
            Status = effectiveStatus.ToString(),
            ScheduledAt = scheduledUtc,
            EstimatedWeightKg = effectiveEstimatedWeight,
            CategoryCode = effectiveCategoryCode,
            InitialPricePerKg = isInquiryOnly ? null : request.InitialPricePerKg,
            ProposedTimeSlot = proposedSlot,
            PickupAddress = effectivePickupAddress,
            PickupLatitude = isInquiryOnly ? null : request.PickupLatitude,
            PickupLongitude = isInquiryOnly ? null : request.PickupLongitude,
            Note = request.Note,
            Lines = sanitizedLines,
            IsInquiryOnly = isInquiryOnly,
            QrCodeValue = $"ECOLINK_ORDER_{orderId:N}"
        };

        if (_dbContext != null)
        {
            try
            {
                var citizenUser = await _dbContext.Users
                    .AsNoTracking()
                    .FirstOrDefaultAsync(u => u.Id == effectiveUserId, cancellationToken)
                    ?? await _dbContext.Users
                        .AsNoTracking()
                        .FirstOrDefaultAsync(u => u.Role == UserRole.Citizen || u.Role == UserRole.User, cancellationToken);

                if (citizenUser != null)
                {
                    effectiveUserId = citizenUser.Id;
                    orderDto.UserId = citizenUser.Id;
                    orderDto.CitizenName = !string.IsNullOrWhiteSpace(citizenUser.FullName)
                        ? citizenUser.FullName
                        : citizenUser.Username;
                }

                var partnerEntity = await _dbContext.CollectionPartners
                    .FirstOrDefaultAsync(p => p.Id == effectivePartnerId || p.UserId == effectivePartnerId, cancellationToken);

                var targetRecyclerUserId = partnerEntity?.UserId ?? effectivePartnerId;
                var recyclerProfile = await _dbContext.RecyclerProfiles
                    .AsNoTracking()
                    .FirstOrDefaultAsync(r => r.UserId == targetRecyclerUserId || r.UserId == effectivePartnerId, cancellationToken);

                CollectionPartner? newPartnerToAdd = null;

                if (partnerEntity == null && recyclerProfile != null)
                {
                    partnerEntity = await _dbContext.CollectionPartners
                        .FirstOrDefaultAsync(p => p.UserId == recyclerProfile.UserId, cancellationToken);

                    if (partnerEntity == null)
                    {
                        newPartnerToAdd = new CollectionPartner
                        {
                            Id = recyclerProfile.UserId,
                            UserId = recyclerProfile.UserId,
                            FacilityName = recyclerProfile.FacilityName,
                            Address = recyclerProfile.BusinessAddress,
                            Latitude = (double)recyclerProfile.Latitude,
                            Longitude = (double)recyclerProfile.Longitude,
                            OperatingHours = recyclerProfile.OperatingHours,
                            ContactPhone = recyclerProfile.ContactPhone,
                            IsVerified = recyclerProfile.VerificationStatus == VerificationStatus.Verified
                        };
                        partnerEntity = newPartnerToAdd;
                    }
                }

                if (partnerEntity == null)
                {
                    var recyclerUser = await _dbContext.Users
                        .AsNoTracking()
                        .FirstOrDefaultAsync(u => u.Id == effectivePartnerId, cancellationToken);

                    if (recyclerUser != null)
                    {
                        newPartnerToAdd = new CollectionPartner
                        {
                            Id = recyclerUser.Id,
                            UserId = recyclerUser.Id,
                            FacilityName = !string.IsNullOrWhiteSpace(recyclerUser.FullName)
                                ? recyclerUser.FullName
                                : recyclerUser.Username,
                            Address = effectivePickupAddress ?? "Cơ sở thu mua EcoLink",
                            Latitude = request.PickupLatitude ?? 10.7769,
                            Longitude = request.PickupLongitude ?? 106.7009,
                            OperatingHours = "08:00 - 18:00",
                            ContactPhone = recyclerUser.PhoneNumber ?? "0901234567",
                            IsVerified = true
                        };
                        partnerEntity = newPartnerToAdd;
                    }
                    else
                    {
                        partnerEntity = await _dbContext.CollectionPartners
                            .FirstOrDefaultAsync(cancellationToken);

                        if (partnerEntity != null && recyclerProfile == null)
                        {
                            recyclerProfile = await _dbContext.RecyclerProfiles
                                .AsNoTracking()
                                .FirstOrDefaultAsync(r => r.UserId == partnerEntity.UserId, cancellationToken);
                        }
                    }
                }

                if (partnerEntity != null && citizenUser != null)
                {
                    var resolvedRecyclerUserId = recyclerProfile?.UserId ?? partnerEntity.UserId;

                    if (!isInquiryOnly)
                    {
                        if (recyclerProfile != null &&
                            (recyclerProfile.VerificationStatus != VerificationStatus.Verified
                             || recyclerProfile.ActiveStatus != RecyclerActiveStatus.Online))
                        {
                            throw new BusinessRuleException(
                                "BR-HND-01",
                                "MSG-HND-01",
                                "Cơ sở thu mua hiện đang tạm ngưng nhận đơn hoặc chưa được xác minh trên hệ thống.");
                        }

                        var activeHandoverCount = await _dbContext.HandoverRequests
                            .AsNoTracking()
                            .CountAsync(h =>
                                h.UserId == citizenUser.Id &&
                                (h.Status == HandoverStatus.Pending
                                 || h.Status == HandoverStatus.Negotiating
                                 || h.Status == HandoverStatus.Accepted
                                 || h.Status == HandoverStatus.Scheduled
                                 || h.Status == HandoverStatus.AwaitingConfirmation),
                                cancellationToken);

                        var unsyncedActiveOrderCount = await _dbContext.TradeOrders
                            .AsNoTracking()
                            .CountAsync(o =>
                                o.UserId == citizenUser.Id
                                && !(o.Note != null && o.Note.Contains(InquiryTag))
                                && (o.Status == OrderStatus.Pending
                                    || o.Status == OrderStatus.Accepted
                                    || o.Status == OrderStatus.Scheduled
                                    || o.Status == OrderStatus.AwaitingConfirmation)
                                && !_dbContext.HandoverRequests.Any(h => h.Id == o.Id),
                                cancellationToken);

                        if (activeHandoverCount + unsyncedActiveOrderCount >= 3)
                        {
                            throw new BusinessRuleException(
                                "BR-HND-LIMIT",
                                "MSG-HND-02",
                                "Bạn đang có tối đa 3 đơn bàn giao chưa hoàn tất. Vui lòng hoàn tất hoặc hủy bớt đơn trước khi tạo đơn mới.");
                        }
                    }

                    if (isInquiryOnly)
                    {
                        var existingOpenOrder = await _dbContext.TradeOrders
                            .AsNoTracking()
                            .Include(o => o.User)
                            .Include(o => o.Partner)
                            .Include(o => o.RecyclerProfile)
                            .Where(o => o.UserId == citizenUser.Id
                                        && (o.Status == OrderStatus.Pending || o.Status == OrderStatus.Negotiating)
                                        && (o.PartnerId == partnerEntity.Id
                                            || o.PartnerId == resolvedRecyclerUserId
                                            || o.RecyclerUserId == resolvedRecyclerUserId))
                            .OrderByDescending(o => o.CreatedAt)
                            .FirstOrDefaultAsync(cancellationToken);

                        if (existingOpenOrder != null)
                        {
                            var existingDto = MapEntityToDto(existingOpenOrder);
                            _orders[existingDto.Id] = existingDto;
                            return existingDto;
                        }
                    }
                    else
                    {
                        var existingInquiryOrder = await _dbContext.TradeOrders
                            .Include(o => o.User)
                            .Include(o => o.Partner)
                            .Include(o => o.RecyclerProfile)
                            .Where(o => o.UserId == citizenUser.Id
                                        && o.Status == OrderStatus.Negotiating
                                        && o.Note != null && o.Note.Contains(InquiryTag)
                                        && (o.PartnerId == partnerEntity.Id
                                            || o.PartnerId == resolvedRecyclerUserId
                                            || o.RecyclerUserId == resolvedRecyclerUserId))
                            .OrderByDescending(o => o.CreatedAt)
                            .FirstOrDefaultAsync(cancellationToken);

                        if (existingInquiryOrder != null)
                        {
                            var nowUtc = DateTime.UtcNow;
                            existingInquiryOrder.Status = OrderStatus.Pending;
                            existingInquiryOrder.ScheduledAt = scheduledUtc;
                            existingInquiryOrder.EstimatedWeightKg = effectiveEstimatedWeight;
                            existingInquiryOrder.CategoryCode = effectiveCategoryCode;
                            existingInquiryOrder.InitialPricePerKg = request.InitialPricePerKg;
                            existingInquiryOrder.AgreedPricePerKg = null;
                            existingInquiryOrder.ProposedTimeSlot = proposedSlot;
                            existingInquiryOrder.PickupAddress = effectivePickupAddress;
                            existingInquiryOrder.Note = noteWithMeta;
                            existingInquiryOrder.UpdatedAt = nowUtc;

                            _dbContext.ChatMessages.Add(new ChatMessage
                            {
                                Id = Guid.NewGuid(),
                                TradeOrderId = existingInquiryOrder.Id,
                                SenderUserId = citizenUser.Id,
                                SenderRole = "System",
                                MessageType = ChatMessageType.System,
                                MessageContent = "Đã khởi tạo yêu cầu bàn giao chính thức từ phiên trao đổi hỏi giá này.",
                                IsRead = false,
                                SentAt = nowUtc,
                                CreatedAt = nowUtc
                            });

                            await _dbContext.SaveChangesAsync(cancellationToken);
                            await HandoverTradeSyncHelper.EnsureHandoverFromTradeOrderAsync(_dbContext, existingInquiryOrder, cancellationToken);

                            var upgradedDto = MapEntityToDto(existingInquiryOrder);
                            _orders[upgradedDto.Id] = upgradedDto;
                            return upgradedDto;
                        }
                    }

                    if (newPartnerToAdd != null)
                    {
                        _dbContext.CollectionPartners.Add(newPartnerToAdd);
                    }

                    var orderEntity = new TradeOrder
                    {
                        Id = orderId,
                        UserId = citizenUser.Id,
                        PartnerId = partnerEntity.Id,
                        // Chỉ gắn RecyclerUserId khi bản ghi tồn tại trong recycler_profiles (tuân thủ FK fk_trade_orders_recycler_profiles)
                        RecyclerUserId = recyclerProfile?.UserId,
                        Status = effectiveStatus,
                        ScheduledAt = scheduledUtc,
                        EstimatedWeightKg = effectiveEstimatedWeight,
                        Note = noteWithMeta,
                        CategoryCode = effectiveCategoryCode,
                        InitialPricePerKg = isInquiryOnly ? null : request.InitialPricePerKg,
                        AgreedPricePerKg = null,
                        ProposedTimeSlot = proposedSlot,
                        PickupAddress = effectivePickupAddress
                    };

                    _dbContext.TradeOrders.Add(orderEntity);
                    await _dbContext.SaveChangesAsync(cancellationToken);
                    if (!isInquiryOnly)
                    {
                        await HandoverTradeSyncHelper.EnsureHandoverFromTradeOrderAsync(_dbContext, orderEntity, cancellationToken);
                    }

                    orderDto.Status = orderEntity.Status.ToString();
                    orderDto.EstimatedWeightKg = orderEntity.EstimatedWeightKg;
                    orderDto.CategoryCode = orderEntity.CategoryCode;
                    orderDto.InitialPricePerKg = orderEntity.InitialPricePerKg;
                    orderDto.PickupAddress = orderEntity.PickupAddress;
                    orderDto.IsInquiryOnly = isInquiryOnly;
                    orderDto.PartnerId = orderEntity.PartnerId;
                    orderDto.RecyclerUserId = recyclerProfile?.UserId ?? partnerEntity.UserId;
                    orderDto.PartnerName = recyclerProfile?.FacilityName ?? partnerEntity.FacilityName;
                }
            }
            catch (Exception ex) when (ex is BusinessRuleException or ForbiddenAccessException or ConflictException or NotFoundException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Không thể ghi đơn bàn giao {OrderId} vào PostgreSQL.", orderId);
                if (_dbContext.Database.IsRelational())
                {
                    throw;
                }
            }
        }

        _orders[orderId] = orderDto;
        _logger.LogInformation("Tạo đơn hẹn bàn giao rác thành công: {OrderId}, QR: {QR}", orderId, orderDto.QrCodeValue);

        return orderDto;
    }

    public async Task<TransactionReceiptDto> ConfirmReceiptByQrAsync(ConfirmQrReceiptRequest request, CancellationToken cancellationToken = default)
    {
        if (!_orders.TryGetValue(request.TradeOrderId, out var order))
        {
            if (_dbContext != null)
            {
                var dbOrder = await _dbContext.TradeOrders
                    .FirstOrDefaultAsync(o => o.Id == request.TradeOrderId, cancellationToken);

                if (dbOrder != null)
                {
                    dbOrder.Status = OrderStatus.Completed;
                    dbOrder.UpdatedAt = DateTime.UtcNow;

                    var unitPrice = request.UnitPrice > 0
                        ? request.UnitPrice
                        : dbOrder.AgreedPricePerKg ?? dbOrder.InitialPricePerKg ?? 0m;

                    var dbReceipt = new TransactionReceipt
                    {
                        Id = Guid.NewGuid(),
                        TradeOrderId = dbOrder.Id,
                        ActualWeightKg = request.ActualWeightKg,
                        UnitPrice = unitPrice,
                        TotalAmountCash = request.ActualWeightKg * unitPrice,
                        PointsAwarded = 0,
                        QrSecurityCode = string.IsNullOrWhiteSpace(request.QrSecurityCode)
                            ? Guid.NewGuid().ToString("N")
                            : request.QrSecurityCode,
                        CompletedAt = DateTime.UtcNow
                    };

                    _dbContext.TransactionReceipts.Add(dbReceipt);
                    await _dbContext.SaveChangesAsync(cancellationToken);

                    return new TransactionReceiptDto
                    {
                        ReceiptId = dbReceipt.Id,
                        TradeOrderId = dbOrder.Id,
                        ActualWeightKg = dbReceipt.ActualWeightKg,
                        TotalAmountCash = dbReceipt.TotalAmountCash,
                        PointsAwarded = dbReceipt.PointsAwarded,
                        CompletedAt = dbReceipt.CompletedAt
                    };
                }
            }

            throw new KeyNotFoundException($"Không tìm thấy đơn hẹn bàn giao {request.TradeOrderId}");
        }

        order.Status = OrderStatus.Completed.ToString();
        var totalCash = request.ActualWeightKg * request.UnitPrice;
        const int pointsAwarded = 0;

        await _gamificationService.AwardPointsForRecyclingAsync(order.UserId, request.ActualWeightKg, cancellationToken);

        var receipt = new TransactionReceiptDto
        {
            ReceiptId = Guid.NewGuid(),
            TradeOrderId = order.Id,
            ActualWeightKg = request.ActualWeightKg,
            TotalAmountCash = totalCash,
            PointsAwarded = pointsAwarded,
            CompletedAt = DateTime.UtcNow
        };

        _logger.LogInformation("Xác nhận biên nhận QR hoàn tất. Đơn {OrderId}: {Weight}kg, {Cash}đ",
            order.Id, request.ActualWeightKg, totalCash);

        return receipt;
    }

    public async Task<IEnumerable<TradeOrderDto>> GetUserOrdersAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (_dbContext != null)
        {
            try
            {
                var handoversForUser = await _dbContext.HandoverRequests
                    .AsNoTracking()
                    .Where(h => h.UserId == userId || h.RecyclerId == userId)
                    .Select(h => new { h.Id, h.Status })
                    .ToListAsync(cancellationToken);

                var existingOrders = await _dbContext.TradeOrders
                    .AsNoTracking()
                    .Where(o =>
                        o.UserId == userId ||
                        o.RecyclerUserId == userId ||
                        o.PartnerId == userId ||
                        (o.Partner != null && o.Partner.UserId == userId))
                    .Select(o => new { o.Id, o.Status })
                    .ToDictionaryAsync(o => o.Id, o => o.Status, cancellationToken);

                foreach (var h in handoversForUser)
                {
                    if (!existingOrders.TryGetValue(h.Id, out var existingStatus) ||
                        HandoverTradeSyncHelper.ToOrderStatus(h.Status) != existingStatus)
                    {
                        await HandoverTradeSyncHelper.SyncHandoverToTradeOrderAsync(_dbContext, h.Id, null, null, cancellationToken);
                    }
                }

                var rawOrders = await _dbContext.TradeOrders
                    .AsNoTracking()
                    .Include(o => o.User)
                    .Include(o => o.Partner)
                    .Include(o => o.RecyclerProfile)
                    .Where(o =>
                        o.UserId == userId ||
                        o.RecyclerUserId == userId ||
                        o.PartnerId == userId ||
                        (o.Partner != null && o.Partner.UserId == userId))
                    .OrderByDescending(o => o.CreatedAt)
                    .ToListAsync(cancellationToken);

                var dtos = rawOrders.Select(MapEntityToDto).ToList();
                if (dtos.Count > 0)
                {
                    var orderIds = dtos.Select(d => d.Id).ToList();
                    var orderTimestamps = rawOrders.ToDictionary(
                        o => o.Id,
                        o => o.UpdatedAt ?? o.CreatedAt);

                    var msgSummaries = await _dbContext.ChatMessages
                        .AsNoTracking()
                        .Where(m => orderIds.Contains(m.TradeOrderId))
                        .Select(m => new
                        {
                            m.TradeOrderId,
                            m.SenderUserId,
                            m.SenderRole,
                            m.MessageType,
                            m.MessageContent,
                            m.ProposedPricePerKg,
                            m.ProposedWeightKg,
                            m.IsRead,
                            m.SentAt
                        })
                        .ToListAsync(cancellationToken);

                    var byOrder = msgSummaries
                        .GroupBy(m => m.TradeOrderId)
                        .ToDictionary(g => g.Key, g => g.ToList());

                    foreach (var dto in dtos)
                    {
                        if (byOrder.TryGetValue(dto.Id, out var msgs) && msgs.Count > 0)
                        {
                            dto.UnreadCount = msgs.Count(m =>
                                !m.IsRead &&
                                m.SenderUserId != userId &&
                                !string.Equals(m.SenderRole, "System", StringComparison.OrdinalIgnoreCase));

                            var latest = msgs.OrderByDescending(m => m.SentAt).First();
                            dto.LastMessageAt = latest.SentAt;
                            dto.LastMessageSenderId = latest.SenderUserId;
                            dto.LastMessageSenderRole = latest.SenderRole;
                            dto.LastMessagePreview = FormatChatMessagePreview(
                                latest.MessageType,
                                latest.MessageContent,
                                latest.ProposedPricePerKg,
                                latest.ProposedWeightKg);
                        }
                        else if (orderTimestamps.TryGetValue(dto.Id, out var fallbackTs))
                        {
                            dto.LastMessageAt = fallbackTs;
                        }
                    }

                    dtos = dtos
                        .OrderByDescending(d =>
                            d.LastMessageAt ??
                            (orderTimestamps.TryGetValue(d.Id, out var ts) ? ts : DateTime.MinValue))
                        .ToList();
                }

                return dtos;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Không thể truy vấn đơn bàn giao từ PostgreSQL cho User {UserId}, dùng bộ đệm tạm.", userId);
            }
        }

        var userOrders = _orders.Values
            .Where(o => o.UserId == userId || o.PartnerId == userId || o.RecyclerUserId == userId)
            .OrderByDescending(o => o.ScheduledAt)
            .ToList();
        return userOrders;
    }

    private static string? FormatChatMessagePreview(
        ChatMessageType messageType,
        string? content,
        decimal? proposedPricePerKg,
        decimal? proposedWeightKg)
    {
        if (messageType == ChatMessageType.Image)
            return "Đã gửi ảnh phế liệu";
        if (messageType == ChatMessageType.Proposal)
            return proposedPricePerKg.HasValue
                ? $"Đề xuất: {proposedPricePerKg.Value:N0} đ/kg · {proposedWeightKg ?? 0:0.##} kg"
                : "Bản đề xuất thương lượng";
        if (string.IsNullOrWhiteSpace(content))
            return null;
        var clean = content.Trim().Replace("\r", " ").Replace("\n", " ");
        return clean.Length > 90 ? clean[..89].TrimEnd() + "…" : clean;
    }

    public async Task<TradeOrderDto> UpdateOrderStatusAsync(
        Guid orderId,
        Guid callerUserId,
        UpdateTradeOrderStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        var normalized = (request.Status ?? string.Empty).Trim().ToLowerInvariant();
        var nextStatus = normalized switch
        {
            "accepted" => OrderStatus.Accepted,
            "rejected" or "declined" => OrderStatus.Rejected,
            "cancelled" or "canceled" or "broken" => OrderStatus.Cancelled,
            "completed" or "done" => OrderStatus.Completed,
            "scheduled" => OrderStatus.Scheduled,
            _ => throw new ArgumentException($"Trạng thái đơn '{request.Status}' không hợp lệ.")
        };

        var trimmedReason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();

        if (_dbContext != null)
        {
            var dbOrder = await _dbContext.TradeOrders
                .Include(o => o.User)
                .Include(o => o.Partner)
                .Include(o => o.RecyclerProfile)
                .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);

            if (dbOrder != null)
            {
                if (dbOrder.Status is OrderStatus.Completed or OrderStatus.Cancelled or OrderStatus.Rejected)
                {
                    throw new BusinessRuleException(
                        "BR-HND-02",
                        "MSG-GEN-01",
                        $"Đơn bàn giao đã ở trạng thái kết thúc ({dbOrder.Status}), không thể thay đổi.");
                }

                if (callerUserId != Guid.Empty)
                {
                    var isCitizenOwner = dbOrder.UserId == callerUserId;
                    var isRecyclerOwner = dbOrder.RecyclerUserId == callerUserId
                        || dbOrder.PartnerId == callerUserId
                        || (dbOrder.Partner != null && dbOrder.Partner.UserId == callerUserId);

                    if (!isCitizenOwner && !isRecyclerOwner)
                    {
                        throw new ForbiddenAccessException(
                            "BR-HND-02",
                            "MSG-ADM-04",
                            "Bạn không có quyền cập nhật trạng thái đơn bàn giao này.");
                    }

                    if (nextStatus is OrderStatus.Accepted or OrderStatus.Rejected && !isRecyclerOwner)
                    {
                        throw new ForbiddenAccessException(
                            "BR-HND-02",
                            "MSG-ADM-04",
                            "Chỉ cơ sở thu mua mới có quyền nhận hoặc từ chối đơn bàn giao.");
                    }

                    if (nextStatus == OrderStatus.Cancelled && !isCitizenOwner)
                    {
                        throw new ForbiddenAccessException(
                            "BR-HND-02",
                            "MSG-ADM-04",
                            "Chỉ người tạo đơn mới có quyền hủy đơn ở trạng thái này.");
                    }
                }

                var (cleanNote, lat, lng, lines, existingReason, _) = ParseStoredNote(dbOrder.Note);
                var now = DateTime.UtcNow;

                dbOrder.Status = nextStatus;
                dbOrder.UpdatedAt = now;

                if (nextStatus == OrderStatus.Accepted)
                {
                    dbOrder.AcceptedAt ??= now;
                    dbOrder.AgreedPricePerKg ??= dbOrder.InitialPricePerKg;
                    dbOrder.ConfirmedTimeSlot ??= dbOrder.ProposedTimeSlot;
                }

                dbOrder.Note = BuildStoredNote(
                    cleanNote,
                    lat,
                    lng,
                    lines,
                    trimmedReason ?? existingReason);

                var effectiveActorId = callerUserId != Guid.Empty ? callerUserId : dbOrder.UserId;
                var sysText = nextStatus switch
                {
                    OrderStatus.Accepted => $"Đơn bàn giao đã được xác nhận nhận thu gom. Khung giờ chốt: {dbOrder.ConfirmedTimeSlot ?? dbOrder.ProposedTimeSlot}.",
                    OrderStatus.Rejected => string.IsNullOrEmpty(trimmedReason)
                        ? "Cơ sở thu gom đã từ chối yêu cầu bàn giao này."
                        : $"Cơ sở thu gom đã từ chối yêu cầu. Lý do: {trimmedReason}",
                    OrderStatus.Cancelled => string.IsNullOrEmpty(trimmedReason)
                        ? "Lịch hẹn bàn giao đã được huỷ."
                        : $"Lịch hẹn bàn giao đã huỷ. Lý do: {trimmedReason}",
                    _ => $"Trạng thái đơn bàn giao chuyển sang {nextStatus}."
                };

                _dbContext.ChatMessages.Add(new ChatMessage
                {
                    Id = Guid.NewGuid(),
                    TradeOrderId = dbOrder.Id,
                    SenderUserId = effectiveActorId,
                    SenderRole = "System",
                    MessageType = ChatMessageType.System,
                    MessageContent = sysText,
                    IsRead = false,
                    SentAt = now,
                    CreatedAt = now
                });

                await _dbContext.SaveChangesAsync(cancellationToken);
                await HandoverTradeSyncHelper.EnsureHandoverFromTradeOrderAsync(_dbContext, dbOrder, cancellationToken);

                var updatedDto = MapEntityToDto(dbOrder);
                _orders[orderId] = updatedDto;
                return updatedDto;
            }
        }

        if (_orders.TryGetValue(orderId, out var cached))
        {
            cached.Status = nextStatus.ToString();
            if (nextStatus == OrderStatus.Accepted)
            {
                cached.ConfirmedTimeSlot ??= cached.ProposedTimeSlot;
                cached.AgreedPricePerKg ??= cached.InitialPricePerKg;
            }
            if (!string.IsNullOrEmpty(trimmedReason))
            {
                cached.CancelReason = trimmedReason;
            }
            return cached;
        }

        throw new KeyNotFoundException($"Không tìm thấy đơn bàn giao {orderId}");
    }

    public async Task<TradeOrderDto> UpdateOrderTimeSlotAsync(
        Guid orderId,
        Guid callerUserId,
        string proposedTimeSlot,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(proposedTimeSlot))
        {
            throw new ArgumentException("Khung giờ thu gom không được để trống.");
        }

        var slot = proposedTimeSlot.Trim();
        var now = DateTime.UtcNow;
        DateTime? parsedExplicitUtc = null;
        if (HandoverTradeSyncHelper.TryParseAppointmentSlotUtc(
            slot,
            now,
            out var parsedSlotUtc,
            out var hasExplicitDate,
            out var hasTime) && hasExplicitDate)
        {
            HandoverTradeSyncHelper.ValidateAppointmentWindowUtc(parsedSlotUtc, hasTime);
            parsedExplicitUtc = parsedSlotUtc;
        }

        if (_dbContext != null)
        {
            var dbOrder = await _dbContext.TradeOrders
                .Include(o => o.User)
                .Include(o => o.Partner)
                .Include(o => o.RecyclerProfile)
                .FirstOrDefaultAsync(o => o.Id == orderId, cancellationToken);

            if (dbOrder != null)
            {
                dbOrder.ProposedTimeSlot = slot;
                if (parsedExplicitUtc.HasValue)
                {
                    dbOrder.ScheduledAt = parsedExplicitUtc.Value;
                }
                dbOrder.UpdatedAt = now;

                var effectiveActorId = callerUserId != Guid.Empty ? callerUserId : dbOrder.UserId;
                _dbContext.ChatMessages.Add(new ChatMessage
                {
                    Id = Guid.NewGuid(),
                    TradeOrderId = dbOrder.Id,
                    SenderUserId = effectiveActorId,
                    SenderRole = "System",
                    MessageType = ChatMessageType.System,
                    MessageContent = $"Khung giờ thu gom đề xuất đã được cập nhật sang: {slot}.",
                    IsRead = false,
                    SentAt = now,
                    CreatedAt = now
                });

                await _dbContext.SaveChangesAsync(cancellationToken);
                await HandoverTradeSyncHelper.EnsureHandoverFromTradeOrderAsync(_dbContext, dbOrder, cancellationToken);

                var updatedDto = MapEntityToDto(dbOrder);
                _orders[orderId] = updatedDto;
                return updatedDto;
            }
        }

        if (_orders.TryGetValue(orderId, out var cached))
        {
            cached.ProposedTimeSlot = slot;
            if (parsedExplicitUtc.HasValue)
            {
                cached.ScheduledAt = parsedExplicitUtc.Value;
            }
            return cached;
        }

        throw new KeyNotFoundException($"Không tìm thấy đơn bàn giao {orderId}");
    }

    private static DateTime NormalizeUtc(DateTime dt) =>
        dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
        };

    private static TradeOrderDto MapEntityToDto(TradeOrder o)
    {
        var (cleanNote, lat, lng, lines, cancelReason, hasInquiryTag) = ParseStoredNote(o.Note);
        var citizenName = !string.IsNullOrWhiteSpace(o.User?.FullName)
            ? o.User.FullName
            : o.User?.Username;
        var resolvedRecyclerUserId = o.RecyclerUserId ?? o.Partner?.UserId;
        var isInquiryOnly = hasInquiryTag && o.Status == OrderStatus.Negotiating && !o.AgreedPricePerKg.HasValue;

        return new TradeOrderDto
        {
            Id = o.Id,
            UserId = o.UserId,
            CitizenName = citizenName,
            PartnerId = o.PartnerId,
            RecyclerUserId = resolvedRecyclerUserId,
            PartnerName = o.RecyclerProfile?.FacilityName ?? o.Partner?.FacilityName,
            Status = o.Status.ToString(),
            ScheduledAt = o.ScheduledAt,
            EstimatedWeightKg = o.EstimatedWeightKg,
            CategoryCode = o.CategoryCode,
            InitialPricePerKg = o.InitialPricePerKg,
            AgreedPricePerKg = o.AgreedPricePerKg,
            ProposedTimeSlot = o.ProposedTimeSlot,
            ConfirmedTimeSlot = o.ConfirmedTimeSlot,
            PickupAddress = o.PickupAddress,
            PickupLatitude = lat,
            PickupLongitude = lng,
            Note = cleanNote,
            CancelReason = cancelReason,
            Lines = lines,
            IsInquiryOnly = isInquiryOnly,
            QrCodeValue = $"ECOLINK_ORDER_{o.Id:N}"
        };
    }

    private static string? BuildStoredNote(
        string? note,
        double? lat,
        double? lng,
        IReadOnlyCollection<TradeOrderLineDto>? lines,
        string? cancelReason,
        bool isInquiryOnly = false)
    {
        var parts = new List<string>();
        var clean = string.IsNullOrWhiteSpace(note)
            ? string.Empty
            : note.Replace(InquiryTag, string.Empty, StringComparison.Ordinal).Trim();
        if (!string.IsNullOrEmpty(clean))
        {
            parts.Add(clean);
        }

        if (isInquiryOnly)
        {
            parts.Add(InquiryTag);
        }

        if (lat.HasValue && lng.HasValue && !(lat.Value == 0 && lng.Value == 0))
        {
            parts.Add(string.Format(
                CultureInfo.InvariantCulture,
                "[GPS:{0:F6},{1:F6}]",
                lat.Value,
                lng.Value));
        }

        if (lines != null && lines.Count > 0)
        {
            var encodedLines = string.Join(
                ",",
                lines.Select(l => string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}:{1:0.##}",
                    l.WasteId.Replace(":", string.Empty).Replace(",", string.Empty).Replace("]", string.Empty),
                    l.Kg)));
            if (!string.IsNullOrEmpty(encodedLines))
            {
                parts.Add($"[LINES:{encodedLines}]");
            }
        }

        if (!string.IsNullOrWhiteSpace(cancelReason))
        {
            var safeReason = cancelReason.Trim().Replace("]", ")");
            parts.Add($"[REASON:{safeReason}]");
        }

        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    private static (
        string? CleanNote,
        double? Lat,
        double? Lng,
        List<TradeOrderLineDto>? Lines,
        string? CancelReason,
        bool IsInquiryOnly) ParseStoredNote(string? storedNote)
    {
        if (string.IsNullOrWhiteSpace(storedNote))
        {
            return (null, null, null, null, null, false);
        }

        var isInquiryOnly = storedNote.Contains(InquiryTag, StringComparison.Ordinal);

        double? lat = null;
        double? lng = null;
        var gpsMatch = GpsTagRegex.Match(storedNote);
        if (gpsMatch.Success)
        {
            if (double.TryParse(gpsMatch.Groups["lat"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedLat))
            {
                lat = parsedLat;
            }
            if (double.TryParse(gpsMatch.Groups["lng"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedLng))
            {
                lng = parsedLng;
            }
        }

        List<TradeOrderLineDto>? lines = null;
        var linesMatch = LinesTagRegex.Match(storedNote);
        if (linesMatch.Success)
        {
            var parsedList = new List<TradeOrderLineDto>();
            var pairs = linesMatch.Groups["items"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries);
            foreach (var pair in pairs)
            {
                var kv = pair.Split(':', 2);
                if (kv.Length == 2 &&
                    !string.IsNullOrWhiteSpace(kv[0]) &&
                    decimal.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var kg) &&
                    kg > 0)
                {
                    parsedList.Add(new TradeOrderLineDto { WasteId = kv[0].Trim(), Kg = kg });
                }
            }
            if (parsedList.Count > 0)
            {
                lines = parsedList;
            }
        }

        string? cancelReason = null;
        var reasonMatch = ReasonTagRegex.Match(storedNote);
        if (reasonMatch.Success)
        {
            cancelReason = reasonMatch.Groups["reason"].Value.Trim();
        }

        var stripped = GpsTagRegex.Replace(storedNote, string.Empty);
        stripped = LinesTagRegex.Replace(stripped, string.Empty);
        stripped = ReasonTagRegex.Replace(stripped, string.Empty);
        stripped = stripped.Replace(InquiryTag, string.Empty, StringComparison.Ordinal).Trim();

        return (string.IsNullOrEmpty(stripped) ? null : stripped, lat, lng, lines, cancelReason, isInquiryOnly);
    }
}
