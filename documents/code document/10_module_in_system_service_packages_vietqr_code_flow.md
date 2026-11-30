# TÀI LIỆU LUỒNG CODE MODULE M-12: GÓI DỊCH VỤ, THANH TOÁN VIETQR (PAYOS) & ĐỐI SOÁT DÒNG TIỀN

**Mã Module:** `M-12` (`FE-14`: `U-16`, `R-07`, `A-10`, `A-11`)  
**Vai trò tham gia (RBAC):**
- `Authenticated` (`[Authorize]`): `GET /api/v1/service-packages`, `GET /api/v1/service-packages/subscriptions/me`, `GET /api/v1/service-payments/orders`, `GET /api/v1/service-payments/orders/{orderCode}` (`Staff`/`Admin` xem được mọi đơn, người thường chỉ xem được đơn của mình).
- `User, Citizen, Recycler, Collector, Admin`: `POST /api/v1/service-payments/create`, `POST /api/v1/service-payments/orders/{orderCode}/cancel`.
- `Public / Gateway` (`[AllowAnonymous]`): `POST /api/v1/service-payments/webhook` (xác thực qua `X-VietQr-Webhook-Secret` hoặc HMAC-SHA256 `Signature`), `POST /api/v1/service-payments/simulate-transfer/{orderCode}` (khóa trên `Production` hoặc khi `VietQr:EnableSimulator=false`).
- `Admin` (`[Authorize(Roles = "Admin")]`): CRUD cấu hình gói dịch vụ (`ServicePackagesController`: `GET/POST/PUT/PATCH .../admin/service-packages*`) và toàn bộ `AdminReconciliationController` (`GET ledger`, `PATCH orders/{orderCode}/resolve`, `GET export`).

---

## 1. Bản đồ Thành phần Mã nguồn & Kiến trúc Class / Dependency Injection

### 1.1. Danh mục Tệp Mã nguồn theo Clean Architecture 4 Tầng

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) | Lifetime DI (`DependencyInjection.cs`) |
| :--- | :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `ServicePackagesController`, `ServicePaymentController`, `AdminReconciliationController` | `Ecolink.WebApi/Controllers/*` | Transient (Controllers) |
| **`Ecolink.Application`** | `IServicePackageService`, `ISubscriptionEntitlementService`, `IAdminReconciliationService`, `IPaymentService`, `IPayOsService` | `Ecolink.Application/Interfaces/IServicePackageServices.cs`, `IPaymentService.cs`, `IPayOsService.cs` | Interface Contracts |
| **`Ecolink.Application`** | `PaymentDtos` (`ServicePackage*`, `ProEligibilityReportDto`, `UserEntitlementSummaryDto`, `MySubscriptionsResponseDto`, `CreatePayInRequest`, `PayInOrderDto`, `VietQrWebhookPayload`, `Reconciliation*`), `PayOsDtos` | `Ecolink.Application/Dtos/PaymentDtos.cs`, `PayOsDtos.cs` | DTOs |
| **`Ecolink.Application`** | `UpsertServicePackageRequestValidator`, `ResolvePaymentAnomalyRequestValidator` | `Ecolink.Application/Validators/ServicePackageValidators.cs` | `Scoped` (`AddValidatorsFromAssembly`) |
| **`Ecolink.Infrastructure`** | `ServicePackageService`, `SubscriptionEntitlementService`, `AdminReconciliationService`, `PaymentService` | `Ecolink.Infrastructure/Services/*` | `Scoped` |
| **`Ecolink.Infrastructure`** | `PayOsService` (PayOS SDK v2.1.0 + EMVCo fallback) | `Ecolink.Infrastructure/Services/PayOsService.cs` | `Singleton` (`IPayOsService`) |
| **`Ecolink.Infrastructure`** | `ServicePackageHelpers`, `TabularReportExportHelper`, `PiiMaskingHelper` | `Ecolink.Infrastructure/Services/ServicePackageHelpers.cs`, `TabularReportExportHelper.cs`, `AuditLogService.cs` | Static helpers |
| **`Ecolink.Infrastructure`** | `ServicePackageConfiguration`, `ServiceOrderConfiguration`, `UserSubscriptionConfiguration`, `PaymentWebhookLogConfiguration`, `AuditLogImmutabilityInterceptor` | `Ecolink.Infrastructure/Data/Configurations/ServicePackageConfigurations.cs`, `Data/Interceptors/AuditLogImmutabilityInterceptor.cs` | EF Config & `Singleton` Interceptor |
| **`Ecolink.Domain`** | `CanonicalServicePackages`, `ServicePackage`, `ServiceOrder`, `UserSubscription`, `PaymentWebhookLog` | `Ecolink.Domain/Entities/ServicePackageEntities.cs` | Entities & Seed constants |
| **`Ecolink.Domain`** | `ServiceTargetRole`, `ServiceOrderStatus`, `ServicePaymentStatus`, `ReconciliationStatus`, `PaymentAnomalyType`, `ReconciliationAction`, `SubscriptionStatus` | `Ecolink.Domain/Enums/DomainEnums.cs` | Domain Enums |

### 1.2. Kiến trúc Class & Biểu đồ Dependency Injection

```mermaid
flowchart LR
    subgraph WebApi["Ecolink.WebApi"]
        SPC["ServicePackagesController"]
        SPY["ServicePaymentController"]
        ARC["AdminReconciliationController"]
    end

    subgraph Infrastructure["Ecolink.Infrastructure"]
        SPS["ServicePackageService"]
        PAY["PaymentService"]
        POS["PayOsService (Singleton / PayOS SDK v2.1.0)"]
        ENT["SubscriptionEntitlementService (IMemoryCache 2m)"]
        ARS["AdminReconciliationService"]
        HLP["ServicePackageHelpers (static)"]
        DB["ApplicationDbContext (+ AuditLogImmutabilityInterceptor)"]
    end

    subgraph CrossCutting["Cross-Cutting & Other Modules"]
        AUD["IAuditLogService"]
        BUS["IEventBus (InMemoryChannelEventBus)"]
        GEO["GeoMatchingService (M-05)"]
        ANA["AdminAnalyticsService (M-15)"]
    end

    SPC --> SPS
    SPY --> PAY
    ARC --> ARS

    SPS --> DB & ENT & AUD
    SPS ..> HLP
    PAY --> DB & ENT & POS & BUS
    PAY ..> HLP
    ARS --> DB & ENT & AUD & BUS
    ARS ..> HLP
    ENT --> DB
    GEO --> ENT
    ANA --> PAY
```

### 1.3. Chi tiết Constructor Dependencies & Trách nhiệm Từng Lớp

