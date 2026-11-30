# TÀI LIỆU LUỒNG CODE MODULE M-08: HỘP THOẠI THƯƠNG LƯỢNG THỜI GIAN THỰC (REAL-TIME NEGOTIATION CHATBOX)

**Mã Module:** `M-08` (`FE-08`: `U-08`, `R-05`)  
**Vai trò tham gia (RBAC):** `Citizen / User`, `Recycler / Collector`, và `Staff / Admin` (chỉ đọc phòng chat khi đơn ở trạng thái `OrderStatus.Disputed`).  
**Giao thức:** REST API (`/api/v1/trade/orders/{orderId}`) + SignalR WebSocket (`/hubs/negotiation-chat`).

---

## 1. Bản đồ Thành phần Mã nguồn theo Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `NegotiationChatController`, `NegotiationChatHub`, `SignalRNegotiationChatNotifier` | `Ecolink.WebApi/Controllers/NegotiationChatController.cs`, `Ecolink.WebApi/Hubs/NegotiationChatHub.cs` |
| **`Ecolink.Application`** | `INegotiationChatService`, `INegotiationChatNotifier`, `NegotiationChatDtos`, Validators (`SendChatMessageRequestValidator`, `SendProposalRequestValidator`, `RespondProposalRequestValidator`) | `Ecolink.Application/Interfaces/INegotiationChatInterfaces.cs`, `Dtos/NegotiationChatDtos.cs`, `Validators/NegotiationChatValidators.cs` |
| **`Ecolink.Infrastructure`** | `NegotiationChatService`, `HandoverTradeSyncHelper`, `CloudflareR2StorageService` | `Ecolink.Infrastructure/Services/NegotiationChatService.cs`, `HandoverTradeSyncHelper.cs` |
| **`Ecolink.Domain`** | `TradeOrder`, `ChatMessage`, `ChatMessageType`, `ProposalStatus`, `OrderStatus` | `Ecolink.Domain/Entities/TradeEntities.cs`, `Ecolink.Domain/Enums/DomainEnums.cs` |

---

## 2. Sơ đồ Luồng Thương lượng Thời gian thực (REST + SignalR + Đồng bộ Đơn)

```mermaid
sequenceDiagram
    autonumber
    actor Citizen
    actor Recycler
    participant Hub as NegotiationChatHub (/hubs/negotiation-chat)
    participant Ctrl as NegotiationChatController
    participant Svc as NegotiationChatService
    participant Sync as HandoverTradeSyncHelper
    participant Notifier as SignalRNegotiationChatNotifier
    participant DB as PostgreSQL

    Citizen->>Hub: Connect (?access_token=...) -> OnConnectedAsync() vào group user:{userId}
    Citizen->>Hub: JoinOrderChatRoom(orderId) -> Kiểm tra BR-NEG-01 -> group order:{orderId}
    Recycler->>Hub: JoinOrderChatRoom(orderId)

    Citizen->>Ctrl: POST /api/v1/trade/orders/{orderId}/proposals (SendProposalRequest)
    Ctrl->>Svc: SendProposalAsync(...)
    Svc->>DB: Chuyển các Proposal Pending cũ -> Superseded
    Svc->>DB: Tạo ChatMessage (Proposal, Pending), chuyển Order Pending -> Negotiating
    Svc->>Sync: SyncNegotiationToHandoverAsync (gỡ tag [INQUIRY], đồng bộ HandoverRequest)
    Svc-->>Ctrl: ProposalMessage + SupersededMessageIds
    Ctrl->>Notifier: NotifyProposalCreatedAsync
    Notifier-->>Hub: Emit "ProposalCreated" (group order:{id}) & "OrderChatUpdated" (group user:{id})

    Recycler->>Ctrl: POST .../proposals/{messageId}/respond (IsAccepted = true)
    Ctrl->>Svc: RespondToProposalAsync(...)
    Svc->>DB: Chuyển Proposal Pending -> Accepted, cập nhật OrderStatus.Accepted
    Svc->>DB: Chốt AgreedPricePerKg, EstimatedWeightKg, ConfirmedTimeSlot, tạo System ChatMessage
    Svc->>Sync: LockHandoverItemPricesAsync & SyncNegotiationToHandoverAsync
    Ctrl->>Notifier: NotifyProposalRespondedAsync
    Notifier-->>Hub: Emit "ProposalResponded" & "OrderChatUpdated"
```

