# TÀI LIỆU LUỒNG CODE MODULE M-06: QUẢN LÝ YÊU CẦU THU GOM (HANDOVER REQUEST MANAGEMENT)

**Mã Module:** `M-06` (`FE-07` — `U-06`, `U-07`, `R-03`, `R-04`, `JOB-03`)  
**Vai trò tham gia (RBAC):** `Citizen / User` (`[Authorize(Roles = "User,Citizen")]` trên `HandoverRequestController`), `Recycler / Collector` (`[Authorize(Roles = "Recycler,Collector")]` trên `RecyclerHandoverController`), và Background Worker `HandoverExpirationJob` (`JOB-03`).

---

## 1. Bản đồ Thành phần Mã nguồn & Kiến trúc Class / Dependency Injection (Clean Architecture & DI Graph)

### 1.1. Bản đồ Thành phần theo 4 Tầng Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `HandoverRequestController`, `RecyclerHandoverController`, `HandoverExpirationJob`, `CurrentUserService` | `Ecolink.WebApi/Controllers/HandoverRequestController.cs`, `Ecolink.WebApi/Controllers/RecyclerHandoverController.cs`, `Ecolink.WebApi/Services/HandoverExpirationJob.cs`, `Ecolink.WebApi/Services/CurrentUserService.cs` |
| **`Ecolink.Application`** | `IHandoverRequestService`, `ICurrentUserService`, `IEventBus`, `HandoverDtos`, `SystemNotificationDispatchedEvent` | `Ecolink.Application/Interfaces/IHandoverRequestService.cs`, `Ecolink.Application/Interfaces/ICurrentUserService.cs`, `Ecolink.Application/Common/EventBusContracts.cs`, `Ecolink.Application/Dtos/HandoverDtos.cs`, `Ecolink.Application/Events/SystemNotificationEvents.cs` |
| **`Ecolink.Infrastructure`** | `HandoverRequestService`, `HandoverTradeSyncHelper`, `GamErrors`, `InMemoryChannelEventBus`, `ApplicationDbContext`, `HandoverRequestConfiguration`, `HandoverRequestItemConfiguration` | `Ecolink.Infrastructure/Services/HandoverRequestService.cs`, `Ecolink.Infrastructure/Services/HandoverTradeSyncHelper.cs`, `Ecolink.Infrastructure/Services/GamificationCommon.cs`, `Ecolink.Infrastructure/Messaging/InMemoryChannelEventBus.cs`, `Ecolink.Infrastructure/Data/Configurations/HandoverRequestConfiguration.cs` |
| **`Ecolink.Domain`** | `HandoverRequest`, `HandoverRequestItem`, `HandoverReceipt`, `RecyclerProfile`, `RecyclerPrice`, `WasteCategory`, `TradeOrder`, `ChatMessage`, `User`, `HandoverStatus`, `OrderStatus`, `PriceStatus` | `Ecolink.Domain/Entities/HandoverRequest.cs`, `Ecolink.Domain/Entities/AuthEntities.cs`, `Ecolink.Domain/Entities/TradeEntities.cs`, `Ecolink.Domain/Enums/HandoverStatus.cs`, `Ecolink.Domain/Enums/DomainEnums.cs` |

### 1.2. Sơ đồ Kiến trúc Dependency Injection (`flowchart LR`)

```mermaid
flowchart LR
    HRC["HandoverRequestController<br/>(/api/v1/handover-requests)"] -->|inject| IHRS["IHandoverRequestService"]
    HRC -->|inject| ICUS["ICurrentUserService"]

    RHC["RecyclerHandoverController<br/>(/api/v1/recycler/handover-requests)"] -->|inject| IHRS
    RHC -->|inject| ICUS

    JOB3["HandoverExpirationJob<br/>(BackgroundService / JOB-03)"] -->|IServiceScopeFactory.CreateScope| IHRS
    JOB3 -->|inject| LOGJ["ILogger&lt;HandoverExpirationJob&gt;"]

    IHRS -.->|Scoped DI| HRS["HandoverRequestService"]
    HRS -->|inject| DB["ApplicationDbContext<br/>(PostgreSQL + Sequences)"]
    HRS -->|inject| LOGS["ILogger&lt;HandoverRequestService&gt;"]
    HRS -->|inject optional| BUS["IEventBus<br/>(InMemoryChannelEventBus)"]
    HRS -->|static call| SYNC["HandoverTradeSyncHelper<br/>(2-Way Sync M-06 <-> M-08/M-09)"]

    BUS -.->|Channel Event| WRK["EventBackgroundWorker<br/>-> NotificationService -> SignalR"]
```

### 1.3. Chi tiết Constructor Dependencies & Trách nhiệm Từng Thành phần

