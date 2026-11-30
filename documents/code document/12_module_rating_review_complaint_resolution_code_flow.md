# TÀI LIỆU LUỒNG CODE MODULE M-11: ĐÁNH GIÁ GIAO DỊCH & GIẢI QUYẾT KHIẾU NẠI HAI CHIỀU

**Mã Module:** `M-11` (`FE-10`: `U-10`, `U-11`, `S-05`)  
**Vai trò tham gia (RBAC):** `Public` (`GET /api/v1/recyclers/{recyclerId}/reviews`), `Authenticated` (`ReviewsController` & `ComplaintsController`), `Staff / Admin` có `[HasPermission(StaffPermissions.HandleComplaint)]` (`StaffComplaintsController`).

---

## 1. Bản đồ Thành phần Mã nguồn theo Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `ReviewsController`, `ComplaintsController`, `StaffComplaintsController` | `Ecolink.WebApi/Controllers/ReviewsController.cs`, `ComplaintsController.cs`, `StaffComplaintsController.cs` |
| **`Ecolink.Application`** | `IReviewService`, `IComplaintService`, `ReviewAndComplaintDtos`, `ReviewAndComplaintValidators` | `Ecolink.Application/Interfaces/IReviewAndComplaintServices.cs`, `Dtos/ReviewAndComplaintDtos.cs`, `Validators/ReviewAndComplaintValidators.cs` |
| **`Ecolink.Infrastructure`** | `ReviewService`, `ComplaintService`, `CloudflareR2StorageService`, `AuditLogService` | `Ecolink.Infrastructure/Services/ReviewService.cs`, `ComplaintService.cs` |
| **`Ecolink.Domain`** | `TransactionReview`, `TransactionComplaint`, `ReviewStatus`, `ComplaintCategory`, `ComplaintStatus`, `ComplaintResolutionOutcome`, `AccountModerationLog` | `Ecolink.Domain/Entities/ReviewAndComplaintEntities.cs`, `Domain/Enums/DomainEnums.cs` |

---

## 2. Sơ đồ Luồng Đánh giá Sao & Phân xử Khiếu nại Song phương

```mermaid
sequenceDiagram
    autonumber
    actor User as Citizen / Complainant
    actor Staff as Staff (HANDLE_COMPLAINT)
    participant RevCtrl as ReviewsController
    participant CmpCtrl as ComplaintsController / StaffComplaintsController
    participant RevSvc as ReviewService
    participant CmpSvc as ComplaintService
    participant DB as PostgreSQL
    participant Bus as IEventBus

    User->>RevCtrl: POST /api/v1/handover-requests/{requestId}/reviews
    RevCtrl->>RevSvc: CreateReviewAsync -> Kiểm tra Completed & trong hạn 14 ngày (BR-RVW-01)
    RevSvc->>DB: Lưu TransactionReview -> RecalculateRecyclerRatingAsync (AverageRating, TotalReviews)
    RevCtrl-->>User: HTTP 201 (MSG-RVW-01)

    User->>CmpCtrl: POST /api/v1/complaints (SubmitComplaintRequest kèm ảnh R2)
    CmpCtrl->>CmpSvc: SubmitComplaintAsync -> Kiểm tra hạn 7 ngày (BR-DSP-01), tạo mã CMP-...
    CmpCtrl-->>User: HTTP 201 (MSG-DSP-01)

    Staff->>CmpCtrl: GET /api/v1/staff/complaints/{id}?claim=true
    CmpCtrl->>CmpSvc: GetStaffComplaintDossierAsync -> Tự nhận hồ sơ (Investigating) & gộp Dossier (Đơn + Biên nhận + Chat)

    Staff->>CmpCtrl: PATCH /api/v1/staff/complaints/{id}/resolve (ResolveComplaintRequest)
    CmpCtrl->>CmpSvc: ResolveComplaintAsync
    CmpSvc->>DB: Áp dụng Outcome (ConfirmReceiptAsIs / CancelDisputedOrder [thu hồi điểm] / CompensateUser / UpholdComplainant / Dismissed)
    opt IssueWarningToRespondent = true
        CmpSvc->>DB: Ghi AccountModerationLog (ActionType = "WARN") & tăng WarningCount
    end
    CmpSvc->>DB: Ghi AuditLog
    CmpSvc--)Bus: Publish "COMPLAINT_RESOLVED" tới cả Complainant & Respondent
    CmpCtrl-->>Staff: HTTP 200 (MSG-DSP-02)
```

---

## 3. Chi tiết Luồng Code Từng Chức năng Cốt lõi

### 3.1. Đánh giá Cơ sở Thu mua (`ReviewsController` $\rightarrow$ `ReviewService`)
1. **Tạo đánh giá (`POST /api/v1/handover-requests/{requestId}/reviews` $\rightarrow$ `CreateReviewAsync`):**
   - Kiểm tra đơn thu gom đã hoàn tất (`HandoverStatus.Completed`), caller là chủ đơn và vẫn còn trong cửa sổ **`ReviewWindowDays = 14` ngày** (`BR-RVW-01`).
   - Chống gửi trùng đánh giá trên cùng một `RequestId`.
   - Lưu `TransactionReview` (`ReviewStatus.Visible`) và gọi `RecalculateRecyclerRatingAsync(recyclerId)` cập nhật ngay `AverageRating` & `TotalReviews` trên `RecyclerProfile`. Trả `201 Created` (`MSG-RVW-01`).
