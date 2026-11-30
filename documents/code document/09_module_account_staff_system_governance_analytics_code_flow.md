# TÀI LIỆU LUỒNG CODE MODULE M-15: QUẢN TRỊ TÀI KHOẢN, NHÂN SỰ RBAC, CHÍNH SÁCH, THÔNG BÁO & THỐNG KÊ

**Mã Module:** `M-15` (`FE-17..18`: `S-06`, `S-07`, `S-11`, `A-01..A-04`, `SU-04`, `EI-07`, Policies `/terms`)  
**Vai trò tham gia (RBAC):**
- `Admin` (`[Authorize(Roles = "Admin")]`): `AdminAnalyticsController`, `AdminStaffController`, `StaffAttendanceController.GetAllStaffAttendance`, `PlatformPoliciesController` (`POST`, `PUT`, `PATCH`, `DELETE`).
- `Staff` có `[HasPermission(StaffPermissions.ManageAccounts)]` (hoặc `Admin` được bypass mặc định theo `BR-ADM-02`): `StaffAccountsController`.
- `Staff, Admin`: `StaffAttendanceController` (`check-in`, `check-out`, `me`), `PlatformPoliciesController` (`GET /api/v1/admin/policies`).
- `Authenticated` (`[Authorize]`): `NotificationsController`, `NotificationHub` (`/hubs/notifications`).
- `Public` (`[AllowAnonymous]`): `GET /api/v1/policies`.

---

## 1. Bản đồ Thành phần Mã nguồn & Kiến trúc Class / Dependency Injection

### 1.1. Danh mục Tệp Mã nguồn theo Clean Architecture 4 Tầng

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) | Lifetime DI (`Program.cs` / `DependencyInjection.cs`) |
| :--- | :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `AdminAnalyticsController`, `AdminStaffController`, `StaffAccountsController`, `StaffAttendanceController`, `NotificationsController`, `PlatformPoliciesController` | `Ecolink.WebApi/Controllers/*` | Transient (Controllers) |
| **`Ecolink.WebApi`** | `NotificationHub`, `SignalRNotificationNotifier` | `Ecolink.WebApi/Hubs/NotificationHub.cs` | Hub / `Scoped` (`INotificationRealtimeNotifier`) |
| **`Ecolink.WebApi`** | `HasPermissionAttribute`, `PermissionRequirement`, `UserAuthSnapshotLoader`, `AccountStatusGuardMiddleware`, `PermissionAuthorizationHandler` | `Ecolink.WebApi/Security/PermissionAuthorization.cs` | Middleware / `Scoped` (`IAuthorizationHandler`) |
| **`Ecolink.WebApi`** | `EventBackgroundWorker` | `Ecolink.WebApi/Services/EventBackgroundWorker.cs` | `HostedService` (`BackgroundService`) |
| **`Ecolink.Application`** | `IAuthStateCacheInvalidator`, `IAuditLogService`, `IAccountGovernanceService`, `IStaffManagementService`, `IStaffAttendanceService`, `IAdminAnalyticsService`, `INotificationService`, `INotificationRealtimeNotifier`, `IPlatformPolicyService` | `Ecolink.Application/Interfaces/IGovernanceServices.cs`, `IPlatformPolicyService.cs` | Interface Contracts |
| **`Ecolink.Application`** | `SystemNotificationDispatchedEvent`, `IEventBus`, `BaseIntegrationEvent` | `Ecolink.Application/Events/SystemNotificationEvents.cs`, `Common/EventBusContracts.cs` | Event Contracts |
| **`Ecolink.Application`** | `GovernanceDtos` (`ExecutiveKpi*`, `AnalyticsChartsDto`, `ReportExport*`, `AuditLog*`, `ManagedAccount*`, `StaffAccount*`, `StaffAttendance*`, `Notification*`), `PlatformPolicyDtos` | `Ecolink.Application/Dtos/GovernanceDtos.cs`, `PlatformPolicyDtos.cs` | DTOs |
| **`Ecolink.Application`** | `LockOrUnlockAccountValidator`, `DeactivateAccountValidator`, `CreateStaffAccountValidator`, `UpdateStaffAccountValidator`, `UpdateStaffStatusValidator`, `UpdateStaffPermissionsValidator`, `StaffCheckInValidator`, `StaffCheckOutValidator` | `Ecolink.Application/Validators/GovernanceValidators.cs` | `Scoped` (`AddValidatorsFromAssembly`) |
| **`Ecolink.Infrastructure`** | `AccountGovernanceService`, `StaffManagementService`, `StaffAttendanceService`, `AdminAnalyticsService`, `AuditLogService`, `NotificationService`, `PlatformPolicyService` | `Ecolink.Infrastructure/Services/*` | `Scoped` |
| **`Ecolink.Infrastructure`** | `MemoryAuthStateCacheInvalidator`, `InMemoryChannelEventBus` | `Ecolink.Infrastructure/Services/AuditLogService.cs`, `Messaging/InMemoryChannelEventBus.cs` | `Singleton` |
| **`Ecolink.Infrastructure`** | `PiiMaskingHelper`, `TabularReportExportHelper` | `Ecolink.Infrastructure/Services/AuditLogService.cs`, `TabularReportExportHelper.cs` | Static helpers |
| **`Ecolink.Infrastructure`** | `AuditableEntityInterceptor` (`Scoped`), `AuditLogImmutabilityInterceptor` (`Singleton`) | `Ecolink.Infrastructure/Data/Interceptors/*` | EF Core `SaveChangesInterceptor` |
| **`Ecolink.Domain`** | `AuditLog`, `AccountModerationLog`, `StaffAttendance`, `PlatformPolicySection`, `Notification`, `StaffProfile`, `StaffPermissionAssignment`, `StaffPermissions` | `Ecolink.Domain/Entities/*`, `Constants/StaffPermissions.cs` | Entities & Constants |

### 1.2. Kiến trúc Class & Biểu đồ Dependency Injection

```mermaid
flowchart LR
    subgraph WebApi["Ecolink.WebApi"]
        AAC["AdminAnalyticsController"]
        ASC["AdminStaffController"]
        SAC["StaffAccountsController"]
        SAT["StaffAttendanceController"]
        NTC["NotificationsController"]
        PPC["PlatformPoliciesController"]
        Guard["AccountStatusGuardMiddleware"]
        PermH["PermissionAuthorizationHandler"]
        Worker["EventBackgroundWorker"]
        NHub["NotificationHub & SignalRNotificationNotifier"]
    end

    subgraph Infrastructure["Ecolink.Infrastructure"]
        AAS["AdminAnalyticsService"]
        SMS["StaffManagementService"]
        AGS["AccountGovernanceService"]
        SAS["StaffAttendanceService"]
        ALS["AuditLogService"]
        NFS["NotificationService"]
        PPS["PlatformPolicyService"]
        CacheInv["MemoryAuthStateCacheInvalidator (Singleton)"]
        Bus["InMemoryChannelEventBus (Singleton)"]
        Db["ApplicationDbContext (+ Interceptors)"]
    end

    AAC --> AAS & ALS
    ASC --> SMS
    SAC --> AGS
    SAT --> SAS
    NTC --> NFS
    PPC --> PPS

    Guard & PermH --> Db
    Worker --> Bus
    Worker --> NFS
    NFS --> NHub

    AGS --> Db & ALS & CacheInv & IEmailService
    SMS --> Db & ALS & CacheInv
    SAS --> Db & ALS
    AAS --> Db & IPaymentService & ALS & IHttpClientFactory
    PPS --> Db & ALS
    ALS --> Db & ICurrentUserService
```

### 1.3. Chi tiết Constructor Dependencies & Trách nhiệm Từng Lớp