| Lớp / Thành phần | Tham số Constructor (Exact DI Parameters) | Lifetime | Trách nhiệm cốt lõi |
| :--- | :--- | :--- | :--- |
| **`HandoverRequestController`** | `IHandoverRequestService service`, `ICurrentUserService currentUser` | Per-Request | Điểm vào API phía Citizen (`U-06`, `U-07`): tạo yêu cầu, xem danh sách/chi tiết, cập nhật khi còn `Pending`, hủy đơn. |
| **`RecyclerHandoverController`** | `IHandoverRequestService service`, `ICurrentUserService currentUser` | Per-Request | Điểm vào API phía Recycler (`R-03`, `R-04`): xem yêu cầu đến của riêng mình, chấp nhận (`Accept`), từ chối (`Reject`), hủy lịch hẹn (`Cancel`). |
| **`HandoverExpirationJob`** | `IServiceScopeFactory scopes`, `ILogger<HandoverExpirationJob> logger` | `HostedService` (`Singleton`) | Chạy nền sau khởi động `30 giây`, lặp mỗi `30 phút`, mở scope DI mới gọi `ExpirePendingAsync(TimeSpan.FromHours(24), stoppingToken)`. |
| **`HandoverRequestService`** | `ApplicationDbContext db`, `ILogger<HandoverRequestService> logger`, `IEventBus? eventBus = null` | `Scoped` | Thực thi toàn bộ quy tắc nghiệp vụ yêu cầu thu gom, sinh mã từ sequence PostgreSQL, đồng bộ hai chiều `TradeOrder` qua `HandoverTradeSyncHelper`, bảo vệ thông tin liên hệ trước khi chấp nhận (`BR-HND-08`) và phát sự kiện thông báo bất đồng bộ. |
| **`HandoverTradeSyncHelper`** | `internal static class` | Static Helper | Đồng bộ hai chiều dùng chung `Guid Id` (`HandoverRequest.Id == TradeOrder.Id`), khóa `AgreedPricePerKg`, quy đổi trạng thái `HandoverStatus` ↔ `OrderStatus` và ghi tin nhắn hệ thống vào `ChatMessages`. |

---

## 2. Bảng Ánh xạ Toàn bộ API Endpoints ↔ Hàm Controller ↔ Hàm Service ↔ Kết quả Trả về

### 2.1. Endpoints Phía Người dân (`HandoverRequestController` — `api/v1/handover-requests`)

| HTTP & Route | Phân quyền (RBAC) | Hàm Controller | Interface & Service Method | HTTP Status & Kết quả Trả về |
| :--- | :--- | :--- | :--- | :--- |
| `POST /api/v1/handover-requests` | `[Authorize(Roles = "User,Citizen")]` | `Task<IActionResult> Create([FromBody] CreateHandoverRequest request, CancellationToken ct)` | `IHandoverRequestService.CreateAsync(Guid userId, CreateHandoverRequest request, CancellationToken ct = default)` | `201 Created` (`CreatedAtAction(nameof(GetById), new { id = data.Id }, body)`) → `ApiResponse<HandoverRequestDto>` (`MessageCode = "MSG-HND-01"`) |
| `GET /api/v1/handover-requests` | `[Authorize(Roles = "User,Citizen")]` | `Task<IActionResult> GetMine([FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] string? search = null, CancellationToken ct = default)` | `IHandoverRequestService.GetUserRequestsAsync(Guid userId, string? status, int page, int pageSize, string? search, CancellationToken ct = default)` | `200 OK` → `ApiResponse<HandoverPagedResult<HandoverRequestDto>>` |
| `GET /api/v1/handover-requests/{id:guid}` | `[Authorize(Roles = "User,Citizen")]` | `Task<IActionResult> GetById(Guid id, CancellationToken ct)` | `IHandoverRequestService.GetUserRequestAsync(Guid userId, Guid requestId, CancellationToken ct = default)` | `200 OK` → `ApiResponse<HandoverRequestDto>` (`404` nếu không tồn tại hoặc không thuộc `userId`) |
| `PUT /api/v1/handover-requests/{id:guid}` | `[Authorize(Roles = "User,Citizen")]` | `Task<IActionResult> Update(Guid id, [FromBody] UpdateHandoverRequest request, CancellationToken ct)` | `IHandoverRequestService.UpdateAsync(Guid userId, Guid requestId, UpdateHandoverRequest request, CancellationToken ct = default)` | `200 OK` → `ApiResponse<HandoverRequestDto>` (`Message = "Cập nhật yêu cầu bàn giao thành công."`) |
| `POST /api/v1/handover-requests/{id:guid}/cancel` | `[Authorize(Roles = "User,Citizen")]` | `Task<IActionResult> Cancel(Guid id, [FromBody] HandoverReasonRequest request, CancellationToken ct)` | `IHandoverRequestService.CancelByUserAsync(Guid userId, Guid requestId, string reason, CancellationToken ct = default)` | `200 OK` → `ApiResponse<HandoverRequestDto>` (`MessageCode = "MSG-HND-06"` nếu hủy muộn, `"MSG-HND-05"` nếu hủy thường) |

### 2.2. Endpoints Phía Cơ sở Thu mua (`RecyclerHandoverController` — `api/v1/recycler/handover-requests`) & Background Job

