# TÀI LIỆU TỔNG QUAN KIẾN TRÚC & LUỒNG THỰC THI CODE BACKEND (ECOLINK CORE API)

**Dự án:** EcoLink – Intelligent Waste Sorting & Trading Platform (`SEP490_G141`)  
**Công nghệ cốt lõi:** `.NET 10` (`ASP.NET Core WebApi`), Entity Framework Core (`Npgsql.EntityFrameworkCore.PostgreSQL` + `NetTopologySuite` PostGIS), `FluentValidation`, `SignalR` WebSocket, `Python FastAPI` (`Ecolink.AiService`)  
**Kiến trúc:** Clean Architecture 4 tầng + Event-Driven In-Memory Bus (`Channel<IIntegrationEvent>`)

---

## 1. Kiến trúc 4 Tầng & Bản đồ Đăng ký Dependency Injection (DI Graph)

Solution `src/Ecolink.Backend` tuân thủ quy tắc phụ thuộc hướng tâm (Dependency Inversion): `Ecolink.WebApi` $\rightarrow$ `Ecolink.Application` & `Ecolink.Infrastructure` $\rightarrow$ `Ecolink.Domain`.

```mermaid
flowchart LR
    WebApi["Ecolink.WebApi\n35 Controller files, 2 SignalR Hubs\nMiddlewares, Security, 4 Hosted Jobs"]
    App["Ecolink.Application\nInterfaces, DTOs, Validators\nApiResponse, Events"]
    Infra["Ecolink.Infrastructure\nApplicationDbContext, Interceptors\nServices, InMemoryChannelEventBus\nExternal Clients"]
    Domain["Ecolink.Domain\nEntities, Enums, Constants\nDomainExceptions"]
    Ai["Ecolink.AiService - Python FastAPI\nYOLO26 Two-Stage + Rules + Curate"]
    Pg["PostgreSQL + PostGIS"]
    Ext["External Services\nCloudflare R2, Gmail SMTP\nPayOS, Nominatim/LocationIQ"]

    WebApi --> App
    WebApi --> Infra
    Infra --> App
    App --> Domain
    Infra --> Domain
    Infra --> Pg
    Infra -. "HttpClient" .-> Ai
    Infra -. "HTTP / SMTP" .-> Ext
```

### 1.1. Đăng ký DI tại `Program.cs` (`Ecolink.WebApi`)
Trong `src/Ecolink.Backend/Ecolink.WebApi/Program.cs`, cấu trúc DI được lắp ghép theo 3 bước chính:

1. **Controllers & Model Binding (`AddControllers` + `ConfigureApiBehaviorOptions`):**
   - Ghi đè `InvalidModelStateResponseFactory`: gom toàn bộ lỗi `ModelState` thành `List<string>` (`"{Key}: {ErrorMessage}"`), bọc trong `ApiResponse<object>.Fail("Dữ liệu đầu vào không hợp lệ.", "MSG-GEN-01", errors)` và trả về `BadRequestObjectResult` (`400 Bad Request`).
2. **Tầng Application (`builder.Services.AddApplicationServices()`):**
   - Định nghĩa tại `Ecolink.Application/DependencyInjection.cs`.
   - Gọi `services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly)` để tự động quét và đăng ký toàn bộ lớp kế thừa `AbstractValidator<T>` (`FluentValidation`) trong assembly `Ecolink.Application`.
3. **Tầng Infrastructure (`builder.Services.AddInfrastructureServices(builder.Configuration)`):**
   - Định nghĩa tại `Ecolink.Infrastructure/DependencyInjection.cs`.
4. **Thành phần WebApi (`SignalR`, `CurrentUserService`, `Auth`, `Authorization`, `HostedServices`):**
   - Kiểm tra cờ CLI `isSeedCli` (`--seed-demo` hoặc `--reset-and-seed-demo`). Nếu chạy CLI seed một lần, hệ thống **không** đăng ký 4 `BackgroundService` mà chạy trực tiếp `DemoDataSeeder.SeedAsync(...)` rồi thoát.

### 1.2. Bảng Toàn bộ Dịch vụ & Lifetime trong DI Container

