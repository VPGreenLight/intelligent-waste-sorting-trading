# TÀI LIỆU LUỒNG CODE MODULE M-13: PHẢN HỒI AI NHẬN DIỆN SAI, GÁN NHÃN & ĐÓNG GÓI DATASET HUẤN LUYỆN

**Mã Module:** `M-13` (`FE-15`: `U-04`, `S-01`, `S-02`, `S-03`)  
**Vai trò tham gia (RBAC):**
- `Authenticated` (`User`, `Citizen`, `Recycler`, `Staff`, `Admin`): `POST /api/v1/waste-scan/classify`, `GET /api/v1/waste-scan/history`, `POST /api/v1/waste-scan/feedback`, `GET /api/v1/waste-scan/feedback/me`.
- `Staff / Admin` có `[Authorize(Roles = "Staff,Admin")]` + `[HasPermission(StaffPermissions.ReviewAi)]` (`REVIEW_AI`): toàn bộ `StaffAiFeedbackController` (`S-01`, `S-02`).
- `Staff / Admin` có `[Authorize(Roles = "Staff,Admin")]` + `[HasPermission(StaffPermissions.CurateDataset)]` (`CURATE_DATASET`): toàn bộ `StaffDatasetCurationController` (`S-03`).

---

## 1. Bản đồ Thành phần Mã nguồn & Kiến trúc Class / Dependency Injection

### 1.1. Phân bổ tệp mã nguồn theo Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `WasteScanController` (phần ghi vết scan, lịch sử, gửi & xem feedback), `StaffAiFeedbackController` (`S-01`, `S-02`), `StaffDatasetCurationController` (`S-03`) | `Ecolink.Backend/Ecolink.WebApi/Controllers/WasteScanController.cs`, `StaffAiFeedbackController.cs`, `StaffDatasetCurationController.cs` |
| **`Ecolink.Application`** | `IAiFeedbackService`, `IAiDatasetCurationService`, `IAiVisionClient`, `IAuditLogService`, `IFileStorageService`, `IEventBus` | `Ecolink.Backend/Ecolink.Application/Interfaces/IAiCurationServices.cs`, `Ecolink.Application/Common/EventBusContracts.cs` |
| **`Ecolink.Application` (DTOs & Validators)** | `AiCurationDtos`, `WasteScanDtos` (`SubmitFeedbackDto`, `WasteScanHistoryFilterRequest`, `MyWasteScanHistoryItemDto`), `SubmitFeedbackDtoValidator`, `YoloBoundingBoxDtoValidator`, `ReviewAiFeedbackRequestValidator`, `AssignGroundTruthLabelRequestValidator`, `BatchAssignLabelsRequestValidator`, `CreateDatasetVersionRequestValidator` | `Ecolink.Backend/Ecolink.Application/Dtos/AiCurationDtos.cs`, `Dtos/WasteScanDtos.cs`, `Validators/AiCurationValidators.cs` |
| **`Ecolink.Infrastructure`** | `AiFeedbackService`, `AiDatasetCurationService`, `AiDatasetExportBuilder` (static), `AiCategoryNormalizer` (static), `AiVisionHttpClient`, `CloudflareR2StorageService`, `AuditLogService`, `TreeCareShared` (static) | `Ecolink.Backend/Ecolink.Infrastructure/Services/AiFeedbackService.cs`, `AiDatasetCurationService.cs`, `AiDatasetExportBuilder.cs`, `AiCategoryNormalizer.cs`, `AiVisionHttpClient.cs`, `CloudflareR2StorageService.cs`, `AuditLogService.cs`, `GamificationCommon.cs` |
| **`Ecolink.Domain`** | `AiScanHistory`, `AIFeedbackLog`, `AiDatasetItem`, `AiDatasetVersion`, `AiDatasetVersionItem`, `WasteCategory`, `FeedbackStatus`, `AiFeedbackReviewDecision`, `DatasetItemSourceType`, `DatasetItemStatus`, `DatasetSplitType`, `DatasetVersionStatus`, `StaffPermissions.ReviewAi`, `StaffPermissions.CurateDataset` | `Ecolink.Backend/Ecolink.Domain/Entities/AiCurationEntities.cs`, `GamificationAndFeedbackEntities.cs`, `Enums/DomainEnums.cs`, `Constants/StaffPermissions.cs` |
| **`Ecolink.AiService` (Python FastAPI)** | `submit_feedback` (`POST /api/v1/feedback`), `curate_dataset_version` (`POST /api/v1/datasets/curate`), `reload_ai_models` (`POST /api/v1/models/reload`) | `Ecolink.AiService/app.py` |

### 1.2. Kiến trúc Dependency Injection & Quan hệ phụ thuộc Class

Tất cả các service nghiệp vụ của `M-13` được đăng ký `Scoped` trong `Ecolink.Infrastructure.DependencyInjection.AddInfrastructureServices`:
- `AddScoped<IAiFeedbackService, AiFeedbackService>()`
- `AddScoped<IAiDatasetCurationService, AiDatasetCurationService>()`
- `AddHttpClient<IAiVisionClient, AiVisionHttpClient>()`
- `AddHttpClient<IFileStorageService, CloudflareR2StorageService>()`
- `AddScoped<IAuditLogService, AuditLogService>()`
- `AddSingleton<IEventBus>(sp => sp.GetRequiredService<InMemoryChannelEventBus>())`
- Các FluentValidation validator được tự động đăng ký qua `AddValidatorsFromAssembly(...)` trong `Ecolink.Application.DependencyInjection.AddApplicationServices`.

```mermaid
flowchart LR
    subgraph WebApi["Ecolink.WebApi (Controllers)"]
        WSC["WasteScanController"]
        SAFC["StaffAiFeedbackController"]
        SDCC["StaffDatasetCurationController"]
    end

    subgraph App["Ecolink.Application (Contracts & Validators)"]
        IAFS["IAiFeedbackService"]
        IADCS["IAiDatasetCurationService"]
        IAVC["IAiVisionClient"]
        VAL["FluentValidation Validators (6 classes)"]
    end

    subgraph Infra["Ecolink.Infrastructure (Services & Helpers)"]
        AFS["AiFeedbackService"]
        ADCS["AiDatasetCurationService"]
        AVHC["AiVisionHttpClient"]
        AEB["AiDatasetExportBuilder (static)"]
        ACN["AiCategoryNormalizer (static)"]
        TCS["TreeCareShared (static)"]
        R2["CloudflareR2StorageService"]
        ALS["AuditLogService"]
        EB["InMemoryChannelEventBus"]
        DB["ApplicationDbContext (PostgreSQL)"]
    end

    subgraph Ext["External / AI"]
        FASTAPI["Ecolink.AiService (FastAPI)"]
    end

    WSC --> IAFS
    WSC --> IAVC
    WSC --> VAL
    SAFC --> IAFS
    SAFC --> IADCS
    SAFC --> VAL
    SDCC --> IADCS
    SDCC --> VAL

    IAFS -.-> AFS
    IADCS -.-> ADCS
    IAVC -.-> AVHC

    AFS --> DB
    AFS --> IAVC
    AFS --> R2
    AFS --> ALS
    AFS --> EB
    AFS --> ACN
    AFS --> TCS

    ADCS --> DB
    ADCS --> IAVC
    ADCS --> ALS
    ADCS --> AEB
    ADCS --> ACN

    AVHC --> FASTAPI
```

