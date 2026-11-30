# TÀI LIỆU LUỒNG CODE MODULE M-10: GAMIFICATION, CÂY ẢO, QUẢNG CÁO TÀI TRỢ & ĐỔI QUÀ

**Mã Module:** `M-10` (`FE-13`: `U-13..U-15`, `S-09`, `S-10`, `A-07`, `A-08`, `JOB-12`)  
**Vai trò tham gia (RBAC):**
- `Public / [AllowAnonymous]`: `GET /api/v1/gamification/leaderboard`, `GET /api/v1/gamification/gifts`.
- `Authenticated` (mọi role có token): `GET /api/v1/gamification/profile/me`, `GET /api/v1/gamification/profile/{userId:guid}`.
- `User, Citizen, Recycler, Collector`: Điểm danh (`check-in`), Quảng cáo tài trợ (`ads`), Ví điểm & Sổ cái (`points`), Đổi quà (`gifts/{id}/redeem`, `redemptions`).
- `User, Citizen` Only (`BR-GAM-08`): Cây Ảo (`tree/me`, `tree/care`, `tree/harvest`, `tree/upgrade`, alias `virtual-tree/*`) và Eco Fact (`eco-facts`).
- `Staff / Admin` có `[HasPermission(StaffPermissions.ManageInventory)]` (`MANAGE_INVENTORY`): toàn bộ `StaffGamificationController` (`S-09`, `S-10`).
- `Admin Only` (`[Authorize(Roles = "Admin")]`): toàn bộ `AdminGamificationController` (`A-07`, `A-08`, cấp điểm điều chỉnh).

---

## 1. Bản đồ Thành phần Mã nguồn & Kiến trúc Class / Dependency Injection

### 1.1. Phân bổ tệp mã nguồn theo Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `GamificationController`, `UserGamificationController`, `PointsAndRewardsController`, `StaffGamificationController`, `AdminGamificationController`, `VoucherExpirationJob` (`JOB-12`) | `Ecolink.WebApi/Controllers/GamificationController.cs`, `UserGamificationController.cs`, `PointsAndRewardsController.cs`, `StaffGamificationController.cs`, `AdminGamificationController.cs`, `Services/VoucherExpirationJob.cs` |
| **`Ecolink.Application`** | `IGamificationService`, `IPointsService`, `IGamificationConfigService`, `ICheckinService`, `IGiftService`, `IVirtualTreeService`, `IEcoFactService`, `ILeaderboardService` | `Ecolink.Application/Interfaces/GamificationInterfaces.cs`, `Interfaces/ITradeAndGamificationServices.cs` |
| **`Ecolink.Application` (DTOs & Validators)** | `GamificationDtos`, `EcoProfileDto`, `LeaderboardEntryDto`, `SaveGiftRequestValidator`, `RedeemGiftRequestValidator`, `CreateRedemptionRequestValidator`, `SaveEcoFactRequestValidator`, `GamificationConfigDtoValidator`, `SaveLeaderboardCycleRequestValidator` | `Ecolink.Application/Dtos/GamificationDtos.cs`, `Dtos/TradeAndGamificationDtos.cs`, `Validators/BlogAndGamificationValidators.cs` |
| **`Ecolink.Infrastructure`** | `GamificationService`, `PointsService`, `GamificationConfigService`, `CheckinService`, `GiftService`, `VirtualTreeService`, `EcoFactService`, `LeaderboardService`, `GamificationCommon` (`TreeCareShared`, `GamTime`, `GamErrors`), `ServicePackageHelpers`, `CloudflareR2StorageService`, `AuditLogService` | `Ecolink.Infrastructure/Services/TradeAndGamificationServices.cs`, `PointsService.cs`, `GamificationConfigService.cs`, `CheckinService.cs`, `GiftService.cs`, `VirtualTreeService.cs`, `EcoFactService.cs`, `LeaderboardService.cs`, `GamificationCommon.cs`, `ServicePackageHelpers.cs` |
| **`Ecolink.Domain`** | `UserPointWallet`, `PointTransaction`, `DailyCheckinLog`, `VirtualTreeProgress`, `Gift`, `GiftRedemption`, `EcoFact`, `GamificationConfig`, `PointRateRule`, `TreeLevelThreshold`, `LeaderboardCycle`, `EcoVoucher`, `PointActionType`, `GiftType`, `RedemptionStatus`, `LeaderboardPeriodType`, `LeaderboardCycleStatus`, `StaffPermissions.ManageInventory` | `Ecolink.Domain/Entities/GamificationEntities.cs`, `GamificationAndFeedbackEntities.cs`, `Enums/GamificationEnums.cs`, `Constants/StaffPermissions.cs` |

### 1.2. Kiến trúc Dependency Injection & Quan hệ phụ thuộc Class

- Các service `IGamificationService`, `IPointsService`, `IGamificationConfigService`, `ICheckinService`, `IGiftService`, `IVirtualTreeService`, `IEcoFactService`, `ILeaderboardService` đều được đăng ký `Scoped` trong `Ecolink.Infrastructure.DependencyInjection.AddInfrastructureServices`.
- `VoucherExpirationJob` (`BackgroundService`) được đăng ký qua `AddHostedService<VoucherExpirationJob>()` trong `Program.cs`, dùng `IServiceScopeFactory` tạo scope mới mỗi chu kỳ để resolve `IGiftService`.

```mermaid
flowchart LR
    subgraph WebApi["Ecolink.WebApi"]
        GC["GamificationController"]
        UGC["UserGamificationController"]
        PRC["PointsAndRewardsController"]
        SGC["StaffGamificationController"]
        AGC["AdminGamificationController"]
        JOB["VoucherExpirationJob (JOB-12)"]
    end

    subgraph Services["Ecolink.Infrastructure Services"]
        GS["GamificationService"]
        CHK["CheckinService"]
        TREE["VirtualTreeService"]
        PTS["PointsService"]
        GIFT["GiftService"]
        FACT["EcoFactService"]
        LB["LeaderboardService"]
        CFG["GamificationConfigService"]
    end

    subgraph Shared["Helpers & Cross-Cutting"]
        TCS["TreeCareShared / GamTime / GamErrors"]
        SPH["ServicePackageHelpers"]
        R2["CloudflareR2StorageService"]
        ALS["AuditLogService"]
        DB["ApplicationDbContext (PostgreSQL)"]
    end

    GC --> GS
    GC --> LB
    UGC --> CHK
    UGC --> TREE
    PRC --> PTS
    PRC --> GIFT
    SGC --> GIFT
    SGC --> FACT
    SGC --> R2
    AGC --> CFG
    AGC --> LB
    AGC --> PTS
    AGC --> ALS
    JOB --> GIFT

    GS --> DB
    GS --> LB
    CHK --> DB
    CHK --> PTS
    CHK --> CFG
    CHK --> TCS
    CHK --> SPH
    TREE --> DB
    TREE --> PTS
    TREE --> CFG
    TREE --> TCS
    GIFT --> DB
    GIFT --> PTS
    GIFT --> CFG
    FACT --> DB
    FACT --> CFG
    LB --> DB
    LB --> PTS
    LB --> ALS
    CFG --> DB
    CFG --> ALS
    PTS --> DB
    PTS --> CFG
    PTS --> TCS
```

