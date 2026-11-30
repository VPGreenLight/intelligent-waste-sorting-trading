# TÀI LIỆU LUỒNG CODE MODULE M-07 & M-09: HOÀN TẤT THU GOM, BIÊN NHẬN ĐIỆN TỬ & ĐƠN GIAO DỊCH

**Mã Module:** `M-07` (`FE-09`: `R-06`, `U-09`, `U-12`, `JOB-01`) & `M-09` (`FE-07/09`: Direct Trade Orders & QR Confirmation)  
**Vai trò tham gia (RBAC):** `Recycler / Collector` (`[Authorize(Roles = "Recycler,Collector")]` trên `RecyclerReceiptController`, `RecyclerTransactionController`), `Citizen / User` (`[Authorize(Roles = "User,Citizen")]` trên `HandoverReceiptController`, `TransactionHistoryController`), và `TradeController` (`/api/v1/trade/*`).

---

## 1. Bản đồ Thành phần Mã nguồn & Kiến trúc Class / Dependency Injection (Clean Architecture & DI Graph)

### 1.1. Bản đồ Thành phần theo 4 Tầng Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `RecyclerReceiptController`, `RecyclerTransactionController`, `HandoverReceiptController`, `TransactionHistoryController`, `TradeController`, `ReceiptAutoCompleteJob`, `NegotiationChatHub`, `CurrentUserService` | `Ecolink.WebApi/Controllers/RecyclerReceiptController.cs`, `Ecolink.WebApi/Controllers/HandoverReceiptController.cs`, `Ecolink.WebApi/Controllers/TradeController.cs`, `Ecolink.WebApi/Services/ReceiptAutoCompleteJob.cs`, `Ecolink.WebApi/Hubs/NegotiationChatHub.cs` |
| **`Ecolink.Application`** | `IHandoverReceiptService`, `ITradeTransactionService`, `IGamificationService`, `IPointsService`, `IFileStorageService`, `IEventBus`, `ICurrentUserService`, `HandoverReceiptDtos`, `TradeAndGamificationDtos`, `SystemNotificationDispatchedEvent` | `Ecolink.Application/Interfaces/IHandoverReceiptService.cs`, `Ecolink.Application/Interfaces/ApplicationInterfaces.cs`, `Ecolink.Application/Interfaces/GamificationInterfaces.cs`, `Ecolink.Application/Dtos/HandoverReceiptDtos.cs`, `Ecolink.Application/Dtos/TradeAndGamificationDtos.cs` |
| **`Ecolink.Infrastructure`** | `HandoverReceiptService`, `TradeTransactionService`, `GamificationService`, `PointsService`, `TreeCareShared`, `GamErrors`, `HandoverTradeSyncHelper`, `CloudflareR2StorageService`, `ApplicationDbContext`, `HandoverRequestConfiguration` (`HandoverReceiptConfiguration`), `TradeAndGamificationConfigurations` | `Ecolink.Infrastructure/Services/HandoverReceiptService.cs`, `Ecolink.Infrastructure/Services/TradeAndGamificationServices.cs`, `Ecolink.Infrastructure/Services/PointsService.cs`, `Ecolink.Infrastructure/Services/GamificationCommon.cs`, `Ecolink.Infrastructure/Services/HandoverTradeSyncHelper.cs`, `Ecolink.Infrastructure/Services/CloudflareR2StorageService.cs` |
| **`Ecolink.Domain`** | `HandoverReceipt`, `HandoverRequest`, `HandoverRequestItem`, `TradeOrder`, `TransactionReceipt`, `ChatMessage`, `TransactionComplaint`, `UserEcoProfile`, `VirtualTreeProgress`, `CollectionPartner`, `RecyclerProfile`, `RecyclerPrice`, `WasteCategory`, `HandoverStatus`, `OrderStatus`, `ComplaintCategory`, `ComplaintStatus` | `Ecolink.Domain/Entities/HandoverReceipt.cs`, `Ecolink.Domain/Entities/HandoverRequest.cs`, `Ecolink.Domain/Entities/TradeEntities.cs`, `Ecolink.Domain/Entities/ReviewAndComplaintEntities.cs`, `Ecolink.Domain/Entities/GamificationAndFeedbackEntities.cs`, `Ecolink.Domain/Enums/HandoverStatus.cs`, `Ecolink.Domain/Enums/DomainEnums.cs` |

### 1.2. Sơ đồ Kiến trúc Dependency Injection (`flowchart LR`)

```mermaid
flowchart LR
    RRC["RecyclerReceiptController<br/>(/api/v1/recycler/handover-requests/{requestId}/receipt)"] -->|inject| IHRC["IHandoverReceiptService"]
    RRC -->|inject| ICUS["ICurrentUserService"]
    RRC -->|inject optional| IFS["IFileStorageService<br/>(CloudflareR2StorageService)"]

    RTC["RecyclerTransactionController<br/>(/api/v1/recycler/transactions)"] -->|inject| IHRC
    RTC -->|inject| ICUS

    HRC["HandoverReceiptController<br/>(/api/v1/handover-requests/{requestId}/receipt)"] -->|inject| IHRC
    HRC -->|inject| ICUS

    THC["TransactionHistoryController<br/>(/api/v1/transactions)"] -->|inject| IHRC
    THC -->|inject| ICUS

    JOB1["ReceiptAutoCompleteJob<br/>(BackgroundService / JOB-01)"] -->|IServiceScopeFactory.CreateScope| IHRC

    IHRC -.->|Scoped DI| HRS["HandoverReceiptService"]
    HRS -->|inject| DB["ApplicationDbContext<br/>(PostgreSQL)"]
    HRS -->|inject| IGAM["IGamificationService<br/>(GamificationService)"]
    HRS -->|inject optional| IPTS["IPointsService<br/>(PointsService)"]
    HRS -->|inject optional| BUS["IEventBus<br/>(InMemoryChannelEventBus)"]
    HRS -->|static call| SYNC["HandoverTradeSyncHelper"]

    IPTS -.->|Scoped DI| PTS["PointsService"]
    PTS -->|static call| TREE["TreeCareShared.AwardHandoverFertilizerAsync"]

    TC["TradeController<br/>(/api/v1/trade)"] -->|inject| IGMS["IGeoMatchingService"]
    TC -->|inject| ITTS["ITradeTransactionService"]
    TC -->|inject| ICUS
    TC -->|inject optional| HUB["IHubContext&lt;NegotiationChatHub&gt;"]

    ITTS -.->|Scoped DI| TTS["TradeTransactionService"]
    TTS -->|inject| IGAM
    TTS -->|inject optional| DB
    TTS -->|static call| SYNC
```