| Thành phần / Interface | Implementation | Lifetime | File cấu hình | Ghi chú kỹ thuật |
| :--- | :--- | :--- | :--- | :--- |
| `ApplicationDbContext` | `ApplicationDbContext` | `Scoped` | `Infrastructure/DependencyInjection.cs` | `UseNpgsql(..., UseNetTopologySuite())` + 2 Interceptors |
| `AuditableEntityInterceptor` | `AuditableEntityInterceptor` | `Scoped` | `Infrastructure/DependencyInjection.cs` | Cần `ICurrentUserService` (`Scoped`) |
| `AuditLogImmutabilityInterceptor` | `AuditLogImmutabilityInterceptor` | `Singleton` | `Infrastructure/DependencyInjection.cs` | Không phụ thuộc state per-request |
| `IMemoryCache` | `MemoryCache` | `Singleton` | `Infrastructure/DependencyInjection.cs` | Cache Geocoding, Auth Snapshot (5p) |
| `InMemoryChannelEventBus` & `IEventBus` | `InMemoryChannelEventBus` | `Singleton` | `Infrastructure/DependencyInjection.cs` | `BoundedChannelOptions(2048)` dùng chung toàn app |
| `IAiVisionClient` | `AiVisionHttpClient` | `Transient` (`AddHttpClient`) | `Infrastructure/DependencyInjection.cs` | Typed `HttpClient` gọi `AiService:BaseUrl` |
| `IGeocodingProxyService` | `GeocodingProxyService` | `Transient` (`AddHttpClient`) | `Infrastructure/DependencyInjection.cs` | `client.Timeout = 8s` |
| `IFileStorageService` | `CloudflareR2StorageService` | `Transient` (`AddHttpClient`) | `Infrastructure/DependencyInjection.cs` | Typed `HttpClient` ký AWS SigV4 |
| `IPayOsService` | `PayOsService` | `Singleton` | `Infrastructure/DependencyInjection.cs` | Ký HMAC-SHA256 & gọi API PayOS |
| `IAuthStateCacheInvalidator` | `MemoryAuthStateCacheInvalidator` | `Singleton` | `Infrastructure/DependencyInjection.cs` | Xóa cache `auth_snapshot:{userId}` |
| `ICurrentUserService` | `CurrentUserService` | `Scoped` | `WebApi/Program.cs` | Đọc `HttpContext.User` qua `IHttpContextAccessor` |
| `INegotiationChatNotifier` | `SignalRNegotiationChatNotifier` | `Scoped` | `WebApi/Program.cs` | Bọc `IHubContext<NegotiationChatHub>` |
| `INotificationRealtimeNotifier` | `SignalRNotificationNotifier` | `Scoped` | `WebApi/Program.cs` | Bọc `IHubContext<NotificationHub>` |
| `IAuthorizationHandler` | `PermissionAuthorizationHandler` | `Scoped` | `WebApi/Program.cs` | Đọc `ApplicationDbContext` & `IMemoryCache` |
| Toàn bộ Domain Services (`IAuthService`, `IRecyclerOnboardingService`, `IWasteRuleEngineService`, `IAiFeedbackService`, `IAiDatasetCurationService`, `IRecyclerManagementService`, `IGeoMatchingService`, `IHandoverRequestService`, `IHandoverReceiptService`, `ITradeTransactionService`, `INegotiationChatService`, `INotificationService`, `IPaymentService`, `IServicePackageService`, `ISubscriptionEntitlementService`, `IAdminReconciliationService`, `IAuditLogService`, `IAccountGovernanceService`, `IStaffManagementService`, `IStaffAttendanceService`, `IAdminAnalyticsService`, `IReviewService`, `IComplaintService`, `IBlogPostService`, `IGamificationService`, `IPointsService`, `IGamificationConfigService`, `ICheckinService`, `IGiftService`, `IVirtualTreeService`, `IEcoFactService`, `ILeaderboardService`, `IPlatformPolicyService`, `ITokenService`, `IEmailService`, `DemoDataSeeder`) | Các lớp `*Service` tương ứng | `Scoped` | `Infrastructure/DependencyInjection.cs` | Gắn chặt vòng đời `ApplicationDbContext` |
| `EventBackgroundWorker`, `HandoverExpirationJob`, `ReceiptAutoCompleteJob`, `VoucherExpirationJob` | `BackgroundService` | `Singleton` (`AddHostedService`) | `WebApi/Program.cs` | Chỉ đăng ký khi `!isSeedCli` |