### 1.3. Chi tiết Constructor Parameters từng lớp

| Lớp | Constructor Parameters (theo thứ tự khai báo) | Trách nhiệm chính |
| :--- | :--- | :--- |
| **`WasteScanController`** | `IAiVisionClient aiClient`, `IWasteRuleEngineService ruleEngine`, `ILogger<WasteScanController> logger`, `IAiFeedbackService? feedbackService = null`, `ICurrentUserService? currentUserService = null`, `IValidator<SubmitFeedbackDto>? feedbackValidator = null`, `IValidator<UpsertSortingRuleRequest>? upsertRuleValidator = null` | Tiếp nhận quét ảnh rác, gọi `RecordScanHistoryAsync`, xem lịch sử quét `/history`, nhận báo sai `/feedback` và lịch sử báo cáo `/feedback/me`. |
| **`StaffAiFeedbackController`** | `IAiFeedbackService feedbackService`, `IAiDatasetCurationService curationService`, `ICurrentUserService currentUserService`, `IValidator<ReviewAiFeedbackRequest> reviewValidator`, `IValidator<AssignGroundTruthLabelRequest> assignValidator`, `IValidator<BatchAssignLabelsRequest> batchAssignValidator` | Cổng Staff `REVIEW_AI`: quản lý hàng đợi phản hồi sai (`S-01`) và hàng đợi gán nhãn Ground-Truth / YOLO Bounding Box (`S-02`). |
| **`StaffDatasetCurationController`** | `IAiDatasetCurationService curationService`, `ICurrentUserService currentUserService`, `IValidator<CreateDatasetVersionRequest> createVersionValidator` | Cổng Staff `CURATE_DATASET`: dashboard cân bằng lớp, đóng gói Dataset Version `70/20/10` chống data leakage và xuất ZIP (`S-03`). |
| **`AiFeedbackService`** | `ApplicationDbContext db`, `IAiVisionClient aiVisionClient`, `IFileStorageService fileStorageService`, `IAuditLogService auditLogService`, `ILogger<AiFeedbackService> logger`, `IWasteRuleEngineService? ruleEngine = null`, `IEventBus? eventBus = null` | Tính SHA-256, upload R2, lưu `AiScanHistory`, tự động đưa mẫu OOD vào `AiDatasetItems`, chống báo trùng `AIFeedbackLog`, thẩm định `ReviewFeedbackAsync` (`ApproveAndLabel`, `ApproveToQueue`, `Reject`), ghi `AuditLog`, phát `SystemNotificationDispatchedEvent`. |
| **`AiDatasetCurationService`** | `ApplicationDbContext db`, `IAiVisionClient aiVisionClient`, `IAuditLogService auditLogService`, `ILogger<AiDatasetCurationService> logger` | Truy vấn hàng đợi gán nhãn, gán nhãn đơn lẻ/hàng loạt theo transaction, tính chỉ số mất cân bằng lớp (`MaxHealthyImbalanceRatio = 2.50m`), chạy thuật toán **Sticky Stratified Split 70/20/10**, đồng bộ FastAPI, xuất ZIP qua `AiDatasetExportBuilder`. |
| **`AiVisionHttpClient`** | `HttpClient httpClient`, `IConfiguration configuration`, `ILogger<AiVisionHttpClient> logger` | Giao tiếp HTTP REST với Python FastAPI `AiService:BaseUrl` (`/api/v1/feedback`, `/api/v1/datasets/curate`, `/api/v1/models/reload`). |

---

## 2. Bảng Ánh xạ Toàn bộ API Endpoints ↔ Controller ↔ Service ↔ Kết quả Trả về

