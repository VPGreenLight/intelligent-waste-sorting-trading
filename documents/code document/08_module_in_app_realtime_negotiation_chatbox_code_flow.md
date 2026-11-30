# TÀI LIỆU LUỒNG CODE MODULE M-08: HỘP THOẠI THƯƠNG LƯỢNG THỜI GIAN THỰC (REAL-TIME NEGOTIATION CHATBOX)

**Mã Module:** `M-08` (`FE-08`: `U-08`, `R-05`, liên thông `BR-DSP-06`)  
**Vai trò tham gia (RBAC):**
- `Citizen` / `User`, `Recycler` / `Collector`: Xem phòng chat, gửi tin nhắn văn bản/ảnh, tải ảnh đính kèm, gửi & phản hồi đề xuất thương lượng, đánh dấu đã đọc (`[Authorize(Roles = "Citizen,User,Recycler,Collector")]`).
- `Recycler` / `Collector`: Chấp nhận trực tiếp điều khoản ban đầu (`POST .../accept-terms`, `[Authorize(Roles = "Recycler,Collector")]`).
- `Staff` / `Admin`: Chỉ được đọc phòng chat qua `GET .../messages` (và kiểm tra truy cập Hub) khi đơn ở trạng thái `OrderStatus.Disputed` để phân xử tranh chấp (`BR-DSP-06`).
**Giao thức:** REST API (`/api/v1/trade/orders/{orderId:guid}/*`) + SignalR WebSocket (`/hubs/negotiation-chat`).

---

## 1. Bản đồ Thành phần Mã nguồn & Kiến trúc Class / Dependency Injection

### 1.1. Danh mục Tệp Mã nguồn theo Clean Architecture 4 Tầng

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) | Lifetime DI (`Program.cs` / `DependencyInjection.cs`) |
| :--- | :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `NegotiationChatController` | `Ecolink.WebApi/Controllers/NegotiationChatController.cs` | Transient (Controller per request) |
| **`Ecolink.WebApi`** | `NegotiationChatHub`, `SignalRNegotiationChatNotifier` | `Ecolink.WebApi/Hubs/NegotiationChatHub.cs` | Hub (per invocation) / `Scoped` (`INegotiationChatNotifier`) |
| **`Ecolink.WebApi`** | `Program.cs` (JWT WebSocket `?access_token=` & `MapHub`) | `Ecolink.WebApi/Program.cs` | Startup Host Config |
| **`Ecolink.Application`** | `INegotiationChatService`, `INegotiationChatNotifier` | `Ecolink.Application/Interfaces/INegotiationChatInterfaces.cs` | Interface Contracts |
| **`Ecolink.Application`** | `OrderChatThreadDto`, `ChatMessageDto`, `NegotiationProposalPayloadDto`, `SendChatMessageRequest`, `SendProposalRequest`, `RespondProposalRequest`, `ProposalAcceptanceResultDto`, `ChatAttachmentUploadResponseDto` | `Ecolink.Application/Dtos/NegotiationChatDtos.cs` | DTOs |
| **`Ecolink.Application`** | `SendChatMessageRequestValidator`, `SendProposalRequestValidator`, `RespondProposalRequestValidator` | `Ecolink.Application/Validators/NegotiationChatValidators.cs` | `Scoped` (`AddValidatorsFromAssembly`) |
| **`Ecolink.Infrastructure`** | `NegotiationChatService` | `Ecolink.Infrastructure/Services/NegotiationChatService.cs` | `Scoped` (`INegotiationChatService`) |
| **`Ecolink.Infrastructure`** | `HandoverTradeSyncHelper` | `Ecolink.Infrastructure/Services/HandoverTradeSyncHelper.cs` | Static internal sync helper |
| **`Ecolink.Infrastructure`** | `CloudflareR2StorageService` | `Ecolink.Infrastructure/Services/CloudflareR2StorageService.cs` | Typed `HttpClient` (`IFileStorageService`) |
| **`Ecolink.Infrastructure`** | `TradeOrderConfiguration`, `ChatMessageConfiguration`, `TransactionReceiptConfiguration` | `Ecolink.Infrastructure/Data/Configurations/TradeAndGamificationConfigurations.cs` | EF Core Fluent Config |
| **`Ecolink.Domain`** | `TradeOrder`, `ChatMessage`, `CollectionPartner`, `TransactionReceipt` | `Ecolink.Domain/Entities/TradeEntities.cs` | Domain Entities |
| **`Ecolink.Domain`** | `OrderStatus`, `ChatMessageType`, `ProposalStatus`, `HandoverStatus`, `UserRole` | `Ecolink.Domain/Enums/DomainEnums.cs`, `HandoverStatus.cs` | Domain Enums |

### 1.2. Kiến trúc Class & Biểu đồ Dependency Injection

```mermaid
classDiagram
    direction LR
    class NegotiationChatController {
        -INegotiationChatService _chatService
        -INegotiationChatNotifier _chatNotifier
        -IFileStorageService _fileStorageService
        -ICurrentUserService _currentUser
        -IValidator~SendChatMessageRequest~ _messageValidator
        -IValidator~SendProposalRequest~ _proposalValidator
        -IValidator~RespondProposalRequest~ _respondValidator
    }

    class NegotiationChatHub {
        -INegotiationChatService _chatService
        -ILogger~NegotiationChatHub~ _logger
        +OnConnectedAsync() Task
        +JoinOrderChatRoom(Guid orderId) Task
        +LeaveOrderChatRoom(Guid orderId) Task
        +SendTypingIndicator(Guid orderId, bool isTyping) Task
    }

    class SignalRNegotiationChatNotifier {
        -IHubContext~NegotiationChatHub~ _hubContext
        -ApplicationDbContext? _db
        +NotifyMessageReceivedAsync(...) Task
        +NotifyProposalCreatedAsync(...) Task
        +NotifyProposalRespondedAsync(...) Task
        +NotifyMessagesReadAsync(...) Task
    }

    class NegotiationChatService {
        -ApplicationDbContext _db
        -ILogger~NegotiationChatService~ _logger
    }

    class CloudflareR2StorageService {
        -HttpClient _httpClient
        -IConfiguration configuration
        -ILogger~CloudflareR2StorageService~ _logger
    }

    class HandoverTradeSyncHelper {
        <<static>>
        +EnsureTradeOrderForChatAsync(...)
        +SyncNegotiationToHandoverAsync(...)
        +TryParseAppointmentSlotUtc(...)
        +ValidateAppointmentWindowUtc(...)
        +LockHandoverItemPricesAsync(...)
    }

    NegotiationChatController --> INegotiationChatService
    NegotiationChatController --> INegotiationChatNotifier
    NegotiationChatController --> IFileStorageService
    NegotiationChatController --> ICurrentUserService
    NegotiationChatHub --> INegotiationChatService
    SignalRNegotiationChatNotifier ..|> INegotiationChatNotifier
    SignalRNegotiationChatNotifier --> NegotiationChatHub : IHubContext
    SignalRNegotiationChatNotifier --> ApplicationDbContext
    NegotiationChatService ..|> INegotiationChatService
    NegotiationChatService --> ApplicationDbContext
    NegotiationChatService ..> HandoverTradeSyncHelper : syncs TradeOrder & HandoverRequest
    CloudflareR2StorageService ..|> IFileStorageService
```

