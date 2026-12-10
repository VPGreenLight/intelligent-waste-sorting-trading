# TÀI LIỆU LUỒNG CODE MODULE M-11: ĐÁNH GIÁ GIAO DỊCH & GIẢI QUYẾT KHIẾU NẠI HAI CHIỀU

**Mã Module:** `M-11` (`FE-10`: `U-10`, `U-11`, `S-05`)  
**Vai trò tham gia (RBAC):**
- `Public / [AllowAnonymous]`: `GET /api/v1/recyclers/{recyclerId:guid}/reviews`.
- `Authenticated` (`[Authorize]`): toàn bộ `ReviewsController` (trừ endpoint public) và `ComplaintsController` (User & Recycler).
- `Staff / Admin` có `[Authorize(Roles = "Staff,Admin")]` + `[HasPermission(StaffPermissions.HandleComplaint)]` (`HANDLE_COMPLAINT`): toàn bộ `StaffComplaintsController`.

---

## 1. Bản đồ Thành phần Mã nguồn & Kiến trúc Class / Dependency Injection

### 1.1. Phân bổ tệp mã nguồn theo Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `ReviewsController`, `ComplaintsController`, `StaffComplaintsController` | `Ecolink.WebApi/Controllers/ReviewsController.cs`, `ComplaintsController.cs`, `StaffComplaintsController.cs` |
| **`Ecolink.Application`** | `IReviewService`, `IComplaintService`, `IAuditLogService`, `IFileStorageService`, `IPointsService`, `IEventBus`, `ICurrentUserService` | `Ecolink.Application/Interfaces/IReviewAndComplaintServices.cs`, `GamificationInterfaces.cs`, `Ecolink.Application/Common/EventBusContracts.cs` |
| **`Ecolink.Application` (DTOs & Validators)** | `ReviewAndComplaintDtos`, `CreateReviewRequestValidator`, `ReportReviewRequestValidator`, `ModerateReviewRequestValidator`, `SubmitComplaintRequestValidator`, `ResolveComplaintRequestValidator` | `Ecolink.Application/Dtos/ReviewAndComplaintDtos.cs`, `Validators/ReviewAndComplaintValidators.cs` |
| **`Ecolink.Infrastructure`** | `ReviewService`, `ComplaintService`, `CloudflareR2StorageService`, `AuditLogService`, `PointsService`, `HandoverTradeSyncHelper` (internal static), `InMemoryChannelEventBus` | `Ecolink.Infrastructure/Services/ReviewService.cs`, `ComplaintService.cs`, `CloudflareR2StorageService.cs`, `AuditLogService.cs`, `PointsService.cs`, `HandoverTradeSyncHelper.cs` |
| **`Ecolink.Domain`** | `TransactionReview`, `TransactionComplaint`, `AccountModerationLog`, `HandoverRequest`, `HandoverReceipt`, `RecyclerProfile`, `ChatMessage`, `UserEcoProfile`, `UserPointWallet`, `PointTransaction`, `ReviewStatus`, `ComplaintCategory`, `ComplaintStatus`, `ComplaintResolutionOutcome`, `StaffPermissions.HandleComplaint` | `Ecolink.Domain/Entities/ReviewAndComplaintEntities.cs`, `Domain/Enums/DomainEnums.cs`, `Constants/StaffPermissions.cs` |

### 1.2. Kiến trúc Dependency Injection & Quan hệ phụ thuộc Class

Đăng ký DI trong `Ecolink.Infrastructure.DependencyInjection.AddInfrastructureServices`:
- `AddScoped<IReviewService, ReviewService>()`
- `AddScoped<IComplaintService, ComplaintService>()`
- `AddHttpClient<IFileStorageService, CloudflareR2StorageService>()`
- `AddScoped<IAuditLogService, AuditLogService>()`
- `AddScoped<IPointsService, PointsService>()`

```mermaid
flowchart LR
    subgraph WebApi["Ecolink.WebApi (Controllers)"]
        RC["ReviewsController"]
        CC["ComplaintsController"]
        SCC["StaffComplaintsController"]
    end

    subgraph App["Ecolink.Application (Contracts & Validators)"]
        IRS["IReviewService"]
        ICS["IComplaintService"]
        VAL["FluentValidation Validators (5 classes)"]
    end

    subgraph Infra["Ecolink.Infrastructure (Services & Helpers)"]
        RS["ReviewService"]
        CS["ComplaintService"]
        R2["CloudflareR2StorageService"]
        ALS["AuditLogService"]
        PTS["PointsService"]
        HTSH["HandoverTradeSyncHelper (static)"]
        EB["InMemoryChannelEventBus"]
        DB["ApplicationDbContext (PostgreSQL)"]
    end

    RC --> IRS
    RC --> VAL
    CC --> ICS
    CC --> VAL
    SCC --> IRS
    SCC --> ICS
    SCC --> VAL

    IRS -.-> RS
    ICS -.-> CS

    RS --> DB
    RS --> ALS

    CS --> DB
    CS --> R2
    CS --> ALS
    CS --> IRS
    CS --> PTS
    CS --> EB
    CS --> HTSH
```

### 1.3. Chi tiết Constructor Parameters từng lớp

