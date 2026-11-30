# TÀI LIỆU LUỒNG CODE MODULE M-10: GAMIFICATION, CÂY ẢO, QUẢNG CÁO TÀI TRỢ & ĐỔI QUÀ

**Mã Module:** `M-10` (`FE-13`: `U-13..U-15`, `S-09`, `S-10`, `A-07`, `A-08`, `JOB-12`)  
**Vai trò tham gia (RBAC):** `Public` (`GET leaderboard`, `GET gamification/gifts`), `Citizen/Recycler` (`PointsAndRewardsController`, `Check-in`, `Ads`), `Citizen Only` (`VirtualTree`, `EcoFacts`), `Staff [MANAGE_INVENTORY]` (`StaffGamificationController`), `Admin Only` (`AdminGamificationController`).

---

## 1. Bản đồ Thành phần Mã nguồn theo Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `GamificationController`, `UserGamificationController`, `PointsAndRewardsController`, `StaffGamificationController`, `AdminGamificationController`, `VoucherExpirationJob` | `Ecolink.WebApi/Controllers/*Gamification*.cs`, `PointsAndRewardsController.cs`, `Services/VoucherExpirationJob.cs` |
| **`Ecolink.Application`** | `IGamificationService`, `IPointsService`, `ICheckinService`, `IVirtualTreeService`, `IGiftService`, `IEcoFactService`, `ILeaderboardService`, `IGamificationConfigService`, `GamificationDtos`, Validators | `Ecolink.Application/Interfaces/GamificationInterfaces.cs`, `Dtos/GamificationDtos.cs`, `Validators/BlogAndGamificationValidators.cs` |
| **`Ecolink.Infrastructure`** | `CheckinService`, `VirtualTreeService`, `PointsService`, `GiftService`, `EcoFactService`, `LeaderboardService`, `GamificationConfigService`, `GamificationCommon` (`TreeCareShared`, `GamTime`, `GamErrors`), `ServicePackageHelpers` | `Ecolink.Infrastructure/Services/CheckinService.cs`, `VirtualTreeService.cs`, `PointsService.cs`, `GiftService.cs`, `EcoFactService.cs`, `LeaderboardService.cs`, `GamificationConfigService.cs`, `GamificationCommon.cs` |
| **`Ecolink.Domain`** | `UserPointWallet`, `PointTransaction`, `DailyCheckinLog`, `VirtualTreeProgress`, `Gift`, `GiftRedemption`, `EcoFact`, `EcoVoucher`, `GamificationConfig`, `PointRateRule`, `TreeLevelThreshold`, `LeaderboardCycle` | `Ecolink.Domain/Entities/GamificationEntities.cs`, `GamificationAndFeedbackEntities.cs`, `Enums/GamificationEnums.cs` |

---

## 2. Sơ đồ Luồng Điểm danh, Xem Quảng cáo, Chăm Cây Ảo & Đổi quà Idempotent

```mermaid
sequenceDiagram
    autonumber
    actor Citizen
    participant UserCtrl as UserGamificationController
    participant Chk as CheckinService
    participant Tree as VirtualTreeService
    participant Pts as PointsService
    participant GiftCtrl as PointsAndRewardsController
    participant GiftSvc as GiftService
    participant DB as PostgreSQL

    Citizen->>UserCtrl: POST /api/v1/gamification/check-in
    UserCtrl->>Chk: CheckInAsync (UTC+7 DateOnly, tính CurrentStreak, DailyNonTransactionCap BR-GAM-02)
    Chk->>Pts: CreditAsync (IdempotencyKey -> ux_point_transactions_idem)
    Chk-->>Citizen: HTTP 200 CheckinResultDto (+ điểm + streak)

    Citizen->>UserCtrl: POST /api/v1/gamification/ads/claim (ClaimAdRewardRequest)
    UserCtrl->>Chk: ClaimAdRewardAsync (tối đa 3 lượt/ngày, >=10s, +15 điểm, khóa AD_REWARD:{user}:{date}:{slot})
    Chk-->>Citizen: HTTP 200 AdRewardClaimResultDto (kèm IsAdFree, CurrentTier)

    Citizen->>UserCtrl: POST /api/v1/gamification/tree/care | /harvest | /upgrade
    UserCtrl->>Tree: CareAsync (-2%/h lazy hydration decay, tối ưu 60-90% x1.4 EXP) / HarvestAsync (+ điểm & mở khóa EcoFact)

    Citizen->>GiftCtrl: POST /api/v1/gifts/{id}/redeem | POST /api/v1/gamification/redemptions
    GiftCtrl->>GiftSvc: RedeemAsync -> Trừ StockQuantity nguyên tử & TryDebitAsync(points) -> Tạo GiftRedemption
```

---

## 3. Chi tiết Luồng Code Từng Chức năng Cốt lõi

### 3.1. Điểm danh Streak & Quảng cáo Tài trợ Xanh (`CheckinService`)
- **Điểm danh hàng ngày (`GET/POST /api/v1/gamification/check-in` & alias `/api/v1/check-in`):**
  - Chặn Staff/Admin (`BR-GAM-08`), tính ngày theo múi giờ Việt Nam `UTC+7` (`GamTime`).
  - Tính chuỗi liên tiếp `CurrentStreak`, cộng thưởng theo cấu hình `GamificationConfig`, kiểm tra trần điểm phi giao dịch trong ngày `DailyNonTransactionCap` (`TreeCareShared.ComputeNonTransactionCapRemainingAsync` — `BR-GAM-02`), và gọi `PointsService.CreditAsync` (chống cộng trùng bằng `IdempotencyKey` có chỉ mục duy nhất `ux_point_transactions_idem`).