### 1.3. Chi tiết Constructor Dependencies & Trách nhiệm Từng Thành phần

| Lớp / Thành phần | Tham số Constructor (Exact DI Parameters) | Lifetime | Trách nhiệm cốt lõi |
| :--- | :--- | :--- | :--- |
| **`RecyclerReceiptController`** | `IHandoverReceiptService service`, `ICurrentUserService currentUser`, `IFileStorageService? fileStorage = null` | Per-Request | Upload ảnh bằng chứng cân lên Cloudflare R2 (`upload-proof`), xem trước (`preview`), phát hành biên nhận (`POST`) và xem biên nhận phía Recycler. |
| **`HandoverReceiptController`** | `IHandoverReceiptService service`, `ICurrentUserService currentUser` | Per-Request | Xem biên nhận phía Citizen (`GET`), xác nhận hoàn tất (`confirm`) hoặc gửi khiếu nại sai lệch (`dispute`). |
| **`RecyclerTransactionController`** & **`TransactionHistoryController`** | `IHandoverReceiptService service`, `ICurrentUserService currentUser` | Per-Request | Truy vấn lịch sử giao dịch đã hoàn tất kèm tổng hợp khối lượng, tiền mặt và điểm theo bộ lọc ngày/từ khóa (`U-12`). |
| **`TradeController`** | `IGeoMatchingService geoMatchingService`, `ITradeTransactionService tradeService`, `ICurrentUserService currentUser`, `ILogger<TradeController> logger`, `IHubContext<NegotiationChatHub>? chatHub = null` | Per-Request | Cung cấp API Direct Trade (`/api/v1/trade/orders`, `PATCH status`, `PATCH time-slot`, `confirm-qr`, `partners/nearby`) và phát tín hiệu SignalR `"OrderChatUpdated"`. |
| **`ReceiptAutoCompleteJob`** | `IServiceScopeFactory scopes`, `ILogger<ReceiptAutoCompleteJob> logger` | `HostedService` | Chạy sau khởi động `45 giây`, lặp mỗi `60 phút`, tự động hoàn tất các biên nhận ở trạng thái `AwaitingConfirmation` quá `48 giờ` (`JOB-01`). |
| **`HandoverReceiptService`** | `ApplicationDbContext db`, `IGamificationService gamification`, `ILogger<HandoverReceiptService> logger`, `IPointsService? points = null`, `IEventBus? eventBus = null` | `Scoped` | Xây dựng kế hoạch cân & tính độ lệch (`PreviewAsync`/`CreateAsync`), sinh mã `RCP-yyyy-NNNN`, xử lý xác nhận hoàn tất (`ConfirmAsync` / `CompleteAsync` có lock nguyên tử), tạo khiếu nại (`DisputeAsync` → `TransactionComplaint`), và truy vấn lịch sử giao dịch. |
| **`TradeTransactionService`** | `ILogger<TradeTransactionService> logger`, `IGamificationService gamificationService`, `ApplicationDbContext? dbContext = null` | `Scoped` | Quản lý vòng đời `TradeOrder` (bao gồm đơn hỏi giá `IsInquiryDraft`, nâng cấp đơn hỏi giá thành đơn chính thức, xác nhận QR `TransactionReceipt`) và đồng bộ với `HandoverRequest` qua `HandoverTradeSyncHelper`. |

---

## 2. Bảng Ánh xạ Toàn bộ API Endpoints ↔ Hàm Controller ↔ Hàm Service ↔ Kết quả Trả về

### 2.1. Endpoints Biên nhận & Lịch sử Giao dịch (Module `M-07`)

| HTTP & Route | Phân quyền (RBAC) | Hàm Controller | Interface & Service Method | HTTP Status & Kết quả Trả về |
| :--- | :--- | :--- | :--- | :--- |
| `POST /api/v1/recycler/handover-requests/{requestId:guid}/receipt/upload-proof` | `[Authorize(Roles = "Recycler,Collector")]` | `RecyclerReceiptController.UploadProof(Guid requestId, IFormFile? file, CancellationToken ct)` | `IFileStorageService.UploadRecyclerDocumentAsync(stream, file.FileName, file.ContentType, $"receipt-proofs/{requestId:N}", ct)` | `200 OK` → `ApiResponse<RecyclerDocumentUploadResponseDto>` (`MSG-GEN-01`); `400` nếu rỗng / > 10MB / sai đuôi (`MSG-CLS-01`) |
| `POST /api/v1/recycler/handover-requests/{requestId:guid}/receipt/preview` | `[Authorize(Roles = "Recycler,Collector")]` | `RecyclerReceiptController.Preview(Guid requestId, [FromBody] CreateReceiptRequest request, CancellationToken ct)` | `IHandoverReceiptService.PreviewAsync(Guid recyclerId, Guid requestId, CreateReceiptRequest request, CancellationToken ct = default)` | `200 OK` → `ApiResponse<ReceiptDto>` (`MessageCode = "MSG-HND-04"` nếu lệch > 20%) |
| `POST /api/v1/recycler/handover-requests/{requestId:guid}/receipt` | `[Authorize(Roles = "Recycler,Collector")]` | `RecyclerReceiptController.Create(Guid requestId, [FromBody] CreateReceiptRequest request, CancellationToken ct)` | `IHandoverReceiptService.CreateAsync(Guid recyclerId, Guid requestId, CreateReceiptRequest request, CancellationToken ct = default)` | `201 Created` → `ApiResponse<ReceiptDto>` (`MessageCode = "MSG-HND-04"` nếu lệch > 20%, ngược lại `null`) |
| `GET /api/v1/recycler/handover-requests/{requestId:guid}/receipt` | `[Authorize(Roles = "Recycler,Collector")]` | `RecyclerReceiptController.Get(Guid requestId, CancellationToken ct)` | `IHandoverReceiptService.GetForRecyclerAsync(Guid recyclerId, Guid requestId, CancellationToken ct = default)` | `200 OK` → `ApiResponse<ReceiptDto>` |
| `GET /api/v1/handover-requests/{requestId:guid}/receipt` | `[Authorize(Roles = "User,Citizen")]` | `HandoverReceiptController.Get(Guid requestId, CancellationToken ct)` | `IHandoverReceiptService.GetForUserAsync(Guid userId, Guid requestId, CancellationToken ct = default)` | `200 OK` → `ApiResponse<ReceiptDto>` (`MessageCode = "MSG-HND-04"` nếu có cảnh báo độ lệch) |
| `POST /api/v1/handover-requests/{requestId:guid}/receipt/confirm` | `[Authorize(Roles = "User,Citizen")]` | `HandoverReceiptController.Confirm(Guid requestId, CancellationToken ct)` | `IHandoverReceiptService.ConfirmAsync(Guid userId, Guid requestId, CancellationToken ct = default)` | `200 OK` → `ApiResponse<ReceiptDto>` (`MessageCode = "MSG-HND-03"`) |
| `POST /api/v1/handover-requests/{requestId:guid}/receipt/dispute` | `[Authorize(Roles = "User,Citizen")]` | `HandoverReceiptController.Dispute(Guid requestId, [FromBody] DisputeReceiptRequest request, CancellationToken ct)` | `IHandoverReceiptService.DisputeAsync(Guid userId, Guid requestId, DisputeReceiptRequest request, CancellationToken ct = default)` | `200 OK` → `ApiResponse<ReceiptDto>` (`MessageCode = "MSG-DSP-01"`) |
| `GET /api/v1/transactions` | `[Authorize(Roles = "User,Citizen")]` | `TransactionHistoryController.GetHistory(DateTime? from, DateTime? to, int page = 1, int pageSize = 20, string? search = null, CancellationToken ct = default)` | `IHandoverReceiptService.GetUserHistoryAsync(Guid userId, DateTime? from, DateTime? to, int page, int pageSize, string? search, CancellationToken ct = default)` | `200 OK` → `ApiResponse<TransactionHistoryDto>` |
| `GET /api/v1/recycler/transactions` | `[Authorize(Roles = "Recycler,Collector")]` | `RecyclerTransactionController.GetHistory(DateTime? from, DateTime? to, int page = 1, int pageSize = 20, string? search = null, CancellationToken ct = default)` | `IHandoverReceiptService.GetRecyclerHistoryAsync(Guid recyclerId, DateTime? from, DateTime? to, int page, int pageSize, string? search, CancellationToken ct = default)` | `200 OK` → `ApiResponse<TransactionHistoryDto>` |
| **`JOB-01`** (`ReceiptAutoCompleteJob`) | BackgroundService | `ExecuteAsync(CancellationToken stoppingToken)` (mỗi 60 phút, timeout 48h) | `IHandoverReceiptService.AutoCompleteExpiredAsync(TimeSpan timeout, CancellationToken ct = default)` | Trả `int count` số biên nhận tự hoàn tất |