---

## 2. Pipeline HTTP Request, Xác thực, Phân quyền & Chuẩn Phản hồi (`Program.cs`)

Thứ tự Middleware trong `Program.cs` được cấu hình nghiêm ngặt:
`GlobalExceptionMiddleware` $\rightarrow$ `UseCors("AllowAll")` $\rightarrow$ `UseAuthentication()` $\rightarrow$ `AccountStatusGuardMiddleware` $\rightarrow$ `UseAuthorization()` $\rightarrow$ `UseSwagger` / `UseSwaggerUI` $\rightarrow$ `MapGet("/health")` / `MapControllers()` / `MapHub<NegotiationChatHub>("/hubs/negotiation-chat")` / `MapHub<NotificationHub>("/hubs/notifications")`.

```mermaid
sequenceDiagram
    autonumber
    actor Client
    participant ExMW as GlobalExceptionMiddleware
    participant Jwt as JwtBearer + OnMessageReceived
    participant Guard as AccountStatusGuardMiddleware
    participant Authz as PermissionAuthorizationHandler
    participant Ctrl as Controller
    participant Val as FluentValidation
    participant Svc as Infrastructure Service
    participant Db as ApplicationDbContext
    participant Int as SaveChangesInterceptors
    participant Bus as InMemoryChannelEventBus

    Client->>ExMW: HTTP Request (Bearer / Cookie / ?access_token=)
    ExMW->>Jwt: await _next(context) trong try-catch
    Jwt->>Jwt: OnMessageReceived trích xuất token (SignalR query, Header, hoặc Cookie "accessToken")
    Jwt->>Jwt: ValidateIssuer, ValidateAudience, SigningKey, Lifetime (ClockSkew = 0)
    Jwt->>Guard: Forward HttpContext.User
    alt User đã xác thực và path không phải /health hoặc /api/v1/auth/logout
        Guard->>Guard: UserAuthSnapshotLoader.LoadAsync(userId, db, cache) - TTL 5 phút
        alt Status == Suspended / Deactivated / Locked (LockoutUntil > UtcNow)
            Guard-->>ExMW: throw ForbiddenAccessException("BR-AUTH-05", "MSG-AUTH-04", ...)
            ExMW-->>Client: HTTP 403 ApiResponse.Fail
        end
    end
    Guard->>Authz: Kiểm tra [Authorize] / [HasPermission("...")]
    alt Không phải Admin và (Staff không ACTIVE hoặc thiếu PermissionCode)
        Authz-->>ExMW: throw ForbiddenAccessException("BR-ADM-02", "MSG-ADM-04", ...)
        ExMW-->>Client: HTTP 403 ApiResponse.Fail
    else Hợp lệ
        Authz->>Ctrl: Invoke Action
        Ctrl->>Val: ValidateAsync(request, ct)
        alt Validation lỗi
            Ctrl-->>Client: HTTP 400 ApiResponse.Fail(..., "MSG-GEN-01", errors)
        else Dữ liệu hợp lệ
            Ctrl->>Svc: Gọi nghiệp vụ qua Interface
            Svc->>Db: Truy vấn / Biến đổi thực thể
            Db->>Int: SavingChangesAsync() -> AuditableEntityInterceptor + AuditLogImmutabilityInterceptor
            Int-->>Db: Điền CreatedAt/CreatedBy/UpdatedAt/UpdatedBy, Soft Delete, Chặn sửa AuditLog
            Db-->>Svc: Commit PostgreSQL
            Svc--)Bus: PublishAsync(SystemNotificationDispatchedEvent)
            Svc-->>Ctrl: Trả DTO kết quả
            Ctrl-->>Client: HTTP 200/201 ApiResponse<T>.Ok(data, message, messageCode)
        end
    end
```

### 2.1. Khung Phản hồi Chuẩn `ApiResponse<T>` (`Ecolink.Application/Common/ApiResponse.cs`)
Mọi endpoint REST chuẩn của hệ thống đều trả về cấu trúc JSON camelCase sau:

| Thuộc tính C# | Kiểu dữ liệu | Ý nghĩa |
| :--- | :--- | :--- |
| `Success` | `bool` | `true` khi thành công (`Ok`), `false` khi thất bại (`Fail`) |
| `MessageCode` | `string?` | Mã thông điệp chuẩn hóa (`MSG-AUTH-01`, `MSG-MTH-03`, `MSG-CLS-01`, `MSG-GEN-01`, `MSG-SYS-500`...) |
| `Message` | `string?` | Thông báo tiếng Việt hiển thị cho người dùng |
| `Data` | `T?` | Payload chính (DTO đơn lẻ hoặc `PagedResult<T>`) |
| `Errors` | `List<string>?` | Danh sách lỗi chi tiết khi validation thất bại |
| `Timestamp` | `DateTime` | Thời điểm UTC sinh phản hồi (`DateTime.UtcNow`) |

### 2.2. Ánh xạ Ngoại lệ trong `GlobalExceptionMiddleware` (`Ecolink.WebApi/Middlewares/GlobalExceptionMiddleware.cs`)
Khi bất kỳ tầng nào ném ngoại lệ (`Ecolink.Domain/Exceptions/DomainExceptions.cs`), `GlobalExceptionMiddleware.HandleExceptionAsync` bắt tập trung và serialize `ApiResponse<object>.Fail(message, messageCode)` với `JsonNamingPolicy.CamelCase`:

| Loại Exception | HTTP Status | `MessageCode` trả về | Mức Log |
| :--- | :--- | :--- | :--- |
| `BusinessRuleException` | `400 Bad Request` | `brEx.MessageCode` (vd `MSG-AUTH-01`, `MSG-SRT-03`) | `LogWarning` |
| `ForbiddenAccessException` | `403 Forbidden` | `fbEx.MessageCode` (vd `MSG-AUTH-04`, `MSG-ADM-04`) | `LogWarning` |
| `ConflictException` | `409 Conflict` | `cfEx.MessageCode` (vd `MSG-CLS-06`, `MSG-SRT-02`) | `LogWarning` |
| `NotFoundException` | `404 Not Found` | `"MSG-NOT-FOUND"` | `LogWarning` |
| `UnauthorizedAccessException` | `401 Unauthorized` | `"MSG-UNAUTHORIZED"` | `LogWarning` |
| Mọi `Exception` khác | `500 Internal Server Error` | `"MSG-SYS-500"` (ẩn stack trace, trả thông báo chung) | `LogError` |

### 2.3. Chuỗi Bảo mật Xác thực & Phân quyền (`JwtBearer`, `AccountStatusGuardMiddleware`, `PermissionAuthorizationHandler`)
1. **Đa kênh trích xuất JWT (`JwtBearerEvents.OnMessageReceived`):**
   - Nếu đường dẫn bắt đầu bằng `/hubs/negotiation-chat` hoặc `/hubs/notifications` và có query `?access_token=...` $\rightarrow$ gán `context.Token = accessToken`.
   - Nếu `context.Token` còn trống và header `Authorization` rỗng $\rightarrow$ đọc HttpOnly Cookie `"accessToken"`.
   - Tham số kiểm tra: `ValidateIssuer = true`, `ValidateAudience = true`, `ValidateIssuerSigningKey = true` (`HMAC-SHA256`), `ValidateLifetime = true`, `ClockSkew = TimeSpan.Zero` (hết hạn chính xác từng giây).
2. **Chặn tài khoản bị khóa tức thời (`AccountStatusGuardMiddleware` + `UserAuthSnapshotLoader`):**
   - Bỏ qua `/health` và `/api/v1/auth/logout`.
   - Lấy `userId` từ claim `ClaimTypes.NameIdentifier` hoặc `"sub"`.
   - Gọi `UserAuthSnapshotLoader.LoadAsync(userId, db, cache)`: kiểm tra `IMemoryCache` theo key `"auth_snapshot:{userId}"` (`MemoryAuthStateCacheInvalidator.CacheKeyPrefix`). Nếu miss cache, truy vấn `dbContext.Users.AsNoTracking()` lấy `Role`, `Status`, `LockoutUntil`, `StaffProfile.Status`, `StaffProfile.Permissions` rồi lưu cache **5 phút**.
   - Nếu `Status` là `Suspended`, `Deactivated`, hoặc `Locked` với `LockoutUntil > DateTime.UtcNow` $\rightarrow$ ném `ForbiddenAccessException("BR-AUTH-05", "MSG-AUTH-04", ...)` $\rightarrow$ `403 Forbidden`.
   - Khi Staff/Admin khóa hoặc sửa quyền tài khoản trong Module `M-15`, gọi `IAuthStateCacheInvalidator.InvalidateUserAuthState(userId)` để ép request kế tiếp nạp lại snapshot mới từ DB ngay lập tức.