### 1.3. Chi tiết Constructor Parameters từng lớp

| Lớp | Constructor Parameters | Trách nhiệm chính |
| :--- | :--- | :--- |
| **`GamificationController`** | `IGamificationService gamificationService`, `ILeaderboardService leaderboardService`, `ICurrentUserService currentUser` | Cung cấp Hồ sơ Sống Xanh (`EcoProfileDto`) và Bảng xếp hạng công khai (`LeaderboardViewDto`). |
| **`UserGamificationController`** | `ICheckinService checkin`, `IVirtualTreeService tree`, `ICurrentUserService currentUser` | Điểm danh Streak & Xem Video Tài trợ Xanh (`ICheckinService`), Chăm sóc/Thu hoạch/Nâng cấp Cây Ảo & Eco Fact (`IVirtualTreeService`). |
| **`PointsAndRewardsController`** | `IPointsService points`, `IGiftService gifts`, `ICurrentUserService currentUser`, `IValidator<RedeemGiftRequest> redeemValidator`, `IValidator<CreateRedemptionRequest> createRedemptionValidator` | Xem ví & lịch sử điểm (`IPointsService`), danh mục quà công khai/người dùng và đổi quà (`IGiftService`). |
| **`StaffGamificationController`** | `IGiftService gifts`, `IEcoFactService facts`, `ICurrentUserService currentUser`, `IValidator<SaveGiftRequest> giftValidator`, `IValidator<SaveEcoFactRequest> ecoFactValidator`, `IFileStorageService? fileStorage = null` | Cổng Staff `MANAGE_INVENTORY`: upload ảnh quà R2, CRUD quà, restock, import voucher, fulfill/cancel đơn đổi quà, CRUD Eco Fact. |
| **`AdminGamificationController`** | `IGamificationConfigService config`, `ILeaderboardService leaderboard`, `ICurrentUserService currentUser`, `IValidator<GamificationConfigDto> configValidator`, `IValidator<SaveLeaderboardCycleRequest> cycleValidator`, `IPointsService? points = null`, `IAuditLogService? auditLog = null` | Cấu hình tham số động (`A-07`), quản trị chu kỳ BXH & trao thưởng Top 3 (`A-08`), cấp điểm điều chỉnh thủ công (`points/grant`). |
| **`VoucherExpirationJob`** | `IServiceScopeFactory scopes`, `ILogger<VoucherExpirationJob> logger` | Hosted service chạy nền lúc `00:05 ICT` hằng ngày để đánh dấu `Expired` các voucher đã quá hạn (`BR-GAM-05`). |
| **`PointsService`** | `ApplicationDbContext db`, `IGamificationConfigService config`, `ILogger<PointsService> logger` | Sổ cái ví điểm idempotent (`CreditAsync`), trừ điểm nguyên tử (`TryDebitAsync`), thưởng `+2` túi phân bón khi hoàn tất biên nhận bàn giao (`AwardHandoverPointsAsync`). |
| **`CheckinService`** | `ApplicationDbContext db`, `IPointsService points`, `IGamificationConfigService config` | Điểm danh hằng ngày theo giờ ICT (`+7`), tính chuỗi `StreakCount`, quản lý giới hạn xem 3 lượt Ads/ngày (`+15` điểm/lượt) và trạng thái `IsAdFree`/`CurrentTier` từ gói thuê bao. |
| **`VirtualTreeService`** | `ApplicationDbContext db`, `IPointsService points`, `IGamificationConfigService config` | Quản lý suy giảm độ ẩm `-2%/h`, tưới nước/bón phân (`x1.4` EXP tại `60–90%` ẩm), thu hoạch quả chín (`CareExp`), nâng cấp cây mở khóa `EcoFact`. |
| **`GiftService`** | `ApplicationDbContext db`, `IPointsService points`, `IGamificationConfigService config` | Đổi quà nguyên tử 1 transaction (trừ tồn kho + trừ ví điểm), cấp mã voucher, Staff `Fulfill`/`Cancel` (hoàn điểm + hoàn tồn kho), `ExpireVouchersAsync`. |
| **`EcoFactService`** | `ApplicationDbContext db`, `IGamificationConfigService config` | CRUD thẻ Eco Fact gắn `UnlockTreeLevel`; xóa cứng nếu chưa có user đạt cấp, ngược lại chuyển `INACTIVE`. |
| **`LeaderboardService`** | `ApplicationDbContext db`, `IPointsService points`, `IAuditLogService? auditLog = null`, `ILogger<LeaderboardService>? logger = null` | CRUD/Activate/Finalize chu kỳ thi đua; tổng hợp điểm theo chu kỳ (không tụt hạng khi tiêu điểm); phát thưởng Top 1/2/3 và lưu `WinnersSnapshotJson`. |
| **`GamificationConfigService`** | `ApplicationDbContext db`, `IAuditLogService? auditLog = null` | Đọc/khởi tạo mặc định (`Id = 1`), cập nhật/reset tham số `GamificationConfig`, `PointRateRule`, `TreeLevelThreshold` kèm ghi `AuditLog`. |

---

## 2. Bảng Ánh xạ Toàn bộ API Endpoints ↔ Controller ↔ Service ↔ Kết quả Trả về

### 2.1. Công khai, Hồ sơ Sống Xanh, Điểm danh, Quảng cáo & Cây Ảo