| STT | HTTP & Route | RBAC / Attribute | Hàm Controller (`Ecolink.WebApi`) | Hàm Interface & Service (`Application` / `Infrastructure`) | HTTP Status & `ApiResponse<T>` / `MessageCode` |
| :---: | :--- | :--- | :--- | :--- | :--- |
| 021 (liên quan) | `POST /api/v1/waste-scan/classify` | `[Authorize]` | `WasteScanController.ClassifyImage(IFormFile? file, string? model, CancellationToken ct)` | `IAiFeedbackService.RecordScanHistoryAsync(...)` $\rightarrow$ `AiFeedbackService.RecordScanHistoryAsync` | `200 OK`: `ApiResponse<WasteScanResponseDto>` (`MSG-CLS-01` hoặc `MSG-CLS-02`) |
| 026 | `GET /api/v1/waste-scan/history` | `[Authorize]` | `WasteScanController.GetMyScanHistory([FromQuery] WasteScanHistoryFilterRequest filter, CancellationToken ct)` | `IAiFeedbackService.GetMyScanHistoryAsync(Guid userId, WasteScanHistoryFilterRequest filter, CancellationToken ct)` $\rightarrow$ `AiFeedbackService` | `200 OK`: `ApiResponse<PagedResult<MyWasteScanHistoryItemDto>>` (`MSG-CLS-HISTORY-OK`) / `503` (`MSG-SYS-503`) |
| 024 | `POST /api/v1/waste-scan/feedback` | `[Authorize]` | `WasteScanController.SubmitFeedback([FromBody] SubmitFeedbackDto feedback, CancellationToken ct)` | `IAiFeedbackService.SubmitFeedbackAsync(Guid? userId, SubmitFeedbackDto request, CancellationToken ct)` $\rightarrow$ `AiFeedbackService` | `200 OK`: `ApiResponse<SubmitAiFeedbackResponseDto>` (`MSG-CLS-06`); `400` (`MSG-GEN-01`); `409` (`MSG-CLS-06`) |
| 130 | `GET /api/v1/waste-scan/feedback/me` | `[Authorize]` | `WasteScanController.GetMyFeedbackReports(string? status, int pageNumber, int pageSize, CancellationToken ct)` | `IAiFeedbackService.GetMyFeedbackReportsAsync(Guid userId, string? status, int pageNumber, int pageSize, CancellationToken ct)` $\rightarrow$ `AiFeedbackService` | `200 OK`: `ApiResponse<PagedResult<MyAiFeedbackReportDto>>` (`MSG-GEN-01`) / `503` (`MSG-SYS-503`) |
| 131 | `GET /api/v1/staff/ai-feedback` | `[Authorize(Roles = "Staff,Admin")]` + `[HasPermission("REVIEW_AI")]` | `StaffAiFeedbackController.GetFeedbackQueue([FromQuery] StaffAiFeedbackFilterRequest filter, CancellationToken ct)` | `IAiFeedbackService.GetStaffFeedbackQueueAsync(StaffAiFeedbackFilterRequest filter, CancellationToken ct)` $\rightarrow$ `AiFeedbackService` | `200 OK`: `ApiResponse<StaffAiFeedbackQueueDto>` (`MSG-GEN-01`) |
| 132 | `GET /api/v1/staff/ai-feedback/{reportId:guid}` | `[HasPermission("REVIEW_AI")]` | `StaffAiFeedbackController.GetFeedbackDetail(Guid reportId, CancellationToken ct)` | `IAiFeedbackService.GetStaffFeedbackDetailAsync(Guid reportId, CancellationToken ct)` $\rightarrow$ `AiFeedbackService` | `200 OK`: `ApiResponse<StaffAiFeedbackDetailDto>` (`MSG-GEN-01`); `404` (`MSG-NOT-FOUND`) |
| 133 | `PATCH /api/v1/staff/ai-feedback/{reportId:guid}/review` | `[HasPermission("REVIEW_AI")]` | `StaffAiFeedbackController.ReviewFeedback(Guid reportId, [FromBody] ReviewAiFeedbackRequest request, CancellationToken ct)` | `IAiFeedbackService.ReviewFeedbackAsync(Guid staffId, Guid reportId, ReviewAiFeedbackRequest request, CancellationToken ct)` $\rightarrow$ `AiFeedbackService` | `200 OK`: `ApiResponse<StaffAiFeedbackDetailDto>` (`MSG-CLS-07`); `400` (`MSG-GEN-01`); `409` (`MSG-CLS-07`) |
| 134 | `GET /api/v1/staff/ai-labeling/queue` | `[HasPermission("REVIEW_AI")]` | `StaffAiFeedbackController.GetLabelingQueue([FromQuery] AiLabelingQueueFilterRequest filter, CancellationToken ct)` | `IAiDatasetCurationService.GetLabelingQueueAsync(AiLabelingQueueFilterRequest filter, CancellationToken ct)` $\rightarrow$ `AiDatasetCurationService` | `200 OK`: `ApiResponse<PagedResult<AiDatasetItemDto>>` (`MSG-GEN-01`) |
| 135 | `PUT /api/v1/staff/ai-labeling/{itemId:guid}` | `[HasPermission("REVIEW_AI")]` | `StaffAiFeedbackController.AssignGroundTruthLabel(Guid itemId, [FromBody] AssignGroundTruthLabelRequest request, CancellationToken ct)` | `IAiDatasetCurationService.AssignGroundTruthLabelAsync(Guid staffId, Guid itemId, AssignGroundTruthLabelRequest request, CancellationToken ct)` $\rightarrow$ `AiDatasetCurationService` | `200 OK`: `ApiResponse<AiDatasetItemDto>` (`MSG-CLS-07`); `400` (`MSG-GEN-01`); `404` (`MSG-NOT-FOUND`) |
| 136 | `POST /api/v1/staff/ai-labeling/batch-assign` | `[HasPermission("REVIEW_AI")]` | `StaffAiFeedbackController.BatchAssignLabels([FromBody] BatchAssignLabelsRequest request, CancellationToken ct)` | `IAiDatasetCurationService.BatchAssignLabelsAsync(Guid staffId, BatchAssignLabelsRequest request, CancellationToken ct)` $\rightarrow$ `AiDatasetCurationService` | `200 OK`: `ApiResponse<BatchAssignLabelsResultDto>` (`MSG-CLS-07`); `400` (`MSG-GEN-01`); `404` (`MSG-NOT-FOUND`) |
| 137 | `GET /api/v1/staff/ai-datasets` | `[Authorize(Roles = "Staff,Admin")]` + `[HasPermission("CURATE_DATASET")]` | `StaffDatasetCurationController.GetDatasetDashboard(CancellationToken ct)` | `IAiDatasetCurationService.GetDatasetOverviewAsync(CancellationToken ct)` $\rightarrow$ `AiDatasetCurationService` | `200 OK`: `ApiResponse<AiDatasetDashboardDto>` (`MSG-GEN-01`) |
| 138 | `POST /api/v1/staff/ai-datasets/versions` | `[HasPermission("CURATE_DATASET")]` | `StaffDatasetCurationController.CreateDatasetVersion([FromBody] CreateDatasetVersionRequest request, CancellationToken ct)` | `IAiDatasetCurationService.CreateDatasetVersionAsync(Guid staffId, CreateDatasetVersionRequest request, CancellationToken ct)` $\rightarrow$ `AiDatasetCurationService` | `201 Created`: `ApiResponse<AiDatasetVersionDto>` (`MSG-CLS-08`); `400` (`MSG-GEN-01`); `409` (`MSG-GEN-01`) |
| 139 | `GET /api/v1/staff/ai-datasets/versions/{versionId:guid}/export` | `[HasPermission("CURATE_DATASET")]` | `StaffDatasetCurationController.ExportDatasetVersion(Guid versionId, [FromQuery] string format = "yolo", CancellationToken ct)` | `IAiDatasetCurationService.ExportDatasetVersionAsync(Guid staffId, Guid versionId, string format, CancellationToken ct)` $\rightarrow$ `AiDatasetCurationService` | `200 OK`: `FileContentResult` (`application/zip`), Headers: `X-EcoLink-Message-Code: MSG-ADM-02`, `X-EcoLink-Sample-Count`; `404` (`MSG-NOT-FOUND`) |

---

## 3. Cấu trúc Dữ liệu: Request DTOs, FluentValidation, Domain Entities & Response DTOs

### 3.1. Request DTOs & Luật FluentValidation

1. **`SubmitFeedbackDto`** (`SubmitFeedbackDtoValidator`):
   - `Guid? ScanId`, `string ImageUrl`, `string PredictedLabel`, `double ConfidenceScore`, `string UserReportedLabel`, `string? Note`
   - Rules:
     - `UserReportedLabel`: `NotEmpty()`, `MaximumLength(50)`
     - `ConfidenceScore`: `InclusiveBetween(0d, 1d)` khi `ConfidenceScore != 0d`
     - `Note`: `MaximumLength(500)` khi không rỗng
2. **`YoloBoundingBoxDto`** (`YoloBoundingBoxDtoValidator`):
   - `string CategoryCode`, `double XCenter`, `double YCenter`, `double Width`, `double Height`
   - Rules: `CategoryCode` (`NotEmpty`, `MaximumLength(50)`), `XCenter` & `YCenter` (`InclusiveBetween(0d, 1d)`), `Width` & `Height` (`GreaterThan(0d)` và `LessThanOrEqualTo(1d)`).
3. **`ReviewAiFeedbackRequest`** (`ReviewAiFeedbackRequestValidator`):
   - `string Decision = "ApproveAndLabel"`, `string? VerifiedLabel`, `string? ReviewNote`, `List<YoloBoundingBoxDto>? YoloAnnotations`
   - Rules:
     - `Decision`: `NotEmpty()`, phải parse được sang `AiFeedbackReviewDecision` (`ApproveAndLabel | ApproveToQueue | Reject`).
     - `VerifiedLabel`: `NotEmpty()` khi `Decision == "ApproveAndLabel"`.
     - `ReviewNote`: bắt buộc `!string.IsNullOrWhiteSpace(n) && n.Trim().Length >= 5` khi `Decision == "Reject"` (`BR-CLS-06`).
     - `YoloAnnotations`: áp dụng `YoloBoundingBoxDtoValidator` cho từng phần tử khi danh sách khác rỗng.