| Lớp | Tham số Constructor | Trách nhiệm chính |
| :--- | :--- | :--- |
| **`AccountGovernanceService`** | `ApplicationDbContext dbContext`, `IAuditLogService auditLogService`, `IAuthStateCacheInvalidator authCacheInvalidator`, `IEmailService emailService`, `ILogger<AccountGovernanceService> logger` | Tra cứu/kiểm duyệt tài khoản Citizen & Recycler (`S-06`, `S-07`), khóa/mở khóa/vô hiệu hóa mềm (`BR-ADM-03`, `BR-ADM-04`), thu hồi `RefreshTokens`, đặt Recycler về `Offline`, xóa Auth Cache, ghi `AccountModerationLog` + `AuditLog`, gửi email best-effort (`BR-NTF-06`). |
| **`StaffManagementService`** | `ApplicationDbContext dbContext`, `IAuditLogService auditLogService`, `IAuthStateCacheInvalidator authCacheInvalidator`, `ILogger<StaffManagementService> logger` | Tạo nhân viên mới (`NV-xxx`, BCrypt), cập nhật hồ sơ/cấp lại mật khẩu tạm, đổi trạng thái nhân sự (`Active`/`Suspended`/`Deactivated`), đồng bộ ma trận quyền `StaffPermissionAssignment`, xóa Auth Cache ngay lập tức và ghi `AuditLog`. |
| **`StaffAttendanceService`** | `ApplicationDbContext dbContext`, `IAuditLogService auditLogService` | Chấm công đầu ca/cuối ca theo múi giờ `UTC+7` (`DateOnly`), tính chuỗi 7 ngày thưởng điểm chuyên cần tách biệt hoàn toàn với ví Citizen (`BR-GAM-08`, `BR-GAM-09`), đếm số tác vụ từ `AuditLogs` trong ca, báo cáo chuyên cần toàn đội ngũ cho Admin. |
| **`AdminAnalyticsService`** | `ApplicationDbContext dbContext`, `IPaymentService paymentService`, `IAuditLogService auditLogService`, `IHttpClientFactory httpClientFactory`, `IConfiguration configuration`, `ILogger<AdminAnalyticsService> logger` | Tổng hợp KPI điều hành (`A-01`), dữ liệu biểu đồ, gọi AI Service `/api/stats` (timeout 2s, fallback nội bộ), trích xuất báo cáo CSV/XLSX ẩn danh PII (`PiiMaskingHelper`, `TabularReportExportHelper`, `BR-ADM-06`) kèm ghi `EXPORT_REPORT` vào `AuditLogs`. |
| **`AuditLogService`** | `ApplicationDbContext dbContext`, `ICurrentUserService currentUserService` | Ghi nhận sự kiện kiểm toán bất biến (`Append-Only`) kèm `IpAddress`, `UserAgent`, `OldValues`/`NewValues` JSONB và cung cấp truy vấn phân trang/lọc cho Admin. |
| **`NotificationService`** | `ApplicationDbContext db`, `ILogger<NotificationService> logger`, `INotificationRealtimeNotifier? realtimeNotifier = null` | Che PII (`MaskSensitivePii`) trước khi lưu vào bảng `notifications`, đồng bộ `UnreadCount`, kiểm tra quyền sở hữu khi đánh dấu đã đọc (`BR-NTF-01`) và đẩy realtime qua `SignalRNotificationNotifier`. |
| **`PlatformPolicyService`** | `ApplicationDbContext db`, `IAuditLogService? auditLogService = null` | Tự khởi tạo bảng & seed 5 mục mặc định (`TERM-01..03`, `ENV-01`, `PRIV-01`), CRUD điều khoản theo nhóm `TERMS`/`ENVIRONMENT`/`PRIVACY`, chặn xóa/tắt mục `ACTIVE` cuối cùng (`BR-POL-03`) và ghi `AuditLog`. |
| **`PermissionAuthorizationHandler`** | `ApplicationDbContext dbContext`, `IMemoryCache cache` | Đọc `CachedUserAuthSnapshot` (TTL 5 phút qua `UserAuthSnapshotLoader`), bypass toàn quyền cho `Admin`, kiểm tra `StaffStatus == "ACTIVE"` và quyền tương ứng cho `Staff`. |
| **`EventBackgroundWorker`** | `InMemoryChannelEventBus eventBus`, `IServiceScopeFactory scopeFactory`, `ILogger<EventBackgroundWorker> logger` | Đọc `SystemNotificationDispatchedEvent` từ `Channel`, chống trùng lặp bằng `TryMarkProcessed(EventId)`, mở `IServiceScope` mới gọi `INotificationService.CreateAndPushAsync(...)` với cô lập ngoại lệ. |

---

## 2. Bảng Ánh xạ Toàn bộ API Endpoints ↔ Controller ↔ Service ↔ Kết quả Trả về

### 2.1. Giám sát Điều hành, Xuất Báo cáo & Nhật ký Kiểm toán (`AdminAnalyticsController` — `api/v1/admin`, `[Authorize(Roles = "Admin")]`)

| HTTP & Route | Chữ ký Hàm Controller | Chữ ký Hàm Service | HTTP Status & Kết quả (`MessageCode`) |
| :--- | :--- | :--- | :--- |
| `GET /api/v1/admin/analytics/kpi-summary` | `GetExecutiveKpiSummary([FromQuery] ExecutiveKpiQueryRequest query, CancellationToken ct)` | `IAdminAnalyticsService.GetExecutiveKpiSummaryAsync(query, ct)` $\rightarrow$ `Task<ExecutiveKpiSummaryDto>` | `200 OK`: `ApiResponse<ExecutiveKpiSummaryDto>` (`MSG-GEN-01`) |
| `GET /api/v1/admin/analytics/charts?months=6` | `GetAnalyticsCharts([FromQuery] int months = 6, CancellationToken ct = default)` | `IAdminAnalyticsService.GetAnalyticsChartsAsync(months, ct)` $\rightarrow$ `Task<AnalyticsChartsDto>` | `200 OK`: `ApiResponse<AnalyticsChartsDto>` (`MSG-GEN-01`) |
| `GET /api/v1/admin/reports/export` | `ExportSystemReport([FromQuery] ReportExportQueryRequest query, CancellationToken ct)` | `IAdminAnalyticsService.ExportSystemReportAsync(adminUserId, query, ct)` $\rightarrow$ `Task<ExportedReportFileResult>` | `200 OK`: `File(Content, ContentType, FileName)` + Headers `X-EcoLink-Message-Code: MSG-ADM-02`, `X-EcoLink-Row-Count` |
| `GET /api/v1/admin/audit-logs` | `GetSystemAuditLogs([FromQuery] AuditLogFilterRequest filter, CancellationToken ct)` | `IAuditLogService.GetAuditLogsAsync(filter, ct)` $\rightarrow$ `Task<PagedResult<AuditLogItemDto>>` | `200 OK`: `ApiResponse<PagedResult<AuditLogItemDto>>` (`MSG-GEN-01`) |

### 2.2. Kiểm duyệt Tài khoản Người dân & Recycler (`StaffAccountsController` — `api/v1/staff/accounts`, `[HasPermission("MANAGE_ACCOUNTS")]`)