| HTTP & Route / Job | Phân quyền (RBAC) | Hàm Controller / Job | Hàm Service (`IHandoverRequestService`) | HTTP Status & Kết quả Trả về |
| :--- | :--- | :--- | :--- | :--- |
| `GET /api/v1/recycler/handover-requests` | `[Authorize(Roles = "Recycler,Collector")]` | `Task<IActionResult> GetIncoming([FromQuery] string? status, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] string? search = null, CancellationToken ct = default)` | `GetRecyclerRequestsAsync(Guid recyclerId, string? status, int page, int pageSize, string? search, CancellationToken ct = default)` | `200 OK` → `ApiResponse<HandoverPagedResult<HandoverRequestDto>>` |
| `GET /api/v1/recycler/handover-requests/{id:guid}` | `[Authorize(Roles = "Recycler,Collector")]` | `Task<IActionResult> GetById(Guid id, CancellationToken ct)` | `GetRecyclerRequestAsync(Guid recyclerId, Guid requestId, CancellationToken ct = default)` | `200 OK` → `ApiResponse<HandoverRequestDto>` (che `PickupAddress` & `Phone` trước khi Accepted) |
| `POST /api/v1/recycler/handover-requests/{id:guid}/accept` | `[Authorize(Roles = "Recycler,Collector")]` | `Task<IActionResult> Accept(Guid id, [FromBody] AcceptHandoverRequest? request, CancellationToken ct)` | `AcceptAsync(Guid recyclerId, Guid requestId, string? note, CancellationToken ct = default)` | `200 OK` → `ApiResponse<HandoverRequestDto>` (`MessageCode = "MSG-HND-02"`) |
| `POST /api/v1/recycler/handover-requests/{id:guid}/reject` | `[Authorize(Roles = "Recycler,Collector")]` | `Task<IActionResult> Reject(Guid id, [FromBody] HandoverReasonRequest request, CancellationToken ct)` | `RejectAsync(Guid recyclerId, Guid requestId, string reason, CancellationToken ct = default)` | `200 OK` → `ApiResponse<HandoverRequestDto>` (`Message = "Đã từ chối yêu cầu bàn giao."`) |
| `POST /api/v1/recycler/handover-requests/{id:guid}/cancel` | `[Authorize(Roles = "Recycler,Collector")]` | `Task<IActionResult> Cancel(Guid id, [FromBody] HandoverReasonRequest request, CancellationToken ct)` | `CancelByRecyclerAsync(Guid recyclerId, Guid requestId, string reason, CancellationToken ct = default)` | `200 OK` → `ApiResponse<HandoverRequestDto>` (`MessageCode = "MSG-HND-06"` hoặc `"MSG-HND-05"`) |
| **`JOB-03`** (`HandoverExpirationJob`) | BackgroundService | `ExecuteAsync(CancellationToken stoppingToken)` (mỗi 30 phút, timeout 24h) | `ExpirePendingAsync(TimeSpan timeout, CancellationToken ct = default)` | Trả `int count` số đơn chuyển sang `HandoverStatus.Expired` |

---

## 3. Cấu trúc Dữ liệu: Request DTOs, Validation, Domain Entities & Response DTOs

### 3.1. Request DTOs & Kiểm tra Dữ liệu (`HandoverDtos.cs` + Service Validation)

> Module `M-06` sử dụng DataAnnotations trên DTO (được `InvalidModelStateResponseFactory` trong `Program.cs` chuẩn hóa thành HTTP `400` với `MSG-GEN-01`) kết hợp kiểm tra nghiệp vụ chuyên sâu bên trong `HandoverRequestService` (không dùng lớp FluentValidation riêng trong `Validators/`).

| Request DTO | Thuộc tính & DataAnnotations | Kiểm tra Bổ sung trong `HandoverRequestService` |
| :--- | :--- | :--- |
| **`HandoverItemRequest`** | `WasteCategoryId` (`Guid?`, `[Required]`), `EstimatedWeightKg` (`decimal?`, `[Required]`), `ItemNote` (`string?`, `[MaxLength(200)]`) | `WasteCategoryId` không trùng lặp trong cùng đơn; danh mục tồn tại & `Status == "Active"` (`BR-SRT-04`); `EstimatedWeightKg > 0` và tối đa 2 chữ số thập phân (`decimal.Round(w, 2) == w`); nằm trong bảng giá `Active` của Recycler và `>= MinQuantityKg`. |
| **`CreateHandoverRequest`** | `RecyclerId` (`Guid?`, `[Required]`), `Items` (`List<HandoverItemRequest>`, `[Required, MinLength(1)]`), `PhotoUrls` (`List<string>`, `[Required, MinLength(1), MaxLength(5)]`), `ProposedTimeSlot` (`DateTimeOffset?`, `[Required]`), `PickupAddress` (`string`, `[Required, MaxLength(500)]`), `Latitude` (`decimal?`, `[Range(-90, 90)]`), `Longitude` (`decimal?`, `[Range(-180, 180)]`), `UserNote` (`string?`, `[MaxLength(200)]`) | `RecyclerId != userId`; giới hạn `MaxActiveRequestsPerUser = 3`; Recycler phải `Verified && Online`; mỗi URL ảnh hợp lệ `http/https` dài `<= 1000` ký tự; `ProposedTimeSlot` phải trong khoảng `[now + 2h, now + 30d]` và nằm trong giờ mở cửa `WeeklyScheduleJson` (ICT GMT+7). |
| **`UpdateHandoverRequest`** | Giống `CreateHandoverRequest` nhưng **không có `RecyclerId`** (không cho đổi cơ sở khi sửa đơn). | Chỉ cho phép sửa khi `Status == HandoverStatus.Pending`. Áp dụng `grandfatheredCategoryIds` để không chặn danh mục đã có trong đơn nếu Admin vừa tắt danh mục đó sau khi tạo đơn. |
| **`HandoverReasonRequest`** | `Reason` (`string`, `[Required, MaxLength(500)]`) | `RequireReason`: `Trim()` khác rỗng và độ dài `<= 500` (`BR-HND-06`). |
| **`AcceptHandoverRequest`** | `Note` (`string?`, `[MaxLength(200)]`) | Chuẩn hóa chuỗi `Normalize(note)`. |

### 3.2. Domain Entities & Bảng PostgreSQL trong `ApplicationDbContext`