4. **`AssignGroundTruthLabelRequest`** (`AssignGroundTruthLabelRequestValidator`):
   - `string? GroundTruthLabel`, `bool ExcludeFromDataset`, `string? QualityNote`, `List<YoloBoundingBoxDto>? YoloAnnotations`
   - Rules: `GroundTruthLabel` `NotEmpty()` khi `!ExcludeFromDataset`; `QualityNote` `MaximumLength(500)`; `YoloAnnotations` dùng `YoloBoundingBoxDtoValidator`.
5. **`BatchAssignLabelsRequest`** (`BatchAssignLabelsRequestValidator`):
   - `List<Guid> ItemIds`, `string GroundTruthLabel`, `string? QualityNote`
   - Rules: `ItemIds` (`CascadeMode.Stop`, `NotNull`, số phần tử `>= 1 && <= 200`); `GroundTruthLabel` `NotEmpty()`.
6. **`CreateDatasetVersionRequest`** (`CreateDatasetVersionRequestValidator`):
   - `string VersionCode`, `string VersionName`, `string? Description`, `int TrainRatio = 70`, `int ValRatio = 20`, `int TestRatio = 10`, `bool SyncToAiService = true`
   - Rules:
     - `VersionCode`: `NotEmpty()`, khớp Regex `^v\d+\.\d+\.\d+$` (Semantic Versioning, VD: `v1.0.0`).
     - `VersionName`: `NotEmpty()`, `MaximumLength(150)`.
     - `TrainRatio > 0`, `ValRatio >= 0`, `TestRatio >= 0`, và `TrainRatio + ValRatio + TestRatio == 100`.
7. **Filter Requests:** `WasteScanHistoryFilterRequest` (`CategoryCode`, `FromDate`, `ToDate`, `PageNumber=1`, `PageSize=20`), `StaffAiFeedbackFilterRequest` (`Status`, `PredictedLabel`, `UserReportedLabel`, `MaxConfidence`, `Search`, `PageNumber=1`, `PageSize=20`), `AiLabelingQueueFilterRequest` (`Status`, `SourceType`, `GroundTruthLabel`, `PredictedLabel`, `UnlabeledOnly`, `PageNumber=1`, `PageSize=20`).

### 3.2. Domain Entities & Bảng PostgreSQL trong `ApplicationDbContext`

| Entity & `DbSet<T>` | Bảng PostgreSQL | Thuộc tính trọng yếu & Ràng buộc DB |
| :--- | :--- | :--- |
| **`AiScanHistory`** (`AiScanHistories`) | `ai_scan_histories` | `Id`, `UserId` (nullable FK `Users`), `ImageUrl`, `ImageStorageKey`, `ImageSha256` (`varchar(64)`), `ImageWidth`, `ImageHeight`, `ModelUsed`, `PredictedLabel`, `ConfidenceScore`, `IsOutOfDistribution`, `DetectedObjectsJson` (`jsonb`), `ScanStatus` (`"Completed"` \| `"LowConfidence"`). Index: `idx_ai_scan_histories_user`, `idx_ai_scan_histories_sha256`, `idx_ai_scan_histories_ood`. Soft-delete query filter `!IsDeleted`. |
| **`AIFeedbackLog`** (`AIFeedbackLogs`) | `AIFeedbackLogs` | `Id`, `UserId`, `ScanId` (nullable FK `AiScanHistories`), `ImageUrl`, `ImageSha256`, `ModelUsed`, `DetectedObjectsSnapshot`, `PredictedLabel`, `ConfidenceScore`, `UserReportedLabel`, `AdminVerifiedLabel`, `Status` (`FeedbackStatus`: `Pending=1`, `Verified=2`, `Rejected=3`), `Note`, `ReviewDecision` (`AiFeedbackReviewDecision`: `ApproveAndLabel=1`, `ApproveToQueue=2`, `Reject=3`), `ReviewedByStaffId`, `ReviewedAt`, `ReviewNote`, `DatasetItemId`. |
| **`AiDatasetItem`** (`AiDatasetItems`) | `ai_dataset_items` | `Id`, `SourceType` (`DatasetItemSourceType`: `UserFeedback=1`, `LowConfidenceAuto=2`, `StaffUpload=3`, `BenchmarkSeed=4`), `SourceScanId`, `SourceFeedbackId`, `ImageUrl`, `ImageSha256` (Unique `uq_ai_dataset_items_sha256`), `ImageWidth`, `ImageHeight`, `PredictedLabel`, `PredictedConfidence`, `GroundTruthCategoryId`, `GroundTruthLabel`, `YoloAnnotationsJson` (`jsonb`), `Status` (`DatasetItemStatus`: `Unlabeled=1`, `VerifiedLabeled=2`, `Excluded=3`), `StickySplit` (`DatasetSplitType?`: `Train=1`, `Validation=2`, `Test=3`), `LabeledByStaffId`, `LabeledAt`, `QualityNote`. RowVersion `xmin`. Check constraint `chk_ai_dataset_items_verified_label`. |
| **`AiDatasetVersion`** (`AiDatasetVersions`) | `ai_dataset_versions` | `Id`, `VersionCode` (Unique `uq_ai_dataset_versions_code`), `VersionName`, `Description`, `TrainRatio`, `ValRatio`, `TestRatio`, `TotalSamples`, `TrainCount`, `ValCount`, `TestCount`, `ClassDistributionJson` (`jsonb`), `ImbalanceRatio` (`numeric(6,2)`), `IsBalanced`, `Status` (`DatasetVersionStatus`: `Published=1`, `SyncedToAi=2`, `Archived=3`), `SyncedToAiAt`, `CreatedByStaffId`. Check constraint `chk_ai_dataset_versions_ratios`. |
| **`AiDatasetVersionItem`** (`AiDatasetVersionItems`) | `ai_dataset_version_items` | `Id`, `VersionId` (Cascade delete), `DatasetItemId` (Restrict), `AssignedSplit`, `CategoryCodeSnapshot`, `YoloAnnotationsSnapshot` (`jsonb`). Unique index `uq_ai_dataset_version_items_pair`. |

### 3.3. Response DTOs

- **`SubmitAiFeedbackResponseDto`**: `ReportId`, `ScanId`, `Status` (`"Pending"`), `NormalizedLabel`, `SyncedToAi`.
- **`MyAiFeedbackReportDto`**: `Id`, `ScanId`, `ImageUrl`, `ModelUsed`, `PredictedLabel`, `ConfidenceScore`, `UserReportedLabel`, `AdminVerifiedLabel`, `Status` (`"Pending"` / `"Reviewed"` / `"Rejected"`), `ReviewDecision`, `Note`, `ReviewNote`, `CreatedAt`, `ReviewedAt`.
- **`StaffAiFeedbackQueueDto`**: `Items` (`IReadOnlyList<StaffAiFeedbackSummaryDto>`), `PageNumber`, `PageSize`, `TotalRecords`, `TotalPages`, `PendingCount`, `ReviewedCount`, `RejectedCount`.
- **`StaffAiFeedbackDetailDto`**: đầy đủ metadata ảnh (`ImageSha256`, `ImageWidth`, `ImageHeight`), thông tin người báo cáo (`ReporterName`, `ReporterRole`), `ReviewedByStaffName`, `DatasetItemId`, `DatasetItemStatus`, `DetectedObjectsSnapshot` (`IReadOnlyList<DetectedWasteObjectDto>`), `ExistingYoloAnnotations` (`IReadOnlyList<YoloBoundingBoxDto>`).
- **`AiDatasetItemDto`**, **`BatchAssignLabelsResultDto`**, **`AiDatasetDashboardDto`** (`Summary` + `ByCategory` + `Versions`), **`AiDatasetVersionDto`**, **`DatasetArchiveExportResult`**.