| STT | HTTP & Route (kèm Alias) | RBAC | Hàm Controller | Hàm Service | HTTP Status & `MessageCode` |
| :---: | :--- | :--- | :--- | :--- | :--- |
| - | `GET /api/v1/gamification/profile/me` | `[Authorize]` | `GamificationController.GetMyProfile` | `IGamificationService.GetUserProfileAsync` | `200 OK`: `ApiResponse<EcoProfileDto>` |
| 076 | `GET /api/v1/gamification/profile/{userId:guid}` | `[Authorize]` | `GamificationController.GetProfile` | `IGamificationService.GetUserProfileAsync` | `200 OK`: `ApiResponse<EcoProfileDto>` |
| 077 | `GET /api/v1/gamification/leaderboard` | `[AllowAnonymous]` | `GamificationController.GetLeaderboard` | `ILeaderboardService.GetLeaderboardViewAsync` | `200 OK`: `ApiResponse<LeaderboardViewDto>` |
| 078 | `GET /api/v1/gamification/check-in/status` (`GET /api/v1/check-in`) | `User,Citizen,Recycler,Collector` | `UserGamificationController.CheckinStatus` | `ICheckinService.GetStatusAsync` | `200 OK`: `ApiResponse<CheckinStatusDto>` |
| 079 | `POST /api/v1/gamification/check-in` (`POST /api/v1/check-in`) | `User,Citizen,Recycler,Collector` | `UserGamificationController.CheckIn` | `ICheckinService.CheckInAsync` | `200 OK`: `ApiResponse<CheckinResultDto>` (`MSG-GAM-08`) |
| - | `GET /api/v1/gamification/ads/status` | `User,Citizen,Recycler,Collector` | `UserGamificationController.AdRewardStatus` | `ICheckinService.GetAdRewardStatusAsync` | `200 OK`: `ApiResponse<AdRewardStatusDto>` |
| - | `POST /api/v1/gamification/ads/claim` | `User,Citizen,Recycler,Collector` | `UserGamificationController.ClaimAdReward` | `ICheckinService.ClaimAdRewardAsync` | `200 OK`: `ApiResponse<AdRewardClaimResultDto>` (`MSG-GAM-08`) |
| - | `GET /api/v1/gamification/tree/me` (`GET /api/v1/virtual-tree`) | `User,Citizen` | `UserGamificationController.Tree` | `IVirtualTreeService.GetAsync` | `200 OK`: `ApiResponse<VirtualTreeDto>` |
| 085b | `POST /api/v1/gamification/tree/care` (`POST /api/v1/virtual-tree/care`) | `User,Citizen` | `UserGamificationController.Care` | `IVirtualTreeService.CareAsync` | `200 OK`: `ApiResponse<VirtualTreeDto>` (`MSG-GAM-06`) |
| 085c | `POST /api/v1/gamification/tree/harvest` (`POST /api/v1/virtual-tree/harvest`) | `User,Citizen` | `UserGamificationController.Harvest` | `IVirtualTreeService.HarvestAsync` | `200 OK`: `ApiResponse<HarvestTreeResultDto>` (`MSG-GAM-06`) |
| 085 | `POST /api/v1/gamification/tree/upgrade` (`POST /api/v1/virtual-tree/water`) | `User,Citizen` | `UserGamificationController.Water` | `IVirtualTreeService.WaterAndUpgradeAsync` | `200 OK`: `ApiResponse<WaterTreeResultDto>` (`MSG-GAM-06`) |
| 086 | `GET /api/v1/gamification/eco-facts/me` (`GET /api/v1/eco-facts`) | `User,Citizen` | `UserGamificationController.Facts` | `IVirtualTreeService.ListUnlockedFactsAsync` | `200 OK`: `ApiResponse<List<EcoFactDto>>` |
| - | `GET /api/v1/gamification/eco-facts/{id:guid}` (`GET /api/v1/eco-facts/{id:guid}`) | `User,Citizen` | `UserGamificationController.Fact` | `IVirtualTreeService.GetUnlockedFactAsync` | `200 OK`: `ApiResponse<EcoFactDto>` |

### 2.2. Ví điểm, Cửa hàng Đổi quà, Vận hành Staff (`S-09`, `S-10`) & Quản trị Admin (`A-07`, `A-08`)

| STT | HTTP & Route (kèm Alias) | RBAC | Hàm Controller | Hàm Service | HTTP Status & `MessageCode` |
| :---: | :--- | :--- | :--- | :--- | :--- |
| - | `GET /api/v1/gamification/points/wallet` (`GET /api/v1/points/wallet`) | `User,Citizen,Recycler,Collector` | `PointsAndRewardsController.Wallet` | `IPointsService.GetWalletAsync` | `200 OK`: `ApiResponse<WalletDto>` |
| 080 | `GET /api/v1/gamification/points/ledger` (`GET /api/v1/points/transactions`) | `User,Citizen,Recycler,Collector` | `PointsAndRewardsController.Transactions` | `IPointsService.GetTransactionsAsync` | `200 OK`: `ApiResponse<GamPagedResult<PointTransactionDto>>` |
| 081 | `GET /api/v1/gamification/gifts` (`[AllowAnonymous]`) & `GET /api/v1/gifts` | Public / Auth | `PointsAndRewardsController.PublicGifts` / `Gifts` | `IGiftService.ListStoreAsync` | `200 OK`: `ApiResponse<List<GiftDto>>` |
| - | `GET /api/v1/gamification/gifts/{id:guid}` (`GET /api/v1/gifts/{id:guid}`) | `User,Citizen,Recycler,Collector` | `PointsAndRewardsController.Gift` | `IGiftService.GetStoreGiftAsync` | `200 OK`: `ApiResponse<GiftDto>` |
| - | `POST /api/v1/gifts/{id:guid}/redeem` | `User,Citizen,Recycler,Collector` | `PointsAndRewardsController.Redeem` | `IGiftService.RedeemAsync` | `201 Created`: `ApiResponse<RedeemResultDto>` (`MSG-GAM-02`) |
| 082 | `POST /api/v1/gamification/redemptions` | `User,Citizen,Recycler,Collector` | `PointsAndRewardsController.RedeemFromBody` | `IGiftService.RedeemAsync` | `201 Created`: `ApiResponse<RedeemResultDto>` (`MSG-GAM-02`) |
| - | `GET /api/v1/gamification/redemptions/me` (`GET /api/v1/gift-redemptions`) | `User,Citizen,Recycler,Collector` | `PointsAndRewardsController.MyRedemptions` | `IGiftService.ListMyRedemptionsAsync` | `200 OK`: `ApiResponse<GamPagedResult<RedemptionDto>>` |
| - | `GET /api/v1/gamification/redemptions/{id:guid}` (`GET /api/v1/gift-redemptions/{id:guid}`) | `User,Citizen,Recycler,Collector` | `PointsAndRewardsController.MyRedemption` | `IGiftService.GetMyRedemptionAsync` | `200 OK`: `ApiResponse<RedemptionDto>` |
| - | `POST /api/v1/staff/gifts/upload-image` | `[HasPermission("MANAGE_INVENTORY")]` | `StaffGamificationController.UploadGiftImage` | `IFileStorageService.UploadRecyclerDocumentAsync` | `200 OK`: `ApiResponse<RecyclerDocumentUploadResponseDto>` |
| - | `GET/POST/PUT /api/v1/staff/gifts`, `GET .../gifts/{id}` | `[HasPermission("MANAGE_INVENTORY")]` | `StaffGamificationController.Gifts` / `CreateGift` / `UpdateGift` / `Gift` | `IGiftService.ListInventoryAsync` / `CreateAsync` / `UpdateAsync` / `GetInventoryGiftAsync` | `200` / `201`: `ApiResponse<GiftDto>` / `GamPagedResult<GiftDto>` |
| 094–095 | `POST .../gifts/{id}/restock`, `POST .../vouchers/import`, `PATCH\|POST .../gifts/{id}/status` | `[HasPermission("MANAGE_INVENTORY")]` | `StaffGamificationController.Restock` / `ImportVouchers` / `GiftStatus` | `IGiftService.RestockAsync` / `ImportVouchersAsync` / `SetStatusAsync` | `200 OK`: `GiftDto` / `ImportVouchersResultDto` |
| 096–097 | `GET .../gifts/{id}/redemptions`, `GET .../redemptions`, `PATCH\|POST .../redemptions/{id}/fulfill` | `[HasPermission("MANAGE_INVENTORY")]` | `StaffGamificationController.GiftRedemptions` / `AllRedemptions` / `Fulfill` | `IGiftService.ListGiftRedemptionsAsync` / `ListAllRedemptionsAsync` / `FulfillAsync` | `200 OK`: `GamPagedResult<RedemptionDto>` / `RedemptionDto` |
| 090 | `GET/POST/PUT/PATCH\|POST status/DELETE /api/v1/staff/eco-facts` | `[HasPermission("MANAGE_INVENTORY")]` | `StaffGamificationController.Facts` / `Fact` / `CreateFact` / `UpdateFact` / `FactStatus` / `DeleteFact` | `IEcoFactService.ListAsync` / `GetAsync` / `CreateAsync` / `UpdateAsync` / `SetStatusAsync` / `DeleteAsync` | `200` / `201`: `EcoFactDto` / `GamPagedResult<EcoFactDto>` |
| - | `GET/PUT /api/v1/admin/gamification/config`, `POST .../config/reset` | `Admin` | `AdminGamificationController.Get` / `Update` / `Reset` | `IGamificationConfigService.GetAsync` / `UpdateAsync` / `ResetToDefaultsAsync` | `200 OK`: `ApiResponse<GamificationConfigDto>` |
| 100–102 | `GET/POST/PUT .../leaderboard-cycles`, `PATCH\|POST .../activate`, `POST .../finalize` | `Admin` | `AdminGamificationController.GetCycles` / `CreateCycle` / `UpdateCycle` / `ActivateCycle` / `FinalizeCycle` | `ILeaderboardService.*` | `200` / `201`: `ApiResponse<LeaderboardCycleDto>` |
| - | `POST /api/v1/admin/gamification/points/grant` | `Admin` | `AdminGamificationController.GrantPoints` | `IPointsService.CreditAsync` + `IAuditLogService.LogAsync` + `GetWalletAsync` | `200 OK`: `ApiResponse<WalletDto>` |