| Lớp | Tham số Constructor | Trách nhiệm chính |
| :--- | :--- | :--- |
| **`ServicePackagesController`** | `IServicePackageService packageService`, `ICurrentUserService currentUserService`, `IValidator<UpsertServicePackageRequest> upsertValidator` | Cung cấp danh mục gói cho Citizen/Recycler, xem gói cá nhân đang hiệu lực và CRUD cấu hình biểu phí cho Admin (`A-10`). |
| **`ServicePaymentController`** | `IPaymentService paymentService`, `ICurrentUserService currentUserService`, `ILogger<ServicePaymentController> logger` | Khởi tạo đơn VietQR (`create`), tra cứu trạng thái đơn (`orders/{orderCode}`), lịch sử đơn (`orders`), hủy đơn chờ (`cancel`), tiếp nhận Webhook ngân hàng/PayOS (`webhook`) và giả lập Dev/Demo (`simulate-transfer`). |
| **`AdminReconciliationController`** | `IAdminReconciliationService reconciliationService`, `ICurrentUserService currentUserService`, `IValidator<ResolvePaymentAnomalyRequest> resolveValidator` | Hiển thị sổ cái dòng tiền & ca bất thường (`ledger`), xử lý đối soát thủ công (`orders/{orderCode}/resolve`) và xuất bảng kê CSV/XLSX ẩn danh PII (`export`). |
| **`ServicePackageService`** | `ApplicationDbContext dbContext`, `ISubscriptionEntitlementService entitlementService`, `IAuditLogService auditLogService` | Bảo đảm 3 gói chuẩn (`BASIC`, `PREMIUM`, `PRO`), đánh giá điều kiện mua theo vai trò & 4 tiêu chí PRO (`EvaluateProEligibilityAsync`), thống kê thuê bao/doanh thu cho Admin, bảo vệ gói `BASIC` khỏi sửa giá/tắt bán (`BR-PAY-05`). |
| **`SubscriptionEntitlementService`** | `ApplicationDbContext dbContext`, `IMemoryCache cache` | Đọc và cache quyền lợi hiệu lực (`sub_entitlements:{userId:N}`, TTL **2 phút**), hỗ trợ đọc batch cho `GeoMatchingService` và xóa cache tức thời khi kích hoạt/đối soát gói. |
| **`PaymentService`** | `ApplicationDbContext dbContext`, `ISubscriptionEntitlementService entitlementService`, `IConfiguration config`, `ILogger<PaymentService> logger`, `IPayOsService? payOsService = null`, `IEventBus? eventBus = null` | Tạo `ServiceOrder` (TTL **15 phút**, chống giả mạo giá, hủy đơn Pending cũ cùng gói), gọi `PayOsService` nếu đủ Key, xác thực chữ ký Webhook (Secret Header hoặc HMAC-SHA256), lưu `PaymentWebhookLog` chống trùng `SHA-256` (`BR-PAY-02`), phân loại 5 kịch bản đối soát, kích hoạt `UserSubscription` và phát sự kiện `"PAYMENT_SUCCESS"`. |
| **`PayOsService`** | `ILogger<PayOsService> logger`, `IConfiguration config` | Khởi tạo `PayOSClient` (SDK v2.1.0), tạo Payment Link (`CreatePaymentLinkAsync`), tra cứu (`GetPaymentOrderAsync`), xác nhận Webhook (`ConfirmWebhookAsync`) và Chi hộ Napas 24/7 (`ExecutePayoutAsync`) kèm fallback VietQR mô phỏng khi chưa nạp key thật. |
| **`AdminReconciliationService`** | `ApplicationDbContext dbContext`, `ISubscriptionEntitlementService entitlementService`, `IAuditLogService auditLogService`, `IEventBus? eventBus = null` | Tổng hợp sổ cái thống nhất giữa `ServiceOrders` và `PaymentWebhookLogs` mồ côi (`WH-...`), thực thi 5 hành động đối soát (`ApproveAndActivate`, `ManualMatchOrder`, `MarkRefunded`, `MarkExcessRefunded`, `CloseAnomaly`), ghi `AuditLog`, đẩy sự kiện `"PAYMENT_RECONCILIATION"`, xuất bảng kê che PII. |

---

## 2. Bảng Ánh xạ Toàn bộ API Endpoints ↔ Controller ↔ Service ↔ Kết quả Trả về

### 2.1. Danh mục Gói & Thuê bao (`ServicePackagesController` — `api/v1`, `[Authorize]`)

| HTTP & Route | Quyền | Chữ ký Hàm Controller | Chữ ký Hàm Service (`IServicePackageService`) | HTTP Status & `MessageCode` |
| :--- | :--- | :--- | :--- | :--- |
| `GET /api/v1/service-packages` | `[Authorize]` | `GetAvailablePackages([FromQuery] string? targetRole = null, CancellationToken ct = default)` | `GetAvailablePackagesAsync(userId, role, targetRole, ct)` $\rightarrow$ `Task<IReadOnlyList<ServicePackageCatalogDto>>` | `200 OK` (`MSG-GEN-01`) |
| `GET /api/v1/service-packages/subscriptions/me` | `[Authorize]` | `GetMySubscriptions(CancellationToken ct)` | `GetMySubscriptionsAsync(userId, ct)` $\rightarrow$ `Task<MySubscriptionsResponseDto>` | `200 OK` (`MSG-GEN-01`) |
| `GET /api/v1/admin/service-packages` | `Admin` | `GetAllServicePackages([FromQuery] string? search, string? targetRole, bool? isActive, CancellationToken ct)` | `GetAllPackagesForAdminAsync(search, targetRole, isActive, ct)` $\rightarrow$ `Task<IReadOnlyList<AdminServicePackageDto>>` | `200 OK` (`MSG-GEN-01`) |
| `POST /api/v1/admin/service-packages` | `Admin` | `CreateServicePackage([FromBody] UpsertServicePackageRequest request, CancellationToken ct)` | `CreatePackageAsync(adminId, request, ct)` $\rightarrow$ `Task<AdminServicePackageDto>` | `201 Created` (`MSG-PAY-07`) |
| `PUT /api/v1/admin/service-packages/{packageId:guid}` | `Admin` | `UpdateServicePackage(Guid packageId, [FromBody] UpsertServicePackageRequest request, CancellationToken ct)` | `UpdatePackageAsync(adminId, packageId, request, ct)` $\rightarrow$ `Task<AdminServicePackageDto>` | `200 OK` (`MSG-PAY-07`) |
| `PATCH /api/v1/admin/service-packages/{packageId:guid}/status` | `Admin` | `TogglePackageStatus(Guid packageId, [FromBody] ToggleServicePackageStatusRequest request, CancellationToken ct)` | `TogglePackageStatusAsync(adminId, packageId, request, ct)` $\rightarrow$ `Task<AdminServicePackageDto>` | `200 OK` (`MSG-PAY-07`) |

### 2.2. Thanh toán VietQR & Webhook (`ServicePaymentController` — `api/v1/service-payments`)