---

## 4. Sơ đồ Tuần tự Luồng Dữ liệu (End-to-End Sequence Diagram)

```mermaid
sequenceDiagram
    autonumber
    actor User
    actor Staff
    participant WSC as WasteScanController
    participant FbCtrl as StaffAiFeedbackController
    participant DsCtrl as StaffDatasetCurationController
    participant FbSvc as AiFeedbackService
    participant DsSvc as AiDatasetCurationService
    participant R2 as CloudflareR2StorageService
    participant Audit as AuditLogService
    participant Bus as IEventBus
    participant AI as AiVisionHttpClient / FastAPI
    participant DB as ApplicationDbContext

    User->>WSC: POST /api/v1/waste-scan/classify (file)
    WSC->>AI: ClassifyWasteImageAsync(aiStream, fileName, model)
    AI-->>WSC: AiScanResultDto
    WSC->>FbSvc: RecordScanHistoryAsync(imageBytes, fileName, contentType, callerId, aiResult)
    FbSvc->>FbSvc: AiCategoryNormalizer.ComputeSha256Hex(imageBytes)
    FbSvc->>R2: UploadRecyclerDocumentAsync(..., "ai-scans/yyyy/MM")
    FbSvc->>DB: Add AiScanHistory & SaveChangesAsync()
    alt isOod == true (BR-CLS-03)
        FbSvc->>DB: Add AiDatasetItem(LowConfidenceAuto, Unlabeled) nếu chưa trùng ImageSha256
    else userId != null && !isOod && label != "unknown"
        FbSvc->>DB: TreeCareShared.TryAwardDailyScanFertilizerAsync(+1 túi phân)
    end
    WSC-->>User: HTTP 200 ApiResponse(WasteScanResponseDto)

    User->>WSC: POST /api/v1/waste-scan/feedback (SubmitFeedbackDto)
    WSC->>FbSvc: SubmitFeedbackAsync(userId, feedback)
    FbSvc->>DB: ResolveActiveWasteCategoryAsync + Kiểm tra trùng ScanId
    FbSvc->>DB: Add AIFeedbackLog(Pending) & SaveChangesAsync()
    FbSvc->>AI: SubmitFeedbackAsync (best-effort POST /api/v1/feedback)
    WSC-->>User: HTTP 200 ApiResponse(SubmitAiFeedbackResponseDto, "MSG-CLS-06")

    Staff->>FbCtrl: PATCH /api/v1/staff/ai-feedback/{reportId}/review
    FbCtrl->>FbSvc: ReviewFeedbackAsync(staffId, reportId, request)
    FbSvc->>DB: Upsert/Exclude AiDatasetItem + Cập nhật AIFeedbackLog + SaveChangesAsync()
    FbSvc->>Audit: LogAsync("REVIEW_AI_FEEDBACK", "AIFeedbackLog", ...)
    FbSvc-)Bus: PublishAsync(SystemNotificationDispatchedEvent, "AI_FEEDBACK_REVIEWED")
    FbCtrl-->>Staff: HTTP 200 ApiResponse(StaffAiFeedbackDetailDto, "MSG-CLS-07")

    Staff->>DsCtrl: POST /api/v1/staff/ai-datasets/versions (CreateDatasetVersionRequest)
    DsCtrl->>DsSvc: CreateDatasetVersionAsync(staffId, request)
    DsSvc->>DB: BeginTransactionAsync() + ComputeStickyStratifiedSplits(70/20/10)
    DsSvc->>DB: Lưu AiDatasetVersion, khóa StickySplit, lưu AiDatasetVersionItems + CommitAsync()
    opt SyncToAiService == true
        DsSvc->>AI: CurateDatasetAsync (POST /api/v1/datasets/curate)
        AI-->>DsSvc: CurateDatasetSyncResponseDto (LeakageDetected=false)
        DsSvc->>DB: Cập nhật Status=SyncedToAi, SyncedToAiAt
    end
    DsSvc->>Audit: LogAsync("CREATE_AI_DATASET_VERSION", ...)
    DsCtrl-->>Staff: HTTP 201 ApiResponse(AiDatasetVersionDto, "MSG-CLS-08")

    Staff->>DsCtrl: GET /api/v1/staff/ai-datasets/versions/{versionId}/export?format=yolo
    DsCtrl->>DsSvc: ExportDatasetVersionAsync(staffId, versionId, "yolo")
    DsSvc->>DsSvc: AiDatasetExportBuilder.BuildZipAsync(version, versionItems, format)
    DsSvc->>Audit: LogAsync("EXPORT_AI_DATASET_VERSION", ...)
    DsCtrl-->>Staff: File .zip (X-EcoLink-Message-Code: MSG-ADM-02)
```

---

## 5. Luồng Dữ liệu, Gọi Hàm & Trả Kết quả Chi tiết theo Từng Chức năng

### 5.1. Ghi vết phiên quét AI & Thu thập mẫu OOD tự động (`RecordScanHistoryAsync`)
1. **Đầu vào:** Tại `WasteScanController.ClassifyImage`, sau khi nhận `AiScanResultDto` thành công từ `_aiClient.ClassifyWasteImageAsync(...)`, Controller trích xuất `callerId` từ `TryResolveCurrentUserId()` (`ICurrentUserService.UserId` hoặc claim `NameIdentifier`/`sub`) và gọi `_feedbackService.RecordScanHistoryAsync(imageBytes, file.FileName, file.ContentType, callerId, aiResult, ct)`.
2. **Xử lý bên trong `AiFeedbackService.RecordScanHistoryAsync`:**
   - Tính mã băm `sha256 = AiCategoryNormalizer.ComputeSha256Hex(imageBytes)` và phần mở rộng `ext = AiCategoryNormalizer.SanitizeFileExtension(fileName)`.
   - Gọi `_fileStorageService.UploadRecyclerDocumentAsync` lên thư mục `ai-scans/{yyyy/MM}` của Cloudflare R2 (nếu lỗi R2 thì catch warning và dùng URI fallback `local://{folderPrefix}/{sha256[..16]}{ext}`).
   - Chuẩn hóa nhãn dự đoán qua `AiCategoryNormalizer.NormalizeCode(predictedRaw)` (trừ `"unknown"`).
   - Xác định `isOod = aiResult.IsOutOfDistribution || confidence < aiResult.ConfidenceThreshold`.
   - Khởi tạo entity `AiScanHistory` (`ScanStatus = isOod ? "LowConfidence" : "Completed"`), thêm vào `_db.AiScanHistories` và gọi `SaveChangesAsync(ct)`.
   - **Liên thông Gamification (`M-10`):** Nếu `userId.HasValue && !isOod && scan.PredictedLabel != "unknown"`, gọi `TreeCareShared.TryAwardDailyScanFertilizerAsync(_db, userId.Value, ct)` để thưởng `+1` túi phân bón Cây Ảo (tối đa 1 lần/ngày cho tài khoản Citizen).
   - **Active Learning (`BR-CLS-03`):** Nếu `isOod == true`, kiểm tra `_db.AiDatasetItems.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.ImageSha256 == sha256, ct)`. Nếu chưa tồn tại, tạo `AiDatasetItem` với `SourceType = DatasetItemSourceType.LowConfidenceAuto`, `Status = DatasetItemStatus.Unlabeled`, `CreatedBy = "ActiveLearningAuto"` và lưu DB.