| HTTP & Route | Chữ ký Hàm Controller | Chữ ký Hàm Service | HTTP Status & Kết quả (`MessageCode`) |
| :--- | :--- | :--- | :--- |
| `GET /api/v1/staff/accounts` | `GetAccounts([FromQuery] AccountGovernanceFilterRequest filter, CancellationToken ct)` | `IAccountGovernanceService.GetAccountsAsync(filter, ct)` $\rightarrow$ `Task<PagedResult<ManagedAccountSummaryDto>>` | `200 OK`: `ApiResponse<PagedResult<ManagedAccountSummaryDto>>` (`MSG-GEN-01`) |
| `GET /api/v1/staff/accounts/{userId:guid}` | `GetAccountDetail(Guid userId, CancellationToken ct)` | `IAccountGovernanceService.GetAccountDetailAsync(userId, ct)` $\rightarrow$ `Task<ManagedAccountDetailDto>` | `200 OK`: `ApiResponse<ManagedAccountDetailDto>` (`MSG-GEN-01`) |
| `PATCH /api/v1/staff/accounts/{userId:guid}/lock` | `LockOrUnlockAccount(Guid userId, [FromBody] LockOrUnlockAccountRequest request, CancellationToken ct)` | `IAccountGovernanceService.LockOrUnlockAccountAsync(actorId, userId, request, ct)` $\rightarrow$ `Task<ManagedAccountSummaryDto>` | `200 OK`: `ApiResponse<ManagedAccountSummaryDto>` (`MSG-ADM-03`) |
| `DELETE /api/v1/staff/accounts/{userId:guid}` | `DeactivateAccount(Guid userId, [FromBody] DeactivateAccountRequest request, CancellationToken ct)` | `IAccountGovernanceService.DeactivateAccountAsync(actorId, userId, request, ct)` $\rightarrow$ `Task<ManagedAccountSummaryDto>` | `200 OK`: `ApiResponse<ManagedAccountSummaryDto>` (`MSG-ADM-03`) |

### 2.3. Quản lý Nhân sự & Phân quyền RBAC (`AdminStaffController` — `api/v1/admin`, `[Authorize(Roles = "Admin")]`)

| HTTP & Route | Chữ ký Hàm Controller | Chữ ký Hàm Service | HTTP Status & Kết quả (`MessageCode`) |
| :--- | :--- | :--- | :--- |
| `GET /api/v1/admin/staff` | `GetStaffAccounts([FromQuery] StaffAccountFilterRequest filter, CancellationToken ct)` | `IStaffManagementService.GetStaffAccountsAsync(filter, ct)` $\rightarrow$ `Task<IReadOnlyList<StaffAccountDto>>` | `200 OK`: `ApiResponse<IReadOnlyList<StaffAccountDto>>` (`MSG-GEN-01`) |
| `POST /api/v1/admin/staff` | `CreateStaffAccount([FromBody] CreateStaffAccountRequest request, CancellationToken ct)` | `IStaffManagementService.CreateStaffAccountAsync(adminId, request, ct)` $\rightarrow$ `Task<StaffAccountDto>` | `201 Created`: `ApiResponse<StaffAccountDto>` (`MSG-GEN-01`) |
| `PUT /api/v1/admin/staff/{staffId:guid}` | `UpdateStaffAccount(Guid staffId, [FromBody] UpdateStaffAccountRequest request, CancellationToken ct)` | `IStaffManagementService.UpdateStaffAccountAsync(adminId, staffId, request, ct)` $\rightarrow$ `Task<StaffAccountDto>` | `200 OK`: `ApiResponse<StaffAccountDto>` (`MSG-GEN-01`) |
| `PATCH /api/v1/admin/staff/{staffId:guid}/status` | `UpdateStaffStatus(Guid staffId, [FromBody] UpdateStaffStatusRequest request, CancellationToken ct)` | `IStaffManagementService.UpdateStaffStatusAsync(adminId, staffId, request, ct)` $\rightarrow$ `Task<StaffAccountDto>` | `200 OK`: `ApiResponse<StaffAccountDto>` (`MSG-ADM-03`) |
| `GET /api/v1/admin/permissions/catalog` | `GetPermissionCatalog()` | `IStaffManagementService.GetPermissionCatalog()` $\rightarrow$ `IReadOnlyList<PermissionCatalogItemDto>` | `200 OK`: `ApiResponse<IReadOnlyList<PermissionCatalogItemDto>>` (`MSG-GEN-01`) |
| `GET /api/v1/admin/staff/{staffId:guid}/permissions` | `GetStaffPermissions(Guid staffId, CancellationToken ct)` | `IStaffManagementService.GetStaffPermissionsAsync(staffId, ct)` $\rightarrow$ `Task<StaffPermissionsDetailDto>` | `200 OK`: `ApiResponse<StaffPermissionsDetailDto>` (`MSG-GEN-01`) |
| `PUT /api/v1/admin/staff/{staffId:guid}/permissions` | `UpdateStaffPermissions(Guid staffId, [FromBody] UpdateStaffPermissionsRequest request, CancellationToken ct)` | `IStaffManagementService.UpdateStaffPermissionsAsync(adminId, staffId, request, ct)` $\rightarrow$ `Task<StaffAccountDto>` | `200 OK`: `ApiResponse<StaffAccountDto>` (`MSG-ADM-01`) |

### 2.4. Chấm công Ca trực (`StaffAttendanceController`)

| HTTP & Route | Quyền | Chữ ký Hàm Controller | Chữ ký Hàm Service | HTTP Status & Kết quả |
| :--- | :--- | :--- | :--- | :--- |
| `POST /api/v1/staff/attendance/check-in` | `Staff, Admin` | `CheckInShift([FromBody] StaffCheckInRequest? request, CancellationToken ct)` | `IStaffAttendanceService.CheckInAsync(staffId, payload, ct)` $\rightarrow$ `Task<StaffAttendanceStatusDto>` | `201 Created`: `ApiResponse<StaffAttendanceStatusDto>` (`MSG-GEN-01`) |
| `POST /api/v1/staff/attendance/check-out` | `Staff, Admin` | `CheckOutShift([FromBody] StaffCheckOutRequest? request, CancellationToken ct)` | `IStaffAttendanceService.CheckOutAsync(staffId, payload, ct)` $\rightarrow$ `Task<StaffAttendanceStatusDto>` | `200 OK`: `ApiResponse<StaffAttendanceStatusDto>` (`MSG-GEN-01`) |
| `GET /api/v1/staff/attendance/me` | `Staff, Admin` | `GetMyAttendanceLogs([FromQuery] int? month, [FromQuery] int? year, CancellationToken ct)` | `IStaffAttendanceService.GetMyAttendanceAsync(staffId, month, year, ct)` $\rightarrow$ `Task<StaffAttendanceStatusDto>` | `200 OK`: `ApiResponse<StaffAttendanceStatusDto>` (`MSG-GEN-01`) |
| `GET /api/v1/admin/staff/attendance` | `Admin` | `GetAllStaffAttendance([FromQuery] AdminStaffAttendanceFilterRequest filter, CancellationToken ct)` | `IStaffAttendanceService.GetAllStaffAttendanceAsync(filter, ct)` $\rightarrow$ `Task<PagedResult<AdminStaffAttendanceItemDto>>` | `200 OK`: `ApiResponse<PagedResult<AdminStaffAttendanceItemDto>>` (`MSG-GEN-01`) |

### 2.5. Thông báo Hệ thống & Chính sách Nền tảng (`NotificationsController`, `NotificationHub`, `PlatformPoliciesController`)