- **Quảng cáo Tài trợ Xanh (`GET /api/v1/gamification/ads/status` & `POST /api/v1/gamification/ads/claim`):**
  - Kiểm tra thời lượng xem tối thiểu **10 giây**, giới hạn **3 lượt/ngày**, sinh khóa chống trùng lặp `AD_REWARD:{userId}:{today:yyyy-MM-dd}:{slot}`.
  - Tuân thủ `DailyNonTransactionCap`, cộng **+15 Điểm Xanh** cho lượt xem hợp lệ tại trang Đổi thưởng và trả về trạng thái `IsAdFree`, `CurrentTier` đọc từ `UserSubscriptions` qua `ServicePackageHelpers.AggregateEntitlements`.

### 3.2. Cơ chế Cây Ảo & Sổ tay Kiến thức Xanh (`VirtualTreeService` + `TreeCareShared`)
- **Suy giảm độ ẩm & Nhân hệ số EXP (`CareAsync`):**
  - Khi người dùng truy cập (`GET /api/v1/gamification/tree/me`), tự động tính suy giảm độ ẩm lười (**-2%/giờ** — lazy hydration decay).
  - Nếu độ ẩm nằm trong vùng tối ưu **`60%–90%`**, EXP nhận được khi chăm sóc được nhân **`x1.4`**.
  - Hỗ trợ `water` (tưới nước) và `fertilize` (bón phân dùng `FertilizerPacks` thưởng thêm sau khi vượt giới hạn miễn phí trong ngày; gói phân bón được thưởng qua `AwardHandoverFertilizerAsync` `+2 túi` khi hoàn tất bàn giao hoặc `TryAwardDailyScanFertilizerAsync` khi quét rác AI).
- **Nâng cấp & Thu hoạch (`WaterAndUpgradeAsync`, `HarvestAsync`):**
  - Nâng cấp cây qua các ngưỡng `TreeLevelThreshold`; khi đạt cấp trưởng thành cho phép `HarvestAsync` nhận Điểm Xanh và tự động mở khóa thẻ `EcoFact` tương ứng (`ListUnlockedFactsAsync` / `GetUnlockedFactAsync`).
- **Quản trị EcoFact (`EcoFactService`):** Cho phép Staff (`MANAGE_INVENTORY`) CRUD thẻ EcoFact; khi xóa sẽ **xóa cứng** nếu chưa có user nào đạt tới `UnlockTreeLevel`, ngược lại chỉ tắt mềm (`"INACTIVE"`).

### 3.3. Sổ cái Ví điểm, Kho quà, Voucher & Tự động Hết hạn (`PointsService`, `GiftService`, `VoucherExpirationJob`)
- **Ví điểm (`PointsService`):** `CreditAsync` (idempotent), `TryDebitAsync` (kiểm tra nguyên tử `CurrentBalance >= points`), `AwardHandoverPointsAsync` (thưởng +2 túi phân bón cho Citizen, giữ `PointsAwarded = 0` trên biên nhận giao dịch).
- **Đổi quà & Phục vụ (`GiftService`):**
  - `RedeemAsync`: Trừ kho nguyên tử `StockQuantity` và gọi `TryDebitAsync` trừ điểm ví; tạo `GiftRedemption` trạng thái `Redeemed` (hoặc cấp mã từ `EcoVoucher` đã import qua `ImportVouchersAsync`).
  - `FulfillAsync` (`StaffGamificationController`): Đánh dấu đã giao quà (`Delivered`) hoặc hủy kèm hoàn trả Điểm Xanh + hoàn tồn kho (`Cancelled`).
- **Tự động hết hạn Voucher (`VoucherExpirationJob` — `JOB-12`):**
  - Chờ 60s sau khi khởi động rồi chạy định kỳ lúc **00:05 ICT** mỗi ngày (`UntilNextRun()`), gọi `IGiftService.ExpireVouchersAsync` để đánh dấu các voucher quá hạn thành `RedemptionStatus.Expired`.

### 3.4. Bảng xếp hạng Chu kỳ & Cấu hình Động (`LeaderboardService`, `GamificationConfigService`)
- `LeaderboardService`: Hỗ trợ Admin tạo, cập nhật, kích hoạt (`ActivateCycleAsync`) và tổng kết chu kỳ đua Top (`FinalizeCycleAsync` — cộng `LeaderboardBonus` cho Top 1/2/3, lưu snapshot `WinnersSnapshotJson` và ghi `AuditLog`). Công khai xem qua `GET /api/v1/gamification/leaderboard`.
- `GamificationConfigService`: Admin cấu hình/khôi phục mặc định tham số Gamification (`GamificationConfig`, `PointRateRule`, `TreeLevelThreshold`), ghi `GAMIFICATION_CONFIG_UPDATE` / `GAMIFICATION_CONFIG_RESET` vào `AuditLogs`. Admin cũng có endpoint `POST /api/v1/admin/gamification/points/grant` để cấp điểm thủ công có `AuditLog` (`ADMIN_POINTS_GRANT`).

---

## 4. Tổng hợp Quy tắc Nghiệp vụ & Mã Thông điệp (`BR-*`, `MSG-*`)

- **Business Rules:** `BR-GAM-01`..`BR-GAM-07` (Điểm giao dịch, trần điểm phi giao dịch, hoàn trả điểm, đổi quà nguyên tử, Cây Ảo & EcoFact, chu kỳ BXH), `BR-GAM-08`, `BR-GAM-09` (Tách biệt điểm Staff), `BR-ADM-02`, `BR-ADM-05`.
- **Message Codes:** `MSG-GAM-01..08`, `MSG-AUTH-02`, `MSG-CLS-01`, `MSG-CLS-02`, `MSG-NTF-03`, `MSG-GEN-01`.