### 2.2. Endpoints `TradeController` (`Route: api/v1/trade` — Module `M-09`)

| HTTP & Route | Hàm Controller (`TradeController`) | Hàm Service (`ITradeTransactionService` / `IGeoMatchingService`) | HTTP Status & Kết quả Trả về |
| :--- | :--- | :--- | :--- |
| `GET /api/v1/trade/partners/nearby` | `GetNearbyPartners(double lat, double lng, string? category, double radiusKm = 10.0, CancellationToken ct = default)` | `IGeoMatchingService.FindNearestPartnersAsync(...)` | `200 OK` → `IEnumerable<CollectionPartnerDto>` |
| `GET /api/v1/trade/orders` | `GetOrders([FromQuery] Guid? userId, CancellationToken ct = default)` | `ITradeTransactionService.GetUserOrdersAsync(effectiveUserId, ct)` | `200 OK` → `ApiResponse<IEnumerable<TradeOrderDto>>` |
| `POST /api/v1/trade/orders` | `CreateOrder([FromBody] CreateTradeOrderRequest request, CancellationToken ct)` | `ITradeTransactionService.CreateTradeOrderAsync(request, ct)` + SignalR `"OrderCreated"` | `200 OK` → `{ success: true, data: order, order, message }` |
| `PATCH /api/v1/trade/orders/{orderId:guid}/status` | `UpdateOrderStatus(Guid orderId, [FromBody] UpdateTradeOrderStatusRequest request, CancellationToken ct = default)` | `ITradeTransactionService.UpdateOrderStatusAsync(orderId, callerId, request, ct)` + SignalR `"OrderStatusUpdated"` | `200 OK` → `ApiResponse<TradeOrderDto>` |
| `PATCH /api/v1/trade/orders/{orderId:guid}/time-slot` | `UpdateOrderTimeSlot(Guid orderId, [FromBody] UpdateTradeOrderTimeSlotRequest request, CancellationToken ct = default)` | `ITradeTransactionService.UpdateOrderTimeSlotAsync(orderId, callerId, request.ProposedTimeSlot, ct)` + SignalR `"OrderTimeSlotUpdated"` | `200 OK` → `ApiResponse<TradeOrderDto>` |
| `POST /api/v1/trade/receipts/confirm-qr` | `ConfirmReceipt([FromBody] ConfirmQrReceiptRequest request, CancellationToken ct)` | `ITradeTransactionService.ConfirmReceiptByQrAsync(request, ct)` | `200 OK` → `{ success: true, receipt, message }` (`404` nếu `KeyNotFoundException`) |

---

## 3. Cấu trúc Dữ liệu: Request DTOs, Validation, Domain Entities & Response DTOs

### 3.1. Request DTOs & Kiểm tra Dữ liệu (`HandoverReceiptDtos.cs`, `TradeAndGamificationDtos.cs`)

| Request DTO | Thuộc tính & DataAnnotations | Kiểm tra Bổ sung trong Service / Controller |
| :--- | :--- | :--- |
| **`ReceiptItemRequest`** | `ItemId` (`Guid?`), `WasteCategoryId` (`Guid?`), `ActualWeightKg` (`decimal?`, `[Required]`) | `ActualWeightKg > 0` và tối đa 2 chữ số thập phân (`BR-HND-05` / `MSG-AUTH-02`); không nhập trùng dòng hoặc bỏ thiếu dòng đã đặt trong `HandoverRequest.Items`. |
| **`CreateReceiptRequest`** | `Items` (`List<ReceiptItemRequest>`, `[Required, MinLength(1)]`), `ScaleProofPhotoUrls` (`List<string>`, `[Required, MinLength(1), MaxLength(5)]`), `ReceiptImageUrl` (`string?`, `[MaxLength(1000)]`) | Bắt buộc 1–5 URL ảnh cân `http/https` (`<= 1000` ký tự, `BR-HND-04` / `MSG-AUTH-02` / `MSG-CLS-01`); `ReceiptImageUrl` hợp lệ nếu khác rỗng. |
| **`DisputeReceiptRequest`** | `Reason` (`string`, `[Required, MaxLength(500)]`), `EvidencePhotoUrls` (`List<string>?`, `[MaxLength(5)]`) | `Reason` trim không rỗng và `<= 500` ký tự (`BR-DSP-06`); tối đa 5 URL ảnh bằng chứng `http/https` hợp lệ. |
| **`CreateTradeOrderRequest`** | `UserId`, `PartnerId`, `ScheduledAt`, `EstimatedWeightKg`, `Note`, `CategoryCode`, `InitialPricePerKg`, `ProposedTimeSlot`, `PickupAddress`, `PickupLatitude`, `PickupLongitude`, `Lines` (`List<TradeOrderLineDto>?`), `IsInquiryDraft` (`bool`) | Nếu `!IsInquiryDraft`: kiểm tra khung giờ hẹn `ValidateAppointmentWindowUtc` (không trong quá khứ, tối đa `+30` ngày). |
| **`ConfirmQrReceiptRequest`** | `TradeOrderId` (`Guid`), `QrSecurityCode` (`string`), `ActualWeightKg` (`decimal`), `UnitPrice` (`decimal`) | Dùng `AgreedPricePerKg ?? InitialPricePerKg` nếu `UnitPrice <= 0`. |