### 1.3. Chi tiết Constructor Dependencies & Trách nhiệm Từng Lớp

| Lớp | Tham số Constructor | Trách nhiệm cốt lõi |
| :--- | :--- | :--- |
| **`NegotiationChatController`** | `INegotiationChatService chatService`, `INegotiationChatNotifier chatNotifier`, `IFileStorageService fileStorageService`, `ICurrentUserService currentUser`, `IValidator<SendChatMessageRequest> messageValidator`, `IValidator<SendProposalRequest> proposalValidator`, `IValidator<RespondProposalRequest> respondValidator` | Tiếp nhận REST request, validate DTO qua FluentValidation, trích xuất `CallerUserId`/`CallerRole` từ `ICurrentUserService`, gọi `INegotiationChatService`, sau đó kích hoạt `INegotiationChatNotifier` phát SignalR và bọc kết quả bằng `ApiResponse<T>`. |
| **`NegotiationChatHub`** | `INegotiationChatService chatService`, `ILogger<NegotiationChatHub> logger` | Quản lý kết nối WebSocket tại `/hubs/negotiation-chat`: tự động đưa connection vào group cá nhân `user:{userId:D}` trong `OnConnectedAsync()`, kiểm tra quyền `BR-NEG-01` trước khi join group `order:{orderId:D}`, và phát sự kiện đang gõ (`UserTypingChanged`). |
| **`SignalRNegotiationChatNotifier`** | `IHubContext<NegotiationChatHub> hubContext`, `ApplicationDbContext? db = null` | Adapter triển khai `INegotiationChatNotifier`: phát các sự kiện `ReceiveChatMessage`, `ProposalCreated`, `ProposalResponded`, `MessagesMarkedAsRead` vào group `order:{orderId:D}`, đồng thời truy vấn `TradeOrders` (`AsNoTracking`) để phát `OrderChatUpdated` tới group `user:{uid:D}` của tất cả các bên liên quan. |
| **`NegotiationChatService`** | `ApplicationDbContext db`, `ILogger<NegotiationChatService> logger` | Thực thi toàn bộ nghiệp vụ thương lượng: nạp & phân quyền `TradeOrder` (có tự đồng bộ từ `HandoverRequest` qua `HandoverTradeSyncHelper.EnsureTradeOrderForChatAsync`), tạo tin nhắn `Text`/`Image`/`Proposal`/`System`, chuyển trạng thái đề xuất cũ thành `Superseded`, khóa điều khoản vào `TradeOrder` & `HandoverRequest`, đánh dấu đã đọc. |
| **`CloudflareR2StorageService`** | `HttpClient httpClient`, `IConfiguration configuration`, `ILogger<CloudflareR2StorageService> logger` | Ký yêu cầu AWS Signature Version 4 (`PUT`) để lưu ảnh đính kèm chat vào bucket R2 theo prefix `chat-attachments/{orderId:N}/{yyyy}/{MM}/{guid}{ext}` (hoặc trả về URL mô phỏng nếu chưa cấu hình R2 thật). |

---

## 2. Bảng Ánh xạ Toàn bộ API Endpoints & SignalR Hub ↔ Controller/Hub ↔ Service ↔ Kết quả Trả về

### 2.1. REST API Endpoints (`NegotiationChatController` — Base Route: `api/v1/trade/orders/{orderId:guid}`)

| HTTP & Route | Quyền (`[Authorize]`) | Chữ ký Hàm Controller (`NegotiationChatController`) | Chữ ký Hàm Service (`INegotiationChatService` / `IFileStorageService`) | HTTP Status & `ApiResponse<T>` & `MessageCode` |
| :--- | :--- | :--- | :--- | :--- |
| `GET /api/v1/trade/orders/{orderId}/messages?page=1&pageSize=50` | `Citizen, User, Recycler, Collector, Staff, Admin` | `Task<IActionResult> GetChatThread(Guid orderId, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)` | `INegotiationChatService.GetOrderChatThreadAsync(Guid orderId, Guid callerUserId, string callerRole, int page = 1, int pageSize = 50, CancellationToken ct = default)` $\rightarrow$ `Task<OrderChatThreadDto>` | `200 OK`: `ApiResponse<OrderChatThreadDto>` (`MSG-NEG-THREAD-OK`) |
| `POST /api/v1/trade/orders/{orderId}/messages` | `Citizen, User, Recycler, Collector` | `Task<IActionResult> SendMessage(Guid orderId, [FromBody] SendChatMessageRequest request, CancellationToken ct = default)` | `INegotiationChatService.SendMessageAsync(Guid orderId, Guid senderUserId, string senderRole, SendChatMessageRequest request, CancellationToken ct = default)` $\rightarrow$ `Task<(ChatMessageDto Message, string RecipientNotification)>` + `NotifyMessageReceivedAsync(...)` | `201 Created`: `ApiResponse<ChatMessageDto>` (`MSG-NEG-02`) |
| `POST /api/v1/trade/orders/{orderId}/messages/attachments` | `Citizen, User, Recycler, Collector` | `Task<IActionResult> UploadChatAttachment(Guid orderId, IFormFile file, CancellationToken ct = default)` | `INegotiationChatService.VerifyChatRoomAccessAsync(...)` $\rightarrow$ `Task<bool>` + `IFileStorageService.UploadRecyclerDocumentAsync(Stream, string, string, $"chat-attachments/{orderId:N}", ct)` $\rightarrow$ `Task<RecyclerDocumentUploadResponseDto>` | `200 OK`: `ApiResponse<ChatAttachmentUploadResponseDto>` (`MSG-NEG-UPLOAD-OK`); `403` (`MSG-NEG-FORBIDDEN`) hoặc `400` (`MSG-GEN-01`) |
| `POST /api/v1/trade/orders/{orderId}/proposals` | `Citizen, User, Recycler, Collector` | `Task<IActionResult> SendProposal(Guid orderId, [FromBody] SendProposalRequest request, CancellationToken ct = default)` | `INegotiationChatService.SendProposalAsync(Guid orderId, Guid senderUserId, string senderRole, SendProposalRequest request, CancellationToken ct = default)` $\rightarrow$ `Task<(ChatMessageDto ProposalMessage, IReadOnlyList<Guid> SupersededMessageIds, string ToastMessage, string RecipientNotification)>` + `NotifyProposalCreatedAsync(...)` | `201 Created`: `ApiResponse<ChatMessageDto>` (`MSG-NEG-01`) |
| `POST /api/v1/trade/orders/{orderId}/proposals/{messageId}/respond` | `Citizen, User, Recycler, Collector` | `Task<IActionResult> RespondToProposal(Guid orderId, Guid messageId, [FromBody] RespondProposalRequest request, CancellationToken ct = default)` | `INegotiationChatService.RespondToProposalAsync(Guid orderId, Guid proposalMessageId, Guid responderUserId, string responderRole, RespondProposalRequest request, CancellationToken ct = default)` $\rightarrow$ `Task<(ProposalAcceptanceResultDto Result, string ToastMessage)>` + `NotifyProposalRespondedAsync(...)` | `200 OK`: `ApiResponse<ProposalAcceptanceResultDto>` (`MSG-NEG-03`) |
| `POST /api/v1/trade/orders/{orderId}/accept-terms` | `Recycler, Collector` | `Task<IActionResult> AcceptOrderInitialTerms(Guid orderId, CancellationToken ct = default)` | `INegotiationChatService.AcceptOrderInitialTermsAsync(Guid orderId, Guid recyclerUserId, string recyclerRole, CancellationToken ct = default)` $\rightarrow$ `Task<(ProposalAcceptanceResultDto Result, string ToastMessage)>` + `NotifyProposalRespondedAsync(...)` | `200 OK`: `ApiResponse<ProposalAcceptanceResultDto>` (`MSG-NEG-03`) |
| `PUT /api/v1/trade/orders/{orderId}/messages/read` | `Citizen, User, Recycler, Collector` | `Task<IActionResult> MarkMessagesAsRead(Guid orderId, CancellationToken ct = default)` | `INegotiationChatService.MarkMessagesAsReadAsync(Guid orderId, Guid readerUserId, string readerRole, CancellationToken ct = default)` $\rightarrow$ `Task<int>` + (nếu `> 0`) `NotifyMessagesReadAsync(...)` | `200 OK`: `ApiResponse<object>` `{ orderId, markedCount, readAtUtc }` (`MSG-NEG-READ-OK`) |