| HTTP & Route | Quyền | Chữ ký Hàm Controller | Chữ ký Hàm Service (`IPaymentService`) | HTTP Status & `MessageCode` |
| :--- | :--- | :--- | :--- | :--- |
| `POST /api/v1/service-payments/create` | `User, Citizen, Recycler, Collector, Admin` | `CreateServicePayment([FromBody] CreatePayInRequest request, CancellationToken ct)` | `CreatePayInOrderAsync(userId, role, request, ct)` $\rightarrow$ `Task<PayInOrderDto>` | `200 OK` (`MSG-PAY-01`) |
| `GET /api/v1/service-payments/orders/{orderCode}` | `[Authorize]` | `GetOrderStatus(string orderCode, CancellationToken ct)` | `GetOrderForUserAsync(userId, isStaffOrAdmin, orderCode, ct)` $\rightarrow$ `Task<PayInOrderDto>` | `200 OK` (`MSG-GEN-01`) |
| `GET /api/v1/service-payments/orders` | `[Authorize]` | `GetAllOrders([FromQuery] string? status, int pageNumber = 1, int pageSize = 20, CancellationToken ct = default)` | `GetUserOrdersAsync(userId, status, pageNumber, pageSize, ct)` $\rightarrow$ `Task<PagedResult<PayInOrderDto>>` | `200 OK` (`MSG-GEN-01`) |
| `POST /api/v1/service-payments/orders/{orderCode}/cancel` | `User, Citizen, Recycler, Collector, Admin` | `CancelPendingOrder(string orderCode, CancellationToken ct)` | `CancelPendingOrderAsync(userId, orderCode, cancelReq?.Reason, ct)` $\rightarrow$ `Task<PayInOrderDto>` | `200 OK` (`MSG-PAY-03`) |
| `POST /api/v1/service-payments/webhook` | `[AllowAnonymous]` | `ReceivePaymentWebhook([FromBody] VietQrWebhookPayload payload, CancellationToken ct)` | `ProcessWebhookAsync(payload, headerSecret, ct)` $\rightarrow$ `Task<WebhookResponseDto>` | `200 OK` (`MSG-PAY-02`) hoặc `400 Bad Request` (`MSG-PAY-05`) |
| `POST /api/v1/service-payments/simulate-transfer/{orderCode}` | `[AllowAnonymous]` (Dev/Test only) | `SimulateTransfer(string orderCode, CancellationToken ct)` | `SimulateTransferAsync(orderCode, simReq, ct)` $\rightarrow$ `Task<PayInOrderDto>` | `200 OK` (`MSG-PAY-02`) |

### 2.3. Đối soát Dòng tiền Admin (`AdminReconciliationController` — `api/v1/admin/reconciliations`, `[Authorize(Roles = "Admin")]`)

| HTTP & Route | Chữ ký Hàm Controller | Chữ ký Hàm Service (`IAdminReconciliationService`) | HTTP Status & Kết quả (`MessageCode`) |
| :--- | :--- | :--- | :--- |
| `GET /api/v1/admin/reconciliations/ledger` | `GetPaymentLedger([FromQuery] ReconciliationLedgerQuery query, CancellationToken ct)` | `GetPaymentLedgerAsync(query, ct)` $\rightarrow$ `Task<ReconciliationLedgerResponseDto>` | `200 OK` (`MSG-GEN-01`) |
| `PATCH /api/v1/admin/reconciliations/orders/{orderCode}/resolve` | `ResolvePaymentAnomaly(string orderCode, [FromBody] ResolvePaymentAnomalyRequest request, CancellationToken ct)` | `ResolvePaymentAnomalyAsync(adminUserId, orderCode, request, ct)` $\rightarrow$ `Task<ReconciliationLedgerItemDto>` | `200 OK` (`MSG-PAY-08`) |
| `GET /api/v1/admin/reconciliations/export` | `ExportReconciliationReport([FromQuery] ReconciliationExportQuery query, CancellationToken ct)` | `ExportReconciliationReportAsync(adminUserId, query, ct)` $\rightarrow$ `Task<ExportedReportFileResult>` | `200 OK` `File(...)` + Headers `X-EcoLink-Message-Code: MSG-ADM-02`, `X-EcoLink-Row-Count` |

---

## 3. Cấu trúc Dữ liệu: Request DTOs, FluentValidation, Domain Entities & Response DTOs

### 3.1. Request DTOs & Luật FluentValidation (`ServicePackageValidators.cs`)

| Request DTO | Thuộc tính chính | Validator & Luật kiểm tra |
| :--- | :--- | :--- |
| **`UpsertServicePackageRequest`** | `PackageCode`, `PackageName`, `TargetRole`, `Description?`, `PriceVnd`, `DurationDays`, `RequiresVerifiedKyb`, `DisplayOrder = 100`, `IsActive = true`, `Features` (`ServicePackageFeaturesDto`) | **`UpsertServicePackageRequestValidator`**:<br>- `PackageCode`: `NotEmpty()`, `Matches("^[A-Z0-9_]{3,50}$")`.<br>- `PackageName`: `NotEmpty()`, `MinimumLength(2)`, `MaximumLength(150)`.<br>- `TargetRole`: thuộc `["User", "Recycler", "All"]`.<br>- Nếu khác `"BASIC"`: `PriceVnd >= 2000m`, `DurationDays` $\in [1, 730]$.<br>- Nếu là `"BASIC"`: `PriceVnd == 0m`, `DurationDays == 0`. |
| **`ResolvePaymentAnomalyRequest`** | `string Action`, `string? TargetOrderCode`, `string? ResolutionBankRef`, `string ResolutionNote` | **`ResolvePaymentAnomalyRequestValidator`**:<br>- `Action`: `NotEmpty()`, parse được sang `ReconciliationAction`.<br>- `ResolutionNote`: `NotEmpty()`, `MinimumLength(10)`, `MaximumLength(500)`.<br>- Khi `Action == ManualMatchOrder`: `TargetOrderCode` `NotEmpty()`.<br>- Khi `Action == MarkRefunded` hoặc `MarkExcessRefunded`: `ResolutionBankRef` `NotEmpty()`. |
| **`CreatePayInRequest`** | `Guid? PackageId`, `string PackageCode = "PREMIUM"`, `decimal? Amount`, `string? Description`, `Guid? UserId` | Controller chặn `Amount <= 0m` (`MSG-PAY-03`); Service đối chiếu `Amount` với `package.PriceVnd` trong DB (`BR-PAY-01`). |
| **`VietQrWebhookPayload`** | `OrderCode?`, `Amount`, `Description?`, `Reference?`, `TransactionDateTime?`, `Signature?`, `Code?`, `Desc?`, `Success?`, `Data` (`PayOsWebhookInnerDataDto?`) | Hỗ trợ cả payload phẳng VietQR lẫn PayOS v2 envelope (`Data: { OrderCode, Amount, Description, Reference, TransactionDateTime, AccountNumber }`). |
| **`SimulateTransferRequest`** | `string Scenario = "Exact"` (`Exact \| Underpaid \| Overpaid \| LateTransfer \| Unmatched`), `decimal? SimulatedAmount`, `string? SimulatedDescription` | Chỉ dùng ở Dev/Test (`EnsureSimulatorAllowed`). |