### 3.2. Domain Entities & Bảng PostgreSQL trong `ApplicationDbContext`

| Entity (`Ecolink.Domain`) | `DbSet<T>` & Bảng PostgreSQL | Thuộc tính, Khóa & Ràng buộc chính |
| :--- | :--- | :--- |
| **`HandoverReceipt`** | `HandoverReceipts` → `handover_receipts` | PK `Id` (`receipt_id`), FK `RequestId` (`request_id`, UNIQUE `ux_handover_receipts_request`), `ReceiptCode` (UNIQUE `ux_handover_receipts_receipt_code`, dạng `RCP-yyyy-NNNN` từ sequence `seq_handover_receipt_code`), `UserId`, `RecyclerId`, `TotalWeightKg` (`> 0`), `TotalAmountCash` (`>= 0`), `PointsAwarded` (`>= 0`), `ScaleProofPhotoUrl` (JSON array 1–5 ảnh), `ReceiptImageUrl`, `CreatedAt`, `ConfirmedByUserAt` (`DateTime?`). |
| **`HandoverRequest` & `HandoverRequestItem`** | `HandoverRequests` → `handover_requests`, `HandoverRequestItems` → `handover_request_items` | Cập nhật `ActualHandoverAt`, `Status` (`Accepted|Scheduled` → `AwaitingConfirmation` → `Completed | Disputed`), cập nhật `ActualWeightKg`, `AgreedPricePerKg` (hoặc thêm mới item phát sinh với `EstimatedWeightKg = 0`). |
| **`TransactionComplaint`** | `TransactionComplaints` → `transaction_complaints` | Tạo tự động khi Citizen gọi `DisputeAsync`: `ComplaintCode = "CMP-yyyyMMdd-XXXX"`, `RequestId`, `ReceiptId`, `ComplainantId`, `ComplainantRole = "Citizen"`, `RespondentId`, `Category = ComplaintCategory.ScaleDiscrepancy`, `Description`, `EvidenceUrlsJson`, `Status = ComplaintStatus.Open`. |
| **`TradeOrder` & `TransactionReceipt`** | `TradeOrders` → `trade_orders`, `TransactionReceipts` → `transaction_receipts` | Đồng bộ 1-1 (`TradeOrder.Id == HandoverRequest.Id`, `TransactionReceipt.TradeOrderId` UNIQUE) và lưu tin nhắn hệ thống vào `ChatMessages`. |
| **`UserEcoProfile` & `VirtualTreeProgress`** | `UserEcoProfiles` → `user_eco_profiles`, `VirtualTreeProgresses` → `virtual_tree_progress` | Cộng `TotalRecycledKg` cho cả Citizen và Recycler; cộng `+2` túi phân bón (`FertilizerPacks += 2`) cho Citizen qua `TreeCareShared.AwardHandoverFertilizerAsync` (idempotent theo `receipt.Id`). |

### 3.3. Response DTOs (`HandoverReceiptDtos.cs`, `TradeAndGamificationDtos.cs`)

- **`ReceiptDto`**: `ReceiptId` (`Guid?`, `null` khi preview), `ReceiptCode`, `RequestId`, `RequestCode`, `RequestStatus`, `Lines` (`List<ReceiptLineDto>`: `ItemId`, `WasteCategoryId`, `WasteCategoryCode`, `WasteCategoryName`, `EstimatedWeightKg`, `ActualWeightKg`, `UnitPricePerKg`, `SubTotal`, `IsExtra`), `TotalWeightKg`, `TotalAmountCash`, `EstimatedWeightKg`, `DeviationPercent`, `HasDeviationWarning`, `DeviationMessage`, `Points`, `PointsCredited`, `ScaleProofPhotoUrls`, `ReceiptImageUrl`, `CreatedAt`, `ConfirmedByUserAt`, `IsLocked`, `CanConfirm`, `Recycler`, `Requester`.
- **`TransactionHistoryDto`**: `Items` (`List<TransactionHistoryItemDto>`: `ReceiptId`, `ReceiptCode`, `RequestId`, `RequestCode`, `CompletedAt`, `CounterpartName`, `Categories`, `TotalWeightKg`, `TotalAmountCash`, `PointsAwarded`), `Page`, `PageSize`, `TotalCount`, `TotalWeightKg` (tổng toàn bộ kết quả lọc), `TotalAmountCash`, `TotalPoints`.
- **`TradeOrderDto`** & **`TransactionReceiptDto`**: phục vụ `TradeController` (`QrCodeValue = $"ECOLINK_ORDER_{Id:N}"`, thông tin tin nhắn cuối `LastMessagePreview`, `UnreadCount`, v.v.).

---

## 4. Sơ đồ Tuần tự Luồng Dữ liệu (`sequenceDiagram`)

