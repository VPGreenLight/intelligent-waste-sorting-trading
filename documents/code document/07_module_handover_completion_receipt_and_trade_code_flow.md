# TÀI LIỆU LUỒNG CODE MODULE M-07 & M-09: HOÀN TẤT THU GOM, BIÊN NHẬN ĐIỆN TỬ & ĐƠN GIAO DỊCH

**Mã Module:** `M-07` (`FE-09`: `R-06`, `U-09`, `JOB-01`) & `M-09` (`FE-07/09`: Direct Trade Orders & QR Confirmation)  
**Vai trò tham gia (RBAC):** `Recycler / Collector` (`RecyclerReceiptController`, `RecyclerTransactionController`), `Citizen / User` (`HandoverReceiptController`, `TransactionHistoryController`), và `TradeController`.

---

## 1. Bản đồ Thành phần Mã nguồn theo Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `RecyclerReceiptController`, `RecyclerTransactionController`, `HandoverReceiptController`, `TransactionHistoryController`, `TradeController`, `ReceiptAutoCompleteJob` | `Ecolink.WebApi/Controllers/RecyclerReceiptController.cs`, `HandoverReceiptController.cs`, `TradeController.cs`, `Ecolink.WebApi/Services/ReceiptAutoCompleteJob.cs` |
| **`Ecolink.Application`** | `IHandoverReceiptService`, `ITradeTransactionService`, `IGamificationService`, `HandoverReceiptDtos`, `TradeAndGamificationDtos` | `Ecolink.Application/Interfaces/IHandoverReceiptService.cs`, `ApplicationInterfaces.cs`, `Dtos/HandoverReceiptDtos.cs`, `Dtos/TradeAndGamificationDtos.cs` |
| **`Ecolink.Infrastructure`** | `HandoverReceiptService`, `TradeTransactionService`, `GamificationService`, `HandoverTradeSyncHelper`, `TreeCareShared` (`GamificationCommon.cs`), `CloudflareR2StorageService` | `Ecolink.Infrastructure/Services/HandoverReceiptService.cs`, `TradeAndGamificationServices.cs`, `HandoverTradeSyncHelper.cs`, `GamificationCommon.cs` |
| **`Ecolink.Domain`** | `HandoverReceipt`, `TradeOrder`, `TransactionReceipt`, `TransactionComplaint`, `UserEcoProfile` | `Ecolink.Domain/Entities/HandoverReceipt.cs`, `TradeEntities.cs`, `ReviewAndComplaintEntities.cs` |

---

## 2. Sơ đồ Luồng Phát hành Biên nhận & Hoàn tất Giao dịch

```mermaid
sequenceDiagram
    autonumber
    actor Recycler
    actor Citizen
    participant RRC as RecyclerReceiptController
    participant HRC as HandoverReceiptController
    participant R2 as CloudflareR2StorageService
    participant Svc as HandoverReceiptService
    participant Sync as HandoverTradeSyncHelper
    participant Pts as Gamification / PointsService
    participant DB as PostgreSQL
    participant Job as ReceiptAutoCompleteJob (JOB-01)

    Recycler->>RRC: POST .../receipt/upload-proof (Multipart <= 10MB)
    RRC->>R2: Upload ảnh cân thực tế (.jpg/.png/.webp)
    R2-->>RRC: Trả ProofImageUrl

    Recycler->>RRC: POST .../receipt (CreateReceiptRequest)
    RRC->>Svc: CreateAsync(recyclerId, requestId, request)
    Svc->>DB: Kiểm tra HandoverRequest Accepted|Scheduled, sinh RCP-yyyy-NNNN
    Svc->>DB: Chốt ActualWeightKg, AgreedPricePerKg, TotalAmountCash
    Svc->>DB: Chuyển HandoverRequest -> AwaitingConfirmation
    Svc--)Citizen: Event "RECEIPT_ISSUED"

    alt Citizen bấm Xác nhận
        Citizen->>HRC: POST .../receipt/confirm
        HRC->>Svc: ConfirmAsync(userId, requestId)
    else Citizen khiếu nại sai lệch
        Citizen->>HRC: POST .../receipt/dispute (DisputeReceiptRequest)
        HRC->>Svc: DisputeAsync -> Tạo TransactionComplaint (CMP-...) & trạng thái Disputed
    else Quá 48h Citizen không phản hồi (JOB-01)
        Job->>Svc: AutoCompleteExpiredAsync(48h) mỗi 60 phút
    end

    Svc->>DB: Cập nhật ConfirmedByUserAt, HandoverStatus.Completed
    Svc->>Sync: SyncReceiptCompletionAsync (Tạo TransactionReceipt, +TotalRecycledKg 2 bên)
    Svc->>Pts: AwardPointsForRecyclingAsync / AwardHandoverPointsAsync & +1 Phân bón Cây Ảo
    Svc--)Recycler: Event "RECEIPT_COMPLETED"
```

---

## 3. Chi tiết Luồng Code Từng Chức năng Cốt lõi

### 3.1. Upload ảnh cân & Phát hành Biên nhận (`RecyclerReceiptController` $\rightarrow$ `HandoverReceiptService`)
1. **Upload bằng chứng cân (`POST /api/v1/recycler/handover-requests/{requestId:guid}/receipt/upload-proof`):**
   - Giới hạn request `12 MB` (`[RequestSizeLimit(12 * 1024 * 1024)]`), kích thước file thực tối đa `10 MB`, chỉ nhận `.jpg`, `.jpeg`, `.png`, `.webp`. Lưu lên Cloudflare R2.