---

## 3. Cấu trúc Dữ liệu: Request DTOs, FluentValidation, Domain Entities & Response DTOs

### 3.1. Request DTOs & Validation Rules

1. **`ClaimAdRewardRequest`**: `CampaignId` (`MaxLength(100)`), `CampaignTitle` (`MaxLength(200)`), `WatchedSeconds` (`Range(0, 600)`, mặc định `10`). Service yêu cầu `WatchedSeconds >= 10`.
2. **`CareTreeRequest`**: `ActionType` (`"water"` hoặc `"fertilize"`).
3. **`RedeemGiftRequest`** (`RedeemGiftRequestValidator`) & **`CreateRedemptionRequest`** (`CreateRedemptionRequestValidator`):
   - `Quantity` (`InclusiveBetween(1, 10)`), `DeliveryAddress` (`MaximumLength(500)`), `GiftId` (`NotEmpty()`).
4. **`SaveGiftRequest`** (`SaveGiftRequestValidator`):
   - `Name` (`!WhiteSpace` $\rightarrow$ `MSG-AUTH-02`, `<= 150` $\rightarrow$ `MSG-NTF-03`), `Type` (`Physical` \| `Voucher`), `PointsRequired >= 0`, `StockQuantity` (`0..1_000_000`).
5. **`SaveEcoFactRequest`** (`SaveEcoFactRequestValidator`):
   - `Title` (`!WhiteSpace` $\rightarrow$ `MSG-AUTH-02`, `<= 200` $\rightarrow$ `MSG-NTF-03`), `Content` (`!WhiteSpace` $\rightarrow$ `MSG-AUTH-02`, `<= 300` $\rightarrow$ `MSG-NTF-03`), `UnlockTreeLevel >= 1`.
6. **`GamificationConfigDto`** (`GamificationConfigDtoValidator`):
   - Các trường điểm $\ge 0$, `DailyTreeCareLimit` (`1..100`), `VoucherValidityDays` (`1..3650`).
   - `TreeLevels`: 1..10 cấp, `Level` liên tục từ `1`, cấp 1 có `RequiredPoints == 0`, các cấp sau `RequiredPoints` tăng dần nghiêm ngặt.
7. **`SaveLeaderboardCycleRequest`** (`SaveLeaderboardCycleRequestValidator`):
   - `Name` (`!WhiteSpace && <= 150`), `PeriodType` (`Weekly` \| `Monthly` \| `Quarterly`), `EndsAt > StartsAt`, `Top1BonusPoints >= Top2BonusPoints >= Top3BonusPoints >= 0`.
8. **Khác:** `RestockGiftRequest`, `ImportVouchersRequest` (`Codes` max 80 ký tự/mã hoặc `Quantity` 1..100000), `FulfillRedemptionRequest` (`Fulfill` \| `Cancel`, `Reason`), `SetStatusRequest` (`ACTIVE` \| `INACTIVE`), `AdminGrantPointsRequest` (`UserId`, `Points > 0`, `Description`).

### 3.2. Domain Entities & Bảng PostgreSQL trong `ApplicationDbContext`