### 2.2. SignalR Hub Methods & Server-to-Client Events (`NegotiationChatHub` — `/hubs/negotiation-chat`, `[Authorize]`)

| Hướng | Tên Method / Event | Tham số / Payload | Nhóm nhận (`Groups`) |
| :--- | :--- | :--- | :--- |
| **Lifecycle** | `OnConnectedAsync()` | Đọc `ClaimTypes.NameIdentifier` / `"sub"` | Thêm connection vào `user:{userId:D}` |
| **Client $\rightarrow$ Server** | `JoinOrderChatRoom(Guid orderId)` | Kiểm tra `VerifyChatRoomAccessAsync(orderId, userId, role)` (`BR-NEG-01`); lỗi ném `HubException` | Thêm vào `order:{orderId:D}`, gửi `"JoinedOrderChatRoom"` (`{ orderId, connectionId, joinedAt }`) về `Caller` |
| **Client $\rightarrow$ Server** | `LeaveOrderChatRoom(Guid orderId)` | `orderId` | Xóa connection khỏi `order:{orderId:D}` |
| **Client $\rightarrow$ Server** | `SendTypingIndicator(Guid orderId, bool isTyping)` | `orderId`, `isTyping` | Gửi `"UserTypingChanged"` (`{ orderId, userId, isTyping, timestamp }`) tới `OthersInGroup("order:{orderId:D}")` |
| **Server $\rightarrow$ Client** | `"ReceiveChatMessage"` | `{ orderId, message: ChatMessageDto, notification: string }` | `Clients.Group("order:{orderId:D}")` |
| **Server $\rightarrow$ Client** | `"ProposalCreated"` | `{ orderId, proposalMessage: ChatMessageDto, supersededMessageIds: Guid[], notification: string }` | `Clients.Group("order:{orderId:D}")` |
| **Server $\rightarrow$ Client** | `"ProposalResponded"` | `{ orderId, result: ProposalAcceptanceResultDto, notification: string }` | `Clients.Group("order:{orderId:D}")` |
| **Server $\rightarrow$ Client** | `"MessagesMarkedAsRead"` | `{ orderId, readerUserId, markedCount, readAtUtc }` | `Clients.Group("order:{orderId:D}")` |
| **Server $\rightarrow$ Client** | `"OrderChatUpdated"` | `{ orderId, eventType, updatedAt }` | `Clients.Group("user:{uid:D}")` cho `UserId`, `RecyclerUserId`, `Partner.UserId` (phát cả từ `SignalRNegotiationChatNotifier` và `TradeController.BroadcastOrderUpdatedAsync`) |

---

## 3. Cấu trúc Dữ liệu: Request DTOs, FluentValidation, Domain Entities & Response DTOs

### 3.1. Request DTOs & Luật FluentValidation (`NegotiationChatValidators.cs`)

| Request DTO | Thuộc tính & Kiểu | Validator & Luật kiểm tra (`RuleFor`) |
| :--- | :--- | :--- |
| **`SendChatMessageRequest`** | `string MessageType = "Text"`, `string? MessageContent`, `string? AttachmentUrl` | **`SendChatMessageRequestValidator`**:<br>- `MessageType`: `CascadeMode.Stop`, `NotEmpty()`, chỉ nhận `"text"` hoặc `"image"` (không phân biệt hoa thường).<br>- Khi `MessageType == "Text"`: `MessageContent` `NotEmpty()`, `MaximumLength(2000)`.<br>- Khi `MessageType == "Image"`: `AttachmentUrl` `NotEmpty()`, `MaximumLength(1000)`; `MessageContent` `MaximumLength(500)` nếu khác rỗng. |
| **`SendProposalRequest`** | `decimal ProposedPricePerKg`, `decimal ProposedWeightKg`, `string ProposedTimeSlot`, `string? CategoryCode`, `string? PickupAddress`, `double? PickupLatitude`, `double? PickupLongitude`, `string? Note` | **`SendProposalRequestValidator`**:<br>- `ProposedPricePerKg`: `GreaterThan(0m)`, `LessThanOrEqualTo(10_000_000m)`.<br>- `ProposedWeightKg`: `GreaterThan(0m)`, `LessThanOrEqualTo(100_000m)`.<br>- `ProposedTimeSlot`: `NotEmpty()`, `MaximumLength(150)` (cộng thêm kiểm tra ngày/giờ động qua `HandoverTradeSyncHelper.ValidateAppointmentWindowUtc` trong Service).<br>- `CategoryCode`: `MaximumLength(50)` nếu có.<br>- `PickupAddress`: `MaximumLength(300)` nếu có.<br>- `Note`: `MaximumLength(1000)` nếu có. |
| **`RespondProposalRequest`** | `bool IsAccepted = true`, `string? ResponseNote` | **`RespondProposalRequestValidator`**:<br>- `ResponseNote`: `MaximumLength(500)` nếu khác rỗng. |
| **`UploadChatAttachment` (`IFormFile`)** | `IFormFile file` (multipart/form-data) | Validate trực tiếp tại Controller: khác `null`, `Length > 0`, `Length <= 5 * 1024 * 1024` (5 MB), `ContentType` thuộc `{"image/jpeg", "image/png", "image/webp"}` (tầng `CloudflareR2StorageService` kiểm tra thêm đuôi `.jpg`, `.jpeg`, `.png`, `.webp`, `.pdf` và giới hạn cứng 10 MB). |

