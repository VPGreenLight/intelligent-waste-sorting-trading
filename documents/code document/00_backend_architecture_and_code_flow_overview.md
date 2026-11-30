# TÀI LIỆU TỔNG QUAN KIẾN TRÚC & LUỒNG THỰC THI CODE BACKEND (ECOLINK CORE API)

**Dự án:** EcoLink – Intelligent Waste Sorting & Trading Platform (`SEP490_G141`)  
**Công nghệ cốt lõi:** `.NET 10` (`ASP.NET Core WebApi`), Entity Framework Core + `PostgreSQL` / `PostGIS (NetTopologySuite)`, `SignalR` WebSocket, `Python 3.11 FastAPI` (Dedicated AI Service)  
**Kiến trúc:** Clean Architecture 4 tầng + Event-Driven In-Memory Bus (`Channel<IIntegrationEvent>`)

---

## 1. Tổng quan Kiến trúc 4 tầng (Clean Architecture)

Solution `src/Ecolink.Backend` tuân thủ chặt chẽ quy tắc hướng phụ thuộc từ ngoài vào trong:

```mermaid
graph TD
    WebApi["4. Ecolink.WebApi<br/>Controllers, SignalR Hubs, Middlewares, Security, Hosted Jobs"]
    Infrastructure["3. Ecolink.Infrastructure<br/>ApplicationDbContext, EF Configurations, Interceptors, Services, External Clients, EventBus"]
    Application["2. Ecolink.Application<br/>Interfaces, DTOs, ApiResponse, Events, FluentValidation Validators"]
    Domain["1. Ecolink.Domain<br/>Entities, Enums, Constants (StaffPermissions), DomainExceptions"]
    AiService["Ecolink.AiService (Python FastAPI)<br/>YOLO26 Two-Stage Object Detection & Classification"]

    WebApi --> Application
    WebApi --> Infrastructure
    Infrastructure --> Application
    Application --> Domain
    Infrastructure -. HTTP Client .-> AiService
```

| Tầng | Vai trò chính | Thành phần tiêu biểu |
| :--- | :--- | :--- |
| **`Ecolink.Domain`** | Thực thể nghiệp vụ thuần, không phụ thuộc thư viện DB hay HTTP | `BaseEntity`, `BaseAuditableEntity`, `StaffPermissions`, `BusinessRuleException`, `NotFoundException`, `ConflictException`, `ForbiddenAccessException` |
| **`Ecolink.Application`** | Hợp đồng dịch vụ, DTOs, quy tắc validate đầu vào và sự kiện tích hợp | `ApiResponse<T>`, `IEventBus`, `IAuthService`, `IWasteRuleEngineService`, `IHandoverRequestService`, `IPaymentService`, FluentValidation Validators |
| **`Ecolink.Infrastructure`** | Triển khai CSDL PostgreSQL/PostGIS, EF Core Interceptors, EventBus, gọi API ngoài | `ApplicationDbContext`, `AuditableEntityInterceptor`, `AuditLogImmutabilityInterceptor`, `InMemoryChannelEventBus`, `AiVisionHttpClient`, `CloudflareR2StorageService`, `GmailSmtpEmailService`, `PayOsService`, `GeocodingProxyService` |
| **`Ecolink.WebApi`** | Cổng tiếp nhận HTTP REST & SignalR WebSocket, Auth/RBAC, xử lý lỗi và chạy Background Jobs | `Program.cs`, `37` Controller classes (`35` tệp `.cs`), `NegotiationChatHub`, `NotificationHub`, `GlobalExceptionMiddleware`, `AccountStatusGuardMiddleware`, `PermissionAuthorizationHandler`, `EventBackgroundWorker`, `HandoverExpirationJob`, `ReceiptAutoCompleteJob`, `VoucherExpirationJob` |

---

## 2. Luồng Thực thi 1 HTTP Request qua Middleware Pipeline (`Program.cs`)

Mọi HTTP Request gửi tới `Ecolink.WebApi` đều đi qua chuỗi xử lý tuần tự cấu hình trong `Program.cs`:

