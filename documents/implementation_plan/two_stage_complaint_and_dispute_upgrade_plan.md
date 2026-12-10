# KẾ HOẠCH TRIỂN KHAI: NÂNG CẤP LUỒNG KHIẾU NẠI 2 GIAI ĐOẠN (TRƯỚC & SAU XÁC NHẬN BIÊN NHẬN)

**Dự án:** EcoLink – Intelligent Waste Sorting & Trading Platform (`SEP490_G141`)  
**Ngày lập:** `2026-12-09`  
**Tài liệu theo dõi tiến độ kèm theo:** [`two_stage_complaint_task_tracking.md`](./two_stage_complaint_task_tracking.md)  
**Tài liệu liên quan:** [`rating_review_complaint_resolution_implementation_plan.md`](./rating_review_complaint_resolution_implementation_plan.md)  
**Phạm vi nâng cấp:** Backend (`Ecolink.Application`, `Ecolink.Infrastructure`), Test Suites (`Ecolink.UnitTests`, `EcoLink.ApiTests`), và đồng bộ Frontend (`ecolink-web`)

---

## 1. CHẨN ĐOÁN HIỆN TRẠNG & MỤC TIÊU CHUẨN HÓA

### 1.1. Những điểm đang mâu thuẫn trong mã nguồn hiện tại
Qua đối chiếu trực tiếp [`HandoverReceiptService.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/HandoverReceiptService.cs), [`ComplaintService.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/ComplaintService.cs), [`ReviewComplaintTests.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.UnitTests/Module11_ReviewsComplaints/ReviewComplaintTests.cs) và [`ReviewsAndComplaintsTests.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/EcoLink.ApiTests/ReviewsAndComplaintsTests.cs):

1. **Tách rời trạng thái đóng băng giữa 2 đường khiếu nại:**
   - `HandoverReceiptService.DisputeAsync` (`#L197-L268`) khi nhận khiếu nại ở `AwaitingConfirmation` sẽ chuyển đơn sang **`HandoverStatus.Disputed`** (đóng băng giao dịch, không cộng thưởng Cây ảo).
   - `ComplaintService.SubmitComplaintAsync` (`#L103-L186`) lại chỉ cho chạy ở `HandoverStatus.Completed` và tạo `TransactionComplaint` nhưng **giữ nguyên `handover.Status = Completed`**. Điều này làm giao dịch đang tranh chấp vẫn hiển thị như đã hoàn tất trên UI (`Transactions.tsx`, `Requests.tsx`) và khó quản lý đồng bộ trạng thái.