2. **Xóa, Báo cáo & Kiểm duyệt đánh giá (`DeleteMyReviewAsync`, `ReportAbusiveReviewAsync`, `ModerateReviewAsync`):**
   - Chủ đánh giá chỉ xóa được đánh giá của chính mình (`BR-RVW-03`, trả `MSG-RVW-03`); sau khi xóa/ẩn tự động gọi lại `RecalculateRecyclerRatingAsync`.
   - Bất kỳ user đăng nhập nào có thể báo cáo đánh giá vi phạm (`POST .../report` $\rightarrow$ `ReviewStatus.Reported`).
   - Staff có quyền `HANDLE_COMPLAINT` gọi `PATCH /api/v1/staff/reviews/{reviewId}/moderate` để ẩn (`Hidden`) hoặc khôi phục (`Visible`).

### 3.2. Gửi Khiếu nại & Hồ sơ Phân xử Toàn diện (`ComplaintsController`, `StaffComplaintsController` $\rightarrow$ `ComplaintService`)
1. **Upload bằng chứng & Gửi khiếu nại:**
   - `POST /api/v1/complaints/upload-evidence` (`RequestSizeLimit = 12 MB`) lưu ảnh bằng chứng lên thư mục `"complaint-evidences"` của Cloudflare R2.
   - `POST /api/v1/complaints` (`SubmitComplaintAsync`): Kiểm tra cửa sổ **`ComplaintWindowDays = 7` ngày** (`BR-DSP-01`), gán danh mục `ComplaintCategory` (`ScaleDiscrepancy`, `PaymentIssue`, `NoShow`, `Misconduct`, `Other`), khởi tạo trạng thái `ComplaintStatus.Open` (`MSG-DSP-01`).
2. **Hồ sơ Khiếu nại cho Staff (`GET /api/v1/staff/complaints/{complaintId}?claim=true` $\rightarrow$ `GetStaffComplaintDossierAsync`):**
   - Nếu `claimTicket = true` và phiếu đang `Open`, tự động chuyển sang `ComplaintStatus.Investigating` và gán `AssignedStaffId`.
   - Trả về **`StaffComplaintDossierDto`** tổng hợp 360°: thông tin 2 bên (`DossierPartyInfoDto`), chi tiết vật liệu bàn giao (`DossierHandoverItemDto`), snapshot biên nhận cân (`DossierReceiptSnapshotDto`) và toàn bộ log tin nhắn thương lượng từ module chat (`DossierChatMessageDto`).
3. **Ra phán quyết & Thu hồi/Bồi hoàn (`PATCH /api/v1/staff/complaints/{complaintId}/resolve` $\rightarrow$ `ResolveComplaintAsync`):**
   - Xử lý theo `ComplaintResolutionOutcome`:
     - **`ConfirmReceiptAsIs`:** Chốt lại biên nhận hợp lệ.
     - **`CancelDisputedOrder`:** Hủy đơn tranh chấp và gọi `ClawBackPointsSafeAsync` thu hồi lại điểm đã cộng trước đó cho cả Citizen & Recycler (`BR-GAM-03`).
     - **`CompensateUser` / `UpholdComplainant` / `Dismissed`:** Ghi nhận kết quả bồi hoàn hoặc bác bỏ khiếu nại.
   - Nếu tích chọn `IssueWarningToRespondent`: Ghi bản ghi cảnh báo vào `AccountModerationLogs` (`ActionType = "WARN"`) và tăng `WarningCount` (ảnh hưởng trực tiếp tới điều kiện xét gói PRO ở `M-12`).
   - Ghi `AuditLog` và phát `SystemNotificationDispatchedEvent` (`NotificationType = "COMPLAINT_RESOLVED"`, `ReferenceType = "TransactionComplaint"`) tới cả nguyên đơn và bị đơn. Trả `MSG-DSP-02`.

---

## 4. Tổng hợp Quy tắc Nghiệp vụ & Mã Thông điệp (`BR-*`, `MSG-*`)

- **Business Rules:** `BR-RVW-01` (Giới hạn đánh giá sau hoàn tất trong 14 ngày), `BR-RVW-02` (Tính điểm sao trung bình), `BR-RVW-03` (Xóa & kiểm duyệt đánh giá), `BR-DSP-01` (Giới hạn khiếu nại 7 ngày), `BR-DSP-02` (Phân xử & bồi hoàn/hủy đơn), `BR-DSP-04`, `BR-DSP-06`, `BR-GAM-03`, `BR-ADM-05`.
- **Message Codes:** `MSG-RVW-01`, `MSG-RVW-02`, `MSG-RVW-03`, `MSG-DSP-01`, `MSG-DSP-02`, `MSG-DSP-03`, `MSG-DSP-04`, `MSG-ADM-04`, `MSG-GEN-01`.