3. **Đầu ra:** Trả về tuple `(Guid ScanId, string ImageUrl)` để `WasteScanController` gắn vào `WasteScanResponseDto`.

### 5.2. Người dân báo cáo AI nhận diện sai & Theo dõi lịch sử (`SubmitFeedbackAsync`, `GetMyFeedbackReportsAsync`, `GetMyScanHistoryAsync`)
1. **Đầu vào & Validation:**
   - `WasteScanController.SubmitFeedback` kiểm tra `UserReportedLabel` khác rỗng và chạy `_feedbackValidator.ValidateAsync(feedback, ct)`. Nếu fail trả về `400 BadRequest` (`MSG-GEN-01`).
   - Controller gọi `_feedbackService.SubmitFeedbackAsync(TryResolveCurrentUserId(), feedback, ct)`.
2. **Xử lý bên trong `AiFeedbackService.SubmitFeedbackAsync`:**
   - Gọi helper `ResolveActiveWasteCategoryAsync(request.UserReportedLabel, ct)`: đảm bảo danh mục mặc định đã seed qua `AiCategoryNormalizer.EnsureDefaultCategoriesIfEmptyAsync(_db, ct)`, chuẩn hóa mã danh mục, truy vấn `_db.WasteCategories.AsNoTracking()`. Nếu không tồn tại hoặc `Status != "Active"` $\rightarrow$ ném `BusinessRuleException("BR-CLS-02", "MSG-GEN-01", ...)`.
   - Nếu `request.ScanId.HasValue`:
     - Kiểm tra trùng trên `_db.AIFeedbackLogs.AsNoTracking().AnyAsync(f => f.ScanId == request.ScanId.Value, ct)`. Nếu đã tồn tại $\rightarrow$ ném `ConflictException("BR-CLS-05", "MSG-CLS-06", ...)`.
     - Đọc `_db.AiScanHistories.AsNoTracking().FirstOrDefaultAsync(s => s.Id == request.ScanId.Value, ct)`. Nếu `null` $\rightarrow$ ném `NotFoundException(...)`.
   - Tạo `AIFeedbackLog` (`Status = FeedbackStatus.Pending`, giữ snapshot `ImageSha256`, `ModelUsed`, `DetectedObjectsSnapshot` từ `AiScanHistory`), lưu DB.
   - Đồng bộ **best-effort** sang Python FastAPI bằng `_aiVisionClient.SubmitFeedbackAsync(...)` (`POST /api/v1/feedback`). Nếu FastAPI offline, chỉ log warning và trả `SyncedToAi = false` (bản ghi PostgreSQL vẫn an toàn).
3. **Truy vấn lịch sử (`GetMyFeedbackReportsAsync`, `GetMyScanHistoryAsync`):**
   - Cô lập chặt theo `userId` (`BR-CLS-08`). Riêng `GetMyScanHistoryAsync` gọi thêm `_ruleEngine?.GetSortingGuideAsync(s.PredictedLabel, ct)` có cache cục bộ theo nhãn để đính kèm `WasteSortingGuideDto` mới nhất cho từng lịch sử quét.
4. **Đầu ra & JSON mẫu (`POST /api/v1/waste-scan/feedback`):**
```json
{
  "success": true,
  "messageCode": "MSG-CLS-06",
  "message": "Cảm ơn bạn đã phản hồi! Dữ liệu đã được chuyển tới Nhân viên vận hành để kiểm chứng và cải thiện mô hình AI.",
  "data": {
    "reportId": "d5b1f074-3a9f-4e43-8a2b-77e892a90b10",
    "scanId": "8f2c12c0-74be-497f-9359-2cc4582192b1",
    "status": "Pending",
    "normalizedLabel": "plastic",
    "syncedToAi": true
  },
  "timestamp": "2026-11-30T10:00:00Z"
}
```

### 5.3. Staff thẩm định phản hồi báo sai (`GetStaffFeedbackQueueAsync`, `GetStaffFeedbackDetailAsync`, `ReviewFeedbackAsync`)
1. **Phân quyền & Đầu vào:**
   - `StaffAiFeedbackController` khóa bởi `[Authorize(Roles = "Staff,Admin")]` và `[HasPermission(StaffPermissions.ReviewAi)]`.
   - `ReviewFeedback` validate `ReviewAiFeedbackRequest` qua `ReviewAiFeedbackRequestValidator` (nếu invalid trả `400 BadRequest` với `MSG-GEN-01`).
2. **Xử lý trong `AiFeedbackService.ReviewFeedbackAsync`:**
   - Tải `AIFeedbackLog` kèm `.Include(f => f.Scan)`. Không thấy $\rightarrow$ `NotFoundException`.
   - Nếu `log.Status != FeedbackStatus.Pending` $\rightarrow$ ném `ConflictException("BR-CLS-06", "MSG-CLS-07", ...)`.
   - Tính `itemSha` ưu tiên `log.ImageSha256`, fallback `ComputeSha256Hex($"feedback:{log.Id}")`.
   - Rẽ 3 nhánh theo `AiFeedbackReviewDecision`:
     - **`Reject`:** Kiểm tra `cleanNote.Length >= 5` (`BR-CLS-06`), đặt `log.Status = FeedbackStatus.Rejected`. Tìm `AiDatasetItem` cùng `ImageSha256` có `StickySplit == null` (thường do OOD tự thu thập), nếu chưa `VerifiedLabeled` thì chuyển thành `DatasetItemStatus.Excluded` để không bị đưa vào tập train.
     - **`ApproveToQueue`:** Gọi helper `UpsertDatasetItemForFeedbackAsync` (khôi phục nếu từng bị soft-delete, hoặc tạo mới `AiDatasetItem` trạng thái `Unlabeled`, `SourceType = UserFeedback`), đặt `log.Status = FeedbackStatus.Verified`, gắn `log.DatasetItemId`.
     - **`ApproveAndLabel`:** Kiểm tra `VerifiedLabel` qua `ResolveActiveWasteCategoryAsync`, chuẩn hóa `YoloAnnotations` qua `NormalizeAndValidateYoloBoxesAsync` (làm tròn 6 chữ số thập phân), upsert `AiDatasetItem` và gán luôn `GroundTruthCategoryId`, `GroundTruthLabel`, `Status = VerifiedLabeled`, `YoloAnnotationsJson`, `LabeledByStaffId`, `LabeledAt`. Đặt `log.Status = FeedbackStatus.Verified`, `log.AdminVerifiedLabel = category.Code`.
   - Gọi `_db.SaveChangesAsync(ct)`.
   - Ghi AuditLog bất biến qua `_auditLogService.LogAsync(action: "REVIEW_AI_FEEDBACK", entityType: "AIFeedbackLog", ...)`.
   - Nếu `log.UserId` hợp lệ, publish `SystemNotificationDispatchedEvent` với `NotificationType = "AI_FEEDBACK_REVIEWED"`, `ReferenceType = "AIFeedbackLog"` vào `IEventBus` để `EventBackgroundWorker` tạo `Notification` và đẩy SignalR tới người gửi.