| Lớp | Constructor Parameters | Trách nhiệm chính |
| :--- | :--- | :--- |
| **`ReviewsController`** | `IReviewService reviewService`, `ICurrentUserService currentUser`, `IValidator<CreateReviewRequest> createValidator`, `IValidator<ReportReviewRequest> reportValidator` | Cung cấp API đánh giá sao 1–5 sau hoàn tất bàn giao, xem đánh giá công khai của Recycler, xem đánh giá cá nhân, tự xóa đánh giá và báo cáo đánh giá vi phạm. |
| **`ComplaintsController`** | `IComplaintService complaintService`, `ICurrentUserService currentUser`, `IValidator<SubmitComplaintRequest> submitValidator` | Tải ảnh bằng chứng lên R2 (`complaint-evidences`), gửi phiếu khiếu nại 2 chiều (User/Recycler) và tra cứu khiếu nại cá nhân. |
| **`StaffComplaintsController`** | `IReviewService reviewService`, `IComplaintService complaintService`, `ICurrentUserService currentUser`, `IValidator<ModerateReviewRequest> moderateValidator`, `IValidator<ResolveComplaintRequest> resolveValidator` | Cổng Staff `HANDLE_COMPLAINT`: ẩn/khôi phục review bị báo cáo, xem hàng đợi khiếu nại, mở Hồ sơ Trọng tài 360° và ban hành phán quyết giải quyết khiếu nại. |
| **`ReviewService`** | `ApplicationDbContext db`, `IAuditLogService auditLogService`, `ILogger<ReviewService> logger` | Kiểm tra cửa sổ 14 ngày, chống trùng đánh giá theo `(RequestId, ReviewerId)`, che tên tác giả công khai (`MaskAuthorName`), tính lại `AverageRating` và `TotalReviews` trên `RecyclerProfile`, ghi `AuditLog`. |
| **`ComplaintService`** | `ApplicationDbContext db`, `IFileStorageService fileStorage`, `IAuditLogService auditLogService`, `IReviewService reviewService`, `ILogger<ComplaintService> logger`, `IPointsService? pointsService = null`, `IEventBus? eventBus = null` | Kiểm tra cửa sổ 7 ngày, sinh mã `CMP-yyyyMMdd-xxxx`, tổng hợp Dossier 360° (Đơn + Vật phẩm + Biên nhận + Chat log), thực thi phán quyết trọng tài trong DB Transaction (thu hồi điểm, xác nhận biên nhận, cảnh cáo `AccountModerationLog`), phát `SystemNotificationDispatchedEvent`. |

---

## 2. Bảng Ánh xạ Toàn bộ API Endpoints ↔ Controller ↔ Service ↔ Kết quả Trả về

| STT | HTTP & Route | RBAC / Attribute | Hàm Controller (`Ecolink.WebApi`) | Hàm Interface & Service (`Application` / `Infrastructure`) | HTTP Status & `ApiResponse<T>` / `MessageCode` |
| :---: | :--- | :--- | :--- | :--- | :--- |
| 103 | `POST /api/v1/handover-requests/{requestId:guid}/reviews` | `[Authorize]` | `ReviewsController.CreateReview(Guid requestId, [FromBody] CreateReviewRequest request, CancellationToken ct)` | `IReviewService.CreateReviewAsync(Guid callerUserId, Guid requestId, CreateReviewRequest request, CancellationToken ct)` $\rightarrow$ `ReviewService` | `201 Created`: `ApiResponse<TransactionReviewDto>` (`MSG-RVW-01`); `400` (`MSG-RVW-02`); `403` (`MSG-ADM-04`); `409` (`MSG-RVW-02`) |
| 104 | `GET /api/v1/recyclers/{recyclerId:guid}/reviews` | `[AllowAnonymous]` | `ReviewsController.GetRecyclerReviews(Guid recyclerId, [FromQuery] RecyclerReviewFilterRequest filter, CancellationToken ct)` | `IReviewService.GetRecyclerReviewsAsync(Guid recyclerId, RecyclerReviewFilterRequest filter, CancellationToken ct)` $\rightarrow$ `ReviewService` | `200 OK`: `ApiResponse<RecyclerReviewsSummaryDto>` (`MSG-GEN-01`); `404` (`MSG-NOT-FOUND`) |
| 105 | `GET /api/v1/reviews/me` | `[Authorize]` | `ReviewsController.GetMyReviews(int pageNumber, int pageSize, CancellationToken ct)` | `IReviewService.GetMyReviewsAsync(Guid callerUserId, int pageNumber, int pageSize, CancellationToken ct)` $\rightarrow$ `ReviewService` | `200 OK`: `ApiResponse<PagedResult<TransactionReviewDto>>` (`MSG-GEN-01`) |
| 106 | `DELETE /api/v1/reviews/{reviewId:guid}` | `[Authorize]` | `ReviewsController.DeleteMyReview(Guid reviewId, CancellationToken ct)` | `IReviewService.DeleteMyReviewAsync(Guid callerUserId, Guid reviewId, CancellationToken ct)` $\rightarrow$ `ReviewService` | `200 OK`: `ApiResponse<TransactionReviewDto>` (`MSG-RVW-03`); `403` (`MSG-ADM-04`); `404` (`MSG-NOT-FOUND`) |
| 107 | `POST /api/v1/reviews/{reviewId:guid}/report` | `[Authorize]` | `ReviewsController.ReportReview(Guid reviewId, [FromBody] ReportReviewRequest request, CancellationToken ct)` | `IReviewService.ReportAbusiveReviewAsync(Guid callerUserId, Guid reviewId, ReportReviewRequest request, CancellationToken ct)` $\rightarrow$ `ReviewService` | `200 OK`: `ApiResponse<TransactionReviewDto>` (`MSG-GEN-01`); `400` (`MSG-GEN-01`); `404` (`MSG-NOT-FOUND`) |
| 108 | `PATCH /api/v1/staff/reviews/{reviewId:guid}/moderate` | `[Authorize(Roles = "Staff,Admin")]` + `[HasPermission("HANDLE_COMPLAINT")]` | `StaffComplaintsController.ModerateReview(Guid reviewId, [FromBody] ModerateReviewRequest request, CancellationToken ct)` | `IReviewService.ModerateReviewAsync(Guid staffUserId, Guid reviewId, ModerateReviewRequest request, CancellationToken ct)` $\rightarrow$ `ReviewService` | `200 OK`: `ApiResponse<TransactionReviewDto>` (`MSG-RVW-03`); `400` (`MSG-GEN-01`); `404`; `409` (`MSG-RVW-03`) |
| 109 | `POST /api/v1/complaints/upload-evidence` | `[Authorize]`, `[RequestSizeLimit(12MB)]` | `ComplaintsController.UploadEvidence(IFormFile? file, CancellationToken ct)` | `IComplaintService.UploadEvidenceAsync(Stream fileStream, string originalFileName, string contentType, CancellationToken ct)` $\rightarrow$ `ComplaintService` | `200 OK`: `ApiResponse<RecyclerDocumentUploadResponseDto>` (`MSG-GEN-01`); `400` (`MSG-GEN-01`) |
| 110 | `POST /api/v1/complaints` | `[Authorize]` | `ComplaintsController.SubmitComplaint([FromBody] SubmitComplaintRequest request, CancellationToken ct)` | `IComplaintService.SubmitComplaintAsync(Guid callerUserId, SubmitComplaintRequest request, CancellationToken ct)` $\rightarrow$ `ComplaintService` | `201 Created`: `ApiResponse<ComplaintDetailDto>` (`MSG-DSP-01`); `400` (`MSG-GEN-01` / `MSG-DSP-03`); `403` (`MSG-ADM-04`); `409` (`MSG-DSP-04`) |
| 111 | `GET /api/v1/complaints/me` | `[Authorize]` | `ComplaintsController.GetMyComplaints([FromQuery] MyComplaintFilterRequest filter, CancellationToken ct)` | `IComplaintService.GetMyComplaintsAsync(Guid callerUserId, MyComplaintFilterRequest filter, CancellationToken ct)` $\rightarrow$ `ComplaintService` | `200 OK`: `ApiResponse<PagedResult<ComplaintSummaryDto>>` (`MSG-GEN-01`) |
| 112 | `GET /api/v1/staff/complaints` | `[HasPermission("HANDLE_COMPLAINT")]` | `StaffComplaintsController.GetComplaintQueue([FromQuery] StaffComplaintFilterRequest filter, CancellationToken ct)` | `IComplaintService.GetStaffComplaintQueueAsync(StaffComplaintFilterRequest filter, CancellationToken ct)` $\rightarrow$ `ComplaintService` | `200 OK`: `ApiResponse<StaffComplaintQueueResponseDto>` (`MSG-GEN-01`) |
| 113 | `GET /api/v1/staff/complaints/{complaintId:guid}` | `[HasPermission("HANDLE_COMPLAINT")]` | `StaffComplaintsController.GetComplaintDossier(Guid complaintId, [FromQuery] bool claim = true, CancellationToken ct)` | `IComplaintService.GetStaffComplaintDossierAsync(Guid staffUserId, Guid complaintId, bool claimTicket, CancellationToken ct)` $\rightarrow$ `ComplaintService` | `200 OK`: `ApiResponse<StaffComplaintDossierDto>` (`MSG-GEN-01`); `404` (`MSG-NOT-FOUND`) |
| 114 | `PATCH /api/v1/staff/complaints/{complaintId:guid}/resolve` | `[HasPermission("HANDLE_COMPLAINT")]` | `StaffComplaintsController.ResolveComplaint(Guid complaintId, [FromBody] ResolveComplaintRequest request, CancellationToken ct)` | `IComplaintService.ResolveComplaintAsync(Guid staffUserId, Guid complaintId, ResolveComplaintRequest request, CancellationToken ct)` $\rightarrow$ `ComplaintService` | `200 OK`: `ApiResponse<ComplaintDetailDto>` (`MSG-DSP-02`); `400` (`MSG-GEN-01`); `404`; `409` (`MSG-DSP-04`) |