### 3.2. Domain Entities & Bảng PostgreSQL (`ServicePackageConfigurations.cs`)

| Entity & Bảng DB | Thuộc tính chính & Kiểu | Ràng buộc / Index / Bảo vệ |
| :--- | :--- | :--- |
| **`ServicePackage`** (`service_packages`) | `Id (Guid PK)`, `PackageCode (max 50 unique)`, `PackageName (max 150)`, `TargetRole (string max 50)`, `Description`, `IsDefaultFree (bool)`, `RequiresVerifiedKyb (bool)`, `PriceVnd (numeric 14,0)`, `DurationDays (int)`, `FeaturesJson (jsonb)`, `IsActive (bool)`, `DisplayOrder (int)` + `BaseAuditableEntity` | Check constraint `chk_service_packages_pricing_mode`: miễn phí (`price_vnd = 0, duration_days = 0`) hoặc trả phí (`price_vnd >= 2000, duration_days BETWEEN 1 AND 730`). Seed sẵn 3 gói chuẩn: `BASIC` (`0đ`, `0 ngày`), `PREMIUM` (`59.000đ`, `30 ngày`), `PRO` (`1.000.000đ`, `365 ngày`, `RequiresVerifiedKyb = true`). |
| **`ServiceOrder`** (`service_orders`) | `Id`, `OrderCode (max 50 unique)`, `UserId (FK Restrict)`, `PackageId (FK Restrict)`, `PackageCodeSnapshot`, `PackageNameSnapshot`, `DurationDaysSnapshot`, `FeaturesSnapshot (jsonb)`, `ExpectedAmountVnd (numeric 14,0)`, `PaidAmountVnd`, `PaymentMethod ("VIETQR")`, `Description`, `QrPayload`, `QrCodeUrl`, `CheckoutUrl`, `TransferContent`, `BankCode`, `BankName`, `AccountNo`, `AccountName`, `GatewayOrderCode (unique)`, `PaymentReference (unique)`, `GatewayTransactionNo`, `OrderStatus`, `PaymentStatus`, `ReconciliationStatus`, `AnomalyType`, `AnomalyNote`, `ResolvedBy`, `ResolvedAt`, `ResolutionNote`, `ResolutionBankRef`, `QrExpiresAt`, `PaidAt` + `BaseAuditableEntity` | Optimistic Concurrency Control via PostgreSQL system column `xmin` (`IsRowVersion()`).<br>Indexes: `uq_service_orders_order_code`, `uq_service_orders_gateway_order_code`, `uq_service_orders_payment_reference`, `idx_service_orders_user_created`, `idx_service_orders_reconciliation`, `idx_service_orders_paid_created`. |
| **`UserSubscription`** (`user_subscriptions`) | `Id`, `UserId`, `PackageId`, `SourceOrderId (unique 1-1)`, `PackageCode`, `FeaturesSnapshot (jsonb)`, `StartsAt`, `ExpiresAt`, `Status (Active \| Expired \| Revoked)`, `RevokedAt`, `RevokeReason` + `BaseAuditableEntity` | Check constraint `chk_user_subscriptions_window` (`expires_at > starts_at`). Index: `idx_user_subscriptions_active_lookup (user_id, status, expires_at)`. |
| **`PaymentWebhookLog`** (`payment_webhook_logs`) | `Id`, `WebhookCode (max 50 unique)`, `IdempotencyKey (max 150 unique)`, `GatewaySource (max 30)`, `MatchedOrderId (FK Restrict nullable)`, `ParsedOrderCode`, `ReceivedAmountVnd (numeric 14,0)`, `BankReference`, `TransferDescription`, `SignatureValid (bool)`, `RawPayload (jsonb)`, `ProcessingResult (max 50)`, `AnomalyType`, `ResolvedBy`, `ResolvedAt`, `ResolutionNote`, `ResolutionBankRef`, `ReceivedAt` | `AuditLogImmutabilityInterceptor` cấm xóa (`Deleted`) và cấm sửa 9 trường bằng chứng gốc (`WebhookCode`, `IdempotencyKey`, `GatewaySource`, `ReceivedAmountVnd`, `BankReference`, `TransferDescription`, `SignatureValid`, `RawPayload`, `ReceivedAt`) theo `BR-ADM-05`. |

### 3.3. Output DTOs (`PaymentDtos.cs`)
- **`ServicePackageCatalogDto`** & **`AdminServicePackageDto`**: thông tin gói, `Features` (`ServicePackageFeaturesDto`), cờ trạng thái người dùng (`IsEligible`, `IneligibleReason`, `IsCurrentPlan`, `IsIncludedInHigherPlan`, `CanRenew`, `CurrentActiveExpiresAt`), báo cáo 4 tiêu chí PRO (`ProEligibilityReportDto`), và số liệu Admin (`ActiveSubscribersCount`, `TotalPaidOrdersCount`, `TotalRevenueVnd`).
- **`MySubscriptionsResponseDto`** & **`UserEntitlementSummaryDto`**: `CurrentTier`, `IsAdFree`, `DailyPointMultiplier`, `HasEcoPlusBadge`, `HasVerifiedBlueBadge`, `IsFeaturedMapMarker`, `MapPriorityBoost`, cùng `ActiveSubscriptions` & `PastSubscriptions`.
- **`PayInOrderDto`**, **`WebhookResponseDto`**, **`ReconciliationLedgerResponseDto`** (`ReconciliationSummaryDto` + `PagedResult<ReconciliationLedgerItemDto>`).

---

## 4. Sơ đồ Tuần tự Luồng Dữ liệu (Mua Gói VietQR, Webhook Idempotent & Đối soát A-11)

