# TÀI LIỆU LUỒNG CODE MODULE M-06: QUẢN LÝ YÊU CẦU THU GOM (HANDOVER REQUEST MANAGEMENT)

**Mã Module:** `M-06` (`FE-07` — U-06, U-07, R-03, R-04, JOB-03)  
**Vai trò tham gia (RBAC):** `Citizen / User` (`[Authorize(Roles = "User,Citizen")]`), `Recycler / Collector` (`[Authorize(Roles = "Recycler,Collector")]`)

---

## 1. Bản đồ Thành phần Mã nguồn theo Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `HandoverRequestController`, `RecyclerHandoverController`, `HandoverExpirationJob` | `Ecolink.WebApi/Controllers/HandoverRequestController.cs`, `RecyclerHandoverController.cs`, `Ecolink.WebApi/Services/HandoverExpirationJob.cs` |
| **`Ecolink.Application`** | `IHandoverRequestService`, `HandoverDtos` (`CreateHandoverRequest`, `UpdateHandoverRequest`, `HandoverReasonRequest`, `AcceptHandoverRequest`, `HandoverRequestDto`, `HandoverPagedResult<T>`) | `Ecolink.Application/Interfaces/IHandoverRequestService.cs`, `Ecolink.Application/Dtos/HandoverDtos.cs` |
| **`Ecolink.Infrastructure`** | `HandoverRequestService`, `HandoverTradeSyncHelper` | `Ecolink.Infrastructure/Services/HandoverRequestService.cs`, `HandoverTradeSyncHelper.cs` |
| **`Ecolink.Domain`** | `HandoverRequest`, `HandoverRequestItem`, `HandoverStatus` | `Ecolink.Domain/Entities/HandoverRequest.cs`, `Ecolink.Domain/Enums/HandoverStatus.cs` |

---

## 2. Sơ đồ Luồng Thực thi Code & Máy Trạng thái (State Machine)

```mermaid
sequenceDiagram
    autonumber
    actor Citizen
    actor Recycler
    participant HRC as HandoverRequestController
    participant RHC as RecyclerHandoverController
    participant Svc as HandoverRequestService
    participant Sync as HandoverTradeSyncHelper
    participant DB as PostgreSQL (EF Core)
    participant Bus as IEventBus (InMemoryChannelEventBus)
    participant Job as HandoverExpirationJob (JOB-03)

    Citizen->>HRC: POST /api/v1/handover-requests (CreateHandoverRequest)
    HRC->>Svc: CreateAsync(userId, request)
    Svc->>DB: Kiểm tra giới hạn tối đa 3 đơn chờ (MaxActiveRequestsPerUser = 3)
    Svc->>DB: Sinh mã HND-yyyyMMdd-NNNN từ seq_handover_request_code
    Svc->>DB: Lưu HandoverRequest (Pending) + HandoverRequestItems
    Svc->>Sync: SyncHandoverToTradeOrderAsync (đồng bộ sang TradeOrder cùng Guid Id)
    Svc--)Bus: Publish SystemNotificationDispatchedEvent ("HANDOVER_REQUESTED")
    HRC-->>Citizen: HTTP 201 ApiResponse<HandoverRequestDto>

    alt Recycler phản hồi trong 24h
        Recycler->>RHC: POST /api/v1/recycler/handover-requests/{id}/accept
        RHC->>Svc: AcceptAsync(recyclerId, requestId, note)
        Svc->>DB: Chuyển Pending|Negotiating -> Accepted, chốt ConfirmedTimeSlot
        Svc->>Sync: LockHandoverItemPricesAsync & SyncHandoverToTradeOrderAsync
        Svc--)Bus: Publish "HANDOVER_ACCEPTED"
    else Quá 24h không phản hồi (JOB-03)
        Job->>Svc: ExpirePendingAsync(24h) mỗi 30 phút
        Svc->>DB: Chuyển HandoverStatus.Pending -> Expired & TradeOrder.Status -> Expired
    end
```

---

## 3. Chi tiết Luồng Code Từng Chức năng Cốt lõi

### 3.1. Tạo yêu cầu thu gom (`HandoverRequestController.Create` $\rightarrow$ `HandoverRequestService.CreateAsync`)
1. **Điểm vào & Phân quyền:** `POST /api/v1/handover-requests` với `[Authorize(Roles = "User,Citizen")]`. Lấy `userId` từ `ICurrentUserService`.
2. **Kiểm tra điều kiện nghiệp vụ:**
   - Giới hạn đơn đang hoạt động: `MaxActiveRequestsPerUser = 3` (`BR-HND-01`, `BR-HND-LIMIT`).
   - Khung giờ hẹn (`ProposedTimeSlot`): Tối thiểu trước `MinLeadHours = 2` giờ và tối đa `MaxAheadDays = 30` ngày (`BR-HND-02`, `BR-NEG-04`).
   - Kiểm tra cơ sở thu mua tồn tại, đã xác minh, đang mở nhận đơn (`IsAvailable`), hỗ trợ danh mục rác và có `1–5` URL ảnh rác (`WastePhotoUrl`).