| Entity (`Ecolink.Domain`) | `DbSet<T>` & Bảng PostgreSQL | Thuộc tính, Khóa & Index chính |
| :--- | :--- | :--- |
| **`HandoverRequest`** | `HandoverRequests` → `handover_requests` | PK `Id` (`request_id`), `RequestCode` (`ux_handover_requests_request_code`, dạng `HND-yyyyMMdd-NNNN`), `UserId` (FK `users`), `RecyclerId` (FK `recycler_profiles`), `PickupAddress`, `Latitude`, `Longitude`, `WastePhotoUrl` (TEXT chứa mảng JSON 1–5 URL), `ProposedTimeSlot`, `ConfirmedTimeSlot`, `ActualHandoverAt`, `Status` (`HandoverStatus`), `UserNote`, `RecyclerNote`, `CancelReason`, `CancelledBy`, `IsLateCancellation` (`bool`), `CreatedAt`, `UpdatedAt`. Indexes: `(user_id, status)`, `(recycler_id, status)`, `(status, created_at)`. |
| **`HandoverRequestItem`** | `HandoverRequestItems` → `handover_request_items` | PK `Id` (`item_id`), FK `RequestId` (`request_id`, Cascade), FK `WasteCategoryId` (`category_id`, Restrict), `EstimatedWeightKg` (Check `>= 0`), `ActualWeightKg`, `AgreedPricePerKg`, `ItemNote`, `CreatedAt`. |
| **`TradeOrder` & `ChatMessage`** | `TradeOrders` → `trade_orders`, `ChatMessages` → `chat_messages` | Đồng bộ qua `HandoverTradeSyncHelper` với `TradeOrder.Id == HandoverRequest.Id` để liên thông với phòng chat thương lượng (`M-08`) và luồng giao dịch (`M-09`). |
| **`PostgreSQL Sequence`** | `seq_handover_request_code` | Khai báo trong `ApplicationDbContext.OnModelCreating`, dùng `nextval('seq_handover_request_code')` để sinh số thứ tự mã đơn nguyên tử. |

### 3.3. Response DTOs (`HandoverDtos.cs`)

- **`HandoverRequestDto`**: `Id`, `RequestCode`, `Status`, `Items` (`List<HandoverItemDto>` gồm `Id`, `WasteCategoryId`, `WasteCategoryCode`, `WasteCategoryName`, `EstimatedWeightKg`, `ActualWeightKg`, `AgreedPricePerKg`, `ItemNote`), `TotalEstimatedWeightKg`, `PhotoUrls`, `ProposedTimeSlot`, `ConfirmedTimeSlot`, `PickupAddress`, `UserNote`, `RecyclerNote`, `CancelReason`, `CancelledByRole` (`"Recycler" | "User" | null`), `IsLateCancellation`, `IsContactRevealed`, `HasReceipt`, `CanEdit`, `CanCancel`, `Recycler` (`HandoverPartyDto?`), `Requester` (`HandoverPartyDto?`), `CreatedAt`, `UpdatedAt`.
- **`HandoverPartyDto`**: `Id`, `Name`, `Phone` (chỉ có khi `IsContactRevealed == true`), `Address`.
- **`HandoverPagedResult<T>`**: `Items` (`List<T>`), `Page` (`int`), `PageSize` (`int`), `TotalCount` (`int`).

---

## 4. Sơ đồ Tuần tự Luồng Dữ liệu (`sequenceDiagram`)

```mermaid
sequenceDiagram
    autonumber
    actor Citizen
    actor Recycler
    participant HRC as HandoverRequestController
    participant RHC as RecyclerHandoverController
    participant Svc as HandoverRequestService
    participant Sync as HandoverTradeSyncHelper
    participant DB as ApplicationDbContext (PostgreSQL)
    participant Bus as IEventBus (InMemoryChannelEventBus)
    participant Job as HandoverExpirationJob (JOB-03)

    Note over Citizen,Bus: 1. Citizen tạo yêu cầu thu gom (POST /api/v1/handover-requests)
    Citizen->>HRC: POST /api/v1/handover-requests (CreateHandoverRequest)
    HRC->>Svc: CreateAsync(UserId, request, ct)
    Svc->>DB: CountAsync(ActiveStatuses) < 3 & FirstOrDefaultAsync(RecyclerProfile)
    Svc->>DB: ValidateAndBuildItemsAsync (WasteCategories + RecyclerPrices)
    Svc->>Svc: ValidateTimeSlot (2h..30d + WeeklyScheduleJson) & ValidatePhotos & ValidateAddress
    Svc->>DB: nextval('seq_handover_request_code') -> HND-yyyyMMdd-NNNN
    Svc->>DB: Add(HandoverRequest Pending + Items) -> SaveChangesAsync
    Svc->>Sync: SyncHandoverToTradeOrderAsync(db, entity.Id, userId, null, ct)
    Sync->>DB: Upsert TradeOrder (cùng Guid Id) + SaveChangesAsync
    Svc--)Bus: PublishAsync(SystemNotificationDispatchedEvent "HANDOVER_REQUESTED" -> RecyclerId)
    Svc->>DB: ToDtoAsync(entity.Id, viewerIsRecycler: false)
    HRC-->>Citizen: HTTP 201 Created ApiResponse<HandoverRequestDto> ("MSG-HND-01")

    Note over Citizen,Bus: 2. Recycler chấp nhận hoặc JOB-03 tự hết hạn sau 24h
    alt Recycler chấp nhận (POST /api/v1/recycler/handover-requests/{id}/accept)
        Recycler->>RHC: POST .../accept (AcceptHandoverRequest)
        RHC->>Svc: AcceptAsync(RecyclerId, id, request?.Note, ct)
        Svc->>DB: FindForRecyclerAsync(Include Items)
        Svc->>Svc: Kiểm tra Status in (Pending, Negotiating) & ProposedTimeSlot > UtcNow
        Svc->>Sync: LockHandoverItemPricesAsync(db, entity, null, ct)
        Svc->>DB: Status = Accepted, ConfirmedTimeSlot = ProposedTimeSlot -> SaveChangesAsync
        Svc->>Sync: SyncHandoverToTradeOrderAsync(..., "Cơ sở thu gom đã chấp nhận...")
        Svc--)Bus: PublishAsync(SystemNotificationDispatchedEvent "HANDOVER_ACCEPTED" -> UserId)
        RHC-->>Recycler: HTTP 200 ApiResponse<HandoverRequestDto> ("MSG-HND-02", IsContactRevealed=true)
    else Quá 24h không phản hồi (JOB-03)
        Job->>Svc: ExpirePendingAsync(TimeSpan.FromHours(24), ct)
        Svc->>DB: ExecuteUpdateAsync HandoverRequests (Pending & CreatedAt < cutoff -> Expired)
        Svc->>DB: ExecuteUpdateAsync TradeOrders (Pending & CreatedAt < cutoff -> Expired)
    end
```