---

## 3. Cấu trúc Dữ liệu: Request DTOs, FluentValidation, Domain Entities & Response DTOs

### 3.1. Request DTOs & Luật FluentValidation

1. **`CreateReviewRequest`** (`CreateReviewRequestValidator`):
   - `int RatingStars`, `string? Comment`
   - Rules: `RatingStars` `InclusiveBetween(1, 5)`; `Comment` `MaximumLength(1000)` khi không rỗng.
2. **`ReportReviewRequest`** (`ReportReviewRequestValidator`):
   - `string Reason`
   - Rules: `NotEmpty()`, sau khi `Trim()` độ dài `>= 5 && <= 500`.
3. **`ModerateReviewRequest`** (`ModerateReviewRequestValidator`):
   - `string Action` (`"Hide"` | `"Restore"`), `string ModerationReason`
   - Rules: `Action` thuộc `{"Hide", "Restore"}`; `ModerationReason` `NotEmpty()`, sau `Trim()` dài `5..500`.
4. **`SubmitComplaintRequest`** (`SubmitComplaintRequestValidator`):
   - `Guid HandoverRequestId`, `string Category`, `string Description`, `List<string>? EvidencePhotoUrls`
   - Rules:
     - `HandoverRequestId`: `NotEqual(Guid.Empty)`
     - `Category`: `NotEmpty()` & parse được sang `ComplaintCategory` (`ScaleDiscrepancy`, `PaymentIssue`, `NoShow`, `Misconduct`, `Other`)
     - `Description`: `NotEmpty()`, sau `Trim()` dài `15..2000` ký tự
     - `EvidencePhotoUrls`: tối đa `5` ảnh (`BR-DSP-02`), mỗi URL phải là HTTP/HTTPS hợp lệ dài $\le 1000$ ký tự.