```mermaid
sequenceDiagram
    autonumber
    actor Client
    participant ExMW as GlobalExceptionMiddleware
    participant Auth as JwtBearer + OnMessageReceived
    participant Guard as AccountStatusGuardMiddleware
    participant Authz as PermissionAuthorizationHandler
    participant Ctrl as Thin Controller
    participant Val as ModelState / FluentValidation
    participant Svc as Infrastructure Service
    participant Db as ApplicationDbContext + Interceptors
    participant Bus as InMemoryChannelEventBus

    Client->>ExMW: HTTP Request (Bearer Header / Cookie / ?access_token=)
    ExMW->>Auth: Forward request trong try-catch tập trung
    Auth->>Auth: Trích xuất JWT từ Header, SignalR Query hoặc Cookie "accessToken"
    Auth->>Guard: Xác thực chữ ký, Issuer, Audience, Lifetime (ClockSkew = 0)
    Guard->>Guard: Kiểm tra UserAuthSnapshotLoader (IMemoryCache 5 phút)
    alt Tài khoản Locked / Suspended / Deactivated
        Guard-->>ExMW: Throw ForbiddenAccessException (BR-AUTH-05, MSG-AUTH-04)
        ExMW-->>Client: HTTP 403 ApiResponse.Fail
    else Tài khoản hợp lệ
        Guard->>Authz: Kiểm tra [Authorize] / [HasPermission]
        alt Thiếu quyền StaffPermission hoặc Staff bị khóa
            Authz-->>ExMW: Throw ForbiddenAccessException (BR-ADM-02, MSG-ADM-04)
            ExMW-->>Client: HTTP 403 ApiResponse.Fail
        else Đủ quyền
            Authz->>Ctrl: Invoke Controller Action
            Ctrl->>Val: InvalidModelStateResponseFactory / FluentValidation
            Ctrl->>Svc: Gọi nghiệp vụ qua Interface Application
            Svc->>Db: Truy vấn / Lưu thay đổi (SaveChangesAsync)
            Db->>Db: AuditableEntityInterceptor + AuditLogImmutabilityInterceptor
            Svc--)Bus: PublishAsync(IntegrationEvent) non-blocking (<1ms)
            Ctrl-->>Client: HTTP 200/201 ApiResponse<T>.Ok(...)
        end
    end
```

### 2.1. Chi tiết từng mắt xích hạ tầng trong Pipeline
1. **Xử lý ngoại lệ tập trung (`GlobalExceptionMiddleware`):**
   - Bắt mọi ngoại lệ chưa xử lý từ các tầng sâu và ánh xạ sang chuẩn `ApiResponse<object>.Fail(message, messageCode)` (camelCase JSON):
     - `BusinessRuleException` $\rightarrow$ `400 Bad Request` (`brEx.MessageCode`)
     - `ForbiddenAccessException` $\rightarrow$ `403 Forbidden` (`fbEx.MessageCode`)
     - `ConflictException` $\rightarrow$ `409 Conflict` (`cfEx.MessageCode`)
     - `NotFoundException` $\rightarrow$ `404 Not Found` (`"MSG-NOT-FOUND"`)
     - `UnauthorizedAccessException` $\rightarrow$ `401 Unauthorized` (`"MSG-UNAUTHORIZED"`)
     - Ngoại lệ hệ thống khác $\rightarrow$ `500 Internal Server Error` (`"MSG-SYS-500"`)
2. **Xác thực đa kênh JWT (`JwtBearerEvents.OnMessageReceived`):**
   - Hỗ trợ đồng thời `Authorization: Bearer <token>`, query string `?access_token=...` cho 2 SignalR Hubs (`/hubs/negotiation-chat`, `/hubs/notifications`), và HttpOnly Cookie `accessToken` cho trình duyệt web.
3. **Chặn tài khoản bị khóa tức thời (`AccountStatusGuardMiddleware`):**
   - Đọc `CachedUserAuthSnapshot` từ `IMemoryCache` (TTL 5 phút, key gắn prefix `MemoryAuthStateCacheInvalidator.CacheKeyPrefix`).
   - Khi Staff/Admin khóa tài khoản, `IAuthStateCacheInvalidator.Invalidate(userId)` xóa cache ngay lập tức, khiến mọi JWT còn hạn của user đó bị chặn ngay ở request kế tiếp với mã `BR-AUTH-05` / `MSG-AUTH-04`.
4. **Phân quyền RBAC hạt mịn (`HasPermissionAttribute` & `PermissionAuthorizationHandler`):**
   - Đọc mã quyền từ attribute `[HasPermission("...")]` (chuẩn hóa qua `StaffPermissions.Normalize`).
   - `Admin` mặc định vượt qua mọi quyền (`BR-ADM-02`); `Staff` bắt buộc đang ở trạng thái `ACTIVE` và sở hữu mã quyền trong `staff_permission_assignments`.
5. **Tự động kiểm toán & bảo vệ bất biến tại DB (`SaveChangesInterceptor`):**
   - `AuditableEntityInterceptor`: Tự điền `CreatedAt`, `CreatedBy`, `UpdatedAt`, `UpdatedBy` từ `ICurrentUserService` và tự động chuyển lệnh `EntityState.Deleted` của `BaseAuditableEntity` thành xóa mềm (`IsDeleted = true`, `DeletedAt = utcNow`).
   - `AuditLogImmutabilityInterceptor`: Cưỡng chế `BR-ADM-05`, ném `InvalidOperationException` nếu code cố tình `Update` hoặc `Delete` bảng `AuditLogs`, hoặc sửa các trường bằng chứng ngân hàng gốc trong `PaymentWebhookLogs`.

---