```mermaid
sequenceDiagram
    autonumber
    actor Buyer as "Citizen / Recycler"
    actor Admin as "Admin (A-11)"
    participant SPC as "ServicePaymentController"
    participant ARC as "AdminReconciliationController"
    participant PaySvc as "PaymentService"
    participant PayOS as "PayOsService (SDK v2.1.0)"
    participant Helpers as "ServicePackageHelpers"
    participant Ent as "SubscriptionEntitlementService"
    participant Recon as "AdminReconciliationService"
    participant DB as "PostgreSQL (+ ImmutabilityInterceptor)"
    participant Bus as "IEventBus"

    Buyer->>SPC: POST /api/v1/service-payments/create (CreatePayInRequest)
    SPC->>PaySvc: CreatePayInOrderAsync(userId, role, request)
    PaySvc->>Helpers: EnsureCanonicalPackagesExistAsync & EvaluateProEligibilityAsync (nếu PRO)
    PaySvc->>DB: Hủy/Expired các đơn Pending cũ cùng User + PackageId
    opt PayOS đã cấu hình ClientId/ApiKey/ChecksumKey thật
        PaySvc->>PayOS: CreatePaymentLinkAsync(...) -> GatewayOrderCode, CheckoutUrl, QrCode
    end
    PaySvc->>DB: INSERT ServiceOrder (ECO..., QrExpiresAt = +15m)
    SPC-->>Buyer: 200 OK ApiResponse<PayInOrderDto> (MSG-PAY-01)

    PayOS->>SPC: POST /api/v1/service-payments/webhook (VietQrWebhookPayload)
    SPC->>PaySvc: ProcessWebhookAsync(payload, headerSecret)
    PaySvc->>PaySvc: VerifyWebhookSignature (X-VietQr-Webhook-Secret hoặc HMAC-SHA256)
    PaySvc->>DB: Kiểm tra IdempotencyKey SHA-256 trong PaymentWebhookLogs (BR-PAY-02)
    PaySvc->>DB: BeginTransaction -> FindMatchingOrderAsync
    alt Khớp đơn, đúng hạn, đủ/dư tiền (Matched / Overpaid)
        PaySvc->>DB: OrderStatus = Paid, PaymentStatus = Success, INSERT PaymentWebhookLog
        PaySvc->>Helpers: ActivateSubscriptionForOrderAsync -> INSERT UserSubscription
        PaySvc->>DB: Commit Transaction
        PaySvc->>Ent: InvalidateUserEntitlements(userId) (xóa cache 2 phút)
        PaySvc--)Bus: Publish SystemNotificationDispatchedEvent ("PAYMENT_SUCCESS")
        SPC-->>PayOS: 200 OK WebhookResponseDto (MSG-PAY-02)
    else Lỗi chữ ký / Thiếu tiền / Trễ hạn / Webhook mồ côi
        PaySvc->>DB: Ghi Anomaly vào ServiceOrder & INSERT PaymentWebhookLog bất biến
    end

    Admin->>ARC: PATCH /api/v1/admin/reconciliations/orders/{code}/resolve
    ARC->>Recon: ResolvePaymentAnomalyAsync(adminId, code, req)
    Recon->>DB: BeginTransaction -> cập nhật ServiceOrder / PaymentWebhookLog (+ ActivateSubscription nếu duyệt)
    Recon->>Ent: InvalidateUserEntitlements(userId)
    Recon->>DB: AuditLogService.LogAsync("RESOLVE_PAYMENT_ANOMALY")
    Recon--)Bus: Publish SystemNotificationDispatchedEvent ("PAYMENT_RECONCILIATION")
    ARC-->>Admin: 200 OK ApiResponse<ReconciliationLedgerItemDto> (MSG-PAY-08)
```

---

## 5. Luồng Dữ liệu, Gọi Hàm & Trả Kết quả Chi tiết theo Từng Chức năng

### 5.1. Danh mục Gói Dịch vụ & Thẩm định Điều kiện Gói PRO (`ServicePackageService` & `ServicePackageHelpers`)
- **`GetAvailablePackagesAsync` (`GET /api/v1/service-packages`):**
  1. Gọi `ServicePackageHelpers.EnsureCanonicalPackagesExistAsync` để đảm bảo 3 gói chuẩn `BASIC`, `PREMIUM`, `PRO` luôn tồn tại.
  2. Lấy `effectiveRole` từ DB (`Users`), lọc gói `IsActive` phù hợp vai trò (`User` chỉ thấy `All | User`; `Recycler` thấy thêm `Recycler`).
  3. Đọc toàn bộ `UserSubscriptions` còn hạn của user, gọi `AggregateEntitlements` lấy `CurrentTier` (`Pro > Premium > Basic`) và `GetTierRank` (`Pro=2`, `Premium=1`, `Basic=0`).
  4. Nếu danh mục có gói PRO (`IsProPackage`), gọi `EvaluateProEligibilityAsync` kiểm tra **4 tiêu chí**:
     - **(1) KYB & Hồ sơ cơ sở:** `User.Status == Active`, `RecyclerProfile.VerificationStatus == Verified`, đủ `FacilityName` & `BusinessAddress`; nếu là tái đăng ký và từng có cảnh cáo sau `StartsAt` của gói Pro cũ thì yêu cầu cập nhật lại hồ sơ (`RequiresProfileReverification`).
     - **(2) Giới hạn cảnh cáo:** `User.WarningCount <= 5`.
     - **(3) Đánh giá tích cực:** `RecyclerProfile.TotalReviews >= 50 && AverageRating >= 4.0m`.
     - **(4) Không cộng dồn trước hạn:** Không tồn tại gói PRO đang `Active` với `ExpiresAt > utcNow`.
  5. Trả `ServicePackageCatalogDto[]` kèm các cờ `IsEligible`, `IsCurrentPlan`, `IsIncludedInHigherPlan`, `CanRenew` và `ProEligibility`.

### 5.2. Quản trị Biểu phí Gói Dịch vụ (`Admin` CRUD — `ServicePackageService`)
- **`CreatePackageAsync`:** Kiểm tra trùng `PackageCode` (`IgnoreQueryFilters()`, trùng ném `ConflictException("BR-PAY-05", "MSG-GEN-01")`), lưu `ServicePackage` mới và ghi `AuditLog` (`CREATE_SERVICE_PACKAGE`).
- **`UpdatePackageAsync`:** Cấm đổi `PackageCode` nếu gói đã có `ServiceOrders` (`BR-PAY-05`); nếu gói là `IsDefaultFree` (`BASIC`), chỉ cho sửa `PackageName`, `Description`, `DisplayOrder` — khóa cứng `PriceVnd = 0`, `DurationDays = 0`, `TargetRole = All`; giá mới chỉ áp dụng cho đơn mới, các `ServiceOrders`/`UserSubscriptions` cũ giữ nguyên bản chụp `FeaturesSnapshot` & `ExpectedAmountVnd` (Grandfathering `BR-PAY-05`). Ghi `AuditLog` (`UPDATE_SERVICE_PACKAGE`).
- **`TogglePackageStatusAsync`:** Cấm tắt (`IsActive = false`) gói mặc định `BASIC` (`IsDefaultFree == true`), ghi `AuditLog` (`TOGGLE_SERVICE_PACKAGE_STATUS`).