5. **`ResolveComplaintRequest`** (`ResolveComplaintRequestValidator`):
   - `string ResolutionOutcome`, `string ResolutionNote`, `bool IssueWarningToRespondent`, `string? WarningReason`
   - Rules:
     - `ResolutionOutcome`: `NotEmpty()` & parse sang `ComplaintResolutionOutcome` (`ConfirmReceiptAsIs`, `CompensateUser`, `UpholdComplainant`, `CancelDisputedOrder`, `Dismissed`)
     - `ResolutionNote`: `NotEmpty()`, sau `Trim()` dài `10..2000` ký tự (`BR-DSP-04`)
     - `WarningReason`: `MaximumLength(500)` khi không rỗng.
6. **Filter Requests:** `RecyclerReviewFilterRequest` (`RatingStars`, `PageNumber=1`, `PageSize=10`), `MyComplaintFilterRequest` (`Role="all"`, `Status`, `PageNumber=1`, `PageSize=10`), `StaffComplaintFilterRequest` (`Status`, `Category`, `Search`, `IncludeReportedReviews=true`, `PageNumber=1`, `PageSize=10`).

### 3.2. Domain Entities & Bảng PostgreSQL trong `ApplicationDbContext`

| Entity & `DbSet<T>` | Bảng PostgreSQL | Thuộc tính chính & Ràng buộc DB |
| :--- | :--- | :--- |
| **`TransactionReview`** (`TransactionReviews`) | `transaction_reviews` | `Id`, `RequestId`, `ReviewerId`, `RecyclerId`, `RatingStars` (check `BETWEEN 1 AND 5`), `Comment` (`varchar(1000)`), `Status` (`ReviewStatus`: `Visible=1`, `Reported=2`, `Hidden=3`, `Deleted=4`), `ReportCount`, `LastReportReason`, `ReportedByUserId`, `ModeratedByStaffId`, `ModeratedAt`, `ModerationReason`. RowVersion `xmin`. Unique index `uq_transaction_reviews_request_reviewer` trên `(RequestId, ReviewerId)`. |
| **`TransactionComplaint`** (`TransactionComplaints`) | `transaction_complaints` | `Id`, `ComplaintCode` (Unique `uq_transaction_complaints_code`), `RequestId`, `ReceiptId`, `ComplainantId`, `ComplainantRole` (`"User"` \| `"Recycler"`), `RespondentId`, `Category` (`ComplaintCategory`), `Description`, `EvidenceUrlsJson` (`jsonb`), `Status` (`ComplaintStatus`: `Open=1`, `Investigating=2`, `Resolved=3`, `Dismissed=4`), `AssignedStaffId`, `TakenAt`, `ResolutionOutcome` (`ComplaintResolutionOutcome?`), `ResolutionNote`, `ResolvedByStaffId`, `ResolvedAt`, `PointsRevoked`, `WarningLogged`. RowVersion `xmin`. Partial Unique Index `uq_transaction_complaints_active_request` (`status IN ('Open', 'Investigating') AND is_deleted = FALSE`) chặn tạo quá 1 khiếu nại đang mở trên cùng đơn (`BR-DSP-01`). |
| **Bảng liên kết bị đọc/ghi** | `handover_requests`, `handover_receipts`, `recycler_profiles`, `chat_messages`, `users`, `account_moderation_logs`, `user_eco_profiles`, `user_point_wallets`, `point_transactions`, `audit_logs` | Cập nhật `AverageRating`/`TotalReviews` trên `RecyclerProfile`; hoàn tất hoặc hủy `HandoverRequest`; trừ điểm `ClawBackPointsSafeAsync` trên `UserEcoProfile` & `UserPointWallet` & `PointTransaction`; ghi `AccountModerationLog` (`ActionType = "WARN"`) và tăng `User.WarningCount`. |

### 3.3. Response DTOs

- **`TransactionReviewDto`**: `ReviewId`, `RequestId`, `RequestCode`, `ReviewerId`, `ReviewerDisplayName`, `RecyclerId`, `FacilityName`, `RatingStars`, `Comment`, `Status`, `ReportCount`, `LastReportReason`, `ModerationReason`, `ModeratedAt`, `CreatedAt`, `UpdatedRecyclerAverageRating`, `UpdatedRecyclerTotalReviews`.
- **`RecyclerReviewsSummaryDto`**: `RecyclerId`, `FacilityName`, `AverageRating`, `TotalReviews`, `StarDistribution` (`FiveStars..OneStar`), `Reviews` (`PagedResult<TransactionReviewDto>`).
- **`ComplaintSummaryDto` / `ComplaintDetailDto`**: `ComplaintId`, `ComplaintCode`, `RequestId`, `RequestCode`, `HandoverStatus`, `ReceiptId`, `ReceiptCode`, `ComplainantId`, `ComplainantName`, `ComplainantRole`, `RespondentId`, `RespondentName`, `Category`, `Description`, `EvidencePhotoUrls`, `Status`, `AssignedStaffId`, `ResolutionOutcome`, `ResolutionNote`, `ResolvedAt`, `PointsRevoked`, `WarningLogged`, `CreatedAt`.
- **`StaffComplaintQueueResponseDto`**: `Complaints` (`PagedResult<ComplaintSummaryDto>`), `OpenCount`, `InvestigatingCount`, `ResolvedCount`, `DismissedCount`, `ReportedReviewsCount`, `ReportedReviews`.
- **`StaffComplaintDossierDto`**: `Complaint`, `Complainant` (`DossierPartyInfoDto`), `Respondent` (`DossierPartyInfoDto`), `HandoverRequestCode`, `HandoverStatus`, `PickupAddress`, `PreferredTimeSlot`, `WastePhotoUrls`, `Items` (`List<DossierHandoverItemDto>`), `Receipt` (`DossierReceiptSnapshotDto?`), `NegotiationMessages` (`List<DossierChatMessageDto>`).

---

## 4. Sơ đồ Tuần tự Luồng Dữ liệu (End-to-End Sequence Diagram)