2. **Bị chặn khi gửi `NoShow` trước khi có biên nhận:**
   - `ComplaintService.SubmitComplaintAsync#L103` chặn cứng `if (handover.Status != HandoverStatus.Completed)` (khớp assertion cũ ở `RVW07`). Do đó nếu một bên bùng hẹn lúc đơn đang `Accepted` hoặc `Scheduled` (không hề có biên nhận), cả `User` lẫn `Recycler` đều không gửi được khiếu nại `NoShow` mặc dù `ComplaintCategory.NoShow` tồn tại trong [`DomainEnums.cs#L187`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Domain/Enums/DomainEnums.cs#L187).
3. **Thiếu kênh đồng bộ khiếu nại khi đơn đang `AwaitingConfirmation` qua `POST /api/v1/complaints`:**
   - Nếu `Recycler` phát sinh tranh chấp hoặc `User` gửi từ trang `/feedback` cho đơn `AwaitingConfirmation`, `SubmitComplaintAsync` hiện từ chối `400 MSG-DSP-03` thay vì chuyển sang `Disputed`.
4. **Điểm rẽ nhánh chưa xử lý hết trong `ComplaintService.ResolveComplaintAsync` (`#L461-L541`):**
   - `UpholdComplainant` (`#L524`) đòi hỏi `receipt != null` (nếu giải quyết `NoShow` lúc chưa có biên nhận sẽ bị bỏ qua không chuyển trạng thái).
   - `ConfirmReceiptAsIs` / `CompensateUser` (`#L492`) chưa chặn trường hợp `receipt == null`.

### 1.2. Nguyên tắc thiết kế đích (Target Architecture — Giữ CẢ HAI giai đoạn đúng bản chất)

```mermaid
stateDiagram-v2
    [*] --> Accepted_Scheduled : "Chốt lịch hẹn (Chưa có biên nhận)"
    Accepted_Scheduled --> Disputed : "Khiếu nại NoShow / Misconduct / Other\n[BeforeReceipt]"
    Accepted_Scheduled --> AwaitingConfirmation : "Recycler lập Biên nhận + Ảnh cân"

    AwaitingConfirmation --> Disputed : "User/Recycler khiếu nại\nSai cân / Đơn giá (ScaleDiscrepancy)\n[BeforeConfirm - Đóng băng trước thưởng]"
    AwaitingConfirmation --> Completed : "User xác nhận Biên nhận\n(hoặc JOB-01 sau 48h)"

    Completed --> Disputed : "User/Recycler khiếu nại trong 7 ngày\n(PaymentIssue, Misconduct, Attitude, Lỡ chốt nhầm)\n[AfterConfirm]"

    Disputed --> Completed : "Staff: ConfirmReceiptAsIs / CompensateUser\n(chỉ khi có Receipt)"
    Disputed --> AwaitingConfirmation : "Staff: Dismissed (nếu Receipt chưa confirm)"
    Disputed --> Accepted_Scheduled : "Staff: Dismissed (nếu chưa có Receipt)"
    Disputed --> Cancelled : "Staff: CancelDisputedOrder\n(Clawback điểm / -2 Phân bón Cây ảo)"
```

| Giai đoạn | Trạng thái hợp lệ | Lý do (`ComplaintCategory`) cho phép | Tác động tức thời khi tạo phiếu | `ComplaintStage` hiển thị cho Staff |
| :--- | :--- | :--- | :--- | :--- |
| **1. Trước khi có biên nhận** *(Bùng hẹn / Sự cố điểm hẹn)* | `Accepted`, `Scheduled` | Chỉ `{ NoShow, Misconduct, Other }` *(Chặn `ScaleDiscrepancy`, `PaymentIssue` với `400 MSG-DSP-03`)* | Chuyển `HandoverStatus -> Disputed` (+ sync `TradeOrder`), thời hạn `7 ngày` tính từ `handover.UpdatedAt` | `BeforeReceipt` |
| **2. Trước xác nhận biên nhận** *(Sai cân / Số liệu)* | `AwaitingConfirmation` | Tất cả `ComplaintCategory` hợp lệ (trọng tâm `ScaleDiscrepancy`) qua `/receipt/dispute` hoặc `/complaints` | Chuyển `HandoverStatus -> Disputed` (+ sync `TradeOrder`), giữ `ConfirmedByUserAt = null`, chưa cấp thưởng | `BeforeConfirm` |
| **3. Sau xác nhận biên nhận** *(Bảo hành hậu giao dịch `7 ngày`)* | `Completed` | Tất cả `ComplaintCategory`: `PaymentIssue`, `Misconduct`, `Other`, `NoShow`, `ScaleDiscrepancy` (lỡ chốt nhầm / auto-confirm) | Chuyển `HandoverStatus -> Disputed` (+ sync `TradeOrder`), đóng băng review mới; cho phép Staff `CancelDisputedOrder` thu hồi thưởng nếu sai phạm | `AfterConfirm` |

---

## 2. CHI TIẾT CÁC THAY ĐỔI KỸ THUẬT THEO TỪNG MODULE

### 2.1. Backend Application DTOs ([`ReviewAndComplaintDtos.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Application/Dtos/ReviewAndComplaintDtos.cs))
- Thêm 2 trường đọc (computed / backward-compatible, **không cần EF Migration phá DB**) trên `ComplaintSummaryDto` (`ComplaintDetailDto` kế thừa tự động):
  - `public string ComplaintStage { get; set; } = "AfterConfirm";` — giá trị `"BeforeReceipt" | "BeforeConfirm" | "AfterConfirm"`.
  - `public bool WasReceiptConfirmedBeforeComplaint { get; set; }` — `true` nếu đơn đã có `Receipt.ConfirmedByUserAt != null && Complaint.CreatedAt >= Receipt.ConfirmedByUserAt`.
- Lý do không cần Migration mới: `Receipt.ConfirmedByUserAt` luôn là `null` khi đơn bị khiếu nại trước xác nhận; ngay cả khi Staff phán quyết `ConfirmReceiptAsIs` sau đó thì `ConfirmedByUserAt` mang timestamp giải quyết (`>= Complaint.CreatedAt`), nên so sánh `c.Receipt != null && c.Receipt.ConfirmedByUserAt != null && c.CreatedAt >= c.Receipt.ConfirmedByUserAt` phân biệt chính xác 100% thời điểm gửi khiếu nại!

### 2.2. Backend Core Service ([`ComplaintService.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/ComplaintService.cs))
1. **Cập nhật điều kiện & chuyển trạng thái trong `SubmitComplaintAsync` (`#L103-L186`):**
   - Cho phép 3 nhóm trạng thái nguồn hợp lệ:
     - `HandoverStatus.Accepted` or `HandoverStatus.Scheduled`: bắt buộc `category is ComplaintCategory.NoShow or ComplaintCategory.Misconduct or ComplaintCategory.Other`. Nếu gửi `ScaleDiscrepancy` hoặc `PaymentIssue` khi chưa lập biên nhận $\rightarrow$ ném `BusinessRuleException("BR-DSP-02", "MSG-DSP-03", "Đơn chưa có biên nhận bàn giao nên chỉ tiếp nhận khiếu nại bùng hẹn (NoShow) hoặc hành vi vi phạm (Misconduct/Other).")`.
     - `HandoverStatus.AwaitingConfirmation`: tiếp nhận mọi loại (tương đương luồng `/receipt/dispute` dành cho cả User và Recycler).
     - `HandoverStatus.Completed`: tiếp nhận mọi loại trong hạn **`7 ngày`** (`timeAnchor = receipt?.ConfirmedByUserAt ?? handover.ActualHandoverAt ?? handover.UpdatedAt`), ưu tiên xử lý `PaymentIssue`, `Misconduct`, `Other` hoặc `ScaleDiscrepancy` khi lỡ chốt nhầm.
     - Mọi trạng thái khác (`Pending`, `Negotiating`, `Rejected`, `Cancelled`, `Expired`): ném `BusinessRuleException("BR-DSP-01", "MSG-DSP-03", ...)`.
     - Nếu đang `Disputed` (hoặc có phiếu `Open`/`Investigating`): vẫn trả `409 ConflictException("BR-DSP-01", "MSG-DSP-04", ...)`.
   - **Đồng bộ đóng băng đơn:** Đặt `handover.Status = HandoverStatus.Disputed; handover.UpdatedAt = now;` khi lưu `TransactionComplaint` và đồng bộ `TradeOrder` qua `HandoverTradeSyncHelper.SyncHandoverToTradeOrderAsync`.
2. **Làm chặt ma trận phán quyết trong `ResolveComplaintAsync` (`#L461-L541`):**
   - `ConfirmReceiptAsIs` / `CompensateUser`:
     - Nếu `receipt == null`: ném `BusinessRuleException("BR-DSP-04", "MSG-GEN-01", "Giao dịch chưa có biên nhận bàn giao, không thể công nhận biên nhận hoặc bồi hoàn theo biên nhận.")`.
     - Nếu `receipt != null`: chuyển `handover.Status = HandoverStatus.Completed`, cấp thưởng nếu `ConfirmedByUserAt == null`.
   - `UpholdComplainant`:
     - Nếu `receipt != null`: giữ/đưa về `Completed` (và cấp thưởng nếu `ConfirmedByUserAt == null`).
     - Nếu `receipt == null` (đơn chưa lập biên nhận, ví dụ `NoShow` ở `Accepted`/`Scheduled`): chuyển `handover.Status = HandoverStatus.Cancelled` với `CancelReason` trích mã khiếu nại (không để kẹt vĩnh viễn ở `Disputed`!).
   - `Dismissed`:
     - Nếu `receipt?.ConfirmedByUserAt != null`: khôi phục về **`HandoverStatus.Completed`**.
     - Else nếu `receipt != null`: khôi phục về **`HandoverStatus.AwaitingConfirmation`**.
     - Else (`receipt == null`): khôi phục về **`HandoverStatus.Accepted`**.
   - `CancelDisputedOrder`:
     - Chuyển `handover.Status = HandoverStatus.Cancelled`, thu hồi điểm / `-2` phân bón Cây ảo (`ClawBackPointsSafeAsync`), và **nếu tồn tại `TransactionReview` chưa xóa trên đơn bị hủy do gian lận**, đánh dấu `Hidden`/`Deleted` hoặc tính lại `RecyclerProfile.AverageRating` để tránh đánh giá ảo tồn tại trên đơn đã bị hủy bởi Trọng tài *(tùy chọn ghi rõ trong task T-05)*.
3. **Bổ sung `FillSummary<T>` (`#L742-L768`):** Gán `ComplaintStage` và `WasReceiptConfirmedBeforeComplaint`.

### 2.3. Kiểm tra Giao thoa với `HandoverReceiptService` & `ReviewService`
- [`HandoverReceiptService.DisputeAsync`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/HandoverReceiptService.cs#L197-L280): Giữ nguyên endpoint `/receipt/dispute` cho UX nhanh ngay trên trang biên nhận `/user/receipt` (tự tạo `TransactionComplaint` với `ReceiptId = receipt.Id` khi `ConfirmedByUserAt == null` $\implies$ `ComplaintStage = "BeforeConfirm"`).
- [`ReviewService.CreateReviewAsync`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/ReviewService.cs#L51-L71): Giữ rule chỉ cho review khi `handover.Status == HandoverStatus.Completed`. Nhờ `SubmitComplaintAsync` chuyển đơn sang `Disputed`, User sẽ tự động bị chặn viết review mới khi đơn đang tranh chấp, và sau khi Staff phán quyết khôi phục `Completed` thì User lại viết review bình thường trong hạn `14` ngày.
- **Lưu ý Đồng bộ `OrderStatus.Disputed` & `CancelDisputedOrder` tại [`HandoverTradeSyncHelper.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/HandoverTradeSyncHelper.cs):** Kiểm tra `SyncHandoverToTradeOrderAsync` cập nhật đúng `TradeOrder.Status` khi chuyển qua lại `Completed <-> Disputed <-> Cancelled`.

### 2.4. Cập nhật Bộ Kiểm thử Tự động (Unit & Integration Tests)
1. **Unit Tests ([`ReviewComplaintTests.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.UnitTests/Module11_ReviewsComplaints/ReviewComplaintTests.cs)):**
   - Cập nhật **`UTC006`** (`#L387-L410`): Assert `refreshedHandover.Status.Should().Be(HandoverStatus.Disputed)` và `complaint.ComplaintStage.Should().Be("AfterConfirm")`, `WasReceiptConfirmedBeforeComplaint.Should().BeTrue()`.
   - Cập nhật **`UTC007`** (`#L413-L431`): Seed đơn `HandoverStatus.Accepted` (không có receipt) khi Recycler gửi `NoShow` $\rightarrow$ thành công, `HandoverStatus.Disputed`, `ComplaintStage.Should().Be("BeforeReceipt")`; thêm check gửi `ScaleDiscrepancy` lúc `Accepted` bị chặn `400 MSG-DSP-03`.
   - Bổ sung **`UTC023` – `UTC026`**:
     - `UTC023`: Gửi khiếu nại qua `SubmitComplaintAsync` trên đơn `AwaitingConfirmation` $\rightarrow$ đóng băng `Disputed`, `ComplaintStage == "BeforeConfirm"`.
     - `UTC024`: Đơn `Completed` bị khiếu nại thành `Disputed`, Staff phán quyết `Dismissed` khôi phục nguyên trạng về `Completed` (và nếu chưa confirm thì khôi phục `AwaitingConfirmation`, nếu chưa có receipt thì về `Accepted`).
     - `UTC025`: Staff chọn `ConfirmReceiptAsIs` trên đơn `NoShow` (`receipt == null`) $\rightarrow$ chặn `BusinessRuleException (BR-DSP-04)`; chọn `UpholdComplainant` trên đơn `NoShow` (`receipt == null`) $\rightarrow$ chuyển về `Cancelled`.
     - `UTC026`: Đơn ở `Pending` / `Negotiating` gửi khiếu nại bất kỳ $\rightarrow$ ném `BusinessRuleException (MSG-DSP-03)`.
2. **Integration Tests ([`ReviewsAndComplaintsTests.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/EcoLink.ApiTests/ReviewsAndComplaintsTests.cs)):**
   - Cập nhật **`RVW07`** (`#L338-L365`): Sửa nhánh chặn không hợp lệ thành đơn `Pending` (`400 MSG-DSP-03`) và chứng minh Recycler gửi `NoShow` ở `Accepted` trả `201 Created` + chuyển `Disputed`, cộng với luồng `Misconduct` trên đơn `Completed` cũng chuyển `Disputed` (`complaintStage == "AfterConfirm"`).
   - Cập nhật **`RVW06` & `RVW14` & `RVW15`**: Xác nhận `handoverStatus == "Disputed"` ngay sau `POST /api/v1/complaints`, xác nhận `ConfirmReceiptAsIs`/`Dismissed` khôi phục `Completed` đúng chuẩn, và kiểm tra `AdminAnalyticsService` đếm `openDisputes` chính xác.

### 2.5. Đồng bộ Nhẹ Frontend (`ecolink-web`) *(Phase 3)*
- [`Feedback.tsx`](file:///c:/Projects/EcoLink/ecolink-web/src/pages/Feedback.tsx#L172-L174): Bổ sung lọc cho cả đơn `collected` (`AwaitingConfirmation`) và `accepted/scheduled` (chỉ bật `NoShow`, `Misconduct`, `Other`), giữ `Completed` cho bảo hành 7 ngày; hiển thị nhãn rõ *Trước xác nhận* vs *Sau xác nhận biên nhận*.
- [`recycler/Requests.tsx`](file:///c:/Projects/EcoLink/ecolink-web/src/pages/recycler/Requests.tsx#L263): Mở nút `Khiếu nại` cho Recycler ở cả đơn `Accepted/Scheduled` (`NoShow`), `AwaitingConfirmation` (`collected`) và `Completed` (`done`), lọc danh mục lỗi động theo trạng thái đơn.
- [`staff/Complaints.tsx`](file:///c:/Projects/EcoLink/ecolink-web/src/pages/staff/Complaints.tsx): Hiển thị badge `complaintStage` (*Trước biên nhận / Trước xác nhận cân / Sau xác nhận 7 ngày*) ngay đầu Hồ sơ Trọng tài 360° để Staff nhận định ngay bối cảnh.

---

## 3. RỦI RO & CHỐT KIỂM CHỨNG NGHIỆM THU
1. **Rủi ro hồi quy trạng thái `Completed` trên `ReceiptTests` / `Transactions`:** Các test xem lịch sử giao dịch (`ReceiptTests.UserHistory_ContainsCompletedOnly`) chỉ lấy đơn `Completed`; việc đưa đơn `Completed` sang `Disputed` khi mở khiếu nại có nghĩa là trong lúc đang tranh chấp, đơn tạm chuyển sang tab *"Đang khiếu nại"* và sẽ tự quay về *"Hoàn tất"* nếu Staff bác đơn (`Dismissed`) hoặc công nhận (`ConfirmReceiptAsIs` / `CompensateUser`). Cần kiểm chứng toàn bộ `ReceiptTests` và `ReviewsAndComplaintsTests`.
2. **Tiêu chuẩn hoàn thành (`Definition of Done`):**
   - `dotnet build Ecolink.slnx`: **0 lỗi**.
   - `dotnet test src\Ecolink.Backend\Ecolink.UnitTests\Ecolink.UnitTests.csproj`: **100% Pass** (bao gồm `UTC006`, `UTC007` cập nhật và `UTC023..UTC026` mới).
   - `EcoLink.ApiTests --filter "FullyQualifiedName~ReviewsAndComplaintsTests|ReceiptTests"`: **100% Pass** khi chạy với WebAPI + PostgreSQL.
   - `ecolink-web`: `npm run build`, `npm run check`, `npm run check:routes` đều thoát mã `0`.