```mermaid
sequenceDiagram
    autonumber
    actor Recycler
    actor Citizen
    participant RRC as RecyclerReceiptController
    participant R2 as CloudflareR2StorageService
    participant HRC as HandoverReceiptController
    participant Svc as HandoverReceiptService
    participant Sync as HandoverTradeSyncHelper
    participant Gam as GamificationService / PointsService
    participant DB as ApplicationDbContext (PostgreSQL)
    participant Bus as IEventBus
    participant Job as ReceiptAutoCompleteJob (JOB-01)

    Note over Recycler,R2: Bước 1: Upload bằng chứng cân (POST .../receipt/upload-proof)
    Recycler->>RRC: POST .../upload-proof (IFormFile <= 10MB)
    RRC->>R2: UploadRecyclerDocumentAsync(stream, fileName, contentType, "receipt-proofs/{requestId:N}")
    R2-->>RRC: RecyclerDocumentUploadResponseDto (FileUrl)
    RRC-->>Recycler: HTTP 200 ApiResponse

    Note over Recycler,Bus: Bước 2: Phát hành biên nhận (POST .../receipt)
    Recycler->>RRC: POST .../receipt (CreateReceiptRequest)
    RRC->>Svc: CreateAsync(RecyclerId, requestId, request, ct)
    Svc->>Svc: BuildPlanAsync (Kiểm tra Accepted/Scheduled, match Items/Extra, giá chốt)
    Svc->>DB: nextval('seq_handover_receipt_code') -> RCP-yyyy-NNNN
    Svc->>DB: Add HandoverReceipt + cập nhật ActualWeightKg, AgreedPricePerKg, Status=AwaitingConfirmation -> SaveChangesAsync
    Svc->>Sync: SyncHandoverToTradeOrderAsync(db, entity.Id, recyclerId, "Đã phát hành biên nhận...", ct)
    Svc--)Bus: PublishAsync("RECEIPT_ISSUED", ReferenceType="HandoverReceipt" -> UserId)
    RRC-->>Recycler: HTTP 201 Created ApiResponse<ReceiptDto>

    Note over Citizen,Job: Bước 3: Citizen Xác nhận, Khiếu nại hoặc JOB-01 Tự hoàn tất
    alt Citizen Xác nhận (POST .../receipt/confirm)
        Citizen->>HRC: POST .../receipt/confirm
        HRC->>Svc: ConfirmAsync(UserId, requestId, ct)
        Svc->>Svc: CompleteAsync(requestId, ct)
    else Quá 48h Citizen không phản hồi (JOB-01)
        Job->>Svc: AutoCompleteExpiredAsync(TimeSpan.FromHours(48), ct)
        Svc->>Svc: CompleteAsync(requestId, ct)
    else Citizen Khiếu nại sai lệch (POST .../receipt/dispute)
        Citizen->>HRC: POST .../receipt/dispute (DisputeReceiptRequest)
        HRC->>Svc: DisputeAsync(UserId, requestId, request, ct)
        Svc->>DB: Status = Disputed + Add TransactionComplaint ("CMP-...") -> SaveChangesAsync
        Svc->>Sync: SyncHandoverToTradeOrderAsync(..., "Đơn chuyển sang Disputed...")
        Svc--)Bus: PublishAsync("RECEIPT_DISPUTED" -> RecyclerId)
    end

    rect rgb(235, 248, 240)
        Note over Svc,Bus: Bên trong CompleteAsync(requestId)
        Svc->>DB: Transaction + ExecuteUpdateAsync (AwaitingConfirmation -> Completed) & ConfirmedByUserAt = UtcNow
        Svc->>Gam: AwardPointsForRecyclingAsync(UserId & RecyclerId, TotalWeightKg)
        Svc->>Gam: PointsService.AwardHandoverPointsAsync(receipt.Id) -> +2 FertilizerPacks cho Citizen
        Svc->>Sync: SyncReceiptCompletionAsync (TradeOrder=Completed, +TransactionReceipt, +ChatMessage, +UserEcoProfile)
        Svc--)Bus: PublishAsync("RECEIPT_COMPLETED" -> UserId & RecyclerId)
    end
```

---

## 5. Luồng Dữ liệu, Gọi Hàm & Trả Kết quả Chi tiết theo Từng Chức năng (Method-by-Method Walkthrough)

### 5.1. Upload Ảnh Bằng chứng Cân (`POST .../receipt/upload-proof`)

1. `RecyclerReceiptController.UploadProof` đặt `[RequestSizeLimit(12 * 1024 * 1024)]` ở tầng HTTP và kiểm tra chặt trong Action:
   - `file == null || file.Length == 0` → `400 BadRequest` (`"MSG-GEN-01"`).
   - `file.Length > 10 * 1024 * 1024` (`10 MB`) → `400 BadRequest` (`"MSG-GEN-01"`).
   - Phần mở rộng phải nằm trong `{ ".jpg", ".jpeg", ".png", ".webp" }` → sai trả `400 BadRequest` (`"MSG-CLS-01"`).
   - Gọi `_fileStorage.UploadRecyclerDocumentAsync(stream, file.FileName, file.ContentType, $"receipt-proofs/{requestId:N}", ct)` đẩy lên Cloudflare R2 và trả `RecyclerDocumentUploadResponseDto` (`FileUrl`, `ObjectKey`, `ContentType`, `SizeBytes`, `UploadedAt`).

---

### 5.2. Xem trước & Phát hành Biên nhận Số (`PreviewAsync` & `CreateAsync`)

1. **Dựng kế hoạch biên nhận (`BuildPlanAsync`)**:
   - Tải `HandoverRequest` kèm `Items` & `WasteCategory` với điều kiện `h.Id == requestId && h.RecyclerId == recyclerId`.
   - **Tương thích ngược với `TradeOrder` (`M-09`)**: nếu chưa có `HandoverRequest` hoặc đang ở `Pending/Negotiating` trong khi `TradeOrder` cùng ID đã chuyển sang `Accepted/Scheduled`, tự động gọi `HandoverTradeSyncHelper.EnsureHandoverFromTradeOrderAsync(_db, legacyTradeOrder, ct)` rồi load lại.
   - Kiểm tra trạng thái: bắt buộc `request.Status is HandoverStatus.Accepted or HandoverStatus.Scheduled` (nếu `AwaitingConfirmation` hoặc `Completed` ném `BusinessRuleException("BR-HND-02", "MSG-GEN-01", ...)`).
   - Kiểm tra chưa tồn tại `HandoverReceipt` cho `requestId` (`BR-HND-04`).
   - Validate `1..5` ảnh cân (`ValidatePhotos`) và `ReceiptImageUrl` (`ValidateOptionalUrl`).
   - **Khớp dòng phế liệu & phát hiện dòng phát sinh (`AF-01`)**:
     - Nếu `it.ItemId.HasValue`: khớp với dòng có sẵn trong `request.Items`, chặn nhập trùng dòng (`seenItems`).
     - Nếu không truyền `ItemId`: thử tự khớp thông minh theo `WasteCategoryId` (hoặc dòng duy nhất nếu đơn chỉ có 1 item); nếu không thuộc đơn ban đầu thì xem là dòng phát sinh (`IsExtra = true`, lưu vào `seenExtras`).
     - Bắt buộc `seenItems.Count == request.Items.Count` (không được bỏ sót loại nào trong yêu cầu ban đầu).
     - Kiểm tra `ActualWeightKg > 0` và tối đa 2 chữ số thập phân (`BR-HND-05`, `MSG-AUTH-02`).
   - **Xác định đơn giá (`Transaction Price Locking`)**:
     - Dòng có sẵn: ưu tiên `item.AgreedPricePerKg` (đã chốt khi Accept/thương lượng), nếu chưa có thì lấy từ `RecyclerPrices` của `recyclerId`.
     - Dòng phát sinh (`item == null`): bắt buộc loại phế liệu tồn tại và nằm trong `RecyclerPrices` đang `PriceStatus.Active` của cơ sở.
   - Mỗi dòng tính `SubTotal = Math.Round(Actual * Price, 0, MidpointRounding.AwayFromZero)`.