| HTTP / Hub & Route | Quyền | Chữ ký Hàm Controller / Hub | Chữ ký Hàm Service | HTTP Status & Kết quả |
| :--- | :--- | :--- | :--- | :--- |
| `GET /api/v1/notifications` | `[Authorize]` | `GetMyNotifications([FromQuery] NotificationFilterRequest filter, CancellationToken ct)` | `INotificationService.GetMyNotificationsAsync(userId, filter, ct)` $\rightarrow$ `Task<NotificationListResponseDto>` | `200 OK`: `ApiResponse<NotificationListResponseDto>` (`MSG-NTF-LIST-OK`) |
| `PATCH /api/v1/notifications/{notificationId}/read` | `[Authorize]` | `MarkNotificationRead(Guid notificationId, CancellationToken ct)` | `INotificationService.MarkAsReadAsync(userId, notificationId, ct)` $\rightarrow$ `Task<MarkNotificationReadResultDto>` | `200 OK`: `ApiResponse<MarkNotificationReadResultDto>` (`MSG-NTF-READ-OK`) |
| `PUT /api/v1/notifications/read-all` | `[Authorize]` | `MarkAllNotificationsRead(CancellationToken ct)` | `INotificationService.MarkAllAsReadAsync(userId, ct)` $\rightarrow$ `Task<MarkAllNotificationsReadResultDto>` | `200 OK`: `ApiResponse<MarkAllNotificationsReadResultDto>` (`MSG-NTF-READ-ALL-OK`) |
| `WS /hubs/notifications` | `[Authorize]` | `OnConnectedAsync()`, `Ping()` | Thêm connection vào group `user:{userId:D}`; nhận `"ReceiveNotification"` & `"UnreadCountUpdated"` | WebSocket SignalR |
| `GET /api/v1/policies` | `[AllowAnonymous]` | `GetPublicPolicies([FromQuery] string? category, CancellationToken ct)` | `IPlatformPolicyService.GetPublicPoliciesAsync(category, ct)` | `200 OK` (`MSG-POL-LIST-OK`) |
| `GET /api/v1/admin/policies` | `Admin, Staff` | `GetAdminPolicies([FromQuery] string? category, string? status, string? search, CancellationToken ct)` | `IPlatformPolicyService.GetAdminPoliciesAsync(category, status, search, ct)` | `200 OK` (`MSG-POL-LIST-OK`) |
| `POST /api/v1/admin/policies` | `Admin` | `CreatePolicy([FromBody] SavePlatformPolicyRequest request, CancellationToken ct)` | `IPlatformPolicyService.CreatePolicyAsync(adminId, request, ct)` | `201 Created` (`MSG-POL-CREATED`) |
| `PUT /api/v1/admin/policies/{id}` | `Admin` | `UpdatePolicy(Guid id, [FromBody] SavePlatformPolicyRequest request, CancellationToken ct)` | `IPlatformPolicyService.UpdatePolicyAsync(adminId, id, request, ct)` | `200 OK` (`MSG-POL-UPDATED`) |
| `PATCH /api/v1/admin/policies/{id}/status` | `Admin` | `SetPolicyStatus(Guid id, [FromBody] SetPlatformPolicyStatusRequest request, CancellationToken ct)` | `IPlatformPolicyService.SetPolicyStatusAsync(adminId, id, request.Status, ct)` | `200 OK` (`MSG-POL-STATUS-UPDATED`) |
| `DELETE /api/v1/admin/policies/{id}` | `Admin` | `DeletePolicy(Guid id, CancellationToken ct)` | `IPlatformPolicyService.DeletePolicyAsync(adminId, id, ct)` | `200 OK` (`MSG-POL-DELETED`) |

---

## 3. Cấu trúc Dữ liệu: Request DTOs, FluentValidation, Domain Entities & Response DTOs

### 3.1. Request DTOs & Luật FluentValidation (`GovernanceValidators.cs`)

| Request DTO | Thuộc tính | Validator & Luật kiểm tra (`RuleFor`) |
| :--- | :--- | :--- |
| **`LockOrUnlockAccountRequest`** | `bool IsLocked`, `string Reason`, `bool IncrementWarning = true`, `Guid? RelatedComplaintId` | `LockOrUnlockAccountValidator`: `Reason` `NotEmpty()`, `MinimumLength(10)`, `MaximumLength(500)`. |
| **`DeactivateAccountRequest`** | `string Reason` | `DeactivateAccountValidator`: `Reason` `NotEmpty()`, `MinimumLength(10)`, `MaximumLength(500)`. |
| **`CreateStaffAccountRequest`** | `FullName`, `Email`, `Username?`, `PhoneNumber?`, `InitialPassword?`, `StaffCode?`, `Department?`, `Position?`, `List<string>? InitialPermissions` | `CreateStaffAccountValidator`: `FullName` 3..100 ký tự; `Email` `EmailAddress()` max 255; `Username` max 50; `InitialPassword` min 8; `InitialPermissions` mọi phần tử qua `StaffPermissions.IsValid`. |
| **`UpdateStaffAccountRequest`** | `FullName`, `PhoneNumber?`, `Department?`, `Position?`, `ResetTemporaryPassword?` | `UpdateStaffAccountValidator`: `FullName` 3..100 ký tự; `ResetTemporaryPassword` min 8 nếu có. |
| **`UpdateStaffStatusRequest`** | `string Status = "Suspended"`, `string Reason` | `UpdateStaffStatusValidator`: `Status` thuộc `["Active", "Suspended", "Deactivated"]`; `Reason` `NotEmpty()`, 10..500 ký tự. |
| **`UpdateStaffPermissionsRequest`** | `List<string> Permissions`, `string? Reason` | `UpdateStaffPermissionsValidator`: `Permissions` `CascadeMode.Stop`, `NotNull()`, mọi phần tử hợp lệ qua `StaffPermissions.IsValid`; `Reason` max 500. |
| **`StaffCheckInRequest` / `StaffCheckOutRequest`** | `string? ShiftNote` | `StaffCheckInValidator` & `StaffCheckOutValidator`: `ShiftNote` `MaximumLength(500)` nếu có. |
| **`SavePlatformPolicyRequest`** | `Code?`, `Category = "TERMS"`, `Title`, `Content`, `DisplayOrder = 1`, `Status = "ACTIVE"` | Kiểm tra trong `PlatformPolicyService.ValidateSaveRequest`: `Title` 1..200 ký tự, `Content` bắt buộc, `DisplayOrder >= 1`, `Category` $\in \{\text{TERMS, ENVIRONMENT, PRIVACY}\}$, `Status` $\in \{\text{ACTIVE, DRAFT, INACTIVE}\}$, `Code` max 40. |

### 3.2. Domain Entities & Bảng PostgreSQL (`ApplicationDbContext`)

| Entity & Bảng DB | Thuộc tính chính & Kiểu | Ràng buộc / Index / Bảo vệ |
| :--- | :--- | :--- |
| **`AuditLog`** (`audit_logs`) | `Id (Guid PK)`, `ActorUserId (Guid? FK -> users, SetNull)`, `ActorEmail (max 255)`, `ActorRole (max 30)`, `Action (max 100)`, `EntityType (max 100)`, `EntityId (max 100)`, `OldValues (jsonb)`, `NewValues (jsonb)`, `Reason (max 500)`, `IpAddress (max 45)`, `UserAgent (max 512)`, `CreatedAt` | Không kế thừa `BaseAuditableEntity`. `AuditLogImmutabilityInterceptor` chặn mọi `Modified`/`Deleted` (`BR-ADM-05`). Indexes: `idx_audit_logs_created_at`, `idx_audit_logs_actor_action`, `idx_audit_logs_entity`. |
| **`AccountModerationLog`** (`account_moderation_logs`) | `Id (Guid PK)`, `TargetUserId (Guid FK -> users, Restrict)`, `PerformedBy (Guid FK -> users, Restrict)`, `ActionType (max 30)`, `PreviousStatus (max 30)`, `NewStatus (max 30)`, `Reason (max 500)`, `RelatedComplaintId (Guid?)`, `RevokedTokensCount (int)`, `CreatedAt` | Index: `idx_account_moderation_logs_target_created_at`. |
| **`StaffProfile`** (`staff_profiles`) | `UserId (Guid PK = FK -> users, Cascade)`, `StaffCode (max 30 unique)`, `Department (max 100)`, `Position (max 100)`, `Status (max 20 default "ACTIVE")` + các trường `BaseAuditableEntity` | Bỏ `Id` kế thừa từ `BaseEntity`; Global QueryFilter `!IsDeleted`. |
| **`StaffPermissionAssignment`** (`staff_permission_assignments`) | `Id (Guid PK)`, `StaffId (Guid FK -> staff_profiles, Cascade)`, `PermissionCode (max 50)`, `GrantedBy (Guid)`, `GrantedAt` | Unique composite index `uq_staff_permission_assignments_staff_perm (staff_id, permission_code)`. |
| **`StaffAttendance`** (`staff_attendances`) | `Id (Guid PK)`, `StaffId (Guid FK -> staff_profiles, Cascade)`, `WorkDate (DateOnly / date)`, `CheckInAt`, `CheckOutAt`, `WorkedMinutes`, `StreakDay`, `WorkPointsEarned`, `TasksCompletedSnapshot`, `ShiftNote (max 500)` + `BaseAuditableEntity` | Unique composite index `uq_staff_attendances_staff_work_date (staff_id, work_date)`. Global QueryFilter `!IsDeleted`. |
| **`Notification`** (`notifications`) | `Id (Guid PK, col notification_id)`, `UserId (Guid FK -> users, Cascade)`, `Title (max 200)`, `Message`, `NotificationType (max 50)`, `ReferenceType (max 50)`, `ReferenceId (Guid?)`, `IsRead (bool)`, `ReadAt`, `CreatedAt` | Index: `ix_notifications_user_read_created (user_id, is_read, created_at)`. |
| **`PlatformPolicySection`** (`platform_policy_sections`) | `Id (Guid PK)`, `Code (max 40 unique)`, `Category (max 30)`, `Title (max 200)`, `Content (text)`, `DisplayOrder (int)`, `Status (max 20)`, `UpdatedByAdminId (Guid?)`, `CreatedAt`, `UpdatedAt` | Indexes: `ux_platform_policy_sections_code`, `ix_platform_policy_sections_status_order`. |