### 3.2. Domain Entities & Bảng PostgreSQL (`ApplicationDbContext` / `TradeAndGamificationConfigurations.cs`)

| Entity & Bảng DB | Thuộc tính chính & Kiểu | Ràng buộc / Enum / Index |
| :--- | :--- | :--- |
| **`TradeOrder`** (`trade_orders`) | `Id (Guid PK = HandoverRequest.Id)`, `UserId (Guid FK -> users)`, `PartnerId (Guid FK -> collection_partners)`, `RecyclerUserId (Guid? FK -> recycler_profiles.user_id)`, `Status (OrderStatus)`, `ScheduledAt (DateTime)`, `EstimatedWeightKg (decimal 12,3)`, `Note (string?)`, `CategoryCode (string? max 50)`, `InitialPricePerKg (decimal? 12,2)`, `AgreedPricePerKg (decimal? 12,2)`, `ProposedTimeSlot (string? max 150)`, `ConfirmedTimeSlot (string? max 150)`, `PickupAddress (string?)`, `AcceptedAt (DateTime?)`, `CreatedAt`, `UpdatedAt` | `Status` lưu dạng chuỗi (`HasConversion<string>()`, max 30): `Pending`, `Accepted`, `Rejected`, `Completed`, `Cancelled`, `Negotiating`, `Scheduled`, `Expired`, `Disputed`, `AwaitingConfirmation`.<br>Indexes: `idx_trade_orders_user_id`, `idx_trade_orders_partner_id`, `idx_trade_orders_recycler_user_id`. |
| **`ChatMessage`** (`chat_messages`) | `Id (Guid PK)`, `TradeOrderId (Guid FK -> trade_orders, Cascade)`, `SenderUserId (Guid FK -> users, Restrict)`, `SenderRole (string max 30)`, `MessageType (ChatMessageType)`, `MessageContent (string? max 2000)`, `AttachmentUrl (string? max 1000)`, `ProposalStatus (ProposalStatus?)`, `ProposedPricePerKg (decimal? 12,2)`, `ProposedWeightKg (decimal? 12,3)`, `ProposedTimeSlot (string? max 150)`, `ProposalDataJson (string? jsonb)`, `IsRead (bool default false)`, `SentAt (DateTime)`, `ReadAt (DateTime?)`, `CreatedAt`, `UpdatedAt` | `MessageType`: `Text`, `Image`, `Proposal`, `System`.<br>`ProposalStatus`: `Pending`, `Accepted`, `Superseded`, `Rejected`.<br>Indexes: `ix_chat_messages_order_id_sent_at (trade_order_id, sent_at)`, `ix_chat_messages_order_id_proposal_status (trade_order_id, proposal_status)`. |
| **Bảng đồng bộ liên thông** | `HandoverRequests` (`handover_requests`), `HandoverRequestItems` (`handover_request_items`), `RecyclerProfiles` (`recycler_profiles`), `RecyclerPrices` (`recycler_prices`), `CollectionPartners` (`collection_partners`), `WasteCategories` (`waste_categories`) | Đồng bộ 2 chiều qua `HandoverTradeSyncHelper`: `EnsureTradeOrderForChatAsync`, `SyncNegotiationToHandoverAsync`, `LockHandoverItemPricesAsync`. |

### 3.3. Output / Response DTOs (`NegotiationChatDtos.cs` & `ApiResponse<T>`)

- **`OrderChatThreadDto`**:
  - Thông tin phòng & 2 bên: `OrderId`, `CitizenUserId`, `CitizenName`, `RecyclerUserId`, `FacilityName`.
  - Trạng thái & điều khoản: `OrderStatus`, `CategoryCode`, `EstimatedWeightKg`, `InitialPricePerKg`, `AgreedPricePerKg`, `ProposedTimeSlot`, `ConfirmedTimeSlot`, `PickupAddress`, `ScheduledAt`, `AcceptedAt`.
  - Cờ điều khiển UI: `IsProposalLocked` (`!IsProposalAllowed(Status)`), `IsInquiryOnly` (`Note` chứa `[INQUIRY]` && `Negotiating` && chưa chốt `AgreedPricePerKg`), `IsChatOpen` (`IsGeneralChatAllowed(Status)`), `UnreadCount`.
  - Nội dung: `ActiveProposal` (`ChatMessageDto?`), `Messages` (`PagedResult<ChatMessageDto>`: `Items`, `PageNumber`, `PageSize`, `TotalRecords`, `TotalPages`, `HasPreviousPage`, `HasNextPage`).
- **`ChatMessageDto`**: `Id`, `OrderId`, `SenderUserId`, `SenderName`, `SenderRole`, `MessageType`, `MessageContent`, `AttachmentUrl`, `Proposal` (`NegotiationProposalPayloadDto?`), `IsRead`, `SentAt`, `ReadAt`.
- **`NegotiationProposalPayloadDto`**: `ProposedPricePerKg`, `ProposedWeightKg`, `ProposedTimeSlot`, `CategoryCode`, `PickupAddress`, `Note`, `ProposalStatus`, `RespondedByUserId`, `RespondedAt`, `ResponseNote`.
- **`ProposalAcceptanceResultDto`**: `OrderId`, `ProposalMessageId`, `ProposalStatus`, `OrderStatus`, `AgreedPricePerKg`, `ConfirmedWeightKg`, `ConfirmedTimeSlot`, `AcceptedAt`, `IsProposalLocked`, `SystemMessage` (`ChatMessageDto`).
- **`ChatAttachmentUploadResponseDto`**: `AttachmentUrl`, `FileName`, `ContentType`, `FileSizeBytes`, `UploadedAt`.

---

## 4. Sơ đồ Tuần tự Luồng Dữ liệu (End-to-End Sequence Diagram)