---

## 5. Luồng Dữ liệu, Gọi Hàm & Trả Kết quả Chi tiết theo Từng Chức năng (Method-by-Method Walkthrough)

### 5.1. Tạo Yêu cầu Thu gom (`POST /api/v1/handover-requests` → `CreateAsync`)

1. **Đầu vào & Controller**:
   - `HandoverRequestController.Create` nhận `CreateHandoverRequest`, trích `UserId` từ `_currentUser.UserId` và gọi `_service.CreateAsync(UserId, request, ct)`.
2. **Xử lý bên trong `HandoverRequestService.CreateAsync`**:
   - **Kiểm tra tự gửi cho chính mình**: nếu `recyclerId == userId` → ném `BusinessRuleException("BR-HND-01", "MSG-GEN-01", ...)`.
   - **Giới hạn số đơn đang hoạt động (`BR-HND-LIMIT`)**: đếm số `HandoverRequest` của `userId` có `Status` nằm trong `ActiveStatuses = { Pending, Negotiating, Accepted, Scheduled, AwaitingConfirmation }`. Nếu `>= MaxActiveRequestsPerUser` (`3`) → ném `BusinessRuleException("BR-HND-LIMIT", "MSG-GEN-01", ...)`.
   - **Kiểm tra Recycler khả dụng (`BR-HND-01`)**: tải `RecyclerProfile` theo `UserId == recyclerId`. Nếu null → `NotFoundException`. Gọi `EnsureRecyclerAvailable(recycler)`: bắt buộc `VerificationStatus == Verified && ActiveStatus == Online`; nếu không → ném `BusinessRuleException("BR-HND-01", "MSG-GEN-01", ...)`.
   - **Validate vật liệu (`ValidateAndBuildItemsAsync`)**:
     - Không rỗng, không trùng `WasteCategoryId` trong cùng đơn.
     - Tải `WasteCategories` và `RecyclerPrices` (`Status == PriceStatus.Active` của `recyclerId`).
     - Kiểm tra từng item: danh mục tồn tại, `category.Status == "Active"` (`BR-SRT-04` / `MSG-SRT-04`), khối lượng `> 0` và tối đa 2 chữ số thập phân (`decimal.Round(w, 2) == w`), Recycler có dòng giá `Active` cho danh mục đó, và `w >= price.MinQuantityKg`.
   - **Validate khung giờ (`ValidateTimeSlot`)**:
     - Chuyển `ProposedTimeSlot` sang UTC; kiểm tra `utc > now`, `utc >= now.AddHours(2)` (`MinLeadHours = 2`), `utc <= now.AddDays(30)` (`MaxAheadDays = 30`).
     - Nếu `recycler.WeeklyScheduleJson` có dữ liệu: quy đổi sang giờ Việt Nam (`local = utc + TimeSpan.FromHours(7)`), tìm `ScheduleDayDto` theo `(int)local.DayOfWeek`. Nếu `day.IsClosed == true` hoặc `local.TimeOfDay < open || local.TimeOfDay >= close` → ném `BusinessRuleException("BR-NEG-04", "MSG-GEN-01", ...)`.
   - **Validate ảnh & địa chỉ**: `ValidatePhotos` kiểm tra `1..5` URL `http`/`https` (`<= 1000` ký tự); `ValidateAddress` kiểm tra không rỗng.
   - **Sinh mã & Lưu DB**:
     - `GenerateCodeAsync(ct)` truy vấn PostgreSQL `SELECT nextval('seq_handover_request_code') AS "Value"` để sinh mã `HND-yyyyMMdd-NNNN` (giờ ICT).
     - Lưu `HandoverRequest` (`Status = HandoverStatus.Pending`, `WastePhotoUrl` serialized JSON) + danh sách `HandoverRequestItem`.
   - **Đồng bộ & Thông báo**:
     - Gọi `HandoverTradeSyncHelper.SyncHandoverToTradeOrderAsync(_db, entity.Id, userId, null, ct)` để tạo `TradeOrder` cùng `Guid Id` (giúp phòng chat `M-08` hoạt động ngay).
     - Gọi `PublishNotificationSafeAsync` đẩy `SystemNotificationDispatchedEvent` (`NotificationType = "HANDOVER_REQUESTED"`, `ReferenceType = "HandoverRequest"`, `ReferenceId = entity.Id`) tới `recyclerId`.
     - Gọi `ToDtoAsync(entity.Id, viewerIsRecycler: false, ct)` để trả DTO hoàn chỉnh.
