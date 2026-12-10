![alt text](image.png)# TASK TRACKING: NÂNG CẤP LUỒNG KHIẾU NẠI 2 GIAI ĐOẠN (BACKEND, TESTS & FE SYNC)

- **Kế hoạch gốc:** [`two_stage_complaint_and_dispute_upgrade_plan.md`](./two_stage_complaint_and_dispute_upgrade_plan.md)
- **Ngày khởi tạo:** `2026-12-09`
- **Trạng thái tổng:** `All 16 tasks complete` (`Phase 1: 7/7`, `Phase 2: 5/5`, `Phase 3: 4/4`; Module 11 Unit Tests `86/86`; toàn bộ `Ecolink.UnitTests` `1,139/1,139`; integration `ReviewsAndComplaintsTests + ReceiptTests` `68/68`; frontend build/check/routes đều pass.)

---

## TỔNG HỢP TIẾN ĐỘ THEO PHASE

| Phase | Tên giai đoạn | Số Task | Hoàn tất | Trạng thái |
| :---: | :--- | :---: | :---: | :--- |
| **Phase 1** | Nâng cấp Backend (`DTOs`, `ComplaintService`, `HandoverTradeSync`, `ReviewService`) | `7` | `7 / 7` | `[x] Done` |
| **Phase 2** | Cập nhật & Mở rộng Kiểm thử (`Ecolink.UnitTests` & `EcoLink.ApiTests`) | `5` | `5 / 5` | `[x] Done` |
| **Phase 3** | Đồng bộ Frontend (`Feedback`, `recycler/Requests`, `staff/Complaints`) & Docs | `4` | `4 / 4` | `[x] Done` |
| **Tổng** | **Toàn bộ phạm vi nâng cấp** | **`16`** | **`16 / 16`** | **`[x] Complete`** |

---

## CHI TIẾT TASK TRACKING

### PHASE 1: BACKEND UPGRADE (`Ecolink.Application` & `Ecolink.Infrastructure`)

