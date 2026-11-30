# TÀI LIỆU LUỒNG CODE MODULE M-15: QUẢN TRỊ TÀI KHOẢN, NHÂN SỰ RBAC, CHÍNH SÁCH, THÔNG BÁO & THỐNG KÊ

**Mã Module:** `M-15` (`FE-17..18`: `S-06`, `S-07`, `S-11`, `A-01..A-04`, `SU-04`, Policies)  
**Vai trò tham gia (RBAC):** `Admin` (`AdminAnalyticsController`, `AdminStaffController`, `PlatformPoliciesController`), `Staff` có `[HasPermission(StaffPermissions.ManageAccounts)]` (`StaffAccountsController`), `Staff/Admin` (`StaffAttendanceController`), `Authenticated` (`NotificationsController`, `NotificationHub`), `Public` (`GET /api/v1/policies`).

---

## 1. Bản đồ Thành phần Mã nguồn theo Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `AdminAnalyticsController`, `AdminStaffController`, `StaffAccountsController`, `StaffAttendanceController`, `NotificationsController`, `PlatformPoliciesController`, `NotificationHub`, `SignalRNotificationNotifier`, `AccountStatusGuardMiddleware`, `PermissionAuthorizationHandler`, `EventBackgroundWorker` | `Ecolink.WebApi/Controllers/*`, `Hubs/NotificationHub.cs`, `Security/PermissionAuthorization.cs`, `Services/EventBackgroundWorker.cs` |
| **`Ecolink.Application`** | `IGovernanceServices` (`IAccountGovernanceService`, `IStaffManagementService`, `IStaffAttendanceService`, `IAdminAnalyticsService`, `IAuditLogService`, `INotificationService`, `IAuthStateCacheInvalidator`), `IPlatformPolicyService`, `SystemNotificationDispatchedEvent`, `GovernanceDtos`, `PlatformPolicyDtos` | `Ecolink.Application/Interfaces/IGovernanceServices.cs`, `IPlatformPolicyService.cs`, `Events/SystemNotificationEvents.cs`, `Dtos/GovernanceDtos.cs` |
| **`Ecolink.Infrastructure`** | `AccountGovernanceService`, `StaffManagementService`, `StaffAttendanceService`, `AdminAnalyticsService`, `AuditLogService`, `MemoryAuthStateCacheInvalidator`, `PiiMaskingHelper`, `NotificationService`, `PlatformPolicyService`, `TabularReportExportHelper`, `AuditableEntityInterceptor`, `AuditLogImmutabilityInterceptor` | `Ecolink.Infrastructure/Services/*`, `Data/Interceptors/*` |
| **`Ecolink.Domain`** | `AuditLog`, `AccountModerationLog`, `StaffAttendance`, `PlatformPolicySection`, `StaffProfile`, `StaffPermissionAssignment`, `Notification`, `StaffPermissions` | `Ecolink.Domain/Entities/GovernanceEntities.cs`, `PlatformPolicySection.cs`, `AuthEntities.cs`, `ContentSupportEntities.cs`, `Constants/StaffPermissions.cs` |

---

## 2. Sơ đồ Luồng Phân quyền RBAC, Khóa Tài khoản Tức thời & Đẩy Thông báo

```mermaid
sequenceDiagram
    autonumber
    actor AdminOrStaff as Admin / Staff (MANAGE_ACCOUNTS)
    actor TargetUser as Target User (JWT còn hạn)
    participant Ctrl as StaffAccountsController / AdminStaffController
    participant Svc as AccountGovernanceService / StaffManagementService
    participant Cache as MemoryAuthStateCacheInvalidator (IMemoryCache)
    participant Guard as AccountStatusGuardMiddleware
    participant DB as PostgreSQL (+ AuditLogImmutabilityInterceptor)
    participant Worker as EventBackgroundWorker -> NotificationHub

    AdminOrStaff->>Ctrl: PATCH /api/v1/staff/accounts/{userId}/lock
    Ctrl->>Svc: LockOrUnlockAccountAsync(actorId, targetUserId, req)
    Svc->>DB: Cập nhật User.Status, thu hồi mọi RefreshTokens, Recycler -> Offline
    Svc->>DB: Ghi AccountModerationLog + AuditLog (LOCK_ACCOUNT)
    Svc->>Cache: InvalidateUserAuthState(targetUserId) (xóa snapshot 5 phút)
    Ctrl-->>AdminOrStaff: HTTP 200 (MSG-ADM-03)

    TargetUser->>Guard: Gửi HTTP Request với JWT cũ chưa hết hạn
    Guard->>Cache: UserAuthSnapshotLoader.LoadAsync -> Miss cache -> Đọc DB
    Guard-->>TargetUser: HTTP 403 Forbidden (BR-AUTH-05, MSG-AUTH-04)

    Note over Worker: Bất kỳ module nào Publish SystemNotificationDispatchedEvent
    Worker->>DB: NotificationService.CreateAndPushAsync (Mask PII -> Lưu Notifications)
    Worker-->>TargetUser: SignalR NotificationHub ("ReceiveNotification" & "UnreadCountUpdated")
```