3. **Đầu ra & JSON mẫu (`201 Created`)**:

```json
{
  "success": true,
  "messageCode": "MSG-HND-01",
  "message": "Yêu cầu bàn giao của bạn đã được gửi.",
  "data": {
    "id": "e1f2a3b4-1111-2222-3333-444455556666",
    "requestCode": "HND-20261130-0042",
    "status": "Pending",
    "items": [
      {
        "id": "f1000000-0000-0000-0000-000000000001",
        "wasteCategoryId": "c1000000-0000-0000-0000-000000000001",
        "wasteCategoryCode": "plastic",
        "wasteCategoryName": "Nhựa tái chế (Plastic)",
        "estimatedWeightKg": 5.5,
        "actualWeightKg": null,
        "agreedPricePerKg": null,
        "itemNote": "Chai PET đã bóp dẹp"
      }
    ],
    "totalEstimatedWeightKg": 5.5,
    "photoUrls": ["https://r2.ecolink.vn/handover/pet-1.jpg"],
    "proposedTimeSlot": "2026-12-01T02:00:00Z",
    "confirmedTimeSlot": null,
    "pickupAddress": "Cổng KTX Dom A, ĐH FPT Hòa Lạc",
    "userNote": "Gọi trước 15 phút",
    "recyclerNote": null,
    "cancelReason": null,
    "cancelledByRole": null,
    "isLateCancellation": false,
    "isContactRevealed": false,
    "hasReceipt": false,
    "canEdit": true,
    "canCancel": true,
    "recycler": {
      "id": "22222222-2222-2222-2222-222222222222",
      "name": "Vựa phế liệu EcoGreen Hòa Lạc",
      "phone": null,
      "address": "Số 18 Đại lộ Thăng Long, Thạch Thất, Hà Nội"
    },
    "requester": null,
    "createdAt": "2026-11-30T10:30:00Z",
    "updatedAt": "2026-11-30T10:30:00Z"
  },
  "errors": null,
  "timestamp": "2026-11-30T10:30:00Z"
}
```

---

### 5.2. Xem Danh sách & Chi tiết Yêu cầu (`GetUserRequestsAsync`, `GetUserRequestAsync`, `GetRecyclerRequestsAsync`, `GetRecyclerRequestAsync`)

1. **Đồng bộ ngầm từ `TradeOrders` (`SyncUnsyncedTradeOrdersForUserAsync` / `SyncSingleTradeOrderForViewerAsync`)**:
   - Trước khi truy vấn `HandoverRequests`, Service kiểm tra xem có đơn nào được tạo hoặc cập nhật trạng thái trực tiếp từ `TradeController` (`M-09`) / `NegotiationChatService` (`M-08`) chưa đồng bộ sang `HandoverRequests` không (`ShouldSyncTradeOrderIntoHandover`). Nếu có → gọi `HandoverTradeSyncHelper.EnsureHandoverFromTradeOrderAsync`.
2. **Phân trang & Tìm kiếm (`PageAsync`)**:
   - Lọc `status` (parse `Enum.TryParse<HandoverStatus>(status, true)` — sai enum ném `BusinessRuleException("BR-HND-02", "MSG-GEN-01", ...)`).
   - Lọc `search` bằng `EF.Functions.ILike` (thoát ký tự wildcard qua `GamErrors.Like(kw)`) trên `RequestCode`, `PickupAddress`, `RecyclerProfiles.FacilityName`, và `Users.FullName`.
   - Giới hạn `page = Math.Max(1, page)`, `pageSize = Math.Clamp(pageSize, 1, 50)`, sắp xếp `CreatedAt DESC`.
3. **Quy tắc bảo vệ thông tin liên hệ (`BR-HND-08` trong `MapAsync`)**:
   - Biến `revealed = Contains(ContactVisible, e.Status) || (e.Status == HandoverStatus.Cancelled && e.ConfirmedTimeSlot.HasValue)`, trong đó `ContactVisible = { Accepted, Scheduled, AwaitingConfirmation, Completed, Disputed }`.
   - Nếu `viewerIsRecycler == true`:
     - `dto.PickupAddress = revealed ? e.PickupAddress : null` (che địa chỉ nhà dân trước khi chấp nhận).
     - `dto.Requester.Phone = revealed ? u?.PhoneNumber : null` và `dto.Requester.Address = revealed ? e.PickupAddress : null`.
     - Không bao giờ trả `Latitude`/`Longitude` GPS của người dân trong `HandoverRequestDto` (`BR-MTH-05`).
     - `dto.CanEdit = false`, `dto.CanCancel = e.Status is HandoverStatus.Accepted or HandoverStatus.Scheduled`.
   - Nếu `viewerIsRecycler == false` (Citizen xem):
     - `dto.Recycler.Phone = revealed ? e.Recycler?.ContactPhone : null` (che SĐT cơ sở trước khi Accepted).

---

### 5.3. Citizen Chỉnh sửa Yêu cầu (`PUT /api/v1/handover-requests/{id:guid}` → `UpdateAsync`)