| Entity & `DbSet<T>` | Bảng PostgreSQL | Thuộc tính chính & Ràng buộc DB |
| :--- | :--- | :--- |
| **`UserPointWallet`** (`UserPointWallets`) | `user_point_wallets` | `Id` (`wallet_id`), `UserId` (Unique `ux_user_point_wallets_user`), `CurrentBalance` (Check `current_balance >= 0`), `TotalEarned`, `TotalSpent`, `UpdatedAt`. |
| **`PointTransaction`** (`PointTransactions`) | `point_transactions` | `Id` (`transaction_id`), `WalletId`, `UserId`, `Points` (`+/-`), `ActionType` (`Handover_Reward`, `Daily_Checkin`, `Redeem_Gift`, `Tree_Care`, `Leaderboard_Bonus`, `Adjustment`), `SourceType`, `SourceId`, `IdempotencyKey` (Unique `ux_point_transactions_idem`), `Description`, `CreatedAt`. |
| **`DailyCheckinLog`** (`DailyCheckinLogs`) | `daily_checkin_logs` | `Id` (`checkin_id`), `UserId`, `CheckinDate` (`date`), `StreakCount`, `PointsAwarded`. Unique `(UserId, CheckinDate)` (`ux_daily_checkin_user_date`). |
| **`VirtualTreeProgress`** (`VirtualTreeProgresses`) | `virtual_tree_progress` | `Id` (`progress_id`), `UserId` (Unique), `TreeLevel`, `GrowthPoints`, `TotalWatered`, `DailyWaterCount`, `LastWaterDate`, `LastWateredAt`, `HydrationPercent` (`0..100`), `LastHydrationAt`, `CareExp` (`>= 0`), `HarvestReady`, `TotalFertilized`, `DailyFertilizeCount`, `LastFertilizeDate`, `FertilizerPacks` (`>= 0`), `LastScanFertilizerDate`, `TotalHarvested`. |
| **`Gift`** (`Gifts`) | `gift_inventory` | `Id` (`gift_id`), `Name`, `Type` (`Physical` \| `Voucher`), `Description`, `ImageUrl`, `PointsRequired` (`>= 0`), `StockQuantity` (`>= 0`), `Status` (`ACTIVE` \| `INACTIVE`). |
| **`GiftRedemption`** (`GiftRedemptions`) | `gift_redemptions` | `Id` (`redemption_id`), `UserId`, `GiftId`, `PointsSpent`, `Quantity`, `RedemptionCode` (Unique `ux_gift_redemptions_code`), `VoucherCode` (Unique `ux_gift_redemptions_voucher`), `ExpiresAt`, `Status` (`Pending`, `Redeemed`, `Delivered`, `Expired`, `Cancelled`), `DeliveryAddress`, `RedeemedAt`, `FulfilledAt`. |
| **`EcoFact`** (`EcoFacts`) | `eco_facts` | `Id` (`fact_id`), `Title`, `Content`, `SourceUrl`, `ImageUrl`, `UnlockTreeLevel` (`>= 1`), `Status` (`ACTIVE` \| `INACTIVE`), `CreatedByStaffId`. |
| **`GamificationConfig`** (`GamificationConfigs`) | `gamification_config` | `Id = 1` (single-row check `id = 1`), `DailyNonTransactionCap` (50), `CheckinBasePoints` (5), `StreakBonusIncrement` (1), `StreakBonusCap` (20), `DailyTreeCareLimit` (3), `VoucherValidityDays` (30), `DefaultPointsPerKg` (10). |
| **`PointRateRule`** (`PointRateRules`) & **`TreeLevelThreshold`** (`TreeLevelThresholds`) | `point_rate_rules`, `tree_level_thresholds` | `WasteCategoryCode` (Unique), `PointsPerKg`; `Level` (PK `1..N`), `Title`, `RequiredPoints`. |
| **`LeaderboardCycle`** (`LeaderboardCycles`) | `leaderboard_cycles` | `Id`, `Name`, `PeriodType`, `StartsAt`, `EndsAt`, `IsActive` (Partial unique index `uq_leaderboard_cycles_single_active` khi `is_active = TRUE`), `Status` (`Upcoming`, `Active`, `Finalized`, `Cancelled`), `Top1/2/3BonusPoints`, `WinnersSnapshotJson` (`jsonb`). |

### 3.3. Response DTOs chính

- **`EcoProfileDto`**, **`WalletDto`**, **`PointTransactionDto`**, **`CheckinStatusDto`**, **`CheckinResultDto`**, **`AdRewardStatusDto`**, **`AdRewardClaimResultDto`**, **`VirtualTreeDto`**, **`WaterTreeResultDto`**, **`HarvestTreeResultDto`**, **`GiftDto`**, **`RedeemResultDto`**, **`RedemptionDto`**, **`ImportVouchersResultDto`**, **`EcoFactDto`**, **`GamificationConfigDto`**, **`LeaderboardCycleDto`**, **`LeaderboardViewDto`**, **`LeaderboardEntryDto`**, **`GamPagedResult<T>`**.

---

## 4. Sơ đồ Tuần tự Luồng Dữ liệu (End-to-End Sequence Diagram)

```mermaid
sequenceDiagram
    autonumber
    actor Citizen
    actor Staff
    participant UserCtrl as UserGamificationController
    participant GiftCtrl as PointsAndRewardsController
    participant StfCtrl as StaffGamificationController
    participant Chk as CheckinService
    participant Tree as VirtualTreeService
    participant Pts as PointsService
    participant GiftSvc as GiftService
    participant Job as VoucherExpirationJob
    participant DB as ApplicationDbContext

    Citizen->>UserCtrl: POST /api/v1/gamification/check-in
    UserCtrl->>Chk: CheckInAsync(userId)
    Chk->>DB: BeginTransactionAsync() + ComputeNonTransactionCapRemainingAsync(today ICT)
    Chk->>DB: Insert DailyCheckinLog(ux_daily_checkin_user_date)
    Chk->>Pts: CreditAsync(..., idempotencyKey="CHECKIN:{userId}:{date}")
    Chk-->>Citizen: HTTP 200 CheckinResultDto (MSG-GAM-08)

    Citizen->>UserCtrl: POST /api/v1/gamification/ads/claim (WatchedSeconds >= 10)
    UserCtrl->>Chk: ClaimAdRewardAsync(userId, request)
    Chk->>Pts: CreditAsync(..., 15, SourceType="SponsoredAd", "AD_REWARD:{userId}:{date}:{slot}")
    Chk-->>Citizen: HTTP 200 AdRewardClaimResultDto (MSG-GAM-08)

    Citizen->>UserCtrl: POST /api/v1/gamification/tree/care (ActionType="water" | "fertilize")
    UserCtrl->>Tree: CareAsync(userId, actionType)
    Tree->>Tree: ComputeEffectiveHydration(-2%/h) & Zone 60-90% (x1.4 EXP)
    Tree->>DB: ExecuteUpdateAsync (CAS trên TotalWatered/TotalFertilized/CareExp)
    UserCtrl-->>Citizen: HTTP 200 VirtualTreeDto (MSG-GAM-06)

    Citizen->>UserCtrl: POST /api/v1/gamification/tree/harvest
    UserCtrl->>Tree: HarvestAsync(userId)
    Tree->>DB: BeginTransactionAsync() + Reset CareExp=0, TotalHarvested+1
    Tree->>Pts: CreditAsync(..., PointActionType.TreeCare, "TREE_HARVEST:{userId}:{harvestNo}")
    UserCtrl-->>Citizen: HTTP 200 HarvestTreeResultDto (MSG-GAM-06)

    Citizen->>GiftCtrl: POST /api/v1/gifts/{id}/redeem (RedeemGiftRequest)
    GiftCtrl->>GiftSvc: RedeemAsync(userId, id, request)
    GiftSvc->>DB: BeginTransactionAsync() + Atomic ExecuteUpdate StockQuantity >= qty
    GiftSvc->>DB: Insert GiftRedemption (Redeemed/Pending)
    GiftSvc->>Pts: TryDebitAsync(userId, cost, PointActionType.RedeemGift, "REDEEM:{redemptionId}")
    GiftCtrl-->>Citizen: HTTP 201 RedeemResultDto (MSG-GAM-02)

    Staff->>StfCtrl: PATCH /api/v1/staff/redemptions/{id}/fulfill (Action="Cancel")
    StfCtrl->>GiftSvc: FulfillAsync(id, request)
    GiftSvc->>DB: Set Status=Cancelled + Hoàn StockQuantity
    GiftSvc->>Pts: CreditAsync(userId, PointsSpent, Adjustment, "REFUND:{id}")

    Job->>GiftSvc: ExpireVouchersAsync() (00:05 ICT hằng ngày)
    GiftSvc->>DB: Update GiftRedemptions (Redeemed & ExpiresAt < now) -> Expired
```