2. **Xem trước & Phát hành biên nhận (`PreviewAsync` / `CreateAsync`):**
   - Yêu cầu `HandoverRequest` thuộc đúng Recycler và đang ở trạng thái `Accepted | Scheduled`.
   - Tính toán `TotalWeightKg`, `TotalAmountCash` theo khối lượng thực tế và đơn giá thỏa thuận; kiểm tra chênh lệch so với ước lượng ban đầu (`DeviationThresholdPercent = 20`).
   - Sinh mã biên nhận `RCP-yyyy-NNNN` từ sequence PostgreSQL `seq_handover_receipt_code`.
   - Lưu `HandoverReceipt` (`ConfirmedByUserAt = null`, `PointsAwarded = 0`), chuyển `HandoverRequest.Status = HandoverStatus.AwaitingConfirmation` và đẩy sự kiện `"RECEIPT_ISSUED"` (`ReferenceType = "HandoverReceipt"`).

### 3.2. Xác nhận hoàn tất, Khiếu nại & Tự động chốt (`JOB-01`)
1. **Citizen xác nhận (`POST /api/v1/handover-requests/{requestId:guid}/receipt/confirm` $\rightarrow$ `ConfirmAsync`):**
   - Chuyển nguyên tử từ `AwaitingConfirmation` $\rightarrow$ `Completed`, gán `ConfirmedByUserAt = DateTime.UtcNow`.
   - Gọi `HandoverTradeSyncHelper.SyncReceiptCompletionAsync(db, receipt, ct)` để tạo `TransactionReceipt`, ghi tin nhắn hệ thống vào phòng chat `M-08`, và cộng `TotalRecycledKg` vào `UserEcoProfile` của cả Citizen và Recycler.
   - Gọi `_gamification.AwardPointsForRecyclingAsync` và `_points?.AwardHandoverPointsAsync` (ghi chú: theo chính sách hiện hành `PointsPerKg = 0`, giao dịch không cộng Điểm Xanh trực tiếp mà tập trung thưởng lượt chăm sóc Cây Ảo qua phân bón giao dịch và theo dõi khối lượng tái chế).
   - Bắn event `"RECEIPT_COMPLETED"`.
2. **Citizen khiếu nại (`POST .../receipt/dispute` $\rightarrow$ `DisputeAsync`):**
   - Chuyển `HandoverRequest.Status = HandoverStatus.Disputed`.
   - Tự động khởi tạo `TransactionComplaint` với mã `CMP-yyyyMMdd-XXXX`, `Category = ComplaintCategory.ScaleDiscrepancy`, `Status = ComplaintStatus.Open` để Staff phân xử ở Module `M-11`.
   - Bắn event `"RECEIPT_DISPUTED"`.
3. **Tự động hoàn tất sau 48 giờ (`ReceiptAutoCompleteJob` — `JOB-01`):**
   - Chạy mỗi `60 phút` (trễ khởi động 45s), `ConfirmationTimeout = 48 giờ`. Gọi `AutoCompleteExpiredAsync(TimeSpan.FromHours(48), stoppingToken)` xử lý tự động các biên nhận quá 48h không phát sinh tranh chấp (`BR-TRD-04`).

### 3.3. Lịch sử giao dịch & Luồng Direct Trade (`TradeController` & `TradeTransactionService`)
- **Lịch sử giao dịch:** `RecyclerTransactionController` (`GET /api/v1/recycler/transactions`) và `TransactionHistoryController` (`GET /api/v1/transactions`) truy vấn phân trang `GetRecyclerHistoryAsync` / `GetUserHistoryAsync` hỗ trợ lọc `from`, `to`, `search`.
- **Direct Trade Orders (`TradeController` — `/api/v1/trade`):**
  - `POST /api/v1/trade/orders` (`CreateTradeOrderAsync`): Hỗ trợ `IsInquiryDraft` tạo đơn trạng thái `OrderStatus.Negotiating` kèm tag `[INQUIRY]` để mở luồng chat hỏi giá trước, hoặc đơn thường `OrderStatus.Pending`; phát sự kiện SignalR `"OrderChatUpdated"` (`eventType = "OrderCreated"`).
  - `PATCH /api/v1/trade/orders/{orderId:guid}/status` (`UpdateOrderStatusAsync`): Chuẩn hóa trạng thái `"accepted"`, `"rejected"/"declined"`, `"cancelled"/"canceled"/"broken"`, `"completed"/"done"`, `"scheduled"` và phát `"OrderStatusUpdated"`.
  - `PATCH /api/v1/trade/orders/{orderId:guid}/time-slot` (`UpdateOrderTimeSlotAsync`): Validate khung giờ hẹn qua `HandoverTradeSyncHelper.ValidateAppointmentWindowUtc`, phát `"OrderTimeSlotUpdated"`.
  - `POST /api/v1/trade/receipts/confirm-qr` (`ConfirmReceiptByQrAsync`): Xác nhận giao dịch qua mã QR biên nhận.

---

## 4. Tổng hợp Quy tắc Nghiệp vụ & Mã Thông điệp (`BR-*`, `MSG-*`)

- **Business Rules:** `BR-HND-02`, `BR-HND-03`, `BR-HND-04` (Biên nhận cân thực tế & ngưỡng chênh lệch 20%), `BR-HND-05`, `BR-HND-07`, `BR-DSP-06`, `BR-GAM-01`, `BR-MTH-05`, `BR-NEG-01`, `BR-NEG-04`.
- **Message Codes:** `MSG-GEN-01`, `MSG-CLS-01`, `MSG-AUTH-02`, `MSG-HND-03`, `MSG-HND-04`, `MSG-DSP-01`.