### 3.3. Output DTOs chính (`GovernanceDtos.cs`, `PlatformPolicyDtos.cs`)
- **KPI & Charts (`A-01`):** `ExecutiveKpiSummaryDto` (chứa `AiBenchmarkSummaryDto` và `OperationalBacklogDto`), `AnalyticsChartsDto` (`MonthlyHandoverTrendItemDto[]`, `WasteCategoryBreakdownItemDto[]`, `AiQualityGroupItemDto[]`), `ExportedReportFileResult`, `AuditLogItemDto`.
- **Quản trị tài khoản & Nhân sự (`S-06..07`, `A-03..04`):** `ManagedAccountSummaryDto`, `ManagedAccountDetailDto` (thêm `ManagedAccountActivityStatsDto` + `AccountModerationLogDto[]`), `StaffAccountDto`, `PermissionCatalogItemDto`, `StaffPermissionsDetailDto`.
- **Chấm công & Thông báo & Chính sách:** `StaffAttendanceStatusDto`, `AdminStaffAttendanceItemDto`, `NotificationListResponseDto` (kế thừa `PagedResult<NotificationDto>` + `UnreadCount`), `MarkNotificationReadResultDto`, `MarkAllNotificationsReadResultDto`, `PlatformPolicySectionDto`.

---

## 4. Sơ đồ Tuần tự Luồng Dữ liệu (RBAC, Khóa Tài khoản Tức thời & Thông báo Thời gian thực)

```mermaid
sequenceDiagram
    autonumber
    actor AdminOrStaff as "Admin / Staff (MANAGE_ACCOUNTS)"
    actor TargetUser as "Target User (JWT còn hạn)"
    participant Guard as "AccountStatusGuardMiddleware"
    participant Perm as "PermissionAuthorizationHandler"
    participant Ctrl as "StaffAccountsController / AdminStaffController"
    participant Svc as "AccountGovernanceService / StaffManagementService"
    participant Cache as "MemoryAuthStateCacheInvalidator (IMemoryCache)"
    participant DB as "PostgreSQL (+ AuditLogImmutabilityInterceptor)"
    participant Bus as "InMemoryChannelEventBus"
    participant Worker as "EventBackgroundWorker -> NotificationService -> NotificationHub"

    AdminOrStaff->>Guard: PATCH /api/v1/staff/accounts/{userId}/lock
    Guard->>Perm: UserAuthSnapshotLoader.LoadAsync(actorId) -> Cache hit/miss
    Perm->>Perm: Admin bypass hoặc Staff ACTIVE + có MANAGE_ACCOUNTS (BR-ADM-02)
    Perm->>Ctrl: Invoke LockOrUnlockAccount
    Ctrl->>Svc: LockOrUnlockAccountAsync(actorId, targetUserId, req)
    Svc->>DB: User.Status = Suspended, RefreshTokens.IsRevoked = true, Recycler = Offline
    Svc->>DB: Thêm AccountModerationLog -> SaveChangesAsync()
    Svc->>Cache: InvalidateUserAuthState(targetUserId) (xóa auth_snapshot:{id})
    Svc->>DB: AuditLogService.LogAsync("LOCK_ACCOUNT") -> INSERT audit_logs
    Svc-->>Ctrl: ManagedAccountSummaryDto
    Ctrl-->>AdminOrStaff: 200 OK ApiResponse (MSG-ADM-03)

    TargetUser->>Guard: Request bất kỳ kèm JWT cũ chưa hết hạn
    Guard->>DB: UserAuthSnapshotLoader miss cache -> query Users & StaffProfile
    Guard-->>TargetUser: Throw ForbiddenAccessException -> 403 (BR-AUTH-05, MSG-AUTH-04)

    Note over Bus,Worker: Bất kỳ module nào Publish SystemNotificationDispatchedEvent
    Bus->>Worker: ReadAllAsync() -> TryMarkProcessed(EventId)
    Worker->>DB: NotificationService.CreateAndPushAsync -> MaskSensitivePii -> INSERT notifications
    Worker-->>TargetUser: NotificationHub ("ReceiveNotification" & "UnreadCountUpdated") tới group user:{id}
```

---

## 5. Luồng Dữ liệu, Gọi Hàm & Trả Kết quả Chi tiết theo Từng Chức năng

### 5.1. Kiểm soát Trạng thái Tài khoản Tức thời (`AccountStatusGuardMiddleware`) & Phân quyền Động (`PermissionAuthorizationHandler`)
1. **Cache Snapshot (`UserAuthSnapshotLoader.LoadAsync`):** Đọc `IMemoryCache` theo key `"auth_snapshot:{userId}"`. Nếu miss cache, truy vấn `Users` (`AsNoTracking`) lấy `Role`, `Status`, `LockoutUntil`, `StaffProfile.Status`, và `StaffProfile.Permissions.Select(p => p.PermissionCode)`, lưu vào `CachedUserAuthSnapshot` với TTL **5 phút**.
2. **`AccountStatusGuardMiddleware.InvokeAsync`:** Chạy ngay sau `UseAuthentication()` trong `Program.cs` (bỏ qua `/health` và `/api/v1/auth/logout`). Nếu `snapshot.Status` là `Suspended`, `Deactivated`, hoặc `Locked` với `LockoutUntil > DateTime.UtcNow`, middleware ném `ForbiddenAccessException("BR-AUTH-05", "MSG-AUTH-04", ...)` để `GlobalExceptionMiddleware` trả `403`.
3. **`PermissionAuthorizationHandler.HandleRequirementAsync`:**
   - Kích hoạt bởi `[HasPermission(StaffPermissions.X)]` (chuẩn hóa thành policy `"Permission:{CODE}"`).
   - Nếu `UserStatus` là `Suspended`/`Deactivated` $\rightarrow$ `ForbiddenAccessException("BR-AUTH-05", "MSG-AUTH-04", ...)`.
   - Nếu `Role == UserRole.Admin` $\rightarrow$ `context.Succeed(requirement)` (`BR-ADM-02`).
   - Nếu `Role == UserRole.Staff` && `StaffStatus == "ACTIVE"` && `Permissions.Contains(requirement.PermissionCode)` $\rightarrow$ `context.Succeed(requirement)`.
   - Ngược lại $\rightarrow$ ném `ForbiddenAccessException("BR-ADM-02", "MSG-ADM-04", "Bạn không có quyền thực hiện thao tác này.")`.