---

## 3. Chi tiết Luồng Code Từng Chức năng Cốt lõi

### 3.1. Kết nối SignalR WebSocket (`NegotiationChatHub`)
1. **Xác thực JWT qua WebSocket (`Program.cs`):** `JwtBearerEvents.OnMessageReceived` đọc JWT từ query `?access_token=...` khi path bắt đầu bằng `/hubs/negotiation-chat`.
2. **Quản lý Group trong Hub:**
   - `OnConnectedAsync()`: Tự động thêm connection vào group cá nhân `user:{userId:D}` để nhận badge cập nhật danh sách hội thoại mọi nơi (`OrderChatUpdated`).
   - `JoinOrderChatRoom(Guid orderId)`: Gọi `INegotiationChatService.VerifyChatRoomAccessAsync` kiểm tra `BR-NEG-01`. Nếu hợp lệ, thêm vào group `order:{orderId:D}` và phát `"JoinedOrderChatRoom"` về cho caller.
   - `LeaveOrderChatRoom(Guid orderId)`: Rời group `order:{orderId:D}`.
   - `SendTypingIndicator(Guid orderId, bool isTyping)`: Phát sự kiện `"UserTypingChanged"` tới `OthersInGroup("order:{orderId:D}")`.

### 3.2. Tải lịch sử, Gửi tin nhắn & Upload ảnh đính kèm
- **`GET /api/v1/trade/orders/{orderId:guid}/messages` (`GetOrderChatThreadAsync`):** Cho phép 2 bên giao dịch truy cập; riêng `Staff / Admin` chỉ được xem khi đơn ở trạng thái `OrderStatus.Disputed` để phân xử tranh chấp (`BR-DSP-06`). Trả về `OrderChatThreadDto` phân trang (`page`, `pageSize = 50`).
- **`POST .../messages/attachments` (`UploadChatAttachment`):** Chỉ cho phép Citizen/Recycler của đơn, giới hạn tối đa **5 MB**, định dạng `image/jpeg`, `image/png`, `image/webp`. Upload lên thư mục `chat-attachments/{orderId:N}` trên Cloudflare R2.
- **`POST .../messages` (`SendMessageAsync`):** Kiểm tra `IsGeneralChatAllowed` (cho phép ở các trạng thái `Pending`, `Negotiating`, `Accepted`, `Scheduled`, `AwaitingConfirmation`, `Completed`, `Disputed`; khóa khi `Rejected`, `Cancelled`, `Expired`). Validate bằng `SendChatMessageRequestValidator` (`text` tối đa 2000 ký tự, `image` bắt buộc có `AttachmentUrl`). Lưu DB và gọi `NotifyMessageReceivedAsync` phát `"ReceiveChatMessage"` + `"OrderChatUpdated"`.
- **`PUT .../messages/read` (`MarkMessagesAsReadAsync`):** Đánh dấu đã đọc các tin nhắn từ đối phương và phát SignalR `"MessagesMarkedAsRead"`.