```mermaid
sequenceDiagram
    autonumber
    actor User as User / Recycler
    actor Staff as Staff (HANDLE_COMPLAINT)
    participant RevCtrl as ReviewsController
    participant CmpCtrl as ComplaintsController
    participant StfCtrl as StaffComplaintsController
    participant RevSvc as ReviewService
    participant CmpSvc as ComplaintService
    participant R2 as CloudflareR2StorageService
    participant Pts as PointsService
    participant Audit as AuditLogService
    participant Bus as IEventBus
    participant DB as ApplicationDbContext

    User->>RevCtrl: POST /api/v1/handover-requests/{requestId}/reviews
    RevCtrl->>RevSvc: CreateReviewAsync(userId, requestId, request)
    RevSvc->>DB: Kiểm tra HandoverStatus==Completed & hạn 14 ngày & chưa có review active
    RevSvc->>DB: Lưu TransactionReview & RecalculateRecyclerRatingAsync(RecyclerProfile)
    RevSvc->>Audit: LogAsync("CREATE_REVIEW", "TransactionReview", ...)
    RevCtrl-->>User: HTTP 201 ApiResponse(TransactionReviewDto, "MSG-RVW-01")

    User->>CmpCtrl: POST /api/v1/complaints/upload-evidence (IFormFile)
    CmpCtrl->>CmpSvc: UploadEvidenceAsync(...)
    CmpSvc->>R2: UploadRecyclerDocumentAsync(..., "complaint-evidences")
    CmpCtrl-->>User: HTTP 200 RecyclerDocumentUploadResponseDto

    User->>CmpCtrl: POST /api/v1/complaints (SubmitComplaintRequest)
    CmpCtrl->>CmpSvc: SubmitComplaintAsync(userId, request)
    CmpSvc->>DB: Check source status/category by complaint stage + 7-day window after confirmation + no active duplicate (BR-DSP-01)
    CmpSvc->>DB: Lưu TransactionComplaint(CMP-yyyyMMdd-xxxx, Open) + mark Handover Disputed + sync TradeOrder
    CmpCtrl-->>User: HTTP 201 ApiResponse(ComplaintDetailDto, "MSG-DSP-01")

    Staff->>StfCtrl: GET /api/v1/staff/complaints/{id}?claim=true
    StfCtrl->>CmpSvc: GetStaffComplaintDossierAsync(staffId, id, claimTicket=true)
    opt claimTicket && Status == Open
        CmpSvc->>DB: Chuyển Investigating + AssignedStaffId + AuditLog("CLAIM_COMPLAINT")
    end
    CmpSvc->>DB: Gom Dossier 360 (HandoverRequest + Items + Receipt + ChatMessages)
    StfCtrl-->>Staff: HTTP 200 StaffComplaintDossierDto

    Staff->>StfCtrl: PATCH /api/v1/staff/complaints/{id}/resolve
    StfCtrl->>CmpSvc: ResolveComplaintAsync(staffId, id, request)
    CmpSvc->>DB: BeginTransactionAsync()
    alt CancelDisputedOrder
        CmpSvc->>DB: Hủy đơn + ClawBackPointsSafeAsync(User & Recycler)
    else ConfirmReceiptAsIs / CompensateUser
        CmpSvc->>DB: Chốt HandoverStatus=Completed
        CmpSvc->>Pts: AwardHandoverPointsAsync(receipt.Id)
    end
    opt IssueWarningToRespondent == true
        CmpSvc->>DB: Tăng User.WarningCount + Add AccountModerationLog("WARN")
    end
    CmpSvc->>DB: Lưu TransactionComplaint + AuditLog("RESOLVE_COMPLAINT") + CommitAsync()
    CmpSvc-)Bus: PublishAsync(SystemNotificationDispatchedEvent, "COMPLAINT_RESOLVED") tới 2 bên
    StfCtrl-->>Staff: HTTP 200 ApiResponse(ComplaintDetailDto, "MSG-DSP-02")
```

---

## 5. Luồng Dữ liệu, Gọi Hàm & Trả Kết quả Chi tiết theo Từng Chức năng

### 5.1. Tạo, xem, tự xóa & báo cáo đánh giá sao (`ReviewService`)
1. **Tạo đánh giá (`CreateReviewAsync`):**
   - `ReviewsController.CreateReview` validate `CreateReviewRequest` qua `CreateReviewRequestValidator`; lỗi trả `400 BadRequest` (`MSG-RVW-02`).
   - `ReviewService.CreateReviewAsync`:
     - Tải `HandoverRequest` $\rightarrow$ không có ném `NotFoundException`.
     - Kiểm tra `handover.UserId == callerUserId`; nếu không $\rightarrow$ `ForbiddenAccessException("BR-RVW-01", "MSG-ADM-04", ...)`.
     - Kiểm tra `handover.Status == HandoverStatus.Completed`; nếu không $\rightarrow$ `BusinessRuleException("BR-RVW-01", "MSG-RVW-02", ...)`.
     - Tính mốc hoàn tất `completedAt = receipt?.ConfirmedByUserAt ?? handover.ActualHandoverAt ?? handover.UpdatedAt`. Nếu `(DateTime.UtcNow - completedAt) > 14 ngày` (`ReviewWindowDays = 14`) $\rightarrow$ `BusinessRuleException("BR-RVW-01", "MSG-RVW-02", ...)`.
     - Kiểm tra `_db.TransactionReviews.IgnoreQueryFilters().FirstOrDefaultAsync(r => r.RequestId == requestId && r.ReviewerId == callerUserId)`. Nếu đã tồn tại bản ghi chưa xóa (`!IsDeleted && Status != Deleted`) $\rightarrow$ `ConflictException("BR-RVW-01", "MSG-RVW-02", ...)`. Nếu từng xóa (`Deleted`), tái sử dụng hàng đó để giữ toàn vẹn unique index `uq_transaction_reviews_request_reviewer`.
     - Lưu DB, gọi `RecalculateRecyclerRatingAsync(handover.RecyclerId, ct)` tính lại trung bình cộng các đánh giá `Visible` hoặc `Reported` (làm tròn 2 chữ số `MidpointRounding.AwayFromZero`) và cập nhật `RecyclerProfile.AverageRating` & `TotalReviews`.
     - Ghi `AuditLog` (`CREATE_REVIEW`) và trả `201 Created` (`MSG-RVW-01`).