### 5.2. Kiểm duyệt Tài khoản Người dân / Recycler (`StaffAccountsController` $\rightarrow$ `AccountGovernanceService`)
- **`GetAccountsAsync`:** Lọc `Users` chỉ lấy `UserRole.User` và `UserRole.Recycler` (loại trừ `Staff`/`Admin`), hỗ trợ lọc `Role`, `Status`, `MinWarnings`, `Keyword` (tìm theo tên, email, username, SĐT, `FacilityName`, `BusinessAddress`), đếm `Completed` từ `HandoverRequests` theo trang và trả `PagedResult<ManagedAccountSummaryDto>`.
- **`GetAccountDetailAsync`:** Nạp `User` + `RecyclerProfile` + `EcoProfile` (`AsNoTracking`), chặn nếu `Role is Staff or Admin` (`NotFoundException`), tính thống kê hoạt động (`TotalHandoverRequests`, `CompletedDealsCount`, `CancelledLateCount`, `TotalRecycledKg` từ `HandoverReceipts`) và lấy 20 bản ghi `AccountModerationLogs` mới nhất.
- **`LockOrUnlockAccountAsync`:**
  1. Kiểm tra `Reason` $\ge 10$ ký tự (`BR-ADM-03`), chặn `actorUserId == targetUserId` (`ForbiddenAccessException`), chặn tác động vào `Staff`/`Admin` (`ForbiddenAccessException("BR-ADM-03", "MSG-ADM-04")`).
  2. Cập nhật `User.Status` (`Suspended` hoặc `Active`), tăng `WarningCount` (nếu khóa và `IncrementWarning == true`), reset `FailedLoginAttempts` & `LockoutUntil` khi mở khóa.
  3. Nếu khóa: thu hồi toàn bộ `RefreshTokens` chưa revoked (`IsRevoked = true`) và đặt `RecyclerProfile.ActiveStatus = RecyclerActiveStatus.Offline`.
  4. Lưu `AccountModerationLog`, `SaveChangesAsync`, gọi `_authCacheInvalidator.InvalidateUserAuthState(user.Id)` để JWT cũ bị chặn ngay lập tức, ghi `AuditLog` (`LOCK_ACCOUNT` / `UNLOCK_ACCOUNT`), gửi email best-effort (`TryNotifyAccountStatusChangedAsync`).
- **`DeactivateAccountAsync`:** Thực hiện xóa mềm logic (`UserStatus.Deactivated`, giữ nguyên mọi bản ghi giao dịch/biên nhận cũ theo `BR-ADM-04`), thu hồi toàn bộ `RefreshTokens`, đưa Recycler về `Offline`, xóa Auth Cache, ghi `AccountModerationLog` (`DEACTIVATE`) + `AuditLog` (`DEACTIVATE_ACCOUNT`).

### 5.3. Quản lý Nhân sự & Cấp quyền RBAC (`AdminStaffController` $\rightarrow$ `StaffManagementService`)
- **`GetStaffAccountsAsync`:** Tự gọi `EnsureOrphanStaffProfilesInitializedAsync` để khởi tạo `StaffProfile` cho tài khoản `Staff` thiếu hồ sơ (nếu username là `"staff"`, tự gán đủ 7 quyền demo), sau đó lọc theo `Status`, `Department`, `PermissionCode` (chuẩn hóa qua `StaffPermissions.Normalize`), `Keyword`.
- **`CreateStaffAccountAsync`:** Kiểm tra trùng `Email`/`Username` (`BR-AUTH-01`, `MSG-AUTH-01`), tự sinh `StaffCode` dạng `NV-001` (`GenerateNextStaffCodeAsync`) nếu không truyền, kiểm tra quyền hợp lệ qua `StaffPermissions.IsValid`, băm mật khẩu BCrypt (mặc định `"Staff@2026!Eco"`), tạo `User` + `StaffProfile` + `StaffPermissionAssignments`, ghi `AuditLog` (`CREATE_STAFF`).
- **`UpdateStaffAccountAsync`:** Cập nhật `FullName`, `PhoneNumber`, `Department`, `Position`; nếu có `ResetTemporaryPassword` thì băm mật khẩu mới, reset `FailedLoginAttempts`/`LockoutUntil`, thu hồi toàn bộ `RefreshTokens` cũ, xóa Auth Cache và ghi `AuditLog` (`UPDATE_STAFF`).
- **`UpdateStaffStatusAsync`:** Chặn tự khóa chính mình (`adminUserId == staffId`), bắt buộc `Reason` $\ge 10$ ký tự, đồng bộ `User.Status` và `StaffProfile.Status` (`"ACTIVE"` hoặc `"INACTIVE"`), thu hồi `RefreshTokens` nếu không `Active`, ghi `AccountModerationLog`, xóa Auth Cache và ghi `AuditLog` (`UPDATE_STAFF_STATUS`).
- **`UpdateStaffPermissionsAsync`:** Chuẩn hóa danh sách quyền qua `StaffPermissions.Normalize` (hỗ trợ cả mã chuẩn `REVIEW_AI` lẫn alias cũ `ai.review`), đồng bộ thêm/xóa trên `StaffPermissionAssignments`, gọi `_authCacheInvalidator.InvalidateUserAuthState(staffId)` để quyền mới có hiệu lực ngay không cần đăng nhập lại, ghi `AuditLog` (`UPDATE_STAFF_PERMISSIONS`) và trả `MSG-ADM-01`.

### 5.4. Chấm công Ca trực Hàng ngày (`StaffAttendanceController` $\rightarrow$ `StaffAttendanceService`)
- **Múi giờ & Tách biệt ví (`BR-GAM-08`, `BR-GAM-09`):** Dùng ngày làm việc `todayVn = DateOnly.FromDateTime(DateTime.UtcNow.Add(TimeSpan.FromHours(7)))`. Điểm chuyên cần (`WorkPointsEarned`) lưu hoàn toàn trên `staff_attendances`, không chạm tới `user_eco_profiles`.
- **`CheckInAsync`:** Kiểm tra `EnsureStaffProfileExistsAsync`, chặn nếu đã check-in trong `todayVn`. Nếu có bản ghi ngày hôm qua (`todayVn.AddDays(-1)`) thì tăng chuỗi `streakDay = (lastAttendance.StreakDay % 7) + 1`, ngược lại reset về `1`. Ngày `1..6` cộng `10` điểm, ngày `7` cộng `15` điểm. Ghi `AuditLog` (`STAFF_CHECK_IN`).
- **`CheckOutAsync`:** Bắt buộc đã check-in và chưa check-out trong `todayVn`. Tính `WorkedMinutes = Math.Max(1, round(now - CheckInAt))`, truy vấn bảng `audit_logs` đếm số tác vụ nhân viên đã thực hiện trong khoảng `[CheckInAt, nowUtc]` (loại trừ `STAFF_CHECK_IN` & `STAFF_CHECK_OUT`) lưu vào `TasksCompletedSnapshot`, ghi `AuditLog` (`STAFF_CHECK_OUT`).
- **`GetMyAttendanceAsync` & `GetAllStaffAttendanceAsync`:** Trả tổng hợp tháng của cá nhân (chuỗi ngày, điểm chuyên cần tháng, tác vụ tháng) hoặc danh sách phân trang toàn bộ nhân viên cho Admin.