1. Gọi `SyncSingleTradeOrderForViewerAsync` để bảo đảm trạng thái mới nhất.
2. Tìm `HandoverRequest` kèm `Items` và `Recycler` theo `h.Id == requestId && h.UserId == userId`. Không thấy → `NotFoundException`.
3. Bắt buộc `entity.Status == HandoverStatus.Pending`; nếu khác → ném `BusinessRuleException("BR-HND-02", "MSG-GEN-01", ...)`.
4. Validate lại danh sách vật liệu (truyền `grandfatheredCategoryIds = existingCategoryIds` để cho phép giữ nguyên loại đã chọn dù danh mục vừa bị Admin chuyển `Inactive`), khung giờ `ValidateTimeSlot`, ảnh và địa chỉ.
5. Xóa `HandoverRequestItems` cũ (`_db.HandoverRequestItems.RemoveRange(entity.Items)`), thêm tường minh các item mới với `item.RequestId = entity.Id` (`_db.HandoverRequestItems.AddRange(items)`), cập nhật `entity` và `SaveChangesAsync`.
6. Gọi `HandoverTradeSyncHelper.SyncHandoverToTradeOrderAsync(_db, entity.Id, userId, "Người dân đã cập nhật thông tin yêu cầu bàn giao.", ct)` để đồng bộ sang `TradeOrder` và ghi tin nhắn hệ thống vào phòng chat `M-08`.

---

### 5.4. Recycler Chấp nhận, Từ chối & Hai bên Hủy đơn (`AcceptAsync`, `RejectAsync`, `CancelByUserAsync`, `CancelByRecyclerAsync`)

1. **Chấp nhận (`POST /api/v1/recycler/handover-requests/{id:guid}/accept` → `AcceptAsync`)**:
   - Tìm đơn thuộc `recyclerId` qua `FindForRecyclerAsync` (`BR-HND-03`).
   - Kiểm tra `entity.Status is HandoverStatus.Pending or HandoverStatus.Negotiating`. Nếu sai → `BusinessRuleException("BR-HND-02", "MSG-GEN-01", ...)`.
   - Kiểm tra `entity.ProposedTimeSlot <= DateTime.UtcNow` → nếu đã quá giờ đề xuất thì ném `BusinessRuleException("BR-NEG-04", "MSG-GEN-01", ...)`.
   - Chuyển `Status = HandoverStatus.Accepted`, `ConfirmedTimeSlot = entity.ProposedTimeSlot` (`BR-NEG-05`), `RecyclerNote = Normalize(note)`.
   - Gọi `HandoverTradeSyncHelper.LockHandoverItemPricesAsync(_db, entity, null, ct)` để khóa đơn giá niêm yết `AgreedPricePerKg` vào từng `HandoverRequestItem`.
   - Lưu DB, đồng bộ sang `TradeOrder` + ghi tin nhắn hệ thống, và bắn sự kiện `"HANDOVER_ACCEPTED"` tới `entity.UserId`.
2. **Từ chối (`POST /api/v1/recycler/handover-requests/{id:guid}/reject` → `RejectAsync`)**:
   - Cho phép từ `Pending | Negotiating` → `Rejected`.
   - Gọi `RequireReason(reason)` (bắt buộc nhập lý do `<= 500` ký tự), lưu `CancelReason`, `CancelledBy = recyclerId`.
   - Đồng bộ sang `TradeOrder` và bắn `"HANDOVER_REJECTED"` tới `entity.UserId`.
3. **Hủy đơn (`CancelByUserAsync` / `CancelByRecyclerAsync`)**:
   - Citizen được hủy khi `Status` thuộc `{ Pending, Negotiating, Accepted, Scheduled }`. Recycler chỉ được hủy khi `Status` thuộc `{ Accepted, Scheduled }` (đã nhận lịch hẹn; nếu chưa nhận thì dùng `Reject`).
   - Hàm `ApplyCancel` kiểm tra:
     ```csharp
     var late = entity.ConfirmedTimeSlot.HasValue &&
                entity.ConfirmedTimeSlot.Value - DateTime.UtcNow <= TimeSpan.FromHours(LateCancelWindowHours); // 4 giờ
     ```
     Gán `Status = HandoverStatus.Cancelled`, `CancelReason`, `CancelledBy = actorId`, `IsLateCancellation = late` (`BR-HND-06`).
   - Đồng bộ `TradeOrder`, bắn sự kiện `"HANDOVER_CANCELLED"` tới đối phương.
   - Controller trả về `MessageCode = data.IsLateCancellation ? "MSG-HND-06" : "MSG-HND-05"`.

---

### 5.5. Tự động Hết hạn Đơn chờ (`HandoverExpirationJob` — `JOB-03` → `ExpirePendingAsync`)

1. `HandoverExpirationJob` khởi động trong `Program.cs` (bỏ qua nếu chạy CLI `--seed-demo`), trễ `30 giây`, sau đó lặp mỗi `30 phút` với `ResponseTimeout = 24 giờ`.
2. Mỗi lượt, Job tạo `IServiceScope` mới, resolve `IHandoverRequestService` và gọi `ExpirePendingAsync(TimeSpan.FromHours(24), stoppingToken)`.
3. Trong `ExpirePendingAsync`:
   - Tính `cutoff = DateTime.UtcNow - timeout`.
   - Trên PostgreSQL (`IsRelational()`): dùng `ExecuteUpdateAsync` nguyên tử với điều kiện `h.Status == HandoverStatus.Pending && h.CreatedAt < cutoff` → chuyển sang `HandoverStatus.Expired` (nếu Recycler vừa Accept đúng mili-giây đó thì `Status` đã đổi, câu `WHERE` sẽ tự động bỏ qua, chống race condition).
   - Đồng thời cập nhật đồng bộ các `TradeOrders` có `Status == OrderStatus.Pending && CreatedAt < cutoff` sang `OrderStatus.Expired`.