```mermaid
sequenceDiagram
    autonumber
    actor Citizen
    actor Recycler
    participant Hub as "NegotiationChatHub (/hubs/negotiation-chat)"
    participant Ctrl as "NegotiationChatController"
    participant Val as "FluentValidation Validators"
    participant Svc as "NegotiationChatService"
    participant Sync as "HandoverTradeSyncHelper"
    participant R2 as "CloudflareR2StorageService"
    participant Notifier as "SignalRNegotiationChatNotifier"
    participant DB as "PostgreSQL (ApplicationDbContext)"

    Citizen->>Hub: Connect (?access_token=JWT) -> OnConnectedAsync()
    Hub-->>Citizen: AddToGroup("user:{citizenId}")
    Citizen->>Hub: JoinOrderChatRoom(orderId)
    Hub->>Svc: VerifyChatRoomAccessAsync(orderId, citizenId, role)
    Svc->>Sync: EnsureTradeOrderForChatAsync(db, orderId)
    Sync->>DB: Đọc HandoverRequests & TradeOrders (đồng bộ nếu lệch trạng thái)
    Svc-->>Hub: true (BR-NEG-01 hợp lệ)
    Hub-->>Citizen: Emit "JoinedOrderChatRoom" tới Caller

    Recycler->>Ctrl: POST /messages/attachments (IFormFile <= 5MB)
    Ctrl->>Svc: VerifyChatRoomAccessAsync(...)
    Ctrl->>R2: UploadRecyclerDocumentAsync(..., "chat-attachments/{orderId:N}")
    R2-->>Ctrl: RecyclerDocumentUploadResponseDto (FileUrl)
    Ctrl-->>Recycler: 200 OK ApiResponse<ChatAttachmentUploadResponseDto> (MSG-NEG-UPLOAD-OK)

    Citizen->>Ctrl: POST /proposals (SendProposalRequest)
    Ctrl->>Val: _proposalValidator.ValidateAsync(request)
    Ctrl->>Svc: SendProposalAsync(orderId, citizenId, role, request)
    Svc->>DB: Load Pending Proposals -> chuyển ProposalStatus = Superseded
    Svc->>Sync: ValidateAppointmentWindowUtc (BR-NEG-04) & gỡ tag [INQUIRY]
    Svc->>DB: Order.Status = Negotiating, thêm ChatMessage(Proposal, Pending)
    Svc->>Sync: SyncNegotiationToHandoverAsync (cập nhật HandoverRequest & Items)
    Svc->>DB: SaveChangesAsync()
    Svc-->>Ctrl: (ProposalMessage, SupersededIds, Toast, RecipientNotification)
    Ctrl->>Notifier: NotifyProposalCreatedAsync(...)
    Notifier-->>Hub: Emit "ProposalCreated" (order:{id}) & "OrderChatUpdated" (user:{id})
    Ctrl-->>Citizen: 201 Created ApiResponse<ChatMessageDto> (MSG-NEG-01)

    Recycler->>Ctrl: POST /proposals/{messageId}/respond (IsAccepted = true)
    Ctrl->>Val: _respondValidator.ValidateAsync(request)
    Ctrl->>Svc: RespondToProposalAsync(orderId, messageId, recyclerId, role, request)
    Svc->>Svc: Chặn tự phản hồi, chặn Superseded / đã xử lý (BR-NEG-03)
    Svc->>DB: ProposalStatus = Accepted, OrderStatus = Accepted, khóa giá/khối lượng/khung giờ, thêm System ChatMessage
    Svc->>Sync: SyncNegotiationToHandoverAsync -> LockHandoverItemPricesAsync (BR-NEG-05)
    Svc->>DB: SaveChangesAsync()
    Svc-->>Ctrl: (ProposalAcceptanceResultDto, ToastMessage)
    Ctrl->>Notifier: NotifyProposalRespondedAsync(...)
    Notifier-->>Hub: Emit "ProposalResponded" (order:{id}) & "OrderChatUpdated" (user:{id})
    Ctrl-->>Recycler: 200 OK ApiResponse<ProposalAcceptanceResultDto> (MSG-NEG-03)
```

---

## 5. Luồng Dữ liệu, Gọi Hàm & Trả Kết quả Chi tiết theo Từng Chức năng

### 5.1. Kết nối SignalR WebSocket & Điều phối Phòng chat (`NegotiationChatHub`)
1. **Xác thực kết nối:** Middleware `JwtBearerEvents.OnMessageReceived` trong `Program.cs` trích xuất token từ query string `?access_token=...` khi `path.StartsWithSegments("/hubs/negotiation-chat")` (do WebSocket trình duyệt không gắn custom `Authorization` header). Hub gắn `[Authorize]`.
2. **`OnConnectedAsync()`:** Đọc `ClaimTypes.NameIdentifier` hoặc `"sub"`; nếu là `Guid` hợp lệ, gọi `Groups.AddToGroupAsync(Context.ConnectionId, $"user:{userId:D}")` để client nhận thông báo cập nhật danh sách hội thoại (`OrderChatUpdated`) ở mọi màn hình.
3. **`JoinOrderChatRoom(Guid orderId)`:**
   - Gọi `INegotiationChatService.VerifyChatRoomAccessAsync(orderId, userId, role, Context.ConnectionAborted)`.
   - Hàm này gọi `LoadAndAuthorizeOrderContextAsync(..., allowStaffOnDisputed: true)` và trả `false` nếu bắt `ForbiddenAccessException` hoặc `NotFoundException`.
   - Nếu `false`, Hub ném `HubException("Bạn không có quyền tham gia phòng thương lượng của đơn bàn giao này (BR-NEG-01).")`.
   - Nếu `true`, thêm connection vào `order:{orderId:D}` và gửi `"JoinedOrderChatRoom"` (`{ orderId, connectionId, joinedAt }`) về `Clients.Caller`.
4. **`LeaveOrderChatRoom(Guid orderId)` & `SendTypingIndicator(Guid orderId, bool isTyping)`:** Rời group `order:{orderId:D}` hoặc phát `"UserTypingChanged"` (`{ orderId, userId, isTyping, timestamp }`) tới `Clients.OthersInGroup(groupName)`.

### 5.2. Tải Lịch sử & Trạng thái Phòng Chat (`GET /api/v1/trade/orders/{orderId}/messages`)
- **Đầu vào:** `orderId` (route), `page = 1`, `pageSize = 50` (query). Controller gọi `_chatService.GetOrderChatThreadAsync(orderId, CallerUserId, CallerRole, page, pageSize, ct)`.
- **Xử lý bên trong `NegotiationChatService.GetOrderChatThreadAsync`:**
  1. Chuẩn hóa phân trang: `page = Math.Max(1, page)` và `pageSize = Math.Clamp(pageSize, 1, 100)`.
  2. Gọi `LoadAndAuthorizeOrderContextAsync(orderId, callerUserId, callerRole, allowStaffOnDisputed: true, ct)`:
     - Trước hết gọi `HandoverTradeSyncHelper.EnsureTradeOrderForChatAsync(_db, orderId, ct)`: kiểm tra `HandoverRequests` (`AsNoTracking`). Nếu có `HandoverRequest` mà `TradeOrders` chưa có hoặc lệch `Status`, tự động gọi `SyncHandoverToTradeOrderAsync` để đồng bộ sang `TradeOrders`; sau đó nạp `TradeOrder` kèm `Include(User)`, `Include(Partner)`, `Include(RecyclerProfile)`. Không tìm thấy ném `NotFoundException` (`404`).
     - Xác định `recyclerUserId` và `facilityName` theo thứ tự ưu tiên: `order.RecyclerProfile` $\rightarrow$ `order.Partner` $\rightarrow$ truy vấn `RecyclerProfiles` (`AsNoTracking`) $\rightarrow$ fallback `order.RecyclerUserId ?? order.PartnerId`.
     - Kiểm tra `BR-NEG-01` & `BR-DSP-06`: Nếu caller không phải Citizen (`order.UserId`) và không phải Recycler (`recyclerUserId` hoặc `order.PartnerId`), chỉ cho phép `Staff`/`Admin` khi `allowStaffOnDisputed == true && order.Status == OrderStatus.Disputed`; ngược lại ném `ForbiddenAccessException("BR-NEG-01", "MSG-NEG-FORBIDDEN", ...)`.
  3. Truy vấn `ChatMessages` (`AsNoTracking`, `Include(SenderUser)`): đếm `totalCount`, đếm `unreadCount` (`SenderUserId != callerUserId && !IsRead`), lấy `activeProposalEntity` mới nhất có `MessageType == Proposal && ProposalStatus == Pending`, và lấy danh sách tin nhắn trang hiện tại sắp theo `OrderBy(m => m.SentAt)`.
  4. Map từng `ChatMessage` qua `MapToMessageDto(...)` (tự động đặt `senderName = "Hệ thống EcoLink"` nếu là `System`, hoặc `CitizenName`/`FacilityName`; deserialize `ProposalDataJson` sang `NegotiationProposalPayloadDto` với fallback từ các cột phẳng nếu JSON lỗi).