3. **Phân quyền RBAC hạt mịn (`HasPermissionAttribute` & `PermissionAuthorizationHandler`):**
   - Trong `Program.cs`, vòng lặp qua `StaffPermissions.AllCodes` (`REVIEW_AI`, `CURATE_DATASET`, `VERIFY_RECYCLER`, `HANDLE_COMPLAINT`, `MANAGE_ACCOUNTS`, `MANAGE_BLOG`, `MANAGE_INVENTORY`) đăng ký policy `"Permission:{CODE}"`.
   - `[HasPermission("...")]` chuẩn hóa alias (ví dụ `partner.verify` $\rightarrow$ `VERIFY_RECYCLER`) qua `StaffPermissions.Normalize`.
   - `PermissionAuthorizationHandler.HandleRequirementAsync`:
     - Nếu `snapshot.Status` là `Suspended` hoặc `Deactivated` $\rightarrow$ ném `ForbiddenAccessException("BR-AUTH-05", "MSG-AUTH-04", ...)`.
     - Nếu `snapshot.Role == UserRole.Admin` $\rightarrow$ `context.Succeed(requirement)` (Admin toàn quyền theo `BR-ADM-02`).
     - Nếu `snapshot.Role == UserRole.Staff`, `StaffStatus == "ACTIVE"` và `snapshot.Permissions.Contains(requirement.PermissionCode)` $\rightarrow$ `context.Succeed(requirement)`.
     - Ngược lại $\rightarrow$ ném `ForbiddenAccessException("BR-ADM-02", "MSG-ADM-04", ...)`.

---

## 3. Tầng Persistence: `ApplicationDbContext` & EF Core Interceptors

### 3.1. `ApplicationDbContext` (`Ecolink.Infrastructure/Data/ApplicationDbContext.cs`)
- Tích hợp `PostgreSQL` + extension `postgis` (`modelBuilder.HasPostgresExtension("postgis")`) và `NetTopologySuite` để lưu/truy vấn tọa độ `Point` (`SRID 4326`).
- Khai báo `42` `DbSet<T>` cho toàn bộ phân hệ (Users, RecyclerProfiles, StaffProfiles, StaffPermissionAssignments, RefreshTokens, PasswordResetTokens, UserEcoProfiles, RecyclerPrices, HandoverRequests, HandoverRequestItems, HandoverReceipts, TradeOrders, ChatMessages, TransactionReceipts, WasteCategories, SortingRules, AiScanHistories, AIFeedbackLogs, AiDatasetItems, AiDatasetVersions, AiDatasetVersionItems, Notifications, BlogPosts, PlatformPolicySections, AuditLogs, AccountModerationLogs, StaffAttendances, ServicePackages, ServiceOrders, UserSubscriptions, PaymentWebhookLogs, TransactionReviews, TransactionComplaints, UserPointWallets, PointTransactions, DailyCheckinLogs, VirtualTreeProgresses, Gifts, GiftRedemptions, EcoFacts, GamificationConfigs, PointRateRules, TreeLevelThresholds, LeaderboardCycles, CollectionPartners, AcceptedMaterials) và 2 PostgreSQL sequences (`seq_handover_request_code`, `seq_handover_receipt_code`).

### 3.2. `AuditableEntityInterceptor` (`Ecolink.Infrastructure/Data/Interceptors/AuditableEntityInterceptor.cs`)
Chặn `SavingChanges` / `SavingChangesAsync` trên mọi thực thể kế thừa `BaseAuditableEntity`:
- Lấy `currentUserId = _currentUserService?.UserId?.ToString() ?? "System"`.
- `EntityState.Added`: tự gán `CreatedAt = DateTime.UtcNow`, `CreatedBy = currentUserId`, `IsDeleted = false`.
- `EntityState.Modified`: tự gán `UpdatedAt = DateTime.UtcNow`, `UpdatedBy = currentUserId`.
- `EntityState.Deleted`: chuyển sang **Soft Delete** (`entry.State = EntityState.Modified`, `IsDeleted = true`, `DeletedAt = DateTime.UtcNow`, `UpdatedBy = currentUserId`).