### 5.5. Dashboard KPI Điều hành & Xuất Báo cáo Ẩn danh PII (`AdminAnalyticsController` $\rightarrow$ `AdminAnalyticsService`)
- **`GetExecutiveKpiSummaryAsync` (`GET .../kpi-summary`):**
  1. Giải mã kỳ lọc `7d | 30d | 90d | all` hoặc `FromDate..ToDate`.
  2. Truy vấn `Users` (Citizen Active), `RecyclerProfiles` (Verified & User Active), `HandoverReceipts` (`Request.Status == Completed` trong kỳ) để tính số đơn, kg/tấn tái chế và tổng giá trị giao dịch (`GrossTradeValueVnd`).
  3. Tính `VietQrServiceRevenueVnd` từ `ServiceOrders` (`OrderStatus == Paid`), có fallback sang `IPaymentService.GetAllOrdersAsync` nếu bảng trống.
  4. Đếm tồn đọng thời gian thực (`PendingAiFeedbackCount`, `PendingRecyclerKybCount`, `OpenComplaintsCount` gộp cả `TransactionComplaints` lẫn `HandoverRequests.Disputed` cũ, `PendingBlogPostsCount`).
  5. Gọi `BuildAiBenchmarkAsync` gửi `GET {AiVisionService:BaseUrl}/api/stats` (timeout 2s) để lấy `total_scans`, `ood_count` (có fallback về số liệu DB nếu Python AI offline).
- **`GetAnalyticsChartsAsync` (`GET .../analytics/charts`):** Tổng hợp 3 chuỗi biểu đồ: xu hướng giao dịch theo tháng (`MonthlyHandoverTrend`), cơ cấu khối lượng theo `WasteCategory` (`WasteCategoryBreakdown`), và chất lượng AI theo 6 nhóm vật liệu (`AiQualityByGroup`).
- **`ExportSystemReportAsync` (`GET .../reports/export`):**
  1. Hỗ trợ 5 `dataset`: `accounts`/`users`, `handovers`, `vietqr_revenues`/`cashflow`, `ai_feedback`, `audit_logs`; và 2 `format`: `csv` / `xlsx`. Sai tham số ném `BusinessRuleException("BR-ADM-06", "MSG-GEN-01")`.
  2. Khi xuất `accounts` hoặc `audit_logs`, gọi `PiiMaskingHelper.MaskEmail` và `MaskPhone` để che PII (`BR-ADM-06`).
  3. Ghi bắt buộc `AuditLog` (`EXPORT_REPORT`, `BR-ADM-05`).
  4. Sinh file bytes qua `TabularReportExportHelper.BuildUtf8BomCsv` hoặc `BuildMinimalOpenXmlWorkbook` (tự đóng gói ZIP OpenXML chuẩn `.xlsx` không cần thư viện ngoài). Controller gắn header `X-EcoLink-Message-Code: MSG-ADM-02` và `X-EcoLink-Row-Count`.

### 5.6. Nhật ký Kiểm toán Bất biến (`AuditLogService` & `AuditLogImmutabilityInterceptor`)
- `AuditLogService.LogAsync` tự đọc `UserId`, `Email`, `Role`, `IpAddress`, `UserAgent` từ `ICurrentUserService` (nếu thiếu Email/Role sẽ tra cứu bổ sung từ `Users`), serialize `OldValues`/`NewValues` sang camelCase JSON lưu cột `jsonb`.
- Mỗi khi `SaveChanges`/`SaveChangesAsync` chạy, `AuditLogImmutabilityInterceptor` kiểm tra `ChangeTracker.Entries<AuditLog>()`: nếu có entry ở trạng thái `Modified` hoặc `Deleted`, lập tức ném `InvalidOperationException` (`BR-ADM-05`), đảm bảo `audit_logs` chỉ cho phép `INSERT` (`Append-Only`). Ngoài ra interceptor này cũng khóa bất biến các trường bằng chứng gốc của `PaymentWebhookLog`.

### 5.7. Thông báo Hệ thống & Đẩy SignalR Bất đồng bộ (`EventBackgroundWorker` $\rightarrow$ `NotificationService` $\rightarrow$ `NotificationHub`)
- **Luồng phát từ các Module:** Các service nghiệp vụ gọi `IEventBus.PublishAsync(new SystemNotificationDispatchedEvent(...))` non-blocking vào `Channel` có sức chứa `2048` của `InMemoryChannelEventBus`.
- **Luồng tiêu thụ nền:** `EventBackgroundWorker` đọc `Reader.ReadAllAsync`, kiểm tra `_eventBus.TryMarkProcessed(integrationEvent.EventId)` để tránh xử lý lặp, mở `IServiceScope` mới gọi `INotificationService.CreateAndPushAsync(...)`.
- **Xử lý bên trong `NotificationService`:**
  - `CreateAndPushAsync`: Kiểm tra `recipientUserId != Guid.Empty`, che SĐT Việt Nam và Email lọt vào tiêu đề/nội dung bằng `MaskSensitivePii` (`BR-NTF-05`), lưu `Notification` vào DB, đếm lại `unreadCount` và gọi `SignalRNotificationNotifier.PushNotificationAsync` phát `"ReceiveNotification"` và `"UnreadCountUpdated"` tới group `user:{userId:D}` trên `/hubs/notifications` (bắt lỗi SignalR để không làm mất thông báo đã lưu DB).
  - `MarkAsReadAsync`: Kiểm tra `entity.UserId == userId` (`BR-NTF-01`, sai chủ sở hữu ném `ForbiddenAccessException("BR-NTF-01", "MSG-NTF-02")`), cập nhật `IsRead = true`, `ReadAt = now` và đẩy lại `UnreadCountUpdated`.
  - **Ví dụ JSON `GET /api/v1/notifications` (`200 OK` - `MSG-NTF-LIST-OK`):**
```json
{
  "success": true,
  "messageCode": "MSG-NTF-LIST-OK",
  "message": "Tải danh sách thông báo hệ thống thành công.",
  "data": {
    "unreadCount": 2,
    "items": [
      {
        "id": "b7c4a120-1234-4a5b-8c9d-0123456789ab",
        "title": "Thanh toán gói dịch vụ thành công",
        "message": "Gói PRO của bạn đã được kích hoạt.",
        "notificationType": "PAYMENT_SUCCESS",
        "referenceType": "ServiceOrder",
        "referenceId": "d1e2f3a4-5678-4b9c-9d0e-112233445566",
        "isRead": false,
        "readAt": null,
        "createdAt": "2026-12-01T08:15:00Z"
      }
    ],
    "pageNumber": 1,
    "pageSize": 20,
    "totalRecords": 1,
    "totalPages": 1,
    "hasPreviousPage": false,
    "hasNextPage": false
  }
}
```

### 5.8. Điều khoản & Chính sách Nền tảng (`PlatformPoliciesController` $\rightarrow$ `PlatformPolicyService`)
- `EnsureInitializedAsync`: Tự tạo bảng `platform_policy_sections` (nếu là DB relational) và seed 5 mục mặc định (`TERM-01`, `TERM-02`, `TERM-03`, `ENV-01`, `PRIV-01`) nếu bảng rỗng.
- `GetPublicPoliciesAsync` chỉ trả các mục `Status == "ACTIVE"`; `GetAdminPoliciesAsync` cho phép lọc `category`, `status`, `search` (`EF.Functions.ILike` trên PostgreSQL).
- `CreatePolicyAsync` / `UpdatePolicyAsync` / `SetPolicyStatusAsync` / `DeletePolicyAsync`: Kiểm tra trùng `Code` (`ConflictException("BR-POL-02", "MSG-POL-02")`), chặn tắt hoặc xóa mục `ACTIVE` cuối cùng (`EnsureNotLastActiveSectionAsync` ném `BusinessRuleException("BR-POL-03", "BR-POL-03")`), và ghi `AuditLog` (`CREATE_PLATFORM_POLICY`, `UPDATE_PLATFORM_POLICY`, `UPDATE_PLATFORM_POLICY_STATUS`, `DELETE_PLATFORM_POLICY`).

---

## 6. Giao tiếp Liên Module (Inter-Module Communication) & Tổng hợp `BR-*` / `MSG-*`

### 6.1. Bảng Giao tiếp Liên Module