---

## 5. Luồng Dữ liệu, Gọi Hàm & Trả Kết quả Chi tiết theo Từng Chức năng

### 5.1. Ví điểm, Sổ cái Idempotent & Thưởng Phân bón Bàn giao (`PointsService`)
1. **`EnsureWalletAsync(userId)`:** Dùng `INSERT INTO user_point_wallets ... ON CONFLICT (user_id) DO NOTHING` (trên relational DB) để khởi tạo ví race-safe.
2. **`CreditAsync(...)`:**
   - Nếu `points <= 0` trả về `0`. Mở hoặc tái sử dụng transaction qua `InTxAsync`.
   - Kiểm tra `IdempotencyKey` trong `PointTransactions`. Chèn dòng giao dịch và gọi `SaveChangesAsync`; nếu đụng unique constraint `ux_point_transactions_idem` (2 luồng chạy song song) thì `ChangeTracker.Clear()` và trả `0L` (không cộng đúp).
   - Cộng `CurrentBalance` và `TotalEarned` bằng `ExecuteUpdateAsync`.
3. **`TryDebitAsync(...)`:**
   - Chạy `ExecuteUpdateAsync` có điều kiện `w.CurrentBalance >= points` (`BR-GAM-03`: số dư không bao giờ âm). Nếu `affected == 0` trả về `false` để caller rollback transaction; nếu thành công ghi giao dịch âm vào `PointTransactions`.
4. **`AwardHandoverPointsAsync(receiptId)`:**
   - Kiểm tra đơn `HandoverRequest` đã `Completed`.
   - Lưu ý nghiệp vụ hiện hành trong code: **không cộng Điểm Xanh** khi hoàn tất bàn giao (`PointsAwarded = 0`), chỉ tặng **`+2` túi phân bón Cây Ảo** cho Citizen bằng `TreeCareShared.AwardHandoverFertilizerAsync(_db, receipt.UserId, 2, ct)` (chống trùng qua `ConcurrentDictionary<Guid, byte> AwardedFertilizerReceipts`).

### 5.2. Điểm danh Streak & Video Quảng cáo Tài trợ Xanh (`CheckinService`)
1. **Điểm danh (`CheckInAsync`):**
   - Dùng `GamTime.Today()` (`DateTime.UtcNow + 7h`) để reset đúng 00:00 ICT.
   - Mở transaction, lấy `DailyCheckinLogs` gần nhất: nếu `last.CheckinDate == today` $\rightarrow$ ném `BusinessRuleException("BR-GAM-09", "MSG-GEN-01", "Bạn đã điểm danh hôm nay rồi.")`.
   - Tính `streak = last?.CheckinDate == today.AddDays(-1) ? last.StreakCount + 1 : 1`.
   - Tính thưởng `reward = s.CheckinReward(streak)` (`CheckinBase + Math.Min((streak - 1) * StreakIncrement, StreakCap)`).
   - Kiểm tra trần phi giao dịch ngày `remaining = TreeCareShared.ComputeNonTransactionCapRemainingAsync(_db, userId, s, today, ct)` (tổng điểm `DailyCheckin + TreeCare` đã nhận từ `StartOfDayUtc(today)`). Nếu `remaining <= 0` $\rightarrow$ ném `BusinessRuleException("BR-GAM-02", "MSG-GAM-05", ...)`.
   - Ghi `DailyCheckinLog` (bắt `ux_daily_checkin_user_date` nếu double-click) và gọi `_points.CreditAsync(..., idempotencyKey: $"CHECKIN:{userId}:{today:yyyy-MM-dd}")`. Trả `CheckinResultDto` (`MSG-GAM-08`).
2. **Video Quảng cáo Tài trợ Xanh (`GetAdRewardStatusAsync`, `ClaimAdRewardAsync`):**
   - Hằng số: `DailyAdWatchLimit = 3`, `AdWatchRewardPoints = 15L`, `MinAdWatchSeconds = 10`.
   - `GetAdRewardStatusAsync` đọc `UserSubscriptions` đang hiệu lực và gọi `ServicePackageHelpers.AggregateEntitlements(activeSubs)` để trả `IsAdFree` và `CurrentTier` (`Basic` \| `Premium` \| `Pro`).
   - `ClaimAdRewardAsync` kiểm tra `watchedSeconds >= 10`, đếm lượt `SourceType == "SponsoredAd"` trong ngày `< 3`, kiểm tra `remainingCap > 0`, gọi `_points.CreditAsync` với `PointActionType.DailyCheckin`, `SourceType = "SponsoredAd"`, `IdempotencyKey = $"AD_REWARD:{userId}:{today:yyyy-MM-dd}:{slot}"`.

### 5.3. Cơ chế Cây Ảo & Sổ tay Eco Fact (`VirtualTreeService`, `EcoFactService`)
1. **Suy giảm độ ẩm lười & Chăm sóc (`CareAsync`):**
   - `ComputeEffectiveHydration`: giảm `-2%` mỗi giờ (`HydrationDecayPerHour = 2.0`) kể từ `LastHydrationAt`. Về `0%` $\rightarrow$ `isWilted = true` (không tụt cấp).
   - **`action == "water"`:** Kiểm tra `dailyWater < DailyWaterLimit(settings)` và `effectiveHydration < 95`. Tăng `+35%` độ ẩm (tối đa `100%`), cộng `+10` EXP (nếu chưa đủ thu hoạch), cập nhật nguyên tử bằng `ExecuteUpdateAsync` với điều kiện optimistic (`TotalWatered == tree.TotalWatered && CareExp == tree.CareExp`).
   - **`action == "fertilize"`:** Chặn nếu `isWilted`, chặn nếu `effectiveHydration < 30` (xót rễ), chặn nếu `alreadyHarvestReady`. Nếu hết lượt miễn phí trong ngày (`DailyFreeFertilizeLimit`: `min(2, TreeLimit)`), tiêu `1` túi `FertilizerPacks`. Nếu độ ẩm nằm trong vùng vàng `60%–90%` $\rightarrow$ cộng **`35` EXP** (thay vì `25` EXP, tương đương `x1.4`), giảm `-10%` độ ẩm.