- **Đầu ra (`200 OK` - `MSG-NEG-THREAD-OK`):**
```json
{
  "success": true,
  "messageCode": "MSG-NEG-THREAD-OK",
  "message": "Tải lịch sử thương lượng và điều khoản đơn bàn giao thành công.",
  "data": {
    "orderId": "8f2b3a11-7e44-4c9d-9a11-223344556677",
    "citizenUserId": "11111111-1111-1111-1111-111111111111",
    "citizenName": "Nguyễn Văn An",
    "recyclerUserId": "22222222-2222-2222-2222-222222222222",
    "facilityName": "Vựa Phế Liệu Xanh",
    "orderStatus": "Negotiating",
    "categoryCode": "plastic",
    "estimatedWeightKg": 12.5,
    "initialPricePerKg": 8500,
    "agreedPricePerKg": null,
    "proposedTimeSlot": "2026-12-02 (09:00 - 11:00)",
    "confirmedTimeSlot": null,
    "pickupAddress": "123 Lê Lợi, Q.1, TP.HCM",
    "isProposalLocked": false,
    "isInquiryOnly": false,
    "isChatOpen": true,
    "unreadCount": 1,
    "activeProposal": null,
    "messages": {
      "items": [],
      "pageNumber": 1,
      "pageSize": 50,
      "totalRecords": 0,
      "totalPages": 0,
      "hasPreviousPage": false,
      "hasNextPage": false
    }
  }
}
```

### 5.3. Tải Ảnh Đính kèm Lên Cloudflare R2 (`POST .../messages/attachments`)
- **Đầu vào & Validate tại Controller:** Nhận `IFormFile file`. Kiểm tra `file != null && file.Length > 0`, `file.Length <= 5MB`, `ContentType` thuộc `image/jpeg`, `image/png`, `image/webp`; vi phạm trả trực tiếp `400 Bad Request` với `MSG-GEN-01`.
- **Kiểm tra quyền & Upload:** Gọi `_chatService.VerifyChatRoomAccessAsync(orderId, CallerUserId, CallerRole, ct)`. Nếu `false` trả `403 Forbidden` (`MSG-NEG-FORBIDDEN`). Sau đó mở stream và gọi `_fileStorageService.UploadRecyclerDocumentAsync(stream, file.FileName, file.ContentType, $"chat-attachments/{orderId:N}", ct)`. `CloudflareR2StorageService` ký `PUT` bằng AWS SigV4 (hoặc trả URL fallback khi thiếu R2 secret) và trả `RecyclerDocumentUploadResponseDto`.
- **Đầu ra:** `200 OK` bọc `ChatAttachmentUploadResponseDto` với `MessageCode = "MSG-NEG-UPLOAD-OK"`.

### 5.4. Gửi Tin nhắn Văn bản hoặc Hình ảnh (`POST .../messages`)
- **Đầu vào & Validation:** Controller validate `SendChatMessageRequest` qua `_messageValidator.ValidateAsync`; lỗi trả `400` (`MSG-GEN-01`).
- **Xử lý Service (`SendMessageAsync`):**
  1. Gọi `LoadAndAuthorizeOrderContextAsync(..., allowStaffOnDisputed: false)`.
  2. Kiểm tra `IsGeneralChatAllowed(context.Order.Status)`: cho phép khi đơn ở các trạng thái `Pending`, `Negotiating`, `Accepted`, `Scheduled`, `AwaitingConfirmation`, `Completed`, `Disputed` (`BR-NEG-02` giữ chat mở để hỏi đường); nếu là `Rejected`, `Cancelled`, `Expired` thì ném `BusinessRuleException("BR-NEG-02", "MSG-NEG-CHAT-CLOSED", ...)`.
  3. Tạo thực thể `ChatMessage` (`ChatMessageType.Image` hoặc `ChatMessageType.Text`, `SenderRole` chuẩn hóa thành `"Citizen"` hoặc `"Recycler"`), lưu `_db.ChatMessages.Add(chatMessage)` và `SaveChangesAsync`.
- **Phát SignalR & Trả kết quả:** Controller gọi `_chatNotifier.NotifyMessageReceivedAsync(orderId, message, recipientNotification, ct)` phát `"ReceiveChatMessage"` tới `order:{orderId:D}` và `"OrderChatUpdated"` tới `user:{uid:D}`, rồi trả `201 Created` (`MSG-NEG-02`).