2. **Tính cảnh báo độ lệch khối lượng (`BuildDto`)**:
   - Chỉ tính trên các dòng không phải phát sinh (`!l.IsExtra && l.Estimated > 0`):
     `deviation = Math.Round((listedActual - estimated) / estimated * 100, 2)`
   - Nếu `Math.Abs(deviation) > DeviationThresholdPercent` (`20%`): gắn `HasDeviationWarning = true` và `DeviationMessage` (chỉ cảnh báo, không chặn lập biên nhận; Controller trả kèm `MessageCode = "MSG-HND-04"`).
3. **Lưu biên nhận & Đồng bộ (`CreateAsync`)**:
   - Ghi nhận `ActualWeightKg` & khóa `AgreedPricePerKg` vào `HandoverRequestItems` (thêm dòng mới với `EstimatedWeightKg = 0`, `ItemNote = "Phát sinh khi cân tại chỗ"` cho dòng extra).
   - Sinh `ReceiptCode` nguyên tử từ PostgreSQL sequence `seq_handover_receipt_code` dạng `RCP-yyyy-NNNN` (giờ ICT).
   - Tạo `HandoverReceipt` (`ConfirmedByUserAt = null`, `PointsAwarded = 0`), chuyển `entity.Status = HandoverStatus.AwaitingConfirmation`, `ActualHandoverAt = now`.
   - `SaveChangesAsync(ct)` (catch `DbUpdateException` để chống tạo trùng đồng thời).
   - Gọi `HandoverTradeSyncHelper.SyncHandoverToTradeOrderAsync` cập nhật `TradeOrder.Status = AwaitingConfirmation` và ghi tin nhắn hệ thống vào `ChatMessages`.
   - Bắn event `"RECEIPT_ISSUED"` (`ReferenceType = "HandoverReceipt"`, `ReferenceId = receipt.Id`) tới `entity.UserId`.
   - Trả `201 Created` với `ReceiptDto`.

---

### 5.3. Citizen Xác nhận Biên nhận, Tự động Chốt sau 48h (`JOB-01`) & Khiếu nại (`ConfirmAsync`, `AutoCompleteExpiredAsync`, `DisputeAsync`)

1. **Citizen Xác nhận (`POST .../receipt/confirm` → `ConfirmAsync` → `CompleteAsync`)**:
   - Kiểm tra `HandoverRequest` thuộc `userId` và đang ở `HandoverStatus.AwaitingConfirmation`.
   - Gọi `CompleteAsync(requestId, ct)` (dùng chung với `JOB-01`):
     - **Chốt nguyên tử chống Race Condition**: Mở DB transaction (`BeginTransactionAsync`), chạy `ExecuteUpdateAsync` có điều kiện `h.Id == requestId && h.Status == HandoverStatus.AwaitingConfirmation` → chuyển sang `HandoverStatus.Completed`. Nếu `changed == 0` (vừa bị job hoặc request khác xử lý xong) → return `null`.
     - Cập nhật `receipt.ConfirmedByUserAt = now`, `receipt.PointsAwarded = 0` và `CommitAsync(ct)`.
     - **Cập nhật Gamification & Cây Ảo**:
       - Gọi `_gamification.AwardPointsForRecyclingAsync` cho cả `receipt.UserId` và `receipt.RecyclerId` để cộng dồn `TotalRecycledKg` trong `UserEcoProfiles`.
       - Gọi `_points.AwardHandoverPointsAsync(receipt.Id, ct)`: kiểm tra idempotent qua `ConcurrentDictionary` `AwardedFertilizerReceipts` và gọi `TreeCareShared.AwardHandoverFertilizerAsync(_db, receipt.UserId, 2, ct)` để tặng **+2 túi phân bón Cây Ảo** cho Citizen (theo chính sách hiện hành `PointsPerKg = 0`, không cộng Điểm Xanh trực tiếp từ giao dịch).
     - **Đồng bộ sang `M-09` (`HandoverTradeSyncHelper.SyncReceiptCompletionAsync`)**:
       - Chuyển `TradeOrder.Status = OrderStatus.Completed`.
       - Tạo bản ghi `TransactionReceipt` (nếu chưa có) với `QrSecurityCode = receipt.ReceiptCode`.
       - Ghi tin nhắn hệ thống hoàn tất giao dịch vào `ChatMessages`.
       - Đảm bảo `UserEcoProfiles` của cả 2 bên có `TotalRecycledKg` cập nhật.
     - **Thông báo**: Bắn 2 sự kiện `"RECEIPT_COMPLETED"` tới cả `receipt.UserId` và `receipt.RecyclerId`.
2. **Tự động hoàn tất sau 48 giờ (`ReceiptAutoCompleteJob` — `JOB-01` → `AutoCompleteExpiredAsync`)**:
   - Quét tất cả `(HandoverReceipts join HandoverRequests)` có `h.Status == HandoverStatus.AwaitingConfirmation && r.CreatedAt < DateTime.UtcNow - TimeSpan.FromHours(48)`.
   - Duyệt từng `requestId`, gọi `CompleteAsync(id, ct)` và luôn gọi `_db.ChangeTracker.Clear()` trong `finally` để tránh rò rỉ tracking giữa các giao dịch.