### 5.3. Khởi tạo Đơn Thanh toán VietQR & Tích hợp PayOS (`POST /api/v1/service-payments/create`)
1. **Kiểm tra đầu vào & Quyền (`PaymentService.CreatePayInOrderAsync`):**
   - Controller chặn `request.Amount <= 0m` (`400`, `MSG-PAY-03`).
   - Service tìm gói theo `PackageId` hoặc `PackageCode`; chặn gói ngừng bán (`IsActive == false` $\rightarrow$ `MSG-PAY-04`), chặn gói miễn phí `BASIC` (`MSG-PAY-03`), chặn `User` mua gói `Recycler` (`ForbiddenAccessException("BR-PAY-03", "MSG-ADM-04")`).
   - **Chống giả mạo giá (`BR-PAY-01`):** Nếu client gửi `Amount > 0` mà `Math.Round(Amount, 0) != package.PriceVnd`, ném `BusinessRuleException("BR-PAY-01", "MSG-PAY-03", ...)`.
   - **Chống hạ cấp vô nghĩa (`BR-PAY-04`):** Nếu user đang có bậc cao hơn (`currentTierRank > targetTierRank`, ví dụ đang `PRO` mà mua `PREMIUM`), ném `BusinessRuleException("BR-PAY-04", "MSG-PAY-03", ...)`.
   - **Kiểm tra 4 tiêu chí PRO:** Nếu mua `PRO`, chạy lại `EvaluateProEligibilityAsync`; không đạt ném `BusinessRuleException("BR-PAY-03", "MSG-PAY-06", ...)`.
2. **Dọn đơn Pending cũ & Sinh mã VietQR:**
   - Chuyển các `ServiceOrders` ở trạng thái `Pending` trước đó của cùng `UserId + PackageId` sang `Expired` (nếu đã quá `QrExpiresAt`) hoặc `Cancelled`.
   - Sinh `OrderCode` dạng `ECO{yyMMdd}{3-digit}{4-hex}` (`TransferContent = OrderCode`), `QrExpiresAt = utcNow.AddMinutes(15)`.
   - Tạo ảnh QR chuẩn VietQR (`https://img.vietqr.io/image/{bankCode}-{accountNo}-compact2.png?amount=...&addInfo=...`). Nếu `IsRealPayOsConfigured()` trả `true`, gọi `PayOsService.CreatePaymentLinkAsync` (PayOS SDK v2.1.0 `_payOS.PaymentRequests.CreateAsync`) để lấy `GatewayOrderCode`, `QrPayload` và `CheckoutUrl`.
   - Lưu `ServiceOrder` kèm các cột snapshot (`PackageCodeSnapshot`, `PackageNameSnapshot`, `DurationDaysSnapshot`, `FeaturesSnapshot`).
- **Ví dụ JSON phản hồi (`200 OK` - `MSG-PAY-01`):**
```json
{
  "success": true,
  "messageCode": "MSG-PAY-01",
  "message": "Quét mã VietQR này để hoàn tất thanh toán dịch vụ EcoLink.",
  "data": {
    "id": "a1b2c3d4-0000-0000-0000-000000000001",
    "userId": "22222222-2222-2222-2222-222222222222",
    "packageId": "51000002-0000-0000-0000-000000000001",
    "packageCode": "PRO",
    "packageName": "Pro (Tích xanh & Ưu tiên bản đồ)",
    "durationDays": 365,
    "orderCode": "ECO261201482A9F1",
    "amount": 1000000,
    "paidAmount": null,
    "description": "Thanh toan goi PRO EcoLink",
    "transferContent": "ECO261201482A9F1",
    "bankCode": "TPB",
    "bankName": "TPBank",
    "accountNo": "05773216801",
    "accountName": "ECOLINK PLATFORM SERVICE",
    "qrCodeUrl": "https://img.vietqr.io/image/TPB-05773216801-compact2.png?amount=1000000&addInfo=ECO261201482A9F1&accountName=ECOLINK%20PLATFORM%20SERVICE",
    "status": "PENDING",
    "reconciliationStatus": "Pending",
    "anomalyType": "None",
    "expiresAt": "2026-12-01T08:30:00Z"
  }
}
```

### 5.4. Tra cứu, Lịch sử & Hủy Đơn Thanh toán
- **`GetOrderForUserAsync` (`GET .../orders/{orderCode}`):** Kiểm tra quyền sở hữu (`!isStaffOrAdmin && order.UserId != currentUserId` $\rightarrow$ `403`, `MSG-ADM-04`), tự động quét quá hạn `SweepOrderExpiryIfNeededAsync` (nếu `Pending` mà `UtcNow > QrExpiresAt` thì chuyển sang `Expired` + `Failed`) và trả `PayInOrderDto`.
- **`GetUserOrdersAsync` (`GET .../orders`):** Phân trang danh sách hóa đơn của chính `currentUserId`, lọc tùy chọn theo `status`.
- **`CancelPendingOrderAsync` (`POST .../orders/{orderCode}/cancel`):** Chỉ chủ sở hữu được hủy; nếu đã `Paid` thì ném `ConflictException("BR-PAY-01", "MSG-PAY-03")`; nếu đang `Pending` chuyển sang `Cancelled` + `Failed`.

### 5.5. Tiếp nhận Webhook VietQR / PayOS & Idempotency (`POST /api/v1/service-payments/webhook`)
`PaymentService.ProcessWebhookInternalAsync` thực hiện tuần tự 4 bước chuẩn ngân hàng:
1. **Chuẩn hóa & Kiểm tra số tiền:** `NormalizeWebhookPayload` hỗ trợ cả payload VietQR phẳng lẫn PayOS v2 (`payload.Data`). Nếu `receivedAmount <= 0` trả `INVALID_PAYLOAD` (`400`, `MSG-PAY-05`).
2. **Xác thực chữ ký (`VerifyWebhookSignature`):**
   - Nếu có `VietQr:WebhookSecret`: chấp nhận `headerSecret` khớp `FixedEquals` (so sánh thời gian hằng số `CryptographicOperations.FixedTimeEquals`), hoặc `HMAC-SHA256` của chuỗi `"{parsedOrderCode}|{receivedAmount:0}|{reference}"` khớp `payload.Signature`.
   - Nếu có `PayOS:ChecksumKey` và `payload.Data != null`: kiểm tra `HMAC-SHA256` của `"amount=...&description=...&orderCode=...&reference=..."`.
   - Nếu sai chữ ký: ghi bản ghi `PaymentWebhookLog` với `ProcessingResult = "InvalidSignature"`, `SignatureValid = false` và trả `400 Bad Request` (`MSG-PAY-05`).