### 5.5. Gửi Đề xuất / Phản Đề xuất Thương lượng (`POST .../proposals`)
- **Đầu vào & Validation:** Validate `SendProposalRequest` qua `_proposalValidator.ValidateAsync` (`ProposedPricePerKg` $\in (0, 10\_000\_000]$, `ProposedWeightKg` $\in (0, 100\_000]$, `ProposedTimeSlot` bắt buộc tối đa 150 ký tự).
- **Xử lý Service (`SendProposalAsync`):**
  1. Gọi `LoadAndAuthorizeOrderContextAsync(..., allowStaffOnDisputed: false)`.
  2. Kiểm tra `IsProposalAllowed(context.Order.Status)`: chỉ hợp lệ khi `Pending` hoặc `Negotiating`; nếu đã khóa ném `BusinessRuleException("BR-NEG-02", "MSG-NEG-PROPOSAL-LOCKED", ...)`.
  3. **Ghi đè đề xuất cũ (`BR-NEG-03`):** Truy vấn mọi `ChatMessages` của `orderId` có `MessageType == Proposal && ProposalStatus == Pending`, cập nhật tất cả sang `ProposalStatus.Superseded` (cả cột phẳng lẫn `ProposalDataJson`) và gom ID vào `supersededIds`.
  4. **Kiểm tra khung giờ (`BR-NEG-04`):** Gọi `HandoverTradeSyncHelper.TryParseAppointmentSlotUtc(normalizedTimeSlot, context.Order.ScheduledAt, ...)` — nếu có ngày tường minh (`hasExplicitDate`), gọi `HandoverTradeSyncHelper.ValidateAppointmentWindowUtc(parsedSlotUtc, hasTime)` để chặn ngày quá khứ hoặc quá `MaxAppointmentAheadDays` (`30` ngày) $\rightarrow$ vi phạm ném `BusinessRuleException("BR-NEG-04", "MSG-GEN-01", ...)`.
  5. **Cập nhật `TradeOrder` & Gỡ tag `[INQUIRY]`:** Nếu `OrderStatus.Pending` thì chuyển `OrderStatus.Negotiating`; xóa `[INQUIRY]` trong `Note`; cập nhật `ProposedTimeSlot`, `ScheduledAt`, `EstimatedWeightKg`, `InitialPricePerKg` (nếu chưa có), reset `AgreedPricePerKg = null`, cập nhật `CategoryCode` (lowercase) và `PickupAddress`.
  6. **Tạo `ChatMessage` mới & Đồng bộ `HandoverRequest`:** Tạo `ChatMessage` kiểu `Proposal`, trạng thái `Pending`, kèm `ProposalDataJson`. Gọi `HandoverTradeSyncHelper.SyncNegotiationToHandoverAsync(_db, context.Order, agreedPricePerKg: null, proposedWeightKg: request.ProposedWeightKg, timeSlotText: normalizedTimeSlot, ct)` để đồng bộ trạng thái, `ProposedTimeSlot`, `WasteCategoryId` (nếu đơn 1 dòng) và `EstimatedWeightKg` sang `HandoverRequests`/`HandoverRequestItems`, rồi `SaveChangesAsync`.
- **Phát SignalR & Trả kết quả:** Controller gọi `NotifyProposalCreatedAsync(orderId, proposalMessage, supersededIds, recipientNotification, ct)` phát `"ProposalCreated"` (kèm `supersededMessageIds` để UI vô hiệu hóa nút Accept trên card cũ) và `"OrderChatUpdated"`, trả `201 Created` (`MSG-NEG-01`).

### 5.6. Phản hồi Đề xuất (`POST .../proposals/{messageId}/respond`)
- **Đầu vào & Validation:** `RespondProposalRequest` (`IsAccepted`, `ResponseNote` $\le 500$) qua `_respondValidator.ValidateAsync`.
- **Xử lý Service (`RespondToProposalAsync`):**
  1. Kiểm tra `LoadAndAuthorizeOrderContextAsync(..., allowStaffOnDisputed: false)` và `IsProposalAllowed(context.Order.Status)` (nếu không ném `MSG-NEG-PROPOSAL-LOCKED`).
  2. Tìm `proposalMessage` theo `Id == proposalMessageId && TradeOrderId == orderId && MessageType == Proposal`; thiếu ném `NotFoundException`.
  3. Kiểm tra `BR-NEG-03`:
     - `proposalMessage.SenderUserId == responderUserId` $\rightarrow$ `BusinessRuleException("BR-NEG-03", "MSG-NEG-SELF-RESPONSE", ...)`.
     - `proposalMessage.ProposalStatus == ProposalStatus.Superseded` $\rightarrow$ `BusinessRuleException("BR-NEG-03", "MSG-NEG-SUPERSEDED", ...)`.
     - `proposalMessage.ProposalStatus != ProposalStatus.Pending` $\rightarrow$ `BusinessRuleException("BR-NEG-03", "MSG-NEG-ALREADY-RESPONDED", ...)`.
  4. **Nếu `request.IsAccepted == true`:**
     - Chuyển `proposalMessage.ProposalStatus = ProposalStatus.Accepted`, `IsRead = true`, `ReadAt = now`.
     - Chốt cứng lên `TradeOrder`: `AgreedPricePerKg = proposalMessage.ProposedPricePerKg ?? InitialPricePerKg`, `EstimatedWeightKg`, `ConfirmedTimeSlot`, cập nhật `ScheduledAt` nếu parse được ngày, chuyển `Status = OrderStatus.Accepted`, `AcceptedAt = now`.
     - Tạo `ChatMessage` kiểu `System` ghi nhận điều khoản đã khóa.
     - Đồng bộ sang `HandoverRequest` qua `SyncNegotiationToHandoverAsync(..., agreedPricePerKg: context.Order.AgreedPricePerKg, ...)` — bên trong hàm này gọi `LockHandoverItemPricesAsync` để khóa `HandoverRequestItem.AgreedPricePerKg` (`BR-NEG-05`).
  5. **Nếu `request.IsAccepted == false`:**
     - Chuyển `proposalMessage.ProposalStatus = ProposalStatus.Rejected`, giữ `TradeOrder.Status = OrderStatus.Negotiating`, tạo `ChatMessage` kiểu `System` (kèm `ResponseNote` nếu có) và gọi `SyncNegotiationToHandoverAsync` với giá `null`.
  6. Cập nhật `ProposalDataJson` lưu thêm `RespondedByUserId`, `RespondedAt`, `ResponseNote` và gọi `SaveChangesAsync`.
- **Phát SignalR & Trả kết quả:** Controller gọi `NotifyProposalRespondedAsync(orderId, result, toastMessage, ct)` phát `"ProposalResponded"` + `"OrderChatUpdated"`, trả `200 OK` `ApiResponse<ProposalAcceptanceResultDto>` (`MSG-NEG-03`).

### 5.7. Chấp nhận Trực tiếp Điều khoản Ban đầu (`POST .../accept-terms`)
- **Đầu vào:** Chỉ cho phép `[Authorize(Roles = "Recycler,Collector")]`.
- **Xử lý Service (`AcceptOrderInitialTermsAsync`):**
  1. Kiểm tra nếu `context.IsCallerCitizen` $\rightarrow$ ném `ForbiddenAccessException("BR-NEG-05", "MSG-NEG-ONLY-RECYCLER", ...)`.
  2. Kiểm tra `IsProposalAllowed(context.Order.Status)` (vi phạm ném `MSG-NEG-PROPOSAL-LOCKED`).
  3. Tìm `latestPendingProposal` của đơn: nếu tồn tại và do đối phương (`SenderUserId != recyclerUserId`) gửi thì **ủy quyền trực tiếp** sang `RespondToProposalAsync(..., new RespondProposalRequest { IsAccepted = true }, ct)`.
  4. Nếu chưa có đề xuất từ Citizen: chốt `AgreedPricePerKg ??= InitialPricePerKg`, `ConfirmedTimeSlot`, chuyển `Status = OrderStatus.Accepted`, `AcceptedAt = now`, tạo `ChatMessage` kiểu `System`, đồng bộ `SyncNegotiationToHandoverAsync` (khóa `HandoverRequestItem.AgreedPricePerKg`) và `SaveChangesAsync`.