---

## 3. Chi tiết Luồng Code Từng Chức năng Cốt lõi

### 3.1. Phân quyền Động RBAC (`StaffPermissions` & `PermissionAuthorizationHandler`)
- `StaffPermissions` định nghĩa 7 mã quyền chuẩn (kèm alias cũ): `REVIEW_AI` (`ai.review`), `CURATE_DATASET` (`ai.dataset`), `VERIFY_RECYCLER` (`partner.verify`), `HANDLE_COMPLAINT` (`complaint.handle`), `MANAGE_ACCOUNTS` (`account.manage`), `MANAGE_BLOG` (`blog.write`), `MANAGE_INVENTORY` (`gift.manage`).
- Controller/Action gắn `[HasPermission(...)]` tạo policy `"Permission:{CODE}"`.
- `PermissionAuthorizationHandler` kiểm tra `CachedUserAuthSnapshot`: `UserRole.Admin` được cấp toàn quyền; `UserRole.Staff` bắt buộc có `StaffStatus == "ACTIVE"` và mã quyền tương ứng trong `StaffPermissionAssignments`. Thiếu quyền ném `ForbiddenAccessException("BR-ADM-02", "MSG-ADM-04")`.

### 3.2. Quản trị Tài khoản, Nhân sự & Chấm công Ca trực
1. **Kiểm soát Tài khoản Người dùng (`StaffAccountsController` $\rightarrow$ `AccountGovernanceService`):**
   - `GetAccountsAsync` / `GetAccountDetailAsync` loại trừ tài khoản `Staff` và `Admin`.
   - `LockOrUnlockAccountAsync`: Thu hồi toàn bộ `RefreshTokens` đang hoạt động, đặt `RecyclerProfile.ActiveStatus = Offline`, gọi `IAuthStateCacheInvalidator.InvalidateUserAuthState(targetUserId)`, ghi `AccountModerationLog` + `AuditLog` (`LOCK_ACCOUNT` / `UNLOCK_ACCOUNT`) và gửi email best-effort.
   - `DeactivateAccountAsync`: Vô hiệu hóa mềm (`UserStatus.Deactivated`), thu hồi token, xóa cache và ghi `DEACTIVATE_ACCOUNT`.
2. **Quản trị Nhân sự & Cấp quyền (`AdminStaffController` $\rightarrow$ `StaffManagementService`):**
   - `CreateStaffAccountAsync`: Sinh mã nhân viên dạng `NV-001`, băm mật khẩu BCrypt, ghi `CREATE_STAFF`.
   - `UpdateStaffAccountAsync`: Hỗ trợ `ResetTemporaryPassword`, thu hồi token cũ và xóa cache.
   - `UpdateStaffStatusAsync`: Chặn tự khóa chính mình, đồng bộ `User.Status` & `StaffProfile.Status`, ghi `AccountModerationLog` + `AuditLog`.
   - `UpdateStaffPermissionsAsync`: Đồng bộ bảng `StaffPermissionAssignments`, xóa auth cache ngay lập tức và ghi `UPDATE_STAFF_PERMISSIONS` (`MSG-ADM-01`).
3. **Chấm công Ca trực Nhân viên (`StaffAttendanceController` $\rightarrow$ `StaffAttendanceService`):**
   - `CheckInAsync`: Tính theo ngày `UTC+7` (`DateOnly`), tối đa 1 lượt/ngày, chuỗi 7 ngày thưởng điểm chuyên cần tách biệt hoàn toàn với ví Citizen (`ngày 1..6 = 10 điểm`, `ngày 7 = 15 điểm`, `BR-GAM-08`, `BR-GAM-09`), ghi `STAFF_CHECK_IN`.
   - `CheckOutAsync`: Tính tổng `WorkedMinutes`, đếm số tác vụ xử lý từ bảng `AuditLogs` trong ca trực, ghi `STAFF_CHECK_OUT`.