## 3. Luồng Xử lý Bất đồng bộ & Tác vụ Chạy nền (Hosted Services)

Trong `Program.cs` (khi không chạy cờ CLI `--seed-demo` / `--reset-and-seed-demo`), WebApi đăng ký **4 `BackgroundService`**:

| Worker / Job | Vai trò & Cơ chế hoạt động |
| :--- | :--- |
| **`EventBackgroundWorker`** | Đọc liên tục từ `InMemoryChannelEventBus.Reader` (`BoundedChannelOptions(2048)`), chống lặp theo `EventId` (`TryMarkProcessed`), tạo `IServiceScope` mới để gọi `INotificationService.CreateAndPushAsync(...)` cho `SystemNotificationDispatchedEvent` và cô lập ngoại lệ để không làm gián đoạn API chính. |
| **`HandoverExpirationJob` (`JOB-03`)** | Quét định kỳ các `HandoverRequest` ở trạng thái `Pending` đã quá 24 giờ không có phản hồi từ Recycler (`BR-HND-03`), chuyển sang `Expired` và phát thông báo cho Citizen. |
| **`ReceiptAutoCompleteJob` (`JOB-01`)** | Quét định kỳ các `HandoverReceipt` ở trạng thái `PendingConfirmation` quá 24 giờ kể từ lúc Recycler phát hành mà Citizen chưa khiếu nại (`BR-TRD-04`), tự động chốt `Completed`, cộng Điểm Xanh và thưởng phân bón Cây Ảo. |
| **`VoucherExpirationJob`** | Quét định kỳ các voucher đổi quà (`RedemptionTransaction`) quá hạn chưa sử dụng để đánh dấu hết hạn và hoàn trả Điểm Xanh + tồn kho quà (`GiftItem.StockQuantity`). |

---

## 4. Danh mục Tài liệu Luồng Code Backend theo Từng Module

| STT | Mã Module | Tên Module / Phân hệ | Tài liệu chi tiết |
| :---: | :---: | :--- | :--- |
| `01` | **M-01** | Authentication & Account Management | [01_module_authentication_code_flow.md](./01_module_authentication_code_flow.md) |
| `02` | **M-02** | Recycler Onboarding & KYB Verification | [02_module_recycler_onboarding_code_flow.md](./02_module_recycler_onboarding_code_flow.md) |
| `03` | **M-03 & AIS** | AI Waste Classification & Rule Engine (+ FastAPI AI Service) | [03_module_ai_waste_classification_code_flow.md](./03_module_ai_waste_classification_code_flow.md) |
| `04` | **M-04** | Recycler Profile, Pricing & Availability | [04_module_recycler_profile_pricing_availability_code_flow.md](./04_module_recycler_profile_pricing_availability_code_flow.md) |
| `05` | **M-05** | Location-Based Recycler Discovery & Geocoding Proxy | [05_module_location_based_recycler_discovery_code_flow.md](./05_module_location_based_recycler_discovery_code_flow.md) |
| `06` | **M-06** | Handover Request Management | [06_module_handover_request_management_code_flow.md](./06_module_handover_request_management_code_flow.md) |
| `07` | **M-07 & M-09** | Handover Completion, Electronic Receipt & Trade Orders | [07_module_handover_completion_receipt_and_trade_code_flow.md](./07_module_handover_completion_receipt_and_trade_code_flow.md) |
| `08` | **M-08** | In-App Real-Time Negotiation Chatbox (`SignalR`) | [08_module_in_app_realtime_negotiation_chatbox_code_flow.md](./08_module_in_app_realtime_negotiation_chatbox_code_flow.md) |
| `09` | **M-15** | Account, Staff, Governance, Policies, Audit & Analytics | [09_module_account_staff_system_governance_analytics_code_flow.md](./09_module_account_staff_system_governance_analytics_code_flow.md) |
| `10` | **M-12** | In-System Service Packages & VietQR Payment (`PayOS`) | [10_module_in_system_service_packages_vietqr_code_flow.md](./10_module_in_system_service_packages_vietqr_code_flow.md) |
| `11` | **M-13** | AI Misclassification Feedback & Dataset Curation | [11_module_ai_misclassification_feedback_dataset_curation_code_flow.md](./11_module_ai_misclassification_feedback_dataset_curation_code_flow.md) |
| `12` | **M-11** | Rating, Review & Complaint Resolution | [12_module_rating_review_complaint_resolution_code_flow.md](./12_module_rating_review_complaint_resolution_code_flow.md) |
| `13` | **M-10** | Gamification, Virtual Tree Care, Sponsored Ads & Rewards | [13_module_gamification_and_rewards_code_flow.md](./13_module_gamification_and_rewards_code_flow.md) |
| `14` | **M-14** | Blog & Content Management Workflow | [14_module_blog_and_content_management_code_flow.md](./14_module_blog_and_content_management_code_flow.md) |