3. **Chống xử lý lặp (`BR-PAY-02`):** Tìm đơn qua `FindMatchingOrderAsync` (theo `parsedOrderCodeRaw` $\rightarrow$ `GatewayOrderCode` $\rightarrow$ Regex `ECO[A-Z0-9]{6,32}` trong `Description` $\rightarrow$ scan 200 đơn gần nhất). Tạo `IdempotencyKey = SHA256($"{gatewaySource}|{refToken}|{resolvedCodeForKey}")`. Nếu đã tồn tại trong `PaymentWebhookLogs` $\rightarrow$ trả ngay `200 OK` (`Status = "ALREADY_PROCESSED"`).
4. **Mở Database Transaction & Phân loại 5 Kịch bản Đối soát:**
   - **Kịch bản 1 — `UnmatchedReference` (Webhook mồ côi):** Không tìm thấy `ServiceOrder` khớp $\rightarrow$ lưu `PaymentWebhookLog` (`MatchedOrderId = null`, `WebhookCode = WH-{yyyyMMdd}-{4hex}`, `AnomalyType = UnmatchedReference`) $\rightarrow$ trả `ANOMALY_FLAGGED`.
   - **Kịch bản 2 — `DuplicateIgnored`:** Đơn đã `Paid` trước đó bởi mã tham chiếu khác $\rightarrow$ lưu `PaymentWebhookLog` (`DuplicateIgnored`) $\rightarrow$ trả `ALREADY_PROCESSED`.
   - **Kịch bản 3 — `LateTransfer`:** Đơn đã `Expired`/`Cancelled` hoặc `utcNow > matchedOrder.QrExpiresAt` $\rightarrow$ đánh dấu `Anomaly`, `ReconciliationStatus.LateTransfer`, lưu `PaymentWebhookLog` (KHÔNG kích hoạt gói).
   - **Kịch bản 4 — `Underpaid`:** `receivedAmount < ExpectedAmountVnd` $\rightarrow$ giữ `OrderStatus` hiện tại, đánh dấu `PaymentStatus = Anomaly`, `ReconciliationStatus.Underpaid`, lưu `PaymentWebhookLog` (KHÔNG kích hoạt gói).
   - **Kịch bản 5 — `Matched` / `Overpaid`:** `receivedAmount >= ExpectedAmountVnd` trong hạn $\rightarrow$ đặt `OrderStatus = Paid`, `PaymentStatus = Success`, `ReconciliationStatus = (isOverpaid ? Overpaid : Matched)`, lưu `PaymentWebhookLog`, gọi `ServicePackageHelpers.ActivateSubscriptionForOrderAsync` (lũy đẳng theo `SourceOrderId`: gói thường cộng dồn từ `MAX(now, expires_at cũ)`, gói PRO luôn bắt đầu tại `utcNow`), commit transaction, gọi `_entitlementService.InvalidateUserEntitlements(userId)` và bắn `IEventBus.PublishAsync(new SystemNotificationDispatchedEvent(..., "PAYMENT_SUCCESS", ...))`.

### 5.6. Giả lập Chuyển khoản (`POST .../simulate-transfer/{orderCode}`)
- `EnsureSimulatorAllowed()` chặn `403` (`MSG-ADM-04`) nếu `VietQr:EnableSimulator == "false"` hoặc môi trường là `Production`.
- Hỗ trợ 5 kịch bản test: `Exact`, `Underpaid`, `Overpaid`, `LateTransfer` (lùi `QrExpiresAt` về `-5` phút và đặt `Expired`), `Unmatched` (xóa mã đơn khỏi payload) rồi đẩy trực tiếp qua `ProcessWebhookInternalAsync(..., trustedInternalCall: true)`.

### 5.7. Kích hoạt & Cache Quyền lợi Thuê bao (`SubscriptionEntitlementService`)
- `GetUserEntitlementsAsync(userId)` đọc cache `IMemoryCache` theo key `"sub_entitlements:{userId:N}"` (TTL **2 phút**). Nếu miss cache, truy vấn `UserSubscriptions` có `Status == Active && StartsAt <= utcNow && ExpiresAt > utcNow`, gộp qua `ServicePackageHelpers.AggregateEntitlements` (chọn `DailyPointMultiplier` và `MapPriorityBoost` lớn nhất, bật boolean `OR` cho `IsAdFree`, `HasEcoPlusBadge`, `HasVerifiedBlueBadge`, `IsFeaturedMapMarker`, suy ra `CurrentTier` = `Pro` / `Premium` / `Basic`).
- `GetBatchEntitlementsAsync(userIds)` đọc cache hàng loạt và chỉ truy vấn 1 câu SQL `WHERE user_id IN (...)` cho các `missingIds`.

### 5.8. Sổ cái Đối soát & Xử lý Bất thường Admin (`AdminReconciliationController` $\rightarrow$ `AdminReconciliationService`)
- **`GetPaymentLedgerAsync` (`GET .../ledger`):** Hợp nhất `ServiceOrders` và `PaymentWebhookLogs` mồ côi (`MatchedOrderId == null && ProcessingResult != "InvalidSignature"`), tính `ReconciliationSummaryDto` (`TotalMatchedRevenueVnd`, `PendingOrdersCount`, `OpenAnomaliesCount`, `TotalDiscrepancyVnd`, `TotalRefundedVnd`), hỗ trợ lọc `ReconciliationStatus`, `AnomalyType`, `OnlyAnomalies`, `Search`, `FromDate`/`ToDate`.
- **`ResolvePaymentAnomalyAsync` (`PATCH .../orders/{orderCode}/resolve`):**
  - Nếu mã bắt đầu bằng `"WH-"` (`ResolveOrphanWebhookAsync`): hỗ trợ `ManualMatchOrder` (khớp webhook mồ côi vào `TargetOrderCode`, kiểm tra đủ tiền `ReceivedAmountVnd >= ExpectedAmountVnd`, cập nhật cả `ServiceOrder` & `PaymentWebhookLog` trong transaction và gọi `ActivateSubscriptionForOrderAsync` + `InvalidateUserEntitlements`), `MarkRefunded`, `CloseAnomaly`.
  - Nếu là mã đơn `"ECO..."`: chặn nếu đã `Resolved`/`Refunded`; hỗ trợ `ApproveAndActivate` (kích hoạt gói + xóa cache), `MarkRefunded`, `MarkExcessRefunded` (chỉ cho đơn `Overpaid`), `CloseAnomaly`.
  - Ghi bắt buộc `AuditLog` (`RESOLVE_PAYMENT_ANOMALY`) và phát `SystemNotificationDispatchedEvent` (`"PAYMENT_RECONCILIATION"`).
- **`ExportReconciliationReportAsync` (`GET .../export`):** Xuất CSV/XLSX qua `TabularReportExportHelper`, che Email & SĐT bằng `PiiMaskingHelper` (`BR-ADM-06`), ghi `AuditLog` (`EXPORT_RECONCILIATION`) và gắn header `X-EcoLink-Message-Code: MSG-ADM-02`.