### 3.3. Dashboard KPI, Xuất Báo cáo & Bảo vệ Bất biến Audit Log
1. **Dashboard KPI & Biểu đồ (`AdminAnalyticsController` $\rightarrow$ `AdminAnalyticsService`):**
   - `GetExecutiveKpiSummaryAsync` / `GetAnalyticsChartsAsync`: Tổng hợp dữ liệu từ `Users`, `RecyclerProfiles`, `HandoverReceipts`, `ServiceOrders` (fallback `IPaymentService`), `AIFeedbackLogs`, `TransactionComplaints`, `HandoverRequests`, `BlogPosts` và gọi Python AI Service (`/api/stats`).
2. **Xuất Báo cáo Dữ liệu (`GET /api/v1/admin/reports/export`):**
   - Hỗ trợ 5 tập dữ liệu (`accounts`/`users`, `handovers`, `vietqr_revenues`/`cashflow`, `ai_feedback`, `audit_logs`) và 2 định dạng `csv` / `xlsx` thông qua `TabularReportExportHelper` (`BuildUtf8BomCsv`, `BuildMinimalOpenXmlWorkbook`).
   - Che dữ liệu nhạy cảm bằng `PiiMaskingHelper.MaskEmail` & `MaskPhone` (`BR-ADM-07`), ghi `AuditLog` (`EXPORT_REPORT`) và trả header `X-EcoLink-Message-Code: MSG-ADM-02`, `X-EcoLink-Row-Count`.
3. **Bảo vệ Bất biến Nhật ký Kiểm toán (`AuditLogImmutabilityInterceptor`):**
   - Chặn mọi thao tác `Modified` hoặc `Deleted` trên `AuditLog` (`InvalidOperationException` `BR-ADM-05`), đảm bảo `AuditLogs` chỉ hỗ trợ ghi nối thêm (`Append-Only`).

### 3.4. Điều khoản Nền tảng (`PlatformPoliciesController`) & Thông báo Thời gian thực (`NotificationHub`)
- **Chính sách Nền tảng (`PlatformPolicyService`):** Hỗ trợ 3 danh mục `TERMS`, `ENVIRONMENT`, `PRIVACY` và trạng thái `ACTIVE`, `DRAFT`, `INACTIVE` (tự seed `TERM-01..03`, `ENV-01`, `PRIV-01`). Chặn xóa/tắt mục `ACTIVE` cuối cùng (`BR-POL-03`).
- **Thông báo Thời gian thực (`NotificationService` + `EventBackgroundWorker` + `NotificationHub`):**
  - `EventBackgroundWorker` nhận `SystemNotificationDispatchedEvent` từ `InMemoryChannelEventBus`, gọi `NotificationService.CreateAndPushAsync` để che PII (`MaskSensitivePii`), lưu vào `Notifications` và đẩy sự kiện SignalR `"ReceiveNotification"` + `"UnreadCountUpdated"` tới group `user:{userId:D}` trên `/hubs/notifications`.

---

## 4. Tổng hợp Quy tắc Nghiệp vụ & Mã Thông điệp (`BR-*`, `MSG-*`)

- **Business Rules:** `BR-ADM-01..07`, `BR-AUTH-01`, `BR-AUTH-05`, `BR-GAM-08`, `BR-GAM-09`, `BR-NTF-01`, `BR-NTF-05`, `BR-NTF-06`, `BR-POL-01..03`.
- **Message Codes:** `MSG-GEN-01`, `MSG-ADM-01..04`, `MSG-AUTH-01`, `MSG-AUTH-04`, `MSG-NTF-LIST-OK`, `MSG-NTF-READ-OK`, `MSG-NTF-READ-ALL-OK`, `MSG-NTF-02`, `MSG-POL-LIST-OK`, `MSG-POL-CREATED`, `MSG-POL-UPDATED`, `MSG-POL-STATUS-UPDATED`, `MSG-POL-DELETED`, `MSG-POL-02`.