### 3.3. `AuditLogImmutabilityInterceptor` (`Ecolink.Infrastructure/Data/Interceptors/AuditLogImmutabilityInterceptor.cs`)
Cưỡng chế quy tắc bất biến `BR-ADM-05` ở tầng EF Core:
- Nếu bất kỳ `AuditLog` nào có `EntityState.Modified` hoặc `EntityState.Deleted` $\rightarrow$ ném `InvalidOperationException`.
- Nếu `PaymentWebhookLog` bị `Deleted` hoặc bị sửa các trường bằng chứng gốc (`WebhookCode`, `IdempotencyKey`, `GatewaySource`, `ReceivedAmountVnd`, `BankReference`, `TransferDescription`, `SignatureValid`, `RawPayload`, `ReceivedAt`) $\rightarrow$ ném `InvalidOperationException`.

---

## 4. Luồng Bất đồng bộ EventBus, Thông báo SignalR & Hosted Jobs

### 4.1. Luồng `InMemoryChannelEventBus` $\rightarrow$ `EventBackgroundWorker` $\rightarrow$ `NotificationService` $\rightarrow$ `NotificationHub`

```mermaid
sequenceDiagram
    autonumber
    participant Svc as Business Service (M-02, M-06, M-07, M-11, M-12, M-13, M-14, M-15)
    participant Bus as InMemoryChannelEventBus (Singleton)
    participant Worker as EventBackgroundWorker (BackgroundService)
    participant NtfSvc as NotificationService (Scoped)
    participant DB as PostgreSQL (Notifications)
    participant Notifier as SignalRNotificationNotifier
    participant Hub as NotificationHub (/hubs/notifications)

    Svc->>Bus: PublishAsync(SystemNotificationDispatchedEvent)
    Bus->>Bus: _channel.Writer.WriteAsync(integrationEvent) (<1ms, non-blocking)
    Bus-->>Svc: ValueTask hoàn tất (API trả HTTP response ngay)

    loop ReadAllAsync(stoppingToken)
        Worker->>Bus: Đọc event từ _eventBus.Reader
        Worker->>Bus: TryMarkProcessed(integrationEvent.EventId)
        alt EventId đã tồn tại trong _processedEvents
            Worker->>Worker: Bỏ qua để đảm bảo Idempotency
        else Event mới
            Worker->>NtfSvc: CreateAndPushAsync(RecipientUserId, Title, Message, NotificationType, ReferenceType, ReferenceId)
            NtfSvc->>NtfSvc: MaskSensitivePii() che SĐT/Email theo BR-NTF-05
            NtfSvc->>DB: INSERT Notification + CountAsync(!IsRead)
            NtfSvc->>Notifier: PushNotificationAsync(userId, NotificationDto, unreadCount)
            Notifier->>Hub: Clients.Group("user:{userId:D}").SendAsync("ReceiveNotification", dto)
            Notifier->>Hub: Clients.Group("user:{userId:D}").SendAsync("UnreadCountUpdated", new { unreadCount })
        end
    end
```

- **`InMemoryChannelEventBus` (`Ecolink.Infrastructure/Messaging/InMemoryChannelEventBus.cs`):** Tạo `Channel.CreateBounded<IIntegrationEvent>(2048)` với `BoundedChannelFullMode.Wait`, `SingleReader = true`, `SingleWriter = false`. Lưu dấu `EventId` trong `ConcurrentDictionary<Guid, DateTime> _processedEvents` (tự dọn các mục cũ hơn 1 giờ khi vượt `10_000` phần tử) để chống xử lý trùng lặp.
- **`EventBackgroundWorker` (`Ecolink.WebApi/Services/EventBackgroundWorker.cs`):** Mỗi event đọc ra được xử lý trong một `IServiceScope` mới (`_scopeFactory.CreateScope()`), bọc `try-catch` cô lập lỗi (`fault-isolation`) để ngoại lệ ở side-effect không làm dừng worker hoặc ảnh hưởng luồng HTTP chính.
- **`NotificationService` (`Ecolink.Infrastructure/Services/NotificationService.cs`):** Tự động lọc che SĐT/Email qua `MaskSensitivePii(...)` (`BR-NTF-05`), lưu bền vững vào bảng `Notifications`, đếm `unreadCount` và gọi `SignalRNotificationNotifier` đẩy đồng thời 2 sự kiện SignalR `"ReceiveNotification"` và `"UnreadCountUpdated"` vào group `"user:{userId:D}"`.
- **2 SignalR Hubs trong `Program.cs`:**
  - `/hubs/notifications` (`NotificationHub`): đẩy thông báo hệ thống thời gian thực.
  - `/hubs/negotiation-chat` (`NegotiationChatHub`): thương lượng giá/khối lượng/khung giờ theo phòng `"order:{orderId:D}"` và group người dùng `"user:{userId:D}"` (kiểm tra quyền phòng qua `INegotiationChatService.VerifyChatRoomAccessAsync`).