2. **Xem công khai (`GetRecyclerReviewsAsync`):**
   - Kiểm tra `RecyclerProfile` tồn tại; lọc đánh giá `Status == Visible || Status == Reported`, tính `StarDistributionDto` (`FiveStars..OneStar`), phân trang và che tên người đánh giá qua `MaskAuthorName` (VD: `"Nguyễn *** An"`).
3. **Tự xóa, Báo cáo & Kiểm duyệt (`DeleteMyReviewAsync`, `ReportAbusiveReviewAsync`, `ModerateReviewAsync`):**
   - `DeleteMyReviewAsync`: chỉ chủ sở hữu (`review.ReviewerId == callerUserId`, ngược lại ném `ForbiddenAccessException("BR-RVW-03", "MSG-ADM-04")`). Đặt `Status = ReviewStatus.Deleted`, tính lại `RecalculateRecyclerRatingAsync`, ghi `AuditLog` (`DELETE_OWN_REVIEW`), trả `MSG-RVW-03`.
   - `ReportAbusiveReviewAsync`: chặn tự báo cáo chính mình (`BusinessRuleException("BR-RVW-03", "MSG-GEN-01")`), tăng `ReportCount += 1`, đặt `Status = ReviewStatus.Reported`.
   - `ModerateReviewAsync`: Staff (`HANDLE_COMPLAINT`) ẩn (`Hidden`) hoặc khôi phục (`Visible`), chặn nếu review đã bị tác giả xóa (`ConflictException("BR-RVW-03", "MSG-RVW-03")`). Tự động tính lại `RecalculateRecyclerRatingAsync` và ghi `AuditLog` (`MODERATE_REVIEW`), trả `MSG-RVW-03`.

### 5.2. Tải bằng chứng & Gửi khiếu nại 2 chiều (`UploadEvidenceAsync`, `SubmitComplaintAsync`, `GetMyComplaintsAsync`)
1. **Upload bằng chứng (`UploadEvidenceAsync`):**
   - `ComplaintsController.UploadEvidence` giới hạn kích thước request `12 MB`, gọi `_complaintService.UploadEvidenceAsync` $\rightarrow$ `_fileStorage.UploadRecyclerDocumentAsync(..., "complaint-evidences", ct)` (R2 giới hạn 10 MB, cho phép `.jpg, .jpeg, .png, .webp, .pdf`).
2. **Gửi khiếu nại (`SubmitComplaintAsync`):**
   - Validate `SubmitComplaintRequestValidator` (`Description` 15..2000 ký tự, tối đa 5 URL hợp lệ).
   - `ComplaintService.SubmitComplaintAsync`:
     - Tải `HandoverRequest`. Xác định vai trò 2 chiều: nếu `callerUserId == handover.UserId` $\rightarrow$ `ComplainantRole = "User"`, `RespondentId = handover.RecyclerId`; nếu `callerUserId == handover.RecyclerId` $\rightarrow$ `ComplainantRole = "Recycler"`, `RespondentId = handover.UserId`; ngược lại ném `ForbiddenAccessException("BR-DSP-01", "MSG-ADM-04", ...)`.
     - Phân giai đoạn nguồn: `Accepted`/`Scheduled` chỉ nhận `NoShow`, `Misconduct`, `Other`; `AwaitingConfirmation` nhận mọi danh mục; `Completed` nhận mọi danh mục trong `ComplaintWindowDays = 7` ngày kể từ `receipt?.ConfirmedByUserAt ?? handover.ActualHandoverAt ?? handover.UpdatedAt`. Trạng thái nguồn khác hoặc danh mục sai giai đoạn ném `BusinessRuleException("BR-DSP-01/02", "MSG-DSP-03", ...)`.
     - Kiểm tra chưa có khiếu nại `Open` / `Investigating` trên cùng `RequestId` (cộng thêm bắt `DbUpdateException` nếu đụng partial unique index `uq_transaction_complaints_active_request`) $\rightarrow$ vi phạm ném `ConflictException("BR-DSP-01", "MSG-DSP-04", ...)`.
     - Sinh mã duy nhất `CMP-{yyyyMMdd}-{4 digits}` theo giờ ICT (`+7h`).
     - Lưu `TransactionComplaint` kèm `ComplaintStage` suy ra từ receipt/timestamp; đặt `handover.Status = Disputed`, đồng bộ `TradeOrder` qua `HandoverTradeSyncHelper.SyncHandoverToTradeOrderAsync`, trả `201 Created` (`MSG-DSP-01`). `WasReceiptConfirmedBeforeComplaint` so sánh `ConfirmedByUserAt <= Complaint.CreatedAt`.
3. **JSON mẫu trả về (`POST /api/v1/complaints`):**
```json
{
  "success": true,
  "messageCode": "MSG-DSP-01",
  "message": "Khiếu nại của bạn đã được gửi và đang được xem xét.",
  "data": {
    "complaintId": "6e71c2b1-23c1-443e-8d14-2a655e59d123",
    "complaintCode": "CMP-20261130-4821",
    "requestId": "9a12b3c4-0000-4000-8000-111122223333",
    "requestCode": "REQ-20261130-0012",
    "handoverStatus": "Completed",
    "complainantRole": "User",
    "category": "ScaleDiscrepancy",
    "status": "Open",
    "evidencePhotoUrls": ["https://cdn.ecolink.vn/complaint-evidences/2026/11/proof.jpg"],
    "pointsRevoked": false,
    "warningLogged": false,
    "createdAt": "2026-11-30T10:15:00Z"
  },
  "timestamp": "2026-11-30T10:15:00Z"
}
```