3. **Citizen Khiếu nại sai lệch (`POST .../receipt/dispute` → `DisputeAsync`)**:
   - Kiểm tra `Reason` (`1..500` ký tự) và `0..5` `EvidencePhotoUrls`.
   - Bắt buộc `HandoverRequest` thuộc `userId` và đang ở `AwaitingConfirmation` (nếu đã `Completed` → chặn theo `BR-HND-07`).
   - Chuyển `entity.Status = HandoverStatus.Disputed`, lưu `entity.CancelReason = reason`.
   - Nếu chưa có `TransactionComplaint` nào đang `Open | Investigating` cho `requestId`: tự động tạo mới `TransactionComplaint` với mã `CMP-yyyyMMdd-XXXX`, `Category = ComplaintCategory.ScaleDiscrepancy`, `Status = ComplaintStatus.Open`, `EvidenceUrlsJson` để chuyển thẳng sang hàng đợi phân xử `S-05` của Staff ở Module `M-11`.
   - Đồng bộ `TradeOrder` sang `Disputed` + ghi chat hệ thống; bắn event `"RECEIPT_DISPUTED"` tới `entity.RecyclerId`.

**JSON mẫu trả về khi Citizen Xác nhận (`200 OK`):**
```json
{
  "success": true,
  "messageCode": "MSG-HND-03",
  "message": "Giao dịch #RCP-2026-0018 đã được đánh dấu hoàn tất.",
  "data": {
    "receiptId": "9a8b7c6d-0000-0000-0000-000000000018",
    "receiptCode": "RCP-2026-0018",
    "requestId": "e1f2a3b4-1111-2222-3333-444455556666",
    "requestCode": "HND-20261130-0042",
    "requestStatus": "Completed",
    "lines": [
      {
        "itemId": "f1000000-0000-0000-0000-000000000001",
        "wasteCategoryId": "c1000000-0000-0000-0000-000000000001",
        "wasteCategoryCode": "plastic",
        "wasteCategoryName": "Nhựa tái chế (Plastic)",
        "estimatedWeightKg": 5.5,
        "actualWeightKg": 6.0,
        "unitPricePerKg": 7000,
        "subTotal": 42000,
        "isExtra": false
      }
    ],
    "totalWeightKg": 6.0,
    "totalAmountCash": 42000,
    "estimatedWeightKg": 5.5,
    "deviationPercent": 9.09,
    "hasDeviationWarning": false,
    "deviationMessage": null,
    "points": 0,
    "pointsCredited": false,
    "scaleProofPhotoUrls": ["https://r2.ecolink.vn/receipt-proofs/scale-1.jpg"],
    "receiptImageUrl": null,
    "createdAt": "2026-11-30T11:00:00Z",
    "confirmedByUserAt": "2026-11-30T11:05:00Z",
    "isLocked": true,
    "canConfirm": false,
    "recycler": {
      "id": "22222222-2222-2222-2222-222222222222",
      "name": "Vựa phế liệu EcoGreen Hòa Lạc",
      "phone": "0988776655",
      "address": "Số 18 Đại lộ Thăng Long, Thạch Thất, Hà Nội"
    },
    "requester": {
      "id": "11111111-1111-1111-1111-111111111111",
      "name": "Nguyễn Văn An",
      "phone": "0912345678",
      "address": "Cổng KTX Dom A, ĐH FPT Hòa Lạc"
    }
  },
  "errors": null,
  "timestamp": "2026-11-30T11:05:00Z"
}
```

---

### 5.4. Lịch sử Giao dịch (`HistoryAsync` — `GET /api/v1/transactions` & `GET /api/v1/recycler/transactions`)

1. Lọc `HandoverReceipts.AsNoTracking().Where(r => r.ConfirmedByUserAt != null)` theo `UserId == ownerId` (nếu `Viewer.User`) hoặc `RecyclerId == ownerId` (nếu `Viewer.Recycler`).
2. Áp dụng bộ lọc `from` / `to` (nếu `to` chỉ có ngày `00:00:00`, tự cộng 1 ngày để lấy trọn ngày đó) và `search` bằng `EF.Functions.ILike` trên `ReceiptCode`, `HandoverRequests.RequestCode`, `RecyclerProfiles.FacilityName`, `Users.FullName`.
3. Tính tổng gộp toàn bộ tập lọc trên SQL: `TotalCount`, `SumAsync(TotalWeightKg)`, `SumAsync(TotalAmountCash)`, `SumAsync(PointsAwarded)`.
4. Lấy trang (`OrderByDescending(ConfirmedByUserAt).Skip(...).Take(...)`), join thông tin tên đối tác (`RecyclerProfiles` hoặc `Users`) và danh sách tên loại phế liệu đã cân (`ActualWeightKg != null`) để trả `TransactionHistoryDto`.

---

### 5.5. Luồng Direct Trade Orders & QR Confirmation (`TradeController` & `TradeTransactionService`)

1. **`CreateTradeOrderAsync` (`POST /api/v1/trade/orders`)**:
   - Hỗ trợ chế độ `IsInquiryDraft = true` (mở phòng chat hỏi giá trước theo `BR-NEG-01`):
     - Đặt `Status = OrderStatus.Negotiating`, gắn tag `[INQUIRY]` vào `Note` thông qua `BuildStoredNote(...)`.
     - Nếu đã tồn tại đơn `Pending | Negotiating` giữa cùng Citizen và Partner/Recycler → tái sử dụng và trả về ngay đơn đó (`existingOpenOrder`), tránh tạo trùng phòng chat.
   - Nếu `IsInquiryDraft = false`:
     - Validate khung giờ hẹn qua `HandoverTradeSyncHelper.ValidateAppointmentWindowUtc`.
     - Nếu trước đó giữa 2 bên đã có đơn hỏi giá `Negotiating` mang tag `[INQUIRY]` → nâng cấp chính đơn đó lên `OrderStatus.Pending`, gán đầy đủ thông số giao dịch, thêm `ChatMessage` hệ thống và gọi `EnsureHandoverFromTradeOrderAsync` để tạo bản ghi `HandoverRequest` tương ứng cùng `Guid Id`.
     - Nếu chưa có → tạo mới `TradeOrder`, sinh `QrCodeValue = $"ECOLINK_ORDER_{orderId:N}"`, gọi `EnsureHandoverFromTradeOrderAsync`, và lưu vào bộ đệm `_orders`.
   - Controller phát sự kiện SignalR `"OrderChatUpdated"` (`eventType = "OrderCreated"`) tới group `user:{uid}` của cả Citizen và Recycler trên `NegotiationChatHub`.
2. **`UpdateOrderStatusAsync` (`PATCH /api/v1/trade/orders/{orderId:guid}/status`)**:
   - Chuẩn hóa các trạng thái `"accepted"`, `"rejected"/"declined"`, `"cancelled"/"canceled"/"broken"`, `"completed"/"done"`, `"scheduled"`.
   - Cập nhật `TradeOrder`, gắn `[REASON:...]` vào `Note`, ghi `ChatMessage` hệ thống, gọi `EnsureHandoverFromTradeOrderAsync` đồng bộ sang `HandoverRequest`, và Controller broadcast `"OrderStatusUpdated"`.