### 4.2. Các Tác vụ Nền Định kỳ (`BackgroundService`)

| Job Class | Mã Job | Chu kỳ / Thời điểm chạy | Giao tiếp Service & Hành động | Quy tắc nghiệp vụ |
| :--- | :--- | :--- | :--- | :--- |
| **`HandoverExpirationJob`** | `JOB-03` | Chờ 30s lúc khởi động, lặp mỗi **30 phút** | Tạo scope gọi `IHandoverRequestService.ExpirePendingAsync(TimeSpan.FromHours(24), ct)` | Chuyển đơn `Pending` quá **24 giờ** không phản hồi sang `Expired` (`BR-HND-03`) |
| **`ReceiptAutoCompleteJob`** | `JOB-01` | Chờ 45s lúc khởi động, lặp mỗi **60 phút** | Tạo scope gọi `IHandoverReceiptService.AutoCompleteExpiredAsync(TimeSpan.FromHours(48), ct)` | Tự chốt hoàn tất biên nhận chờ người dân xác nhận quá **48 giờ**, cộng điểm & thưởng phân bón (`BR-HND-07`, `BR-GAM-01`) |
| **`VoucherExpirationJob`** | `JOB-12` | Chờ 60s lúc khởi động, sau đó chạy lúc **00:05 ICT** mỗi ngày | Tạo scope gọi `IGiftService.ExpireVouchersAsync(ct)` | Đánh dấu `Expired` các voucher đổi quà đã quá hạn sử dụng (`BR-GAM-05`) |
| **`EventBackgroundWorker`** | — | Chạy liên tục (`ReadAllAsync`) | Tiêu thụ `InMemoryChannelEventBus` gọi `INotificationService.CreateAndPushAsync(...)` | Xử lý bất đồng bộ `SystemNotificationDispatchedEvent` |

---

## 5. Ma trận Giao tiếp Liên Module & Danh mục Tài liệu Chi tiết

### 5.1. Ma trận Giao tiếp Liên Module Toàn Hệ thống