### 5.3. Hàng đợi Staff & Hồ sơ Trọng tài 360° (`GetStaffComplaintQueueAsync`, `GetStaffComplaintDossierAsync`)
1. **Hàng đợi (`GetStaffComplaintQueueAsync`):**
   - Tính bộ đếm tồn đọng theo 4 trạng thái (`OpenCount`, `InvestigatingCount`, `ResolvedCount`, `DismissedCount`) và `ReportedReviewsCount`.
   - Lọc theo `Status`, `Category`, `Search` (tìm trên `ComplaintCode`, `Description`, `RequestCode`, tên/email nguyên đơn và bị đơn), ưu tiên phiếu `Open`/`Investigating` lên trước.
   - Nếu `filter.IncludeReportedReviews == true`, gọi `_reviewService.GetReportedReviewsForStaffAsync(ct)` trả kèm tối đa 50 review cần kiểm duyệt.
2. **Hồ sơ Trọng tài 360° (`GetStaffComplaintDossierAsync`):**
   - Tải `TransactionComplaint` kèm `Complainant`, `Respondent`, `Request` (`Items` + `WasteCategory`), `Receipt`.
   - Nếu `claimTicket == true && complaint.Status == ComplaintStatus.Open`: tự động chuyển `Status = ComplaintStatus.Investigating`, gán `AssignedStaffId = staffUserId`, `TakenAt = DateTime.UtcNow`, lưu DB và ghi `AuditLog` (`CLAIM_COMPLAINT`).
   - Truy vấn toàn bộ lịch sử thương lượng bất biến từ `_db.ChatMessages.AsNoTracking().Where(m => m.TradeOrderId == complaint.RequestId).OrderBy(m => m.SentAt)` (`BR-DSP-06`), đóng gói thành `StaffComplaintDossierDto`.

### 5.4. Ban hành Phán quyết Trọng tài & Thu hồi Điểm / Cảnh cáo (`ResolveComplaintAsync`)
1. **Kiểm tra điều kiện & mở Transaction:**
   - Validate `ResolveComplaintRequestValidator`. Mở DB Transaction (`BeginTransactionAsync` trên relational DB).
   - Tải `TransactionComplaint`; nếu đã `Resolved` hoặc `Dismissed` $\rightarrow$ ném `ConflictException("BR-DSP-04", "MSG-DSP-04", ...)`.
   - Tải `HandoverRequest` và `HandoverReceipt` tương ứng.
2. **Thực thi theo `ComplaintResolutionOutcome`:**
   - **`CancelDisputedOrder`:** Chuyển `handover.Status = HandoverStatus.Cancelled`, ghi `CancelReason`. Nếu `receipt != null && receipt.PointsAwarded > 0`, gọi `ClawBackPointsSafeAsync` cho cả `handover.UserId` và `handover.RecyclerId`, đặt `receipt.PointsAwarded = 0`, `pointsRevoked = true`.
     - Bên trong `ClawBackPointsSafeAsync`: trừ tối đa về 0 (`Math.Max(0, ...)` theo `BR-GAM-03`) trên `UserEcoProfile`; trên `UserPointWallets` kiểm tra idempotency key `COMPLAINT_CLAWBACK:{complaintId}:{userId}`, chỉ trừ tối đa bằng `wallet.CurrentBalance` và ghi sổ cái `PointTransaction` giá trị âm (`ActionType = Adjustment`, `SourceType = "ComplaintClawback"`).
   - **`ConfirmReceiptAsIs` / `CompensateUser`:** Nếu đơn đang `Disputed` hoặc `AwaitingConfirmation`, chuyển thành `HandoverStatus.Completed`. Nếu biên nhận chưa xác nhận (`receipt.ConfirmedByUserAt == null`), đánh dấu đã xác nhận, gọi `_pointsService?.AwardHandoverPointsAsync(receipt.Id, ct)` và `HandoverTradeSyncHelper.SyncReceiptCompletionAsync(_db, receipt, ct)`.
   - **`Dismissed`:** Nếu đơn đang `Disputed`, khôi phục về `Completed` / `AwaitingConfirmation` / `Accepted` tùy trạng thái biên nhận.
   - **`UpholdComplainant`:** Nếu đơn đang `Disputed` và có biên nhận, chuyển `HandoverStatus.Completed`.
   - Cuối nhánh `handover != null`, gọi `HandoverTradeSyncHelper.SyncHandoverToTradeOrderAsync` lưu nhật ký phán quyết trọng tài.
3. **Cảnh cáo vi phạm & Hoàn tất:**
   - Nếu `request.IssueWarningToRespondent == true`: tìm `Respondent` trong `Users`, tăng `respondent.WarningCount += 1`, cập nhật `ModerationReason`, `ModeratedAt`, `ModeratedBy` và chèn bản ghi `AccountModerationLog` (`ActionType = "WARN"`, `RelatedComplaintId = complaint.Id`). *(Giá trị `WarningCount` ảnh hưởng trực tiếp tới điều kiện xét gói PRO `M-12` trong `ServicePackageHelpers.EvaluateProEligibilityAsync`)*.
   - Cập nhật `complaint.Status` (`Dismissed` hoặc `Resolved`), lưu DB, ghi `AuditLog` (`RESOLVE_COMPLAINT`), commit transaction.
   - Phát sự kiện `SystemNotificationDispatchedEvent` (`NotificationType = "COMPLAINT_RESOLVED"`, `ReferenceType = "TransactionComplaint"`) qua `IEventBus` tới cả `ComplainantId` và `RespondentId`. Trả `200 OK` (`MSG-DSP-02`).