### 3.3. Gửi Đề xuất Thương lượng & Phản hồi (`Proposals` & `AcceptTerms`)
1. **Gửi Đề xuất (`POST .../proposals` $\rightarrow$ `SendProposalAsync`):**
   - Chỉ cho phép khi `OrderStatus` là `Pending` hoặc `Negotiating` (`IsProposalAllowed`, vi phạm ném `MSG-NEG-PROPOSAL-LOCKED`).
   - Validate qua `SendProposalRequestValidator`: `ProposedPricePerKg` `(0, 10_000_000]`, `ProposedWeightKg` `(0, 100_000]`, `ProposedTimeSlot` bắt buộc (tối đa 150 ký tự, kiểm tra qua `ValidateAppointmentWindowUtc` `BR-NEG-04`).
   - Tự động chuyển mọi `ChatMessage` đề xuất đang `Pending` trước đó sang `ProposalStatus.Superseded`.
   - Nếu đơn đang là `Pending` thì chuyển sang `Negotiating`, gỡ tag `[INQUIRY]` trong `Note`, đồng bộ sang `HandoverRequest` qua `HandoverTradeSyncHelper.SyncNegotiationToHandoverAsync`.
2. **Phản hồi Đề xuất (`POST .../proposals/{messageId:guid}/respond` $\rightarrow$ `RespondToProposalAsync`):**
   - Chặn người tự chấp nhận/từ chối đề xuất của chính mình (`MSG-NEG-SELF-RESPONSE`), chặn phản hồi đề xuất đã bị thay thế (`MSG-NEG-SUPERSEDED`) hoặc đã xử lý (`MSG-NEG-ALREADY-RESPONDED`).
   - Khi `IsAccepted == true`: Chuyển đề xuất sang `ProposalStatus.Accepted`, chuyển đơn sang `OrderStatus.Accepted`, khóa `AgreedPricePerKg`, `EstimatedWeightKg`, `ConfirmedTimeSlot`, `AcceptedAt`, thêm `ChatMessage` kiểu `System` vào luồng chat và đồng bộ `HandoverRequest` (`BR-NEG-02`, `BR-NEG-03`).
   - Khi `IsAccepted == false`: Chuyển đề xuất sang `ProposalStatus.Rejected`, giữ đơn ở `Negotiating`, ghi `ChatMessage` kiểu `System`.
3. **Chấp nhận ngay điều khoản ban đầu (`POST .../accept-terms` $\rightarrow$ `AcceptOrderInitialTermsAsync`):**
   - Dành riêng cho `Recycler,Collector` (`BR-NEG-05`, `MSG-NEG-ONLY-RECYCLER`). Nếu đã có đề xuất `Pending` từ phía Citizen thì ủy quyền sang `RespondToProposalAsync(..., IsAccepted = true)`; nếu chưa có thì khóa luôn `AgreedPricePerKg ??= InitialPricePerKg`, `ConfirmedTimeSlot` và chuyển đơn sang `Accepted`.

---

## 4. Tổng hợp Quy tắc Nghiệp vụ & Mã Thông điệp (`BR-*`, `MSG-*`)

- **Business Rules:** `BR-NEG-01` (Kiểm soát quyền phòng chat), `BR-NEG-02` (Chốt đơn giá/khối lượng sau khi Accept), `BR-NEG-03` (Không cho tự phản hồi & ghi đè đề xuất cũ thành Superseded), `BR-NEG-04` (Kiểm tra khung giờ hẹn hợp lệ), `BR-NEG-05` (Chỉ Recycler chốt điều khoản trực tiếp & khóa giá), `BR-HND-02`, `BR-DSP-06`.
- **Message Codes:** `MSG-NEG-01`, `MSG-NEG-02`, `MSG-NEG-03`, `MSG-NEG-THREAD-OK`, `MSG-NEG-UPLOAD-OK`, `MSG-NEG-READ-OK`, `MSG-NEG-FORBIDDEN`, `MSG-NEG-CHAT-CLOSED`, `MSG-NEG-PROPOSAL-LOCKED`, `MSG-NEG-SELF-RESPONSE`, `MSG-NEG-SUPERSEDED`, `MSG-NEG-ALREADY-RESPONDED`, `MSG-NEG-ONLY-RECYCLER`, `MSG-GEN-01`.