2. **Thu hoạch quả chín (`HarvestAsync`):**
   - Yêu cầu `effectiveHydration > 0` và `HarvestReady || CareExp >= MaxCareExpForLevel(TreeLevel)` (`80 + (level - 1) * 20`).
   - Tính thưởng `rawReward = 10 + level * 5`, kẹp theo `ComputeNonTransactionCapRemainingAsync` (`BR-GAM-02`, hết trần ném `MSG-GAM-05`).
   - Reset `CareExp = 0`, `HarvestReady = false`, tăng `TotalHarvested += 1`, gọi `_points.CreditAsync(..., PointActionType.TreeCare, "VirtualTreeHarvest", $"TREE_HARVEST:{userId}:{nextHarvestNo}")`.
3. **Nâng cấp cấp cây (`WaterAndUpgradeAsync`):**
   - Kiểm tra chưa đạt `MaxLevel`, lấy `cost = next.RequiredPoints`. Mở transaction, cập nhật `TreeLevel = currentLevel + 1`, `GrowthPoints += cost`, `HydrationPercent >= 80`, và gọi `_points.TryDebitAsync(..., PointActionType.TreeCare, "VirtualTree", $"TREE:{userId}:L{currentLevel + 1}")`. Không đủ điểm $\rightarrow$ ném `BusinessRuleException("BR-GAM-03", "MSG-GAM-03", ...)` và rollback. Trả về danh sách `EcoFactDto` vừa mở khóa ở cấp mới.
4. **JSON mẫu trả về (`POST /api/v1/gamification/tree/harvest`):**
```json
{
  "success": true,
  "messageCode": "MSG-GAM-06",
  "message": "Thu hoạch thành công +20 Điểm Xanh vào ví!",
  "data": {
    "tree": {
      "level": 2,
      "levelTitle": "Sprout",
      "hydrationPercent": 80,
      "inOptimalHydrationZone": true,
      "careExp": 0,
      "maxCareExp": 100,
      "harvestReady": false,
      "totalHarvested": 1,
      "walletBalance": 145
    },
    "pointsAwarded": 20,
    "limitedByDailyCap": false
  },
  "timestamp": "2026-11-30T10:30:00Z"
}
```

### 5.4. Đổi quà Nguyên tử, Phục vụ Staff & Job Hết hạn (`GiftService`, `VoucherExpirationJob`)
1. **Đổi quà (`RedeemAsync`):**
   - Kiểm tra quà `ACTIVE`. Nếu `Voucher`: chỉ cho `Quantity == 1` (`BR-GAM-05`). Nếu `Physical`: bắt buộc `DeliveryAddress` (`BR-GAM-04`, `MSG-AUTH-02`).
   - Mở transaction:
     1. Trừ tồn kho nguyên tử: `ExecuteUpdateAsync` với điều kiện `g.Status == "ACTIVE" && g.StockQuantity >= qty` (hết hàng $\rightarrow$ ném `MSG-GAM-04`).
     2. Tạo `GiftRedemption`: sinh `RedemptionCode` (`RDM-yyyyMMdd-XXXXXX`); nếu là `Voucher` thì sinh `VoucherCode` (`ECO-XXXX-XXXX-XXXX`), `ExpiresAt = now.AddDays(settings.VoucherDays)`, `Status = RedemptionStatus.Redeemed`; nếu `Physical` thì `Status = RedemptionStatus.Pending`.
     3. Gọi `_points.TryDebitAsync(userId, cost, PointActionType.RedeemGift, "GiftRedemption", redemption.Id.ToString(), $"REDEEM:{redemption.Id}", ...)`. Không đủ điểm $\rightarrow$ ném `BR-GAM-03` / `MSG-GAM-03` và rollback cả tồn kho.
     4. Commit transaction, trả `201 Created` (`MSG-GAM-02`).
2. **Xử lý đơn đổi quà của Staff (`FulfillAsync`):**
   - `Action = "Cancel"`: chuyển `Status = Cancelled`, hoàn lại `StockQuantity` cho `Gift` và gọi `_points.CreditAsync` với `IdempotencyKey = $"REFUND:{existing.Id}"` hoàn trả toàn bộ `PointsSpent`.
   - `Action = "Fulfill"` (mặc định): chuyển từ `Pending` hoặc `Redeemed` (chưa quá hạn) sang `Delivered`.
3. **Job hết hạn Voucher (`VoucherExpirationJob` — `JOB-12`):**
   - Chờ `60s` sau khi app start, chạy `IGiftService.ExpireVouchersAsync` cập nhật hàng loạt `GiftRedemptions` có `Status == Redeemed && ExpiresAt < now` thành `RedemptionStatus.Expired`, sau đó ngủ tới `00:05 ICT` ngày hôm sau (`UntilNextRun()`).

### 5.5. Bảng xếp hạng Chu kỳ & Cấu hình Động (`LeaderboardService`, `GamificationConfigService`, `AdminGamificationController`)
1. **Bảng xếp hạng (`LeaderboardService.GetLeaderboardViewAsync` & `ComputeRankedEntriesCoreAsync`):**
   - Điểm xếp hạng dựa trên điểm **tích lũy trong chu kỳ** (`PointTransactions` có `Points > 0 && ActionType != LeaderboardBonus` trong `[StartsAt, EndsAt]`), fallback sang `TotalEarned` nếu chưa có hoạt động trong kỳ — đổi quà không làm tụt hạng (`BR-GAM-07`).
   - Nếu `cycleId` trỏ tới chu kỳ đã `Finalized` và có `WinnersSnapshotJson`, trả snapshot đã chốt.
2. **Chốt chu kỳ (`FinalizeCycleAsync`):**
   - Lấy Top 3 ứng viên `TotalPoints > 0`, gọi `_points.CreditAsync` với `PointActionType.LeaderboardBonus` và khóa idempotent `LEADERBOARD:{cycle.Id}:RANK:{entry.Rank}:{entry.UserId}`.
   - Chuyển `Status = Finalized`, `IsActive = false`, lưu `WinnersSnapshotJson`, ghi `AuditLog` (`LEADERBOARD_CYCLE_FINALIZE`).
3. **Cấu hình động (`GamificationConfigService`):**
   - Lần đọc đầu tiên gọi `EnsureDefaultsAsync` chèn `Id = 1` và 4 cấp cây mặc định (`Seedling`, `Sprout`, `Young Tree`, `Ancient Canopy`) bằng `ON CONFLICT DO NOTHING`.
   - `UpdateAsync` / `ResetToDefaultsAsync`: kiểm tra `PointRateRules` khớp `WasteCategories`, kiểm tra không có `EcoFact` active nào gắn với cấp lớn hơn `levels.Count`, cập nhật trong transaction và ghi `AuditLog` (`GAMIFICATION_CONFIG_UPDATE` / `GAMIFICATION_CONFIG_RESET`).