---

## 6. Giao tiếp Liên Module & Tổng hợp `BR-*` / `MSG-*`

### 6.1. Giao tiếp Liên Module (Inter-Module Communication)

| Hướng giao tiếp | Module đối tác | Cơ chế / Thành phần gọi | Mục đích & Dữ liệu trao đổi |
| :--- | :--- | :--- | :--- |
| **`M-11` $\leftrightarrow$ Handover & Receipt (`M-05`, `M-06`)** | Giao nhận & Biên nhận | Đọc/cập nhật `HandoverRequests`, `HandoverReceipts`; gọi `HandoverTradeSyncHelper.SyncHandoverToTradeOrderAsync` & `SyncReceiptCompletionAsync` | Kiểm tra đơn `Completed` trong 14/7 ngày; đồng bộ trạng thái `Completed`/`Cancelled` khi Staff phân xử khiếu nại. |
| **`M-11` $\rightarrow$ Negotiation Chat (`M-05b`)** | Chat thương lượng | Đọc `ApplicationDbContext.ChatMessages` | Nạp lịch sử thương lượng giá/khối lượng/khung giờ vào Hồ sơ Trọng tài 360° (`StaffComplaintDossierDto`). |
| **`M-11` $\rightarrow$ Recycler (`M-04`) & Packages (`M-12`)** | Hồ sơ Đối tác & Gói PRO | Cập nhật `RecyclerProfile.AverageRating`, `TotalReviews`; ghi `User.WarningCount` | Ảnh hưởng trực tiếp đến thứ hạng hiển thị Recycler và 4 tiêu chí xét duyệt gói Tích xanh PRO (`AverageRating >= 4.0`, `TotalReviews >= 50`, `WarningCount <= 5`). |
| **`M-11` $\rightarrow$ Gamification (`M-10`)** | Ví điểm & Sổ cái | `IPointsService.AwardHandoverPointsAsync` và `ClawBackPointsSafeAsync` (`UserEcoProfiles`, `UserPointWallets`, `PointTransactions`) | Thưởng/hoàn tất biên nhận hoặc thu hồi điểm idempotent (`COMPLAINT_CLAWBACK:...`) khi hủy đơn tranh chấp. |
| **`M-11` $\rightarrow$ Governance (`M-15`)** | Kiểm toán & Kỷ luật | `IAuditLogService.LogAsync`, ghi `AccountModerationLogs` | Ghi nhận `CREATE_REVIEW`, `DELETE_OWN_REVIEW`, `MODERATE_REVIEW`, `CLAIM_COMPLAINT`, `RESOLVE_COMPLAINT`, và log cảnh cáo `WARN`. |
| **`M-11` $\rightarrow$ Notification (`M-09`)** | EventBus & SignalR | `IEventBus.PublishAsync(SystemNotificationDispatchedEvent)` | Gửi thông báo kết quả giải quyết khiếu nại `"COMPLAINT_RESOLVED"` cho cả nguyên đơn và bị đơn. |
| **`M-11` $\rightarrow$ Infra Storage** | Cloudflare R2 | `IFileStorageService.UploadRecyclerDocumentAsync(..., "complaint-evidences")` | Lưu trữ ảnh bằng chứng khiếu nại (tối đa 10 MB/tệp, tối đa 5 ảnh/phiếu). |

### 6.2. Tổng hợp Quy tắc Nghiệp vụ (`BR-*`) & Mã Thông điệp (`MSG-*`)

- **Business Rules (`BR-*`):**
  - `BR-RVW-01`: Chỉ chủ đơn (`UserId`) được đánh giá đơn `Completed` trong vòng 14 ngày; tối đa 1 đánh giá active trên mỗi đơn.
  - `BR-RVW-02`: Không chỉnh sửa số sao trực tiếp; tính `AverageRating` làm tròn 2 chữ số từ các review `Visible`/`Reported`.
  - `BR-RVW-03`: Chỉ tác giả được xóa đánh giá của mình; không thể tự báo cáo đánh giá bản thân; Staff `HANDLE_COMPLAINT` có quyền ẩn/khôi phục (`Hide`/`Restore`).
  - `BR-DSP-01`: Khiếu nại hai chiều (`User` hoặc `Recycler`) chỉ gửi được sau khi đơn `Completed` trong vòng 7 ngày; tối đa 1 phiếu `Open`/`Investigating` cho mỗi `HandoverRequest` (`uq_transaction_complaints_active_request`).
  - `BR-DSP-02`: Tối đa 5 URL ảnh bằng chứng HTTP/HTTPS mỗi phiếu khiếu nại.
  - `BR-DSP-04`: Biên bản giải trình phán quyết (`ResolutionNote`) bắt buộc 10–2000 ký tự; không giải quyết lại phiếu đã `Resolved`/`Dismissed`.
  - `BR-DSP-06`: Cô lập truy vấn khiếu nại cá nhân và tổng hợp Hồ sơ Trọng tài 360° kèm lịch sử chat bất biến.
  - `BR-GAM-03`, `BR-ADM-05`.
- **Message Codes (`MSG-*`):**
  - `MSG-RVW-01` (Tạo đánh giá thành công), `MSG-RVW-02` (Lỗi validate/trùng/quá hạn 14 ngày), `MSG-RVW-03` (Xóa hoặc kiểm duyệt đánh giá thành công / xung đột trạng thái đã xóa).
  - `MSG-DSP-01` (Gửi khiếu nại thành công), `MSG-DSP-02` (Phán quyết khiếu nại thành công), `MSG-DSP-03` (Đơn chưa `Completed` hoặc quá hạn 7 ngày), `MSG-DSP-04` (Đã tồn tại khiếu nại active / đã giải quyết trước đó).
  - `MSG-ADM-04`, `MSG-GEN-01`, `MSG-NOT-FOUND`.