- **Đầu ra:** Phát SignalR `"ProposalResponded"` + `"OrderChatUpdated"` và trả `200 OK` (`MSG-NEG-03`).

### 5.8. Đánh dấu Đã đọc (`PUT .../messages/read`)
- `MarkMessagesAsReadAsync` lọc toàn bộ `ChatMessages` có `TradeOrderId == orderId && SenderUserId != readerUserId && !IsRead`, gán `IsRead = true`, `ReadAt = now`, `UpdatedAt = now` và `SaveChangesAsync`.
- Nếu `markedCount > 0`, Controller gọi `_chatNotifier.NotifyMessagesReadAsync(orderId, CallerUserId, markedCount, readAtUtc, ct)` phát `"MessagesMarkedAsRead"` tới group `order:{orderId:D}`. Trả `200 OK` `{ orderId, markedCount, readAtUtc }` (`MSG-NEG-READ-OK`).

---

## 6. Giao tiếp Liên Module (Inter-Module Communication) & Tổng hợp `BR-*` / `MSG-*`

### 6.1. Bảng Giao tiếp Liên Module

| Chiều | Module / Thành phần | Cơ chế giao tiếp | Dữ liệu trao đổi & Mục đích |
| :--- | :--- | :--- | :--- |
| **Upstream $\rightarrow$ M-08** | **M-06** (`HandoverRequestService`), **M-07** (`HandoverReceiptService`), **M-11** (`ComplaintService`) | Gọi trực tiếp `HandoverTradeSyncHelper.SyncHandoverToTradeOrderAsync` & `SyncReceiptCompletionAsync` | Đồng bộ vòng đời `HandoverRequest` / `HandoverReceipt` sang `TradeOrders`, tự chèn `ChatMessage` kiểu `System` khi đổi trạng thái, hoàn tất biên nhận hoặc mở tranh chấp `Disputed`. |
| **Upstream $\rightarrow$ M-08** | `TradeController` | Gọi `IHubContext<NegotiationChatHub>` (`BroadcastOrderUpdatedAsync`) | Khi tạo/đổi trạng thái/đổi khung giờ `TradeOrder`, phát SignalR `"OrderChatUpdated"` vào group `user:{uid:D}` để cập nhật danh sách chat theo thời gian thực. |
| **M-08 $\rightarrow$ Downstream** | **M-06** (`HandoverRequestService`) & **M-07** (`HandoverReceiptService`) | Gọi `HandoverTradeSyncHelper.SyncNegotiationToHandoverAsync` & `LockHandoverItemPricesAsync` | Đồng bộ thay đổi khối lượng, loại rác, khung giờ hẹn (`ProposedTimeSlot`/`ConfirmedTimeSlot`), trạng thái `Negotiating`/`Accepted` và khóa đơn giá `HandoverRequestItem.AgreedPricePerKg` dùng cho lập biên nhận. |
| **M-08 $\rightarrow$ Downstream** | **M-02 / Hạ tầng Lưu trữ** (`CloudflareR2StorageService` qua `IFileStorageService`) | DI interface `IFileStorageService` (`HttpClient` AWS SigV4) | Lưu ảnh phế liệu/điểm hẹn trong chat lên bucket R2 tại `chat-attachments/{orderId:N}/...`. |
| **M-08 $\rightarrow$ Downstream** | **M-11** (`ComplaintService` / Staff Dispute) | Chia sẻ bảng `chat_messages` & `LoadAndAuthorizeOrderContextAsync(..., allowStaffOnDisputed: true)` | Cho phép Staff đọc toàn bộ lịch sử tin nhắn bất biến (`BR-DSP-06`) khi đơn có khiếu nại ở trạng thái `OrderStatus.Disputed`. |

### 6.2. Tổng hợp Quy tắc Nghiệp vụ & Mã Thông điệp (`BR-*`, `MSG-*`)

| Mã Code | Ý nghĩa & Vị trí thực thi trong mã nguồn |
| :--- | :--- |
| **`BR-NEG-01`** | Phòng chat chỉ hiển thị cho Citizen (`Order.UserId`) và Recycler (`RecyclerUserId` / `PartnerId`) của đơn đó (`NegotiationChatService.LoadAndAuthorizeOrderContextAsync`, `NegotiationChatHub.JoinOrderChatRoom`). |
| **`BR-NEG-02`** | Đề xuất giá/khung giờ chỉ tạo hoặc phản hồi được khi đơn ở `Pending`/`Negotiating` (`IsProposalAllowed`). Tin nhắn `Text`/`Image` vẫn mở ngay cả sau khi `Accepted`/`Scheduled`/`Completed` để hỏi đường (`IsGeneralChatAllowed`). |
| **`BR-NEG-03`** | Chỉ đề xuất `Pending` mới nhất có hiệu lực: tạo đề xuất mới tự động chuyển mọi đề xuất `Pending` cũ thành `Superseded`; cấm tự phản hồi đề xuất của chính mình; cấm phản hồi đề xuất `Superseded` hoặc đã phản hồi. |
| **`BR-NEG-04`** | Khung giờ thu gom đề xuất bắt buộc hợp lệ, không thuộc quá khứ và không vượt quá 30 ngày (`HandoverTradeSyncHelper.ValidateAppointmentWindowUtc`). |
| **`BR-NEG-05`** | Chỉ Recycler (`AcceptOrderInitialTermsAsync`) mới được bấm chốt điều khoản ban đầu; khi chốt, hệ thống lưu cứng `AgreedPricePerKg`, `ConfirmedTimeSlot`, `AcceptedAt` và khóa `HandoverRequestItem.AgreedPricePerKg` (`LockHandoverItemPricesAsync`). |
| **`BR-HND-02`**, **`BR-DSP-06`** | Tự chuyển `Pending` $\rightarrow$ `Negotiating` khi gửi đề xuất (`BR-HND-02`); cho phép `Staff`/`Admin` chỉ đọc lịch sử chat khi đơn ở trạng thái `Disputed` (`BR-DSP-06`). |
| **`MSG-NEG-*`, `MSG-GEN-01`** | `MSG-NEG-THREAD-OK` (200 GET thread), `MSG-NEG-UPLOAD-OK` (200 upload ảnh), `MSG-NEG-READ-OK` (200 đánh dấu đọc), `MSG-NEG-01` (201 tạo đề xuất), `MSG-NEG-02` (201 gửi tin nhắn + nội dung thông báo), `MSG-NEG-03` (200 chốt/phản hồi đề xuất), `MSG-NEG-FORBIDDEN` (403), `MSG-NEG-CHAT-CLOSED` (400), `MSG-NEG-PROPOSAL-LOCKED` (400), `MSG-NEG-SELF-RESPONSE` (400), `MSG-NEG-SUPERSEDED` (400), `MSG-NEG-ALREADY-RESPONDED` (400), `MSG-NEG-ONLY-RECYCLER` (403), `MSG-GEN-01` (400 validation / khung giờ). |