---

## 6. Giao tiếp Liên Module (Inter-Module Communication) & Tổng hợp `BR-*` / `MSG-*`

### 6.1. Bảng Giao tiếp Liên Module

| Hướng | Module / Thành phần liên kết | Cơ chế giao tiếp | Dữ liệu / Sự kiện trao đổi |
| :--- | :--- | :--- | :--- |
| **M-04 / M-05 → M-06** | **Recycler Profile & Discovery** | Shared DB (`RecyclerProfiles`, `RecyclerPrices`, `WasteCategories`) | Kiểm tra `VerificationStatus == Verified`, `ActiveStatus == Online`, `WeeklyScheduleJson`, `MinQuantityKg` và bảng giá `Active` khi tạo/sửa đơn. |
| **M-06 ↔ M-08 & M-09** | **Negotiation Chat & Trade Orders** | `HandoverTradeSyncHelper` (Shared DB `TradeOrders`, `ChatMessages` cùng `Guid Id`) | Mọi thay đổi `Create`, `Update`, `Accept`, `Reject`, `Cancel`, `Expire` đều đồng bộ trạng thái & tin nhắn hệ thống sang `TradeOrders` / `ChatMessages`; ngược lại khi đọc danh sách/chi tiết đơn cũng tự kéo cập nhật từ `TradeOrders` nếu có. |
| **M-06 → M-07** | **Handover Receipt (`HandoverReceiptService`)** | Shared DB (`HandoverRequests`, `HandoverRequestItems`) | Đơn ở trạng thái `Accepted | Scheduled` cùng `AgreedPricePerKg` đã khóa là đầu vào để Recycler lập biên nhận cân thực tế ở `M-07`. |
| **M-06 → Notification** | **`InMemoryChannelEventBus` → `EventBackgroundWorker` → `NotificationService` + `NotificationHub`** | Asynchronous Event (`IEventBus.PublishAsync`) | Phát `SystemNotificationDispatchedEvent` với `ReferenceType = "HandoverRequest"` và các type: `HANDOVER_REQUESTED`, `HANDOVER_ACCEPTED`, `HANDOVER_REJECTED`, `HANDOVER_CANCELLED`. |

### 6.2. Tổng hợp Quy tắc Nghiệp vụ (`BR-*`) & Mã Thông điệp (`MSG-*`)

| Mã Code | Loại | Ý nghĩa & Vị trí kiểm tra trong Code |
| :--- | :--- | :--- |
| **`BR-HND-01` / `BR-HND-LIMIT`** | Rule | Chỉ gửi yêu cầu tới Recycler đã `Verified`, đang `Online`, có giá `Active` cho từng loại, đạt `MinQuantityKg`; không tự gửi cho chính mình; tối đa `3` đơn đang hoạt động/user (`CreateAsync`). |
| **`BR-HND-02`** | Rule | Máy trạng thái một chiều: chỉ sửa khi `Pending`, chỉ Accept/Reject khi `Pending | Negotiating`, chỉ Recycler Cancel khi `Accepted | Scheduled` (`UpdateAsync`, `AcceptAsync`, `RejectAsync`, `ApplyCancel`). |
| **`BR-HND-03`** | Rule | Cô lập dữ liệu sở hữu: Recycler chỉ thấy và thao tác trên đơn có `RecyclerId == recyclerId` (`FindForRecyclerAsync`); tự hết hạn đơn `Pending` sau `24h` qua `JOB-03` (`ExpirePendingAsync`). |
| **`BR-HND-06` / `MSG-HND-06`** | Rule / Msg | Hủy đơn bắt buộc có lý do (`RequireReason`); nếu hủy trong vòng `4 giờ` trước `ConfirmedTimeSlot` (`LateCancelWindowHours = 4`) → gắn `IsLateCancellation = true` và trả `MSG-HND-06`. |
| **`BR-HND-08` / `BR-MTH-05`** | Rule | Che SĐT đối phương và địa chỉ thu gom trước khi đơn được `Accepted` (`MapAsync`), không bao giờ trả tọa độ GPS của người dân cho Recycler. |
| **`BR-NEG-04` / `BR-NEG-05`** | Rule | Khung giờ hẹn phải cách hiện tại `>= 2 giờ` và `<= 30 ngày`, nằm trong lịch mở cửa `WeeklyScheduleJson` (`ValidateTimeSlot`); khi `AcceptAsync` thì khóa cứng `ConfirmedTimeSlot` & `AgreedPricePerKg`. |
| **`BR-SRT-04` / `MSG-SRT-04`** | Rule / Msg | Chặn tạo đơn với danh mục rác đã chuyển `Inactive` (cho phép giữ nguyên khi `UpdateAsync` nhờ `grandfatheredCategoryIds`). |
| **`MSG-HND-01`, `MSG-HND-02`, `MSG-HND-05`** | Msg | `MSG-HND-01` (Tạo đơn thành công), `MSG-HND-02` (Recycler chấp nhận đơn), `MSG-HND-05` (Hủy đơn thông thường thành công). |
| **`MSG-GEN-01`** | Msg | Lỗi dữ liệu đầu vào hoặc vi phạm điều kiện nghiệp vụ chung. |