3. **Sinh mã đơn & Lưu DB:**
   - Truy vấn PostgreSQL sequence `seq_handover_request_code` tạo mã `HND-yyyyMMdd-NNNN`.
   - Khởi tạo `HandoverRequest` (`Status = HandoverStatus.Pending`) cùng danh sách `HandoverRequestItem`.
   - Gọi `HandoverTradeSyncHelper.SyncHandoverToTradeOrderAsync` tạo/đồng bộ bản ghi `TradeOrder` dùng **chung `Guid Id`** để gắn kết với module chat (`M-08`) và giao dịch (`M-09`).
4. **Thông báo bất đồng bộ:** Đẩy `SystemNotificationDispatchedEvent` với `ReferenceType = "HandoverRequest"`, `NotificationType = "HANDOVER_REQUESTED"` tới `RecyclerUserId`. Trả `201 Created`.

### 3.2. Cập nhật, Xác nhận, Từ chối & Hủy đơn
| Hành động | Endpoint & Controller | Hàm Service | Chuyển trạng thái & Quy tắc áp dụng |
| :--- | :--- | :--- | :--- |
| **Cập nhật đơn** | `PUT /api/v1/handover-requests/{id}` (`HandoverRequestController.Update`) | `UpdateAsync` | Chỉ cho phép khi `Status == Pending`. Cập nhật địa chỉ, giờ hẹn, ảnh và danh sách vật liệu. |
| **Chấp nhận đơn** | `POST /api/v1/recycler/handover-requests/{id}/accept` (`RecyclerHandoverController.Accept`) | `AcceptAsync` | Cho phép từ `Pending \| Negotiating` $\rightarrow$ `Accepted`. Gán `ConfirmedTimeSlot = ProposedTimeSlot`, gọi `HandoverTradeSyncHelper.LockHandoverItemPricesAsync` khóa `AgreedPricePerKg`, bắn event `"HANDOVER_ACCEPTED"`. |
| **Từ chối đơn** | `POST /api/v1/recycler/handover-requests/{id}/reject` (`RecyclerHandoverController.Reject`) | `RejectAsync` | Cho phép từ `Pending \| Negotiating` $\rightarrow$ `Rejected`. Bắt buộc có `Reason`, bắn event `"HANDOVER_REJECTED"`. |
| **Citizen hủy đơn** | `POST /api/v1/handover-requests/{id}/cancel` (`HandoverRequestController.Cancel`) | `CancelByUserAsync` | Cho phép từ `Pending \| Negotiating \| Accepted \| Scheduled` $\rightarrow$ `Cancelled`. Nếu `ConfirmedTimeSlot - UtcNow <= 4 giờ` (`LateCancelWindowHours = 4`), gắn cờ `IsLateCancellation = true` (`BR-HND-06`). Bắn event `"HANDOVER_CANCELLED"`. |
| **Recycler hủy đơn** | `POST /api/v1/recycler/handover-requests/{id}/cancel` (`RecyclerHandoverController.Cancel`) | `CancelByRecyclerAsync` | Chỉ cho phép từ `Accepted \| Scheduled` $\rightarrow$ `Cancelled`. Gắn `IsLateCancellation = true` nếu hủy trong vòng 4 giờ trước giờ hẹn (`BR-HND-06`). Bắn event `"HANDOVER_CANCELLED"`. |

### 3.3. Tự động hết hạn đơn chờ (`HandoverExpirationJob` — `JOB-03`)
- Kế thừa `BackgroundService`. Sau khi khởi động 30 giây, chạy vòng lặp mỗi **30 phút** với `ResponseTimeout = 24 giờ`.
- Tạo scope DI mới, gọi `IHandoverRequestService.ExpirePendingAsync(TimeSpan.FromHours(24), stoppingToken)`.
- Tìm toàn bộ `HandoverRequest` có `Status == HandoverStatus.Pending` và `CreatedAt < cutoff`, chuyển sang `HandoverStatus.Expired`, đồng thời chuyển các `TradeOrder` `OrderStatus.Pending` tương ứng sang `OrderStatus.Expired` (`BR-HND-03`).

---

## 4. Tổng hợp Quy tắc Nghiệp vụ & Mã Thông điệp (`BR-*`, `MSG-*`)

- **Business Rules:** `BR-HND-01` (Giới hạn 3 đơn active/user), `BR-HND-02` (Ràng buộc giờ hẹn 2h..30 ngày), `BR-HND-03` (Hết hạn sau 24h), `BR-HND-06` (Hủy muộn trong vòng `4h` trước `ConfirmedTimeSlot`), `BR-HND-08` (Che/bảo vệ thông tin liên hệ nhạy cảm trước khi chấp nhận), `BR-HND-LIMIT`, `BR-SRT-04`, `BR-NEG-04`.
- **Message Codes:** `MSG-HND-01`, `MSG-HND-02`, `MSG-HND-05`, `MSG-HND-06`, `MSG-SRT-04`, `MSG-GEN-01`.