### 5.9. PayOS Gateway Adapter (`PayOsService`)
- Đọc `PayOS:ClientId`, `PayOS:ApiKey`, `PayOS:ChecksumKey` để khởi tạo `PayOSClient` (PayOS SDK v2.1.0).
- Cung cấp `CreatePaymentLinkAsync` (tạo đơn + fallback VietQR URL), `GetPaymentOrderAsync`, `ProcessWebhookAsync`, `ConfirmWebhookAsync`, và `ExecutePayoutAsync` (chi hộ Napas 24/7 qua `ResolveBankBin` ánh xạ mã ngân hàng `TPB` $\rightarrow$ `970423`, `VCB` $\rightarrow$ `970436`, `MB` $\rightarrow$ `970422`, ... kèm fallback mô phỏng khi tài khoản chưa cấp quyền Payout).

---

## 6. Giao tiếp Liên Module (Inter-Module Communication) & Tổng hợp `BR-*` / `MSG-*`

### 6.1. Bảng Giao tiếp Liên Module

| Chiều | Module / Thành phần | Cơ chế giao tiếp | Dữ liệu trao đổi & Mục đích |
| :--- | :--- | :--- | :--- |
| **M-12 $\rightarrow$ M-05** | `GeoMatchingService` (`M-05`) | DI `ISubscriptionEntitlementService.GetBatchEntitlementsAsync(...)` | Gắn huy hiệu Tích xanh (`HasVerifiedBlueBadge` $\rightarrow$ `HasVerifiedBadge`) và ghim nổi bật bản đồ (`IsFeaturedMapMarker` $\rightarrow$ `IsFeatured`) cho các cơ sở thu gom gói `PRO`. |
| **M-12 $\rightarrow$ M-15** | `AdminAnalyticsService` (`M-15`) | DI `IPaymentService` + truy vấn bảng `service_orders` | Tính KPI doanh thu VietQR (`VietQrServiceRevenueVnd`) và xuất báo cáo `vietqr_revenues` / `cashflow`. |
| **M-12 $\rightarrow$ M-15** | `AuditLogService`, `AuditLogImmutabilityInterceptor`, `PiiMaskingHelper`, `TabularReportExportHelper` (`M-15`) | DI `IAuditLogService` + Static Helpers + EF Interceptor | Ghi Audit Log cho mọi thao tác tạo/sửa/tắt gói (`A-10`), đối soát thủ công & xuất báo cáo (`A-11`); khóa bất biến bằng chứng gốc `PaymentWebhookLog` (`BR-ADM-05`); che PII khi xuất bảng kê (`BR-ADM-06`). |
| **M-12 $\rightarrow$ M-15** | `InMemoryChannelEventBus` $\rightarrow$ `EventBackgroundWorker` $\rightarrow$ `NotificationService` (`M-15`) | `IEventBus.PublishAsync(SystemNotificationDispatchedEvent)` | Gửi thông báo thanh toán thành công (`"PAYMENT_SUCCESS"`) và kết quả đối soát (`"PAYMENT_RECONCILIATION"`) bền vững + realtime SignalR `/hubs/notifications`. |
| **M-02 & M-11 $\rightarrow$ M-12** | `RecyclerProfiles` (`M-02`), `Users.WarningCount` (`M-15`), `Reviews` (`M-11`) | Truy vấn DB trong `ServicePackageHelpers.EvaluateProEligibilityAsync` | Thẩm định 4 tiêu chí gói PRO: trạng thái KYB `Verified`, `WarningCount <= 5`, `TotalReviews >= 50` và `AverageRating >= 4.0`. |

### 6.2. Tổng hợp Quy tắc Nghiệp vụ & Mã Thông điệp (`BR-*`, `MSG-*`)

| Mã Code | Ý nghĩa & Vị trí thực thi trong mã nguồn |
| :--- | :--- |
| **`BR-PAY-01`** | Tạo mã đơn `ECO...`, TTL **15 phút**, chặn mua gói miễn phí `BASIC`, ép đối chiếu giá niêm yết chống giả mạo từ client (`PaymentService.CreatePayInOrderAsync`), khóa `simulate-transfer` trên Production. |
| **`BR-PAY-02`** | Xác thực chữ ký Webhook (`X-VietQr-Webhook-Secret` / `HMAC-SHA256`) và chống xử lý lặp bằng `IdempotencyKey` `SHA-256` trên bảng `payment_webhook_logs` + lũy đẳng theo `SourceOrderId` khi kích hoạt `UserSubscription`. |
| **`BR-PAY-03`** | Phân quyền gói theo vai trò (`Citizen` vs `Recycler`), kiểm tra 4 tiêu chí PRO (`KYB`, `WarningCount <= 5`, `TotalReviews >= 50 && AverageRating >= 4.0`, không cộng dồn trước hạn) và phân loại 5 kịch bản bất thường Webhook (`UnmatchedReference`, `LateTransfer`, `Underpaid`, `Overpaid`, `DuplicateIgnored`). |
| **`BR-PAY-04`** | Kích hoạt quyền lợi gói: gói gia hạn (`PREMIUM`) cộng dồn từ `MAX(utcNow, expiresAt cũ)`; gói `PRO` kích hoạt ngay tại `utcNow`; chặn mua gói thấp hơn khi đang dùng gói cao hơn; xóa cache `sub_entitlements:{userId:N}` ngay lập tức. |
| **`BR-PAY-05`** | Bảo vệ danh mục: giữ nguyên cấu hình giá `0đ`/`0 ngày` của gói mặc định `BASIC`, cấm tắt gói `BASIC`, cấm đổi `PackageCode` khi đã có đơn hàng, và bảo toàn giá/đặc quyền cũ (`Snapshot` Grandfathering) cho thuê bao đang chạy. |
| **`BR-PAY-06`** | Đối soát dòng tiền Admin (`A-11`): hỗ trợ 5 hành động đối soát (`ApproveAndActivate`, `ManualMatchOrder`, `MarkRefunded`, `MarkExcessRefunded`, `CloseAnomaly`) kèm biên bản lý do $\ge 10$ ký tự. |
| **`BR-ADM-05`, `BR-ADM-06`** | Khóa bất biến `PaymentWebhookLog` (9 trường bằng chứng gốc) & ghi `AuditLog` (`BR-ADM-05`); che PII Email/SĐT khi xuất báo cáo đối soát (`BR-ADM-06`). |
| **`MSG-*`** | `MSG-PAY-01` (Tạo đơn VietQR thành công), `MSG-PAY-02` (Xác nhận thanh toán/Webhook thành công), `MSG-PAY-03` (Hủy đơn / Lỗi số tiền / Gói miễn phí / Hạ cấp), `MSG-PAY-04` (Gói ngừng mở bán), `MSG-PAY-05` (400 chữ ký Webhook không hợp lệ), `MSG-PAY-06` (Không đủ 4 tiêu chí PRO), `MSG-PAY-07` (Admin tạo/sửa/đổi trạng thái gói thành công), `MSG-PAY-08` (Đối soát giao dịch thành công / Conflict đã đối soát), `MSG-ADM-02`, `MSG-ADM-04`, `MSG-GEN-01`. |