| ID | Trạng thái | Hạng mục công việc chi tiết | Tệp mã nguồn đích | Phụ thuộc | Tiêu chí nghiệm thu (Acceptance Criteria) |
| :--- | :---: | :--- | :--- | :---: | :--- |
| **T-01** | `[x]` | Bổ sung `ComplaintStage` (`BeforeReceipt \| BeforeConfirm \| AfterConfirm`) và `WasReceiptConfirmedBeforeComplaint` (`bool`) vào `ComplaintSummaryDto`. | [`ReviewAndComplaintDtos.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Application/Dtos/ReviewAndComplaintDtos.cs) | — | DTO biên dịch sạch, tương thích ngược toàn bộ JSON response cũ. |
| **T-02** | `[x]` | Mở rộng `ComplaintService.SubmitComplaintAsync` nhận 3 trạng thái hợp lệ: `Accepted`/`Scheduled` (chỉ `NoShow`, `Misconduct`, `Other`), `AwaitingConfirmation` (all), `Completed` (trong `7 ngày`). Chặn các trạng thái khác hoặc sai nhóm category tại chưa có biên nhận (`400 MSG-DSP-03`). | [`ComplaintService.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/ComplaintService.cs) | — | Trả `400 BR-DSP-01/02 MSG-DSP-03` đúng ranh giới từng trạng thái; giữ nguyên chặn trùng `409 MSG-DSP-04`. |
| **T-03** | `[x]` | Đồng bộ chuyển `handover.Status = HandoverStatus.Disputed` (và gọi sync `TradeOrder.Status = OrderStatus.Disputed`) ngay khi `SubmitComplaintAsync` tạo phiếu thành công ở cả 3 giai đoạn trên. | [`ComplaintService.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/ComplaintService.cs) | T-02 | Mọi đơn có `TransactionComplaint` đang `Open`/`Investigating` đều có `HandoverStatus == Disputed`. |
| **T-04** | `[x]` | Sửa `ComplaintService.ResolveComplaintAsync`: chặn `ConfirmReceiptAsIs`/`CompensateUser` khi `receipt == null`; cho `UpholdComplainant` trên đơn `receipt == null` chuyển sang `Cancelled`; đảm bảo `Dismissed` hoàn trả đúng `Completed` / `AwaitingConfirmation` / `Accepted`. | [`ComplaintService.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/ComplaintService.cs) | T-03 | Không còn tình trạng kẹt `Disputed` hoặc cộng thưởng trên đơn chưa từng có biên nhận. |
| **T-05** | `[x]` | Kiểm tra & đồng bộ `TransactionReview` khi `CancelDisputedOrder` hủy đơn từng `Completed`: nếu có review `Visible/Reported` gắn trên đơn bị hủy do trọng tài, tự động ẩn và gọi `IReviewService.RecalculateRecyclerRatingAsync` cập nhật `AverageRating` & `TotalReviews`. | [`ComplaintService.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/ComplaintService.cs), [`IReviewAndComplaintServices.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Application/Interfaces/IReviewAndComplaintServices.cs) | T-04 | `RecyclerProfile.AverageRating` không còn tính sao của đơn đã bị Trọng tài hủy `CancelDisputedOrder`. |
| **T-06** | `[x]` | Cập nhật `ComplaintService.FillSummary<T>` tính chính xác `ComplaintStage` & `WasReceiptConfirmedBeforeComplaint` từ `Receipt` & `CreatedAt`, bao gồm giữ mốc thời gian `confirmTimestamp > CreatedAt` khi Staff xác nhận biên nhận. | [`ComplaintService.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/ComplaintService.cs) | T-01, T-04 | Đúng chuẩn `BeforeConfirm` ngay cả sau khi Staff chốt `ConfirmReceiptAsIs`. |
| **T-07** | `[x]` | Rà soát `HandoverReceiptService.DisputeAsync` & `HandoverTradeSyncHelper` đảm bảo `Receipt` dispute tạo phiếu đồng bộ `ComplaintStage = BeforeConfirm` và không lệch trạng thái `TradeOrder`. | [`HandoverReceiptService.cs#L197-L280`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/HandoverReceiptService.cs#L197-L280) | T-03, T-06 | `dotnet build Ecolink.slnx` đạt `0 Error, 0 Warning`. |

---

### PHASE 2: TEST UPDATES (`Ecolink.UnitTests` & `EcoLink.ApiTests`)

| ID | Trạng thái | Hạng mục công việc chi tiết | Tệp kiểm thử đích | Phụ thuộc | Tiêu chí nghiệm thu (Acceptance Criteria) |
| :--- | :---: | :--- | :--- | :---: | :--- |
| **T-08** | `[x]` | Cập nhật `UTC006` kiểm chứng đơn `Completed` sau `SubmitComplaintAsync` chuyển sang `HandoverStatus.Disputed`, `ComplaintStage == "AfterConfirm"`, `WasReceiptConfirmedBeforeComplaint == true`. | [`ReviewComplaintTests.cs#L387-L410`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.UnitTests/Module11_ReviewsComplaints/ReviewComplaintTests.cs#L387-L410) | T-03, T-06 | `UTC006` pass; Module 11 pass `86/86`. |
| **T-09** | `[x]` | Cập nhật `UTC007`: test `Recycler` gửi `NoShow` ở `HandoverStatus.Accepted` thành công (`Disputed`, `BeforeReceipt`) và test gửi `ScaleDiscrepancy` ở `Accepted` bị chặn `MSG-DSP-03`. | [`ReviewComplaintTests.cs#L413-L431`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.UnitTests/Module11_ReviewsComplaints/ReviewComplaintTests.cs#L413-L431) | T-02 | `UTC007` pass; Module 11 pass `86/86`. |
| **T-10** | `[x]` | Thêm mới 4 Unit Test cases **`UTC023` – `UTC026`**: (1) `SubmitComplaintAsync` ở `AwaitingConfirmation` -> `Disputed` + `BeforeConfirm`; (2) `Dismissed` khôi phục đúng `Completed` / `AwaitingConfirmation` / `Accepted`; (3) chặn `ConfirmReceiptAsIs` khi `receipt == null` & cho `UpholdComplainant` chuyển `Cancelled`; (4) chặn trạng thái nguồn không hợp lệ + `CancelDisputedOrder` ẩn review và tính lại rating. | [`ReviewComplaintTests.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.UnitTests/Module11_ReviewsComplaints/ReviewComplaintTests.cs) | T-04, T-05, T-06 | Toàn bộ `Ecolink.UnitTests`: `1,139/1,139` Passed. |
| **T-11** | `[x]` | Cập nhật integration tests `RVW07` theo ba giai đoạn và bổ sung stage assertions trên `RVW06`, `RVW08`, `RVW14`, `RVW15`. | `ReviewsAndComplaintsTests.cs` | T-02..T-07 | Build sạch; suite `ReviewsAndComplaintsTests` live pass. |
| **T-12** | `[x]` | Chạy hồi quy `ReceiptTests` và luồng đếm `openDisputes` của analytics. | `ReceiptTests.cs`, `GovernanceTests.cs` | T-11 | Bộ integration được lọc `ReviewsAndComplaintsTests|ReceiptTests`: `68/68` Passed, 0 Failed. |

---

### PHASE 3: FRONTEND SYNC (`ecolink-web`) & DOCUMENTATION UPDATE

| ID | Trạng thái | Hạng mục công việc chi tiết | Tệp đích | Phụ thuộc | Tiêu chí nghiệm thu (Acceptance Criteria) |
| :--- | :---: | :--- | :--- | :---: | :--- |
| **T-13** | `[x]` | Cập nhật `Feedback.tsx`: hiển thị đơn `Accepted/Scheduled` (3 danh mục hợp lệ), `AwaitingConfirmation` và `Completed`; lọc danh mục theo giai đoạn, giữ danh sách review Completed riêng. | `ecolink-web/src/pages/Feedback.tsx` | T-02 | Giai đoạn/danh mục hiển thị theo trạng thái; `npm run check` pass. |
| **T-14** | `[x]` | Mở modal khiếu nại Recycler ở `Accepted/Scheduled`, `AwaitingConfirmation` (`collected`) và `Completed` (`done`), lọc danh mục theo giai đoạn. | `ecolink-web/src/pages/recycler/Requests.tsx` | T-02 | Nộp được NoShow trước biên nhận và khiếu nại các giai đoạn tiếp theo; build pass. |
| **T-15** | `[x]` | Cập nhật DTO frontend và badge giai đoạn trong hồ sơ trọng tài 360°. | `reviewComplaintApi.ts`, `staff/Complaints.tsx` | T-01, T-06 | `npm run build`, `npm run check`, `npm run check:routes` đều pass. |
| **T-16** | `[x]` | Đồng bộ Report-5.1/5.2, tài liệu API, code flow, Screen Flow và `BR-DSP-01` với luồng 3 giai đoạn và test mới. | `documents/api contact/`, `documents/test document/`, `documents/diagram/`, `documents/business_rule_&_system_message.md` | T-10..T-15 | Markdown/flow đã cập nhật; integration runtime còn chờ WebAPI/PostgreSQL để xác nhận live. |

---

## LỆNH KIỂM CHỨNG NHANH KHI THỰC THI TỪNG PHASE

```powershell
# 1. Build Backend & Chạy Unit Test Module 11 + Toàn bộ Unit Test
dotnet build src\Ecolink.Backend\Ecolink.slnx
dotnet test src\Ecolink.Backend\Ecolink.UnitTests\Ecolink.UnitTests.csproj --no-build --filter "FullyQualifiedName~Module11_ReviewsComplaints"
dotnet test src\Ecolink.Backend\Ecolink.UnitTests\Ecolink.UnitTests.csproj --no-build

# 2. Chạy Integration Test Module 11 & Receipt (khi WebAPI + PostgreSQL đang chạy)
dotnet test src\Ecolink.Backend\EcoLink.ApiTests\EcoLink.ApiTests.csproj --filter "FullyQualifiedName~ReviewsAndComplaintsTests|ReceiptTests"

# 3. Kiểm tra Frontend sau Phase 3 (trong thư mục c:\Projects\EcoLink\ecolink-web)
npm run build
npm run check
npm run check:routes
```