4. **Admin cấp điểm thủ công (`AdminGamificationController.GrantPoints`):**
   - Gọi `_points.CreditAsync(request.UserId, request.Points, PointActionType.Adjustment, "AdminGrant", ..., $"ADMIN_GRANT:{Guid.NewGuid():N}", ...)`, ghi `AuditLog` (`ADMIN_POINTS_GRANT`). *(Lưu ý mã thực tế ở dòng 174 truyền `ApiResponse<WalletDto>.Ok(wallet, "MSG-GAM-01", "Đã cấp điểm điều chỉnh thành công.")`).*

---

## 6. Giao tiếp Liên Module & Tổng hợp `BR-*` / `MSG-*`

### 6.1. Giao tiếp Liên Module (Inter-Module Communication)

| Hướng giao tiếp | Module đối tác | Cơ chế / Thành phần gọi | Mục đích & Dữ liệu trao đổi |
| :--- | :--- | :--- | :--- |
| **Upstream $\rightarrow$ `M-10`** | Handover Receipt (`M-06`) & Complaint (`M-11`) | `HandoverReceiptService` & `ComplaintService` gọi `IPointsService.AwardHandoverPointsAsync(receiptId)` | Tặng `+2` túi phân bón Cây Ảo cho Citizen khi hoàn tất biên nhận bàn giao. |
| **Upstream $\rightarrow$ `M-10`** | AI Waste Scan (`M-02` / `M-13`) | `AiFeedbackService.RecordScanHistoryAsync` gọi `TreeCareShared.TryAwardDailyScanFertilizerAsync` | Tặng `+1` túi phân bón mỗi ngày khi Citizen quét rác AI thành công (`!isOod`). |
| **Upstream $\rightarrow$ `M-10`** | Complaint (`M-11`) | `ComplaintService.ClawBackPointsSafeAsync` ghi trực tiếp `UserPointWallets`, `PointTransactions`, `UserEcoProfiles` | Thu hồi điểm idempotent (`COMPLAINT_CLAWBACK:...`) khi hủy đơn tranh chấp. |
| **`M-10` $\rightarrow$ `M-12`** | Service Packages & VietQR | `CheckinService.GetEntitlementSummaryAsync` đọc `UserSubscriptions` và gọi `ServicePackageHelpers.AggregateEntitlements` | Trả cờ `IsAdFree` và `CurrentTier` (`Basic`/`Premium`/`Pro`) cho màn hình Quảng cáo Tài trợ. |
| **`M-10` $\rightarrow$ `M-03` & `M-05`** | Waste Categories & Handover | `GamificationConfigService` kiểm tra `WasteCategories`; `LeaderboardService` & `GamificationService` đọc `HandoverRequests`, `HandoverReceipts`, `RecyclerProfiles` | Xác thực mã danh mục điểm/kg; tổng hợp `TotalRecycledKg`, `Area`, `FacilityName` cho BXH và EcoProfile. |
| **`M-10` $\rightarrow$ `M-15`** | Governance & Audit Trail | `IAuditLogService.LogAsync` trong `GamificationConfigService`, `LeaderboardService`, `AdminGamificationController` | Ghi log `GAMIFICATION_CONFIG_UPDATE`, `GAMIFICATION_CONFIG_RESET`, `LEADERBOARD_CYCLE_*`, `ADMIN_POINTS_GRANT`. |
| **`M-10` $\rightarrow$ Infra Storage** | Cloudflare R2 | `StaffGamificationController.UploadGiftImage` gọi `IFileStorageService.UploadRecyclerDocumentAsync(..., "gamification-gifts")` | Upload ảnh quà tặng lên R2 (tối đa 5 MB). |

### 6.2. Tổng hợp Quy tắc Nghiệp vụ (`BR-*`) & Mã Thông điệp (`MSG-*`)

- **Business Rules (`BR-*`):**
  - `BR-GAM-01`: Idempotency sổ cái điểm qua `ux_point_transactions_idem`; hoàn tất bàn giao tặng phân bón Cây Ảo (`PointsAwarded = 0`).
  - `BR-GAM-02`: Trần điểm phi giao dịch mỗi ngày (`DailyNonTransactionCap`, gộp `DailyCheckin + SponsoredAd + TreeCare`), giới hạn 3 lượt xem video tài trợ/ngày (`>= 10s`, `+15` điểm/lượt).
  - `BR-GAM-03`: Số dư ví không bao giờ âm (`TryDebitAsync` kiểm tra `CurrentBalance >= points` + check constraint DB).
  - `BR-GAM-04`: Đổi quà nguyên tử trong 1 transaction (trừ tồn kho + trừ điểm); quà hiện vật bắt buộc `DeliveryAddress`.
  - `BR-GAM-05`: Voucher dùng 1 lần, đổi 1 mã/lượt, có hạn `VoucherValidityDays`; `JOB-12` tự động hết hạn lúc `00:05 ICT`; Staff hủy đơn hoàn điểm + hoàn tồn kho.
  - `BR-GAM-06`: Cây Ảo (suy giảm `-2%/h`, tưới/bón phân giới hạn ngày, ẩm vàng `60–90%` `x1.4` EXP, thu hoạch quả, nâng cấp mở khóa Eco Fact); bảo toàn Eco Fact đã mở khóa khi xóa.
  - `BR-GAM-07`: Chu kỳ BXH chỉ có tối đa 1 chu kỳ `IsActive = true`; xếp hạng dựa trên điểm tích lũy, đổi quà không tụt hạng; chốt kỳ cộng thưởng Top 1/2/3 idempotent.
  - `BR-GAM-08`, `BR-GAM-09`: Citizen & Recycler dùng chung ví/điểm danh/đổi quà; Cây Ảo & Eco Fact chỉ dành cho `User`/`Citizen`; reset điểm danh lúc `00:00 ICT`.
  - `BR-ADM-02`, `BR-ADM-05`.
- **Message Codes (`MSG-*`):**
  - `MSG-GAM-01` (Cấp điểm), `MSG-GAM-02` (Đổi quà thành công), `MSG-GAM-03` (Không đủ điểm), `MSG-GAM-04` (Quà hết hàng/ngừng hoạt động), `MSG-GAM-05` (Chạm trần điểm/giới hạn ngày), `MSG-GAM-06` (Chăm sóc/thu hoạch/nâng cấp cây thành công), `MSG-GAM-08` (Điểm danh/xem Ads nhận điểm thành công).
  - `MSG-AUTH-02`, `MSG-CLS-01`, `MSG-CLS-02`, `MSG-NTF-03`, `MSG-GEN-01`, `MSG-NOT-FOUND`.