| Chiều | Module / Thành phần | Cơ chế giao tiếp | Mục đích & Tác động |
| :--- | :--- | :--- | :--- |
| **M-15 $\rightarrow$ Toàn hệ thống** | Mọi API Controller (M-01..M-14) | `AccountStatusGuardMiddleware`, `PermissionAuthorizationHandler`, `[HasPermission(...)]`, `AuditableEntityInterceptor` | Bảo vệ mọi endpoint theo quyền RBAC hạt mịn (`VerifyRecycler`, `ReviewAi`, `CurateDataset`, `HandleComplaint`, `ManageAccounts`, `MANAGE_BLOG`, `ManageInventory`), chặn tức thời JWT của tài khoản bị khóa và tự điền `CreatedBy`/`UpdatedBy`/Soft-Delete. |
| **Toàn hệ thống $\rightarrow$ M-15** | M-02, M-04, M-09, M-10, M-11, M-12, M-13, M-14 | Gọi `IAuditLogService.LogAsync(...)` | Ghi nhật ký kiểm toán bất biến vào `audit_logs` cho mọi thao tác nhạy cảm (cấu hình giá, duyệt KYB, phân xử khiếu nại, sửa gói VietQR, đối soát, kiểm duyệt AI, xuất bản Blog, chỉnh điểm). |
| **Toàn hệ thống $\rightarrow$ M-15** | M-02, M-06, M-07, M-11, M-12, M-13 | `IEventBus.PublishAsync(SystemNotificationDispatchedEvent)` $\rightarrow$ `EventBackgroundWorker` $\rightarrow$ `NotificationService` $\rightarrow$ `NotificationHub` | Tiếp nhận sự kiện thông báo phi đồng bộ, che PII (`BR-NTF-05`), lưu bền vững vào `notifications` và đẩy realtime qua SignalR `/hubs/notifications`. |
| **M-15 $\leftrightarrow$ M-12** | `AdminAnalyticsService` $\leftrightarrow$ `IPaymentService` & `ServiceOrders` & `AdminReconciliationService` | DI `IPaymentService` + chia sẻ `PiiMaskingHelper` & `TabularReportExportHelper` + `AuditLogImmutabilityInterceptor` | `AdminAnalyticsService` tính doanh thu VietQR & xuất báo cáo dòng tiền; `AdminReconciliationService` dùng `PiiMaskingHelper` & `TabularReportExportHelper`; interceptor bảo vệ bằng chứng `PaymentWebhookLog`. |
| **M-15 $\leftrightarrow$ M-03** | `AdminAnalyticsService` $\rightarrow$ Python AI Service | `IHttpClientFactory` (`GET {AiVisionService:BaseUrl}/api/stats`, timeout 2s) | Lấy tổng lượt quét và tỷ lệ OOD thực tế để hiển thị `AiBenchmark` và biểu đồ chất lượng AI theo nhóm. |
| **M-15 $\rightarrow$ M-01** | `AccountGovernanceService`, `StaffManagementService` $\rightarrow$ `IEmailService`, `RefreshTokens`, `IAuthStateCacheInvalidator` | DI `IEmailService` + DB `refresh_tokens` + `IMemoryCache` | Thu hồi token khi khóa/đổi mật khẩu nhân sự, xóa cache auth snapshot tức thời và gửi email thông báo trạng thái. |

### 6.2. Tổng hợp Quy tắc Nghiệp vụ & Mã Thông điệp (`BR-*`, `MSG-*`)

| Mã Code | Ý nghĩa & Vị trí thực thi trong mã nguồn |
| :--- | :--- |
| **`BR-ADM-01`** | Chỉ `Admin` được tạo/quản lý nhân viên nội bộ và sinh mã `NV-xxx` (`AdminStaffController`, `StaffManagementService`). |
| **`BR-ADM-02`** | Phân quyền động RBAC qua 7 mã quyền `StaffPermissions` (`REVIEW_AI`, `CURATE_DATASET`, `VERIFY_RECYCLER`, `HANDLE_COMPLAINT`, `MANAGE_ACCOUNTS`, `MANAGE_BLOG`, `MANAGE_INVENTORY`); `Admin` tự động có toàn quyền; `Staff` bắt buộc `ACTIVE` (`PermissionAuthorizationHandler`). |
| **`BR-ADM-03`** | Mọi thao tác khóa/đình chỉ/vô hiệu hóa phải có lý do $\ge 10$ ký tự, chặn tự khóa chính mình, chặn leo thang vào `Staff`/`Admin` từ endpoint Staff, thu hồi toàn bộ `RefreshTokens` và xóa Auth Cache ngay (`AccountGovernanceService`, `StaffManagementService`). |
| **`BR-ADM-04`** | Vô hiệu hóa mềm (`UserStatus.Deactivated`) giữ nguyên toàn bộ lịch sử đơn/biên nhận (`AccountGovernanceService.DeactivateAccountAsync`). |
| **`BR-ADM-05`** | Nhật ký `audit_logs` (và bằng chứng gốc `payment_webhook_logs`) là bất biến `Append-Only`, chặn mọi `Update`/`Delete` ở tầng EF Core (`AuditLogImmutabilityInterceptor`); mọi thao tác xuất báo cáo đều phải ghi `EXPORT_REPORT`. |
| **`BR-ADM-06`, `BR-ADM-07`** | Xuất báo cáo CSV/XLSX phải che PII (`PiiMaskingHelper.MaskEmail`, `MaskPhone`, `BR-ADM-06`); KPI/Biểu đồ chỉ tổng hợp từ tài khoản `Active`/`Verified` và giao dịch `Completed` (`BR-ADM-07`). |
| **`BR-AUTH-01`, `BR-AUTH-05`** | Chặn trùng email/username khi tạo Staff (`BR-AUTH-01`); chặn tức thời JWT còn hạn của tài khoản `Locked`/`Suspended`/`Deactivated` tại `AccountStatusGuardMiddleware` (`BR-AUTH-05`). |
| **`BR-GAM-08`, `BR-GAM-09`** | Điểm chuyên cần nhân viên tách biệt hoàn toàn với ví Điểm Xanh Citizen (`BR-GAM-08`); tối đa 1 lượt check-in/ngày theo `UTC+7`, chuỗi 7 ngày thưởng `10` (ngày 1..6) hoặc `15` (ngày 7), đứt chuỗi về ngày 1 (`StaffAttendanceService`, `BR-GAM-09`). |
| **`BR-NTF-01`, `BR-NTF-05`, `BR-NTF-06`** | Chỉ chủ sở hữu mới được đánh dấu đã đọc thông báo (`BR-NTF-01`); che SĐT/Email trong nội dung thông báo (`MaskSensitivePii`, `BR-NTF-05`); lỗi gửi Email/SignalR không làm gián đoạn nghiệp vụ chính (`BR-NTF-06`). |
| **`BR-POL-01..03`** | Validate danh mục/trạng thái chính sách (`BR-POL-01`), cấm trùng `Code` (`BR-POL-02`), cấm tắt/xóa mục `ACTIVE` cuối cùng (`BR-POL-03`). |
| **`MSG-*`** | `MSG-ADM-01` (Cập nhật quyền RBAC thành công), `MSG-ADM-02` (Header xuất báo cáo thành công), `MSG-ADM-03` (Cập nhật trạng thái tài khoản thành công), `MSG-ADM-04` (403 không đủ quyền / cấm tự khóa / cấm tác động nội bộ), `MSG-AUTH-01` (Trùng email/username), `MSG-AUTH-04` (403 tài khoản bị khóa/đình chỉ), `MSG-NTF-LIST-OK`, `MSG-NTF-READ-OK`, `MSG-NTF-READ-ALL-OK`, `MSG-NTF-02` (403 đánh dấu đọc thông báo người khác), `MSG-POL-LIST-OK`, `MSG-POL-CREATED`, `MSG-POL-UPDATED`, `MSG-POL-STATUS-UPDATED`, `MSG-POL-DELETED`, `MSG-POL-02` (409 trùng mã điều khoản), `MSG-GEN-01`. |