3. **Đầu ra:** Gọi lại `GetStaffFeedbackDetailAsync(log.Id, ct)` và Controller trả về `200 OK` với `MessageCode = "MSG-CLS-07"`.

### 5.4. Gán nhãn Ground-Truth & Bounding Box YOLO (`GetLabelingQueueAsync`, `AssignGroundTruthLabelAsync`, `BatchAssignLabelsAsync`)
1. **Hàng đợi gán nhãn (`GetLabelingQueueAsync`):** Lọc trên `_db.AiDatasetItems.AsNoTracking().Include(i => i.LabeledByStaff)` theo `UnlabeledOnly`, `Status`, `SourceType`, `GroundTruthLabel`, `PredictedLabel`. Ưu tiên xếp `Unlabeled` lên đầu (`OrderBy(i => i.Status == DatasetItemStatus.Unlabeled ? 0 : 1).ThenByDescending(i => i.CreatedAt)`).
2. **Gán nhãn đơn lẻ (`AssignGroundTruthLabelAsync`):**
   - Validate qua `AssignGroundTruthLabelRequestValidator`.
   - Nếu `ExcludeFromDataset == true`: đặt `Status = DatasetItemStatus.Excluded`.
   - Ngược lại: kiểm tra `GroundTruthLabel` qua `ResolveActiveWasteCategoryAsync`, chuẩn hóa từng `YoloBoundingBoxDto` (tọa độ `[0, 1]`, làm tròn 6 chữ số), cập nhật `Status = VerifiedLabeled`, `YoloAnnotationsJson`, `LabeledByStaffId`, `LabeledAt`.
   - Lưu DB và ghi `AuditLog` (`action: "ASSIGN_GROUND_TRUTH_LABEL"`, `entityType: "AiDatasetItem"`).
3. **Gán nhãn hàng loạt nguyên tử (`BatchAssignLabelsAsync`):**
   - Validate qua `BatchAssignLabelsRequestValidator` (`1..200` `ItemIds`).
   - Mở transaction `_db.Database.BeginTransactionAsync(ct)`. Kiểm tra `items.Count == distinctIds.Count`; nếu thiếu bất kỳ `itemId` nào $\rightarrow$ ném `NotFoundException` và transaction tự động rollback toàn bộ lô.
   - Cập nhật đồng loạt `GroundTruthCategoryId`, `GroundTruthLabel`, `Status = VerifiedLabeled`, lưu DB, commit transaction và ghi `AuditLog` (`action: "BATCH_ASSIGN_AI_LABELS"`).

### 5.5. Dashboard cân bằng lớp, Sticky Stratified Split 70/20/10 & Xuất ZIP (`GetDatasetOverviewAsync`, `CreateDatasetVersionAsync`, `ExportDatasetVersionAsync`)
1. **Phân tích tổng quan & Mất cân bằng lớp (`GetDatasetOverviewAsync`):**
   - Thống kê trên từng `WasteCategory` (`Status == "Active"`): số mẫu `VerifiedLabeled` theo từng tập `Train`, `Val`, `Test`, `Unassigned`, cộng thêm thống kê `VerifiedFeedbackCount` vs `FalseReportCount` để ước tính `AccuracyPercent` (mặc định `94.6m` nếu chưa có lượt đánh giá).
   - `ComputeClassBalanceMetrics`: tính `ImbalanceRatio = maxCount / minCount` (làm tròn 2 chữ số thập phân); `IsBalanced = ratio <= 2.50m` (`MaxHealthyImbalanceRatio`), đồng thời đánh dấu `WeakestCategory` (`NeedsMoreSamples = true` nếu mất cân bằng).
2. **Đóng gói phiên bản Dataset (`CreateDatasetVersionAsync`):**
   - Validate `CreateDatasetVersionRequestValidator` (`VersionCode` khớp `^v\d+\.\d+\.\d+$`, tổng tỷ lệ `== 100`, `TrainRatio > 0`).
   - Kiểm tra trùng `VersionCode` bằng `.IgnoreQueryFilters().AnyAsync(...)` $\rightarrow$ trùng ném `ConflictException("BR-CLS-07", "MSG-GEN-01", ...)`.
   - Lấy toàn bộ `AiDatasetItem` có `Status == VerifiedLabeled && GroundTruthCategoryId != null && GroundTruthLabel != null`. Nếu rỗng $\rightarrow$ `BusinessRuleException("BR-CLS-06", "MSG-GEN-01", ...)`.
   - Chạy **thuật toán `ComputeStickyStratifiedSplits` (3 tầng chống Data Leakage `BR-CLS-07`)**:
     1. *Gom nhóm theo `ImageSha256` (`ShaHashGroup`):* mọi bản ghi có cùng hash ảnh phải đi cùng nhau vào 1 tập duy nhất.
     2. *Bảo toàn `StickySplit`:* nếu `ShaHashGroup` đã từng được gán `StickySplit` ở phiên bản trước, khóa cứng vào split đó (tính vào `existingTrain/Val/Test`).
     3. *Phân tầng bù tỷ lệ cho nhóm mới (`unlocked`):* tính target từng lớp (`targetVal`, `targetTest`, `targetTrain` với bảo vệ tối thiểu 1 mẫu Train nếu lớp nhỏ), sắp xếp deterministic bằng `SHA256($"{versionCode}:{sha256}")`, rồi gọi `PickNextStratifiedSplit` chọn split có `DeficitRatio = (target - cur) / target` lớn nhất (ưu tiên `Train > Validation > Test`).
   - Trong DB Transaction: lưu `AiDatasetVersion` (`Status = Published`), cập nhật `item.StickySplit` cho các mẫu chưa khóa, tạo `AiDatasetVersionItem` snapshot (`AssignedSplit`, `CategoryCodeSnapshot`, `YoloAnnotationsSnapshot`), rồi commit.
   - Nếu `request.SyncToAiService == true`: gọi `_aiVisionClient.CurateDatasetAsync` (`POST /api/v1/datasets/curate` trên FastAPI). FastAPI tự kiểm tra lại `leakage_train_test` và `leakage_train_val`, ghi `manifest.json` vào `curated_datasets/{version_code}/`. Nếu `syncResult.Success == true`, backend cập nhật `version.Status = DatasetVersionStatus.SyncedToAi` và `SyncedToAiAt = DateTime.UtcNow`. Nếu AI Service lỗi/offline, vẫn giữ phiên bản `Published` và trả `AiSyncWarning`.
   - Ghi `AuditLog` (`CREATE_AI_DATASET_VERSION`) và trả `201 Created` (`MSG-CLS-08`).