3. **`UpdateOrderTimeSlotAsync` (`PATCH /api/v1/trade/orders/{orderId:guid}/time-slot`)**:
   - Parse chuỗi khung giờ (`TryParseAppointmentSlotUtc`) và kiểm tra hợp lệ (`ValidateAppointmentWindowUtc`), cập nhật `ProposedTimeSlot` & `ScheduledAt`, ghi chat hệ thống, đồng bộ `HandoverRequest`, và Controller broadcast `"OrderTimeSlotUpdated"`.
4. **`ConfirmReceiptByQrAsync` (`POST /api/v1/trade/receipts/confirm-qr`)**:
   - Chốt trực tiếp `TradeOrder` sang `OrderStatus.Completed` và tạo `TransactionReceipt` kèm `QrSecurityCode`, trả `TransactionReceiptDto`.

---

## 6. Giao tiếp Liên Module (Inter-Module Communication) & Tổng hợp `BR-*` / `MSG-*`

### 6.1. Bảng Giao tiếp Liên Module

| Hướng | Module / Thành phần liên kết | Cơ chế giao tiếp | Dữ liệu / Sự kiện trao đổi |
| :--- | :--- | :--- | :--- |
| **M-06 → M-07** | **Handover Request** | Shared DB (`HandoverRequests`, `HandoverRequestItems`) | Yêu cầu `Accepted | Scheduled` và `AgreedPricePerKg` là điều kiện tiên quyết để `HandoverReceiptService` lập biên nhận. |
| **M-07 ↔ M-08 & M-09** | **Negotiation Chat & Trade** | `HandoverTradeSyncHelper` + SignalR `IHubContext<NegotiationChatHub>` | Đồng bộ `HandoverReceipt` ↔ `TradeOrder` + `TransactionReceipt` + tin nhắn hệ thống `ChatMessages`; `TradeController` phát `"OrderChatUpdated"` tới `user:{uid}` qua `NegotiationChatHub`. |
| **M-07 → M-10** | **Gamification & Virtual Tree** | Synchronous DI (`IGamificationService`, `IPointsService`) + `TreeCareShared` | Khi `CompleteAsync` chạy: cộng `TotalRecycledKg` vào `UserEcoProfiles` cho cả 2 bên và tặng **+2 túi phân bón Cây Ảo** (`FertilizerPacks`) cho Citizen (idempotent theo `receipt.Id`, không cộng Điểm Xanh trực tiếp). |
| **M-07 → M-11** | **Complaints & Reviews** | Shared DB (`TransactionComplaints`, `HandoverReceipts`) | Khi Citizen gọi `DisputeAsync`, tự động tạo `TransactionComplaint` (`ScaleDiscrepancy`, `Open`) đẩy vào hàng đợi `S-05` của Staff; khi đơn `Completed`, mở khóa quyền đánh giá `U-10` trong `M-11`. |
| **M-07 → Storage** | **Cloudflare R2 (`IFileStorageService`)** | Synchronous DI (`CloudflareR2StorageService`) | `RecyclerReceiptController.UploadProof` upload ảnh cân lên R2 folder `receipt-proofs/{requestId:N}`. |
| **M-07 → Notification** | **`InMemoryChannelEventBus` → `EventBackgroundWorker` → `NotificationService` + `NotificationHub`** | Asynchronous Event (`IEventBus.PublishAsync`) | Phát `SystemNotificationDispatchedEvent` (`ReferenceType = "HandoverReceipt"`) cho `RECEIPT_ISSUED`, `RECEIPT_DISPUTED`, `RECEIPT_COMPLETED`. |

### 6.2. Tổng hợp Quy tắc Nghiệp vụ (`BR-*`) & Mã Thông điệp (`MSG-*`)

| Mã Code | Loại | Ý nghĩa & Vị trí kiểm tra trong Code |
| :--- | :--- | :--- |
| **`BR-HND-02` / `BR-HND-03`** | Rule | Chỉ Recycler sở hữu đơn và đơn đang ở trạng thái `Accepted | Scheduled` mới được lập biên nhận (`BuildPlanAsync`). |
| **`BR-HND-04` / `MSG-HND-04`** | Rule / Msg | Biên nhận bắt buộc có `1..5` ảnh cân (`ValidatePhotos`); đơn hoàn tất khi Citizen xác nhận hoặc sau `48h` qua `JOB-01`; nếu độ lệch khối lượng thực tế vs ước tính vượt `20%` (`DeviationThresholdPercent = 20`) thì gắn cảnh báo `MSG-HND-04`. |
| **`BR-HND-05` / `MSG-AUTH-02`** | Rule / Msg | Quyết toán theo `ActualWeightKg * AgreedPricePerKg` (làm tròn `AwayFromZero`), hỗ trợ thêm dòng phát sinh có bảng giá `Active`; khối lượng `> 0` tối đa 2 chữ số thập phân; hệ thống chỉ ghi nhận tiền mặt. |
| **`BR-HND-07` / `MSG-HND-03`** | Rule / Msg | Sau khi `Completed` (`ConfirmedByUserAt != null`), giao dịch bị khóa vĩnh viễn (`IsLocked = true`), không thể sửa/khiếu nại lại (`ConfirmAsync`, `DisputeAsync`). |
| **`BR-DSP-06` / `MSG-DSP-01`** | Rule / Msg | Citizen khiếu nại biên nhận ở trạng thái `AwaitingConfirmation` → chuyển đơn sang `Disputed` và tự động sinh `TransactionComplaint` (`CMP-yyyyMMdd-XXXX`) chờ Staff phân xử. |
| **`BR-GAM-01`** | Rule | Khi giao dịch `Completed`, cập nhật `TotalRecycledKg` và tặng `+2` túi phân bón Cây Ảo một lần duy nhất cho mỗi biên nhận (`PointsPerKg = 0`). |
| **`BR-NEG-01` / `BR-NEG-04`** | Rule | `TradeTransactionService` hỗ trợ tái sử dụng đơn hỏi giá `IsInquiryDraft` (`[INQUIRY]`) và kiểm tra khung giờ hẹn qua `ValidateAppointmentWindowUtc`. |
| **`MSG-CLS-01`** | Msg | Định dạng tệp ảnh không hợp lệ (chỉ chấp nhận `.jpg`, `.jpeg`, `.png`, `.webp`) hoặc URL ảnh không hợp lệ. |
| **`MSG-GEN-01`** | Msg | Lỗi validation đầu vào hoặc vi phạm điều kiện trạng thái chung. |