| Module | Giao tiếp Đồng bộ (DI / HTTP / DB) | Giao tiếp Bất đồng bộ (`IEventBus` / SignalR / Job) |
| :--- | :--- | :--- |
| **M-01 Auth** | Đọc `UserSubscriptions` qua `ServicePackageHelpers.AggregateEntitlements`; đọc `StaffProfiles`/`StaffPermissionAssignments`; gọi `JwtTokenService` & `GmailSmtpEmailService`; khởi tạo `UserEcoProfile` & `RecyclerProfile` | Không phát event; thay đổi mật khẩu/khóa làm mới trạng thái kiểm tra tại `AccountStatusGuardMiddleware` |
| **M-02 Onboarding** | Gọi `CloudflareR2StorageService` (AWS SigV4 PUT), `GmailSmtpEmailService`; cập nhật `User.Role`, `RecyclerProfile`, khởi tạo `RecyclerPrice` | Phát `SystemNotificationDispatchedEvent` (`"KYB_VERIFICATION"`) khi duyệt/từ chối |
| **M-03 & AIS** | `WasteScanController` gọi `AiVisionHttpClient` $\rightarrow$ FastAPI (`POST /api/v1/classify`, `GET /api/v1/models`), `AiFeedbackService` (upload R2, lưu `AiScanHistories`, tự đẩy OOD vào `AiDatasetItems`, gọi `TreeCareShared.TryAwardDailyScanFertilizerAsync`), `WasteRuleEngineService` (`ConcurrentDictionary` + `WasteCategories`/`SortingRules` + `PUT /api/v1/rules`); `WasteCategoryController` gọi `RecyclerManagementService` $\rightarrow$ `InvalidateRuleCacheAsync` & `IAuditLogService` | Không qua `EventBus`; đồng bộ quy tắc tức thời qua HTTP `PUT /api/v1/rules` sang FastAPI |
| **M-04 Recycler Mgmt** | Đọc/ghi `RecyclerProfile`, `RecyclerPrice`, `WasteCategories`; gọi `WasteRuleEngineService.InvalidateRuleCacheAsync`, `IAuditLogService` | Phục vụ dữ liệu trực tiếp cho `M-05` (`GeoMatchingService`), `M-06`, `M-07` |
| **M-05 Discovery** | `GeoMatchingService` truy vấn không gian PostGIS `ST_DWithin` trên `RecyclerProfiles` + `RecyclerPrices` + `UserSubscriptions` (huy hiệu Pro / ghim nổi bật); `GeocodingProxyService` gọi Nominatim/LocationIQ kèm `IMemoryCache` | Không |
| **M-06 Handover Request** | Kiểm tra `RecyclerProfile`, `WasteCategories`, `HandoverRequests`; gọi `HandoverExpirationJob` (`JOB-03`) | Phát `SystemNotificationDispatchedEvent` khi tạo/nhận/hủy/hết hạn đơn |
| **M-07 & M-09 Receipt & Trade** | Chốt `HandoverReceipt`, đồng bộ `TradeOrder`; gọi `IPointsService` / `IGamificationService` cộng điểm & phân bón; gọi `ReceiptAutoCompleteJob` (`JOB-01`) | Phát `SystemNotificationDispatchedEvent` khi phát hành/xác nhận biên nhận |
| **M-08 Chat** | `NegotiationChatService` cập nhật đề xuất giá/lịch trên `HandoverRequest` & upload ảnh lên `IFileStorageService` | `NegotiationChatHub` (`/hubs/negotiation-chat`) phát tin nhắn/proposal thời gian thực + phát `SystemNotificationDispatchedEvent` |
| **M-15 Governance** | `AccountGovernanceService` gọi `IAuthStateCacheInvalidator.InvalidateUserAuthState`, `IAuditLogService`, `GmailSmtpEmailService`; `AdminAnalyticsService` tổng hợp toàn DB | Phát `SystemNotificationDispatchedEvent` khi cảnh cáo/khóa tài khoản |
| **M-12 Service Packages** | `PayOsService` tạo link VietQR & xác thực webhook; `PaymentWebhookLog` được bảo vệ bởi `AuditLogImmutabilityInterceptor`; `ServicePackageHelpers.ActivateSubscriptionForOrderAsync` | Phát `SystemNotificationDispatchedEvent` khi thanh toán thành công |
| **M-13 AI Curation** | `AiFeedbackService` & `AiDatasetCurationService` gọi `AiVisionHttpClient` (`POST /api/v1/datasets/curate`, `POST /api/v1/models/reload`) và `IAuditLogService` | Phát `SystemNotificationDispatchedEvent` thông báo kết quả thẩm định báo cáo sai |
| **M-11 Review & Complaint** | `ReviewService` cập nhật `RecyclerProfile.AverageRating`/`TotalReviews` (dùng bởi `M-05` & điều kiện gói Pro `M-12`); `ComplaintService` chuyển `HandoverRequest` sang `Disputed` | Phát `SystemNotificationDispatchedEvent` khi có đánh giá/khiếu nại/phán quyết |
| **M-10 Gamification** | `PointsService`, `CheckinService`, `VirtualTreeService`, `GiftService`, `LeaderboardService` đọc/ghi `UserEcoProfile`, `UserPointWallet`, `VirtualTreeProgress`; gọi `VoucherExpirationJob` (`JOB-12`) | Phát `SystemNotificationDispatchedEvent` khi nhận thưởng/đổi quà |
| **M-14 Blog** | `BlogPostService` upload ảnh qua `IFileStorageService`, ghi `BlogPosts` & `IAuditLogService` | Phát `SystemNotificationDispatchedEvent` khi Admin duyệt/từ chối bài viết |

### 5.2. Danh mục Tài liệu Luồng Code Chi tiết (14 Modules)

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