3. **Xuất gói huấn luyện ZIP (`ExportDatasetVersionAsync`):**
   - Tải `AiDatasetVersion` và `AiDatasetVersionItems` kèm `DatasetItem`. Nếu không tìm thấy version $\rightarrow$ `NotFoundException`.
   - Gọi `AiDatasetExportBuilder.BuildZipAsync(version, versionItems, format, ct)`:
     - Nếu `format == "yolo"` (mặc định): ghi `data.yaml` (dùng 10 lớp chuẩn từ `AiCategoryNormalizer.YoloClassOrder`), từng file `labels/{splitDir}/{DatasetItemId}.txt` (`classId xCenter yCenter width height`, nếu không có box thì sinh box toàn ảnh `0.500000 0.500000 1.000000 1.000000`), `images/{splitDir}/{DatasetItemId}.url.txt` chứa URL ảnh R2, và `manifest.json`.
     - Nếu `format == "imagefolder"`: ghi `{splitDir}/{categoryCode}/{DatasetItemId}{ext}.url.txt` và `manifest.json`.
   - Ghi `AuditLog` (`EXPORT_AI_DATASET_VERSION`). Controller gắn header `X-EcoLink-Message-Code: MSG-ADM-02` và `X-EcoLink-Sample-Count`, trả file `ecolink-dataset-{versionCode}-{format}.zip` (`application/zip`).

---

## 6. Giao tiếp Liên Module & Tổng hợp `BR-*` / `MSG-*`

### 6.1. Giao tiếp Liên Module (Inter-Module Communication)

| Hướng giao tiếp | Module đối tác | Cơ chế / Thành phần gọi | Mục đích & Dữ liệu trao đổi |
| :--- | :--- | :--- | :--- |
| **Upstream $\rightarrow$ `M-13`** | `M-02` / `M-03` (AI Waste Scan & Sorting Rules) | `WasteScanController` gọi `IAiFeedbackService.RecordScanHistoryAsync`, `SubmitFeedbackAsync`, `GetMyScanHistoryAsync`, `GetMyFeedbackReportsAsync` | Lưu vết lịch sử quét SHA-256, nhận báo cáo sai, đọc lịch sử quét kèm hướng dẫn phân loại. |
| **`M-13` $\rightarrow$ `M-03`** | Rule Engine & Danh mục rác | `AiFeedbackService` & `AiDatasetCurationService` đọc `ApplicationDbContext.WasteCategories`, `IWasteRuleEngineService.GetSortingGuideAsync` | Chuẩn hóa nhãn rác hợp lệ và gắn hướng dẫn phân loại vào lịch sử quét. |
| **`M-13` $\rightarrow$ `M-10`** | Gamification (Cây Ảo) | `AiFeedbackService` gọi `TreeCareShared.TryAwardDailyScanFertilizerAsync(_db, userId, ct)` | Tặng `+1` túi phân bón Cây Ảo mỗi ngày khi Citizen quét rác AI thành công (`!isOod`). |
| **`M-13` $\rightarrow$ `M-15`** | Governance & Audit Trail | `IAuditLogService.LogAsync(...)` | Ghi log bất biến các hành động `REVIEW_AI_FEEDBACK`, `ASSIGN_GROUND_TRUTH_LABEL`, `BATCH_ASSIGN_AI_LABELS`, `CREATE_AI_DATASET_VERSION`, `EXPORT_AI_DATASET_VERSION`. |
| **`M-13` $\rightarrow$ Notification (`M-09`)** | Notification & SignalR | `IEventBus.PublishAsync(new SystemNotificationDispatchedEvent(..., "AI_FEEDBACK_REVIEWED", "AIFeedbackLog", log.Id))` | Gửi thông báo bất đồng bộ qua `EventBackgroundWorker` $\rightarrow$ `NotificationService` $\rightarrow$ `NotificationHub` tới người gửi phản hồi. |
| **`M-13` $\rightarrow$ Infra / External** | Cloudflare R2 & Python FastAPI | `IFileStorageService.UploadRecyclerDocumentAsync`, `IAiVisionClient.SubmitFeedbackAsync`, `IAiVisionClient.CurateDatasetAsync` | Lưu ảnh gốc quét rác lên R2 (`ai-scans/...`), đồng bộ feedback và dataset manifest sang `Ecolink.AiService`. |

### 6.2. Tổng hợp Quy tắc Nghiệp vụ (`BR-*`) & Mã Thông điệp (`MSG-*`)

- **Business Rules (`BR-*`):**
  - `BR-CLS-02`: Danh mục rác phải tồn tại và đang `Active` trong `WasteCategories`; chuẩn hóa alias qua `AiCategoryNormalizer`.
  - `BR-CLS-03`: Tự động thu thập mẫu OOD / độ tin cậy thấp (`IsOutOfDistribution || confidence < ConfidenceThreshold`) vào `AiDatasetItems` (`LowConfidenceAuto`, `Unlabeled`).
  - `BR-CLS-05`: Chống báo cáo trùng lặp trên cùng một `ScanId` (`ConflictException`).
  - `BR-CLS-06`: Thẩm định báo cáo 1 lần duy nhất (`Pending` $\rightarrow$ `Verified` / `Rejected`); quyết định `Reject` bắt buộc lý do $\ge 5$ ký tự và loại trừ mẫu OOD chưa gán nhãn khỏi Dataset (`Excluded`); chỉ mẫu `VerifiedLabeled` được đưa vào Dataset Version.
  - `BR-CLS-07`: Thuật toán **Sticky Stratified Split** (`TrainRatio + ValRatio + TestRatio = 100`, `TrainRatio > 0`), nhóm theo `ImageSha256` và khóa cứng `StickySplit` để chống tuyệt đối Data Leakage.
  - `BR-CLS-08`: Cô lập dữ liệu lịch sử quét và lịch sử báo cáo AI sai theo `UserId`.
  - `BR-ADM-02`, `BR-ADM-05`: Phân quyền hạt mịn `REVIEW_AI` / `CURATE_DATASET` và ghi `AuditLog` bất biến.
- **Message Codes (`MSG-*`):**
  - `MSG-CLS-01`, `MSG-CLS-02`, `MSG-CLS-03`, `MSG-CLS-04`, `MSG-CLS-05`: Kết quả và validate nhận diện ảnh tại `WasteScanController`.
  - `MSG-CLS-06`: Gửi phản hồi AI nhận diện sai thành công / trùng `ScanId` (`409 Conflict`).
  - `MSG-CLS-07`: Thẩm định / gán nhãn Ground-Truth thành công (`200 OK`) hoặc báo cáo đã thẩm định trước đó (`409 Conflict`).
  - `MSG-CLS-08`: Đóng gói phiên bản Dataset thành công (`201 Created`).
  - `MSG-CLS-HISTORY-OK`: Tải lịch sử quét ảnh AI cá nhân thành công.
  - `MSG-ADM-02`: Header `X-EcoLink-Message-Code` khi xuất file ZIP Dataset.
  - `MSG-GEN-01`, `MSG-NOT-FOUND`, `MSG-SYS-503`.
