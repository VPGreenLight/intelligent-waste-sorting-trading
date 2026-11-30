# TÀI LIỆU LUỒNG CODE MODULE M-03 & AIS: NHẬN DIỆN RÁC AI & RULE ENGINE PHÂN LOẠI

**Mã Module:** `M-03` (`FE-03`: `G-01`, `U-01..U-04`, `A-05`, `A-06`) & `AIS` (Dedicated AI Vision Service)  
**Vai trò tham gia (RBAC):** `Public [AllowAnonymous]` (`GET models`, `GET rules`, `GET waste-categories`), `Authenticated [Authorize]` (`POST classify`, `GET history`, `POST feedback`, `GET feedback/me`), `Admin Only [Authorize(Roles = "Admin")]` (`PUT rules/{categoryId}`, `PATCH rules/{ruleId}/publish`, `POST/PUT/PATCH waste-categories`).

---

## 1. Bản đồ Thành phần Mã nguồn & Kiến trúc Class / Dependency Injection

| Tầng / Dịch vụ | Thành phần | Đường dẫn tương đối |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `WasteScanController`, `WasteCategoryController` | `src/Ecolink.Backend/Ecolink.WebApi/Controllers/WasteScanController.cs`, `WasteCategoryController.cs` |
| **`Ecolink.Application`** | `IAiVisionClient`, `IWasteRuleEngineService`, `IAiFeedbackService`, `IRecyclerManagementService`, `WasteScanDtos`, `WasteCatalogValidators`, `AiCurationValidators` | `src/Ecolink.Backend/Ecolink.Application/Interfaces/ApplicationInterfaces.cs`, `IAiCurationServices.cs`, `IRecyclerManagementService.cs`, `Dtos/WasteScanDtos.cs`, `Validators/WasteCatalogValidators.cs`, `AiCurationValidators.cs` |
| **`Ecolink.Infrastructure`** | `AiVisionHttpClient`, `WasteRuleEngineService`, `AiFeedbackService`, `RecyclerManagementService`, `AiCategoryNormalizer`, `CloudflareR2StorageService`, `AuditLogService`, `TreeCareShared` | `src/Ecolink.Backend/Ecolink.Infrastructure/Services/AiVisionHttpClient.cs`, `WasteRuleEngineService.cs`, `AiFeedbackService.cs`, `RecyclerManagementService.cs`, `AiCategoryNormalizer.cs`, `GamificationCommon.cs` |
| **`Ecolink.Domain`** | `WasteCategory`, `SortingRule`, `AiScanHistory`, `AIFeedbackLog`, `AiDatasetItem` | `src/Ecolink.Backend/Ecolink.Domain/Entities/WasteEntities.cs`, `AiCurationEntities.cs`, `GamificationAndFeedbackEntities.cs` |
| **`Ecolink.AiService` (Python)** | `app.py` (`FastAPI`), `model_manager.py` (`ModelManager` Unified YOLO26 Two-Stage Engine) | `src/Ecolink.AiService/app.py`, `src/Ecolink.AiService/model_manager.py` |

### 1.1. Sơ đồ Class & Dependency Injection (`mermaid` `classDiagram`)

```mermaid
classDiagram
    class WasteScanController {
        -IAiVisionClient _aiClient
        -IWasteRuleEngineService _ruleEngine
        -ILogger~WasteScanController~ _logger
        -IAiFeedbackService? _feedbackService
        -ICurrentUserService? _currentUserService
        -IValidator~SubmitFeedbackDto~? _feedbackValidator
        -IValidator~UpsertSortingRuleRequest~? _upsertRuleValidator
        +ClassifyImage(file, model, ct)
        +GetAvailableModels(ct)
        +GetAllRules(detailed, includeDraft, ct)
        +GetMyScanHistory(filter, ct)
        +UpsertSortingRule(categoryId, request, ct)
        +PublishSortingRule(ruleId, ct)
        +SubmitFeedback(feedback, ct)
        +GetMyFeedbackReports(status, pageNumber, pageSize, ct)
    }

    class WasteCategoryController {
        -IRecyclerManagementService _service
        -IValidator~CreateWasteCategoryRequest~? _createValidator
        -IValidator~UpdateWasteCategoryRequest~? _updateValidator
        -IValidator~ToggleWasteCategoryStatusRequest~? _statusValidator
        +GetAll(includeInactive, includeNonRecyclable, ct)
        +CreateCategory(request, ct)
        +UpdateCategory(categoryId, request, ct)
        +ToggleCategoryStatus(categoryId, request, ct)
    }

    class AiVisionHttpClient {
        -HttpClient _httpClient
        -ILogger~AiVisionHttpClient~ _logger
        -string _aiServiceBaseUrl
        +ClassifyWasteImageAsync(imageStream, fileName, model, ct)
        +GetAvailableModelsAsync(ct)
        +SubmitFeedbackAsync(feedback, ct)
        +SyncSortingRuleAsync(categoryCode, binColorName, instructions, ct)
        +SyncCategoryRuleStatusAsync(categoryCode, isActive, ct)
    }

    class WasteRuleEngineService {
        -ConcurrentDictionary~string, WasteSortingGuideDto~ _ruleCache
        -ApplicationDbContext? _db
        -IAuditLogService? _auditLogService
        -IAiVisionClient? _aiVisionClient
        +GetSortingGuideAsync(categoryCode, ct)
        +GetAllRulesAsync(ct)
        +GetAllRuleDetailsAsync(includeDraft, ct)
        +UpsertSortingRuleAsync(adminUserId, categoryId, request, ct)
        +PublishSortingRuleAsync(adminUserId, ruleId, ct)
        +InvalidateRuleCacheAsync(categoryCode, ct)
    }

    class AiFeedbackService {
        -ApplicationDbContext _db
        -IAiVisionClient _aiVisionClient
        -IFileStorageService _fileStorageService
        -IAuditLogService _auditLogService
        -IWasteRuleEngineService? _ruleEngine
        +RecordScanHistoryAsync(...)
        +SubmitFeedbackAsync(...)
        +GetMyScanHistoryAsync(...)
        +GetMyFeedbackReportsAsync(...)
    }

    class RecyclerManagementService {
        -ApplicationDbContext _db
        -IAuditLogService? _auditLogService
        -IWasteRuleEngineService? _ruleEngine
        +GetWasteCategoriesAsync(ct)
        +GetAllWasteCategoriesAsync(...)
        +CreateWasteCategoryAsync(...)
        +UpdateWasteCategoryAsync(...)
        +ToggleWasteCategoryStatusAsync(...)
    }

    class FastApiAiService {
        <<Ecolink.AiService>>
        +classify_waste_image()
        +detect_waste_objects()
        +list_models()
        +update_rules()
        +submit_misclassification_feedback()
    }

    class ModelManager {
        <<Python>>
        +resolve_model_id(model_id)
        +predict(pil_image, model_id, use_detection_crop)
        +_extract_multi_object_candidates(...)
        +_classify_crops_batch(crops, classifier_id)
        +detect_objects(pil_image, conf_threshold)
    }

    WasteScanController --> IAiVisionClient
    WasteScanController --> IWasteRuleEngineService
    WasteScanController --> IAiFeedbackService
    WasteScanController --> ICurrentUserService
    WasteCategoryController --> IRecyclerManagementService
    AiVisionHttpClient ..|> IAiVisionClient
    AiVisionHttpClient ..> FastApiAiService : HTTP JSON/Multipart
    WasteRuleEngineService ..|> IWasteRuleEngineService
    WasteRuleEngineService --> ApplicationDbContext
    WasteRuleEngineService --> IAuditLogService
    WasteRuleEngineService --> IAiVisionClient
    AiFeedbackService ..|> IAiFeedbackService
    AiFeedbackService --> ApplicationDbContext
    AiFeedbackService --> IFileStorageService
    AiFeedbackService --> IAiVisionClient
    AiFeedbackService --> IWasteRuleEngineService
    RecyclerManagementService ..|> IRecyclerManagementService
    RecyclerManagementService --> IWasteRuleEngineService : InvalidateRuleCacheAsync
    RecyclerManagementService --> IAuditLogService
    FastApiAiService --> ModelManager
```

### 1.2. Chi tiết Constructor Dependencies & Trách nhiệm

| Lớp | Tham số Constructor (DI) | Trách nhiệm chính |
| :--- | :--- | :--- |
| **`WasteScanController`** | `IAiVisionClient`, `IWasteRuleEngineService`, `ILogger<WasteScanController>`, cùng các optional (`IAiFeedbackService?`, `ICurrentUserService?`, `IValidator<SubmitFeedbackDto>?`, `IValidator<UpsertSortingRuleRequest>?`) | Tiếp nhận ảnh phân loại rác, validate file/model, gọi AI Vision Service, ghi vết `AiScanHistory`, gắn `WasteSortingGuideDto` cho từng vật thể và vật thể chính, quản lý CRUD/Publish Rule Engine & tiếp nhận phản hồi báo sai từ người dân. |
| **`WasteCategoryController`** | `IRecyclerManagementService`, `IValidator<CreateWasteCategoryRequest>?`, `IValidator<UpdateWasteCategoryRequest>?`, `IValidator<ToggleWasteCategoryStatusRequest>?` | Cung cấp API công khai đọc danh mục rác và API Admin tạo/sửa/bật-tắt trạng thái `WasteCategory`. |
| **`AiVisionHttpClient`** (`Transient` qua `AddHttpClient`) | `HttpClient`, `IConfiguration`, `ILogger<AiVisionHttpClient>` | Giao tiếp HTTP REST với Python FastAPI tại `AiService:BaseUrl` (`http://localhost:8000`) dùng `JsonNamingPolicy.SnakeCaseLower`: phân loại ảnh, lấy danh sách model, gửi feedback và đồng bộ Rule Engine (`PUT /api/v1/rules`). |
| **`WasteRuleEngineService`** (`Scoped`) | `ILogger<WasteRuleEngineService>`, `ApplicationDbContext?`, `IAuditLogService?`, `IAiVisionClient?` | Quản lý cache `static readonly ConcurrentDictionary<string, WasteSortingGuideDto> _ruleCache`, tự seed 10 `WasteCategory` + `SortingRule` mặc định, lưu bản nháp `DRAFT`, xuất bản `ACTIVE`, ghi `AuditLog` và đồng bộ rule sang AI Service. |
| **`AiFeedbackService`** (`Scoped`) | `ApplicationDbContext`, `IAiVisionClient`, `IFileStorageService`, `IAuditLogService`, `ILogger<AiFeedbackService>`, `IWasteRuleEngineService?`, `IEventBus?` | Băm SHA-256 ảnh quét, upload lên Cloudflare R2, lưu `AiScanHistory`, thưởng phân bón quét rác hằng ngày (`TreeCareShared.TryAwardDailyScanFertilizerAsync`), tự thu thập mẫu OOD vào `AiDatasetItems`, và xử lý báo cáo nhận diện sai (`AIFeedbackLogs`). |
| **`RecyclerManagementService`** (`Scoped`) | `ApplicationDbContext`, `ILogger<RecyclerManagementService>`, `IAuditLogService?`, `IWasteRuleEngineService?` | Đảm bảo 10 danh mục rác gốc, CRUD `WasteCategory` (`BR-SRT-02`, `BR-SRT-04`), tự sinh kèm `SortingRule` `DRAFT` khi tạo danh mục mới, gọi `_ruleEngine.InvalidateRuleCacheAsync(...)` và ghi `AuditLog`. |
| **`ModelManager`** (`Python`) | `models_dir` | Quản lý lazy-load trọng số `.pt`/`.pth`, điều phối pipeline **Unified YOLO26 Two-Stage Engine** (`yolo26n_waste_detect.pt` + COCO `yolo26n.pt` + `yolo26s_waste_cls.pt`), xử lý fallback single-stage và benchmark Torchvision. |

---

## 2. Bảng Ánh xạ Toàn bộ API Endpoints ↔ Hàm Controller ↔ Hàm Service ↔ Kết quả Trả về

### 2.1. Endpoints trên `Ecolink.WebApi` (`WasteScanController` & `WasteCategoryController`)

| # | HTTP & Route | RBAC Attribute | Hàm Controller (C# Signature) | Hàm Service / Client (C# Signature) | HTTP Status, Kiểu Trả về & `MessageCode` |
| :-: | :--- | :--- | :--- | :--- | :--- |
| 1 | `POST /api/v1/waste-scan/classify` | `[Authorize]` | `Task<IActionResult> ClassifyImage(IFormFile? file, [FromForm] string? model = "yolo26_detect", CancellationToken ct = default)` | `IAiVisionClient.ClassifyWasteImageAsync(...)` $\rightarrow$ `IAiFeedbackService.RecordScanHistoryAsync(...)` $\rightarrow$ `IWasteRuleEngineService.GetSortingGuideAsync(...)` | `200 OK` `ApiResponse<WasteScanResponseDto>` (`"MSG-CLS-01"` / `"MSG-CLS-02"` nếu OOD) / `400` (`"MSG-CLS-03..06"`) |
| 2 | `GET /api/v1/waste-scan/models` | `[AllowAnonymous]` | `Task<IActionResult> GetAvailableModels(CancellationToken ct)` | `IAiVisionClient.GetAvailableModelsAsync(ct)` | `200 OK` `ApiResponse<object>` |
| 3 | `GET /api/v1/waste-scan/rules` | `[AllowAnonymous]` | `Task<IActionResult> GetAllRules([FromQuery] bool detailed = false, [FromQuery] bool includeDraft = false, CancellationToken ct = default)` | `IWasteRuleEngineService.GetAllRuleDetailsAsync(includeDraft, ct)` (Admin/Staff + `detailed=true`) hoặc `GetAllRulesAsync(ct)` | `200 OK` `ApiResponse<IReadOnlyList<SortingRuleDetailDto>>` hoặc `ApiResponse<IEnumerable<WasteSortingGuideDto>>` (`"MSG-SRT-RULE-LIST-OK"`) |
| 4 | `GET /api/v1/waste-scan/history` | `[Authorize]` | `Task<IActionResult> GetMyScanHistory([FromQuery] WasteScanHistoryFilterRequest filter, CancellationToken ct = default)` | `IAiFeedbackService.GetMyScanHistoryAsync(Guid userId, WasteScanHistoryFilterRequest filter, CancellationToken ct)` | `200 OK` `ApiResponse<PagedResult<MyWasteScanHistoryItemDto>>` (`"MSG-CLS-HISTORY-OK"`) / `503` (`"MSG-SYS-503"`) |
| 5 | `PUT /api/v1/waste-scan/rules/{categoryId:guid}` | `[Authorize(Roles = "Admin")]` | `Task<IActionResult> UpsertSortingRule(Guid categoryId, [FromBody] UpsertSortingRuleRequest request, CancellationToken ct = default)` | `IWasteRuleEngineService.UpsertSortingRuleAsync(Guid adminUserId, Guid categoryId, UpsertSortingRuleRequest request, CancellationToken ct)` | `200 OK` `ApiResponse<SortingRuleDetailDto>` (`"MSG-SRT-RULE-SAVED"`) / `400` / `404` |
| 6 | `PATCH /api/v1/waste-scan/rules/{ruleId:guid}/publish` | `[Authorize(Roles = "Admin")]` | `Task<IActionResult> PublishSortingRule(Guid ruleId, CancellationToken ct = default)` | `IWasteRuleEngineService.PublishSortingRuleAsync(Guid adminUserId, Guid ruleId, CancellationToken ct)` | `200 OK` `ApiResponse<PublishSortingRuleResultDto>` (`"MSG-SRT-RULE-PUBLISHED"`) / `400` (`"MSG-SRT-03"`, `"MSG-SRT-04"`) / `404` |
| 7 | `POST /api/v1/waste-scan/feedback` | `[Authorize]` | `Task<IActionResult> SubmitFeedback([FromBody] SubmitFeedbackDto feedback, CancellationToken ct = default)` | `IAiFeedbackService.SubmitFeedbackAsync(Guid? userId, SubmitFeedbackDto request, CancellationToken ct)` | `200 OK` `ApiResponse<SubmitAiFeedbackResponseDto>` (`"MSG-CLS-06"`) / `400` (`"MSG-GEN-01"`) / `409` (`"MSG-CLS-06"`) |
| 8 | `GET /api/v1/waste-scan/feedback/me` | `[Authorize]` | `Task<ActionResult<ApiResponse<PagedResult<MyAiFeedbackReportDto>>>> GetMyFeedbackReports([FromQuery] string? status = null, [FromQuery] int pageNumber = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)` | `IAiFeedbackService.GetMyFeedbackReportsAsync(Guid userId, string? status, int pageNumber, int pageSize, CancellationToken ct)` | `200 OK` `ApiResponse<PagedResult<MyAiFeedbackReportDto>>` (`"MSG-GEN-01"`) / `503` |
| 9 | `GET /api/v1/waste-categories` | `[AllowAnonymous]` | `Task<IActionResult> GetAll([FromQuery] bool includeInactive = false, [FromQuery] bool includeNonRecyclable = false, CancellationToken ct = default)` | `IRecyclerManagementService.GetAllWasteCategoriesAsync(...)` hoặc `GetWasteCategoriesAsync(ct)` | `200 OK` `ApiResponse<IReadOnlyList<WasteCategoryDto>>` (`"MSG-SRT-LIST-OK"`) |
| 10 | `POST /api/v1/waste-categories` | `[Authorize(Roles = "Admin")]` | `Task<IActionResult> CreateCategory([FromBody] CreateWasteCategoryRequest request, CancellationToken ct = default)` | `IRecyclerManagementService.CreateWasteCategoryAsync(Guid adminUserId, CreateWasteCategoryRequest request, CancellationToken ct)` | `201 Created` `ApiResponse<WasteCategoryDto>` (`"MSG-SRT-CREATED"`) / `409` (`"MSG-SRT-02"`) |
| 11 | `PUT /api/v1/waste-categories/{categoryId:guid}` | `[Authorize(Roles = "Admin")]` | `Task<IActionResult> UpdateCategory(Guid categoryId, [FromBody] UpdateWasteCategoryRequest request, CancellationToken ct = default)` | `IRecyclerManagementService.UpdateWasteCategoryAsync(Guid adminUserId, Guid categoryId, UpdateWasteCategoryRequest request, CancellationToken ct)` | `200 OK` `ApiResponse<WasteCategoryDto>` (`"MSG-SRT-UPDATED"`) / `404` |
| 12 | `PATCH /api/v1/waste-categories/{categoryId:guid}/status` | `[Authorize(Roles = "Admin")]` | `Task<IActionResult> ToggleCategoryStatus(Guid categoryId, [FromBody] ToggleWasteCategoryStatusRequest request, CancellationToken ct = default)` | `IRecyclerManagementService.ToggleWasteCategoryStatusAsync(Guid adminUserId, Guid categoryId, ToggleWasteCategoryStatusRequest request, CancellationToken ct)` | `200 OK` `ApiResponse<WasteCategoryDto>` (`"MSG-SRT-STATUS-UPDATED"`) / `400` (`"MSG-SRT-04"`) / `404` |

### 2.2. Endpoints nội bộ trên `Ecolink.AiService` (`Python FastAPI` - `app.py`)

| HTTP & Route | Hàm Python (`app.py`) | Hàm `ModelManager` / Helper | Kết quả trả về (Pydantic / JSON) |
| :--- | :--- | :--- | :--- |
| `POST /api/v1/classify` | `classify_waste_image(file, model, use_detection_crop, confidence_threshold)` | `resolve_model_id` $\rightarrow$ `predict` $\rightarrow$ `record_scan_stat` | `AiScanResponse` (SnakeCase JSON) |
| `POST /api/v1/detect` | `detect_waste_objects(file, confidence_threshold)` | `detect_objects` | `WasteDetectionResponse` (kèm `annotated_image_base64`) |
| `POST /api/v1/classify/batch` | `classify_waste_batch(files, model, confidence_threshold)` | `predict` lặp từng ảnh | `BatchScanResponse` |
| `GET /api/v1/models` & `GET /api/v1/models/{model_id}` | `list_models()`, `get_model_details(model_id)` | `list_available_models()`, `get_model_details()` | Danh sách model & benchmark |
| `GET /api/v1/rules` & `PUT /api/v1/rules` | `get_all_rules()`, `update_rules(RuleUpdateRequest)` | `load_rules_data()`, `save_rules_data()` (`rules.json`) | `{ success, message, confidence_threshold }` |
| `POST /api/v1/feedback` & `GET /api/v1/feedback` | `submit_misclassification_feedback(FeedbackCreateRequest)`, `get_all_feedback_logs()` | `load_feedback_data()`, `save_feedback_data()` (`feedback.json`) | `{ success, message, feedback }` |
| `POST /api/v1/datasets/curate` & `POST /api/v1/models/reload` | `curate_dataset_version(DatasetCurateRequest)`, `reload_ai_models()` | Kiểm tra `train+val+test == 100` & chống trùng SHA-256 (`BR-CLS-07`); `model_manager.reload_models()` | Manifest JSON & reload report |
| `GET /health`, `GET /api/v1/stats`, `GET /api/v1/samples` | `health_check()`, `get_inference_stats()`, `get_sample_images_list()` | `stats.json` & thư mục mẫu | Health, stats & sample test images |

---

## 3. Cấu trúc Dữ liệu: Request DTOs, FluentValidation, Domain Entities & Response DTOs

### 3.1. Request DTOs & Luật `FluentValidation` (`WasteScanDtos.cs`, `WasteCatalogValidators.cs`, `AiCurationValidators.cs`)

| Request DTO | Trường dữ liệu (`Property: Type`) | Quy tắc `FluentValidation` |
| :--- | :--- | :--- |
| **`CreateWasteCategoryRequest`** | `Code: string`, `Name: string`, `Description: string?`, `StandardBinColor: string`, `IconUrl: string?`, `IsRecyclable: bool = true` | `Code`: `NotEmpty`, `<=50`, `Matches("^[a-z0-9_]+$")`. `Name`: `NotEmpty`, `<=100`. `StandardBinColor`: `NotEmpty`, `<=50`. `Description` & `IconUrl`: `<=500` khi khác rỗng. |
| **`UpdateWasteCategoryRequest`** | `Name: string`, `Description: string?`, `StandardBinColor: string`, `IconUrl: string?`, `IsRecyclable: bool = true` | `Name`: `NotEmpty`, `<=100`. `StandardBinColor`: `NotEmpty`, `<=50`. `Description` & `IconUrl`: `<=500`. |
| **`ToggleWasteCategoryStatusRequest`** | `Status: string = "Active"` | `Cascade(Stop)`, `NotEmpty`, chỉ chấp nhận `"Active"` hoặc `"Inactive"`. |
| **`UpsertSortingRuleRequest`** | `Title: string`, `PreparationSteps: string`, `SortingInstruction: string`, `HandlingAction: string`, `HazardWarning: string?`, `ApplicableRegion: string = "VN_NATIONAL"` | `Title`: `NotEmpty`, `<=150`. `PreparationSteps` & `SortingInstruction`: `NotEmpty`, `<=2000`. `HandlingAction`: `NotEmpty`, `<=1000`. `HazardWarning`: `<=1000`. `ApplicableRegion`: `<=100`. |
| **`SubmitFeedbackDto`** | `ScanId: Guid?`, `ImageUrl: string`, `PredictedLabel: string`, `ConfidenceScore: double`, `UserReportedLabel: string`, `Note: string?` | `UserReportedLabel`: `NotEmpty`, `<=50`. `ConfidenceScore`: `[0, 1]` khi `!= 0`. `Note`: `<=500`. |
| **`WasteScanHistoryFilterRequest`** | `CategoryCode: string?`, `FromDate: DateTime?`, `ToDate: DateTime?`, `PageNumber: int = 1`, `PageSize: int = 20` | Query params; `PageSize` kẹp trong `[1, 50]` ở `AiFeedbackService`. |

### 3.2. Domain Entities & Bảng `ApplicationDbContext` (`DbSet<T>`)

| `DbSet<T>` / Entity | Trường dữ liệu chính | Vai trò & Quy tắc |
| :--- | :--- | :--- |
| **`WasteCategories` (`WasteCategory : BaseEntity`)** | `Id: Guid`, `Code: string`, `Name: string`, `Description: string?`, `StandardBinColor: string`, `IconUrl: string?`, `IsRecyclable: bool`, `Status: string` (`"Active"`/`"Inactive"`) | Danh mục gốc (`10` lớp chuẩn: `plastic`, `paper`, `glass`, `metal`, `cardboard`, `trash`, `battery`, `biological`, `clothes`, `shoes`). Không xóa vật lý (`BR-SRT-04`). |
| **`SortingRules` (`SortingRule : BaseEntity`)** | `Id: Guid`, `WasteCategoryId: Guid` (1-1), `Title`, `PreparationSteps`, `SortingInstruction`, `HandlingAction`, `HazardWarning`, `ApplicableRegion`, `Status` (`"DRAFT"` / `"ACTIVE"`) | Quy tắc phân loại tĩnh gắn 1-1 với `WasteCategory`. Chỉ bản `"ACTIVE"` của danh mục `"Active"` mới được phục vụ cho Citizen (`BR-SRT-03`, `BR-SRT-04`). |
| **`AiScanHistories` (`AiScanHistory : BaseAuditableEntity`)** | `UserId: Guid?`, `ImageUrl`, `ImageStorageKey?`, `ImageSha256`, `ImageWidth`, `ImageHeight`, `ModelUsed`, `PredictedLabel`, `ConfidenceScore: double`, `IsOutOfDistribution: bool`, `DetectedObjectsJson: string`, `ScanStatus` (`"Completed"` / `"LowConfidence"`) | Lưu vết mọi phiên quét AI; gắn `ImageSha256` phục vụ kiểm định dữ liệu & truy vấn lịch sử cá nhân (`BR-CLS-08`). |
| **`AiDatasetItems` (`AiDatasetItem : BaseAuditableEntity`)** | `SourceType: DatasetItemSourceType`, `SourceScanId: Guid?`, `ImageUrl`, `ImageSha256`, `PredictedLabel?`, `PredictedConfidence?`, `Status: DatasetItemStatus` | Tự động nạp mẫu OOD (`LowConfidenceAuto`, `Unlabeled`) vào hàng đợi Active Learning `M-13` (`BR-CLS-03`), chống trùng theo `ImageSha256`. |
| **`AIFeedbackLogs` (`AIFeedbackLog`)** | `UserId`, `ScanId`, `ImageUrl`, `ImageSha256`, `ModelUsed`, `DetectedObjectsSnapshot`, `PredictedLabel`, `ConfidenceScore`, `UserReportedLabel`, `Status: FeedbackStatus`, `Note` | Lưu phản hồi báo sai từ người dân (`U-04`); không cho gửi trùng `ScanId` (`BR-CLS-05`). |

### 3.3. Response DTOs (`WasteScanDtos.cs`, `RecyclerDtos.cs`)

- **`WasteScanResponseDto`**: `ScanId: Guid?`, `ImageUrl: string?`, `AiResult: AiScanResultDto`, `SortingGuide: WasteSortingGuideDto?`, `Message: string`.
- **`AiScanResultDto`**: `Success: bool`, `IsOutOfDistribution: bool`, `ConfidenceThreshold: double = 0.60`, `ModelUsed: string?`, `ModelName: string?`, `ModelFamily: string?`, `ImageWidth: int`, `ImageHeight: int`, `TopPrediction: WastePredictionDto?`, `Predictions: List<WastePredictionDto>`, `AllProbabilities: List<WastePredictionDto>`, `DetectedCount: int`, `CategorySummary: Dictionary<string, int>`, `DetectedObjects: List<DetectedWasteObjectDto>`, `Pipeline: string?`, `CroppedBbox: List<double>?`, `InferenceTimeMs: double`, `ErrorMessage: string?`.
- **`DetectedWasteObjectDto`**: `Id: int`, `RawClass: string`, `Label: string`, `DisplayName: string`, `Confidence: double`, `CenterScore: double`, `IsPrimary: bool`, `Source: string?`, `Bbox: List<double>`, `SortingGuide: WasteSortingGuideDto?`.
- **`WasteSortingGuideDto`**: `CategoryCode`, `CategoryName`, `StandardBinColor`, `PreparationSteps`, `HandlingAction`, `HazardWarning?`.
- **`SortingRuleDetailDto`** & **`PublishSortingRuleResultDto`** (`Rule`, `AiServiceSynced`, `AiSyncMessage`).
- **`WasteCategoryDto`**: `Id`, `Code`, `Name`, `Description`, `StandardBinColor`, `IconUrl`, `IsRecyclable`, `Status`, `HasSortingRule`, `RuleStatus`, `CreatedAt`, `UpdatedAt`.

---

## 4. Sơ đồ Tuần tự Luồng Dữ liệu (`mermaid` `sequenceDiagram`)

```mermaid
sequenceDiagram
    autonumber
    actor User
    participant Ctrl as WasteScanController
    participant Client as AiVisionHttpClient
    participant API as FastAPI (app.py)
    participant MM as ModelManager (YOLO26)
    participant Hist as AiFeedbackService
    participant R2 as CloudflareR2StorageService
    participant Rule as WasteRuleEngineService
    participant DB as PostgreSQL

    User->>Ctrl: POST /api/v1/waste-scan/classify (file, model="yolo26_detect")
    Ctrl->>Ctrl: Validate size <= 10MB, ext (.jpg/.jpeg/.png/.webp/.bmp), model hợp lệ
    Ctrl->>Client: ClassifyWasteImageAsync(aiStream, fileName, model, ct)
    Client->>API: POST /api/v1/classify (multipart/form-data)
    API->>MM: predict(pil_image, resolved_model, use_detection_crop=True)
    MM->>MM: Stage 1: yolo26n_waste_detect.pt + COCO yolo26n.pt (lọc person, gợi ý chai/cốc)
    MM->>MM: _merge_vertically_split_boxes() -> _crop_with_padding(+6%)
    MM->>MM: Stage 2: _classify_crops_batch(yolo26s_cls, imgsz=256)
    MM->>MM: _deduplicate_candidates() -> compute_center_weighted_score() (handheld_boost=1.35)
    MM-->>API: TopPrediction, DetectedObjects[], Pipeline ("yolo26_unified_two_stage" / "yolo26_single_stage")
    API->>API: Kiểm tra confidence < threshold (0.60) hoặc rules[label].is_active == false -> is_ood
    API-->>Client: HTTP 200 JSON (SnakeCase) -> Deserialize AiScanResultDto

    Client-->>Ctrl: AiScanResultDto
    Ctrl->>Hist: RecordScanHistoryAsync(imageBytes, fileName, contentType, callerId, aiResult)
    Hist->>Hist: ComputeSha256Hex(imageBytes)
    Hist->>R2: UploadRecyclerDocumentAsync(..., "ai-scans/yyyy/MM") (fallback local:// nếu lỗi)
    Hist->>DB: INSERT AiScanHistories
    opt userId != null && !isOod && label != "unknown"
        Hist->>DB: TreeCareShared.TryAwardDailyScanFertilizerAsync() (+1 FertilizerPack/ngày)
    end
    opt isOod == true
        Hist->>DB: INSERT AiDatasetItems (LowConfidenceAuto, Unlabeled) nếu chưa trùng SHA-256
    end

    Ctrl->>Rule: GetSortingGuideAsync(label, ct) cho từng DetectedObject & TopPrediction
    Rule->>DB: Đọc SortingRules + WasteCategories (Status="Active" & "ACTIVE") + cập nhật _ruleCache
    Ctrl-->>User: HTTP 200 ApiResponse<WasteScanResponseDto> ("MSG-CLS-01" hoặc "MSG-CLS-02")
```

---

## 5. Luồng Dữ liệu, Gọi Hàm & Trả Kết quả Chi tiết theo Từng Chức năng

### 5.1. Phân loại Rác Đa vật thể AI (`POST /api/v1/waste-scan/classify` $\rightarrow$ `ClassifyImage`)
1. **Đầu vào & Kiểm tra sơ bộ tại `WasteScanController`:**
   - Yêu cầu `[Authorize]`, giới hạn `[RequestSizeLimit(12 * 1024 * 1024)]`.
   - Kiểm tra `file == null || file.Length == 0` hoặc `file.Length > 10MB` $\rightarrow$ `400 Bad Request` (`"MSG-CLS-04"`).
   - Kiểm tra đuôi file thuộc `{ ".jpg", ".jpeg", ".png", ".webp", ".bmp" }` $\rightarrow$ sai trả `400` (`"MSG-CLS-05"`).
   - Kiểm tra `model` thuộc `{ "yolo26_detect", "yolo26s_cls", "yolo26n_cls", "yolo26s", "yolo26n", "yolo26", "yolov8_detect", "mobilenet_v3", "efficientnet_b0", "yolov8n" }` $\rightarrow$ sai trả `400` (`"MSG-CLS-06"`).
   - Đọc toàn bộ `file` vào `byte[] imageBytes` (dùng chung cho stream gửi sang AI và băm SHA-256 lưu lịch sử).
2. **Gọi AI Service (`AiVisionHttpClient.ClassifyWasteImageAsync`):**
   - Đóng gói `MultipartFormDataContent` (`file` + `model`), `POST` tới `{AiService:BaseUrl}/api/v1/classify`.
   - Nếu HTTP lỗi hoặc không kết nối được, trả về `AiScanResultDto { Success = false, ErrorMessage = ... }`; Controller trả `400 Bad Request` (`"MSG-CLS-03"`).
   - Nếu thành công, deserialize SnakeCase JSON sang `AiScanResultDto`.
3. **Suy luận Hai Giai đoạn trong Python (`app.py` & `model_manager.py`):**
   - `app.py` kiểm tra `resolve_model_id(model)`, đọc ảnh sang RGB (`Image.open(...).convert("RGB")`), nạp ngưỡng tin cậy `threshold` từ `rules.json` (mặc định `0.60`), gọi `model_manager.predict(...)`.
   - **Stage 1 (`_extract_multi_object_candidates`):**
     - Resize cạnh dài tối đa `960px` (`det_input`). Chạy `yolo26n_waste_detect.pt` (`imgsz=640`, `conf=0.20`).
     - Nếu `det_res.boxes` rỗng hoặc có box độ tin cậy `< 0.75` / diện tích `> 25%`, chạy bổ trợ **COCO `yolo26n.pt`** (`imgsz=320`) để nhận diện vùng `person` (loại bỏ tay/người và tường phía sau) và các vật chứa trong suốt (`COCO_CONTAINER_HINTS`: `bottle`, `cup`, `wine glass`, `vase`, `bowl`, `book`).
     - Gộp các box bị cắt đôi theo chiều dọc (`_merge_vertically_split_boxes`).
   - **Stage 2 (`_crop_with_padding` + `_classify_crops_batch`):**
     - Cắt từng box kèm **+6% square padding** (`_crop_with_padding`), chống xâm lấn box lân cận, resize tối đa `288px` và letterbox vuông.
     - Chạy `yolo26s_waste_cls.pt` (`imgsz=256`) theo batch (True Batch Inference), gộp 12 nhãn gốc (3 màu thủy tinh $\rightarrow$ `glass`) về 10 nhãn `CLASS_NAMES`. Nếu chỉ có 1 vật thể chiếm `>= 30%` diện tích mà Stage 1 & Stage 2 mâu thuẫn, thực hiện đối chiếu chéo toàn khung (`0.65 * crop + 0.35 * full_frame`).
     - Áp dụng luật dung hợp (fusion) chống nhận diện nhầm PET ngược sáng thành thủy tinh (`is_backlit_pet`), chống báo nhầm pin (`is_false_hazard_battery`) và quần áo (`is_ruled_paper_clothes`).
   - **Khử trùng lặp & Xếp hạng tâm (`_deduplicate_candidates` + `compute_center_weighted_score`):**
     - Giới hạn tối đa `8` vật thể; tính `center_score` ưu tiên vật thể gần tâm khung ngắm, diện tích hợp lý và nhân `handheld_boost = 1.35` nếu đang cầm trên tay người. Vật thể hạng `#1` gắn `is_primary = true`.
   - **Fallback Single-Stage:** Nếu Stage 1 không tìm thấy box nào, chạy phân loại toàn ảnh và nhân độ tin cậy với `zero_det_factor = 0.55` (`pipeline = "yolo26_single_stage"`).
   - **Kiểm tra OOD tại `app.py`:** Đặt `is_ood = true` nếu `top_pred is None`, `top_pred.confidence < threshold`, hoặc danh mục đó đang bị tắt trong `rules.json` (`is_active == false`). Ghi thống kê vào `stats.json`.
4. **Ghi Lịch sử & Rule Engine tại `.NET` (`WasteScanController.ClassifyImage`):**
   - Gọi `_feedbackService.RecordScanHistoryAsync(...)`: tính `SHA-256`, upload ảnh lên R2 (`ai-scans/{yyyy/MM}`), lưu `AiScanHistory`, thưởng `1` gói phân bón/ngày nếu là Citizen và không OOD (`TreeCareShared.TryAwardDailyScanFertilizerAsync`), và tự động thêm vào `AiDatasetItems` (`LowConfidenceAuto`) nếu `isOod == true`.
   - Duyệt `aiResult.DetectedObjects`: gọi `_ruleEngine.GetSortingGuideAsync(obj.Label, ct)` (dùng `guideCache` cục bộ trong request). Nếu `objGuide == null` (danh mục bị tắt `Inactive` hoặc rule chưa `ACTIVE`), chuyển nhãn vật thể đó thành `"unknown"` (`"Loại rác chưa hỗ trợ phân loại"`).
   - Nếu `IsOutOfDistribution || TopPrediction == null || Confidence < ConfidenceThreshold` $\rightarrow$ trả `200 OK` với `MessageCode = "MSG-CLS-02"`.
   - Nếu `ruleGuide == null` cho vật thể `#1`: tìm vật thể hoạt động tiếp theo có `Confidence >= ConfidenceThreshold`; nếu không có thì đánh dấu `IsOutOfDistribution = true`, xóa `CategorySummary` và trả `"MSG-CLS-02"`.
   - Nếu hợp lệ: cập nhật lại `CategorySummary` và `DetectedCount` chỉ tính các vật thể đang hoạt động, gán `response.SortingGuide = ruleGuide` và trả `200 OK` (`"MSG-CLS-01"`).
5. **JSON Trả về mẫu (`200 OK`, `"MSG-CLS-01"`):**
```json
{
  "success": true,
  "messageCode": "MSG-CLS-01",
  "message": "Kết quả nhận diện: Nhựa tái chế (Plastic).",
  "data": {
    "scanId": "a1b2c3d4-...",
    "imageUrl": "https://pub-...r2.dev/ai-scans/2026/12/9f8e7d.jpg",
    "aiResult": {
      "success": true,
      "isOutOfDistribution": false,
      "confidenceThreshold": 0.6,
      "modelUsed": "yolo26_detect",
      "detectedCount": 1,
      "categorySummary": { "plastic": 1 },
      "topPrediction": {
        "label": "plastic",
        "confidence": 0.942,
        "displayName": "Nhựa tái chế (Plastic)"
      },
      "detectedObjects": [
        {
          "id": 1,
          "label": "plastic",
          "confidence": 0.942,
          "centerScore": 0.812,
          "isPrimary": true,
          "bbox": [120.5, 85.0, 450.2, 680.0]
        }
      ],
      "pipeline": "yolo26_unified_two_stage",
      "inferenceTimeMs": 48.2
    },
    "sortingGuide": {
      "categoryCode": "plastic",
      "categoryName": "Nhựa tái chế (Plastic)",
      "standardBinColor": "Cam",
      "preparationSteps": "1. Tráng sạch cặn...",
      "handlingAction": "Bỏ vào thùng rác màu Cam...",
      "hazardWarning": "Không trộn lẫn..."
    }
  }
}
```

### 5.2. Lịch sử Quét & Báo cáo AI Nhận diện Sai (`GET history`, `POST feedback`, `GET feedback/me`)
1. **`GET /api/v1/waste-scan/history` (`AiFeedbackService.GetMyScanHistoryAsync`):**
   - Cô lập theo `UserId` (`BR-CLS-08`), lọc theo `CategoryCode` (chuẩn hóa qua `AiCategoryNormalizer.NormalizeCode`), `FromDate`, `ToDate` (chuyển sang UTC), sắp xếp mới nhất trước và đính kèm `WasteSortingGuideDto` cho từng dòng. Trả `200 OK` (`"MSG-CLS-HISTORY-OK"`).
2. **`POST /api/v1/waste-scan/feedback` (`AiFeedbackService.SubmitFeedbackAsync`):**
   - Validate qua `SubmitFeedbackDtoValidator`.
   - Kiểm tra nhãn báo đúng `UserReportedLabel` tồn tại và đang `Active` trong `WasteCategories` (`ResolveActiveWasteCategoryAsync`, sai $\rightarrow$ `BusinessRuleException("BR-CLS-02", "MSG-GEN-01", ...)`).
   - Nếu có `ScanId`: kiểm tra trùng trong `AIFeedbackLogs` (trùng $\rightarrow$ `ConflictException("BR-CLS-05", "MSG-CLS-06", ...)`), kiểm tra `AiScanHistory` tồn tại (`NotFoundException`).
   - Lưu `AIFeedbackLog` (`Status = FeedbackStatus.Pending`) và gọi best-effort `_aiVisionClient.SubmitFeedbackAsync(...)` gửi `POST /api/v1/feedback` sang FastAPI. Trả `200 OK` (`"MSG-CLS-06"`).
3. **`GET /api/v1/waste-scan/feedback/me` (`AiFeedbackService.GetMyFeedbackReportsAsync`):** Truy vấn `AIFeedbackLogs` theo `UserId` (`BR-CLS-08`) & `status` (chuẩn hóa `Verified` $\leftrightarrow$ `"Reviewed"`), trả `PagedResult<MyAiFeedbackReportDto>`.

### 5.3. Quản trị Danh mục Rác & Luật Phân loại (`WasteCategoryController` & `WasteScanController` Rules)
1. **Tra cứu (`GET /api/v1/waste-categories` & `GET /api/v1/waste-scan/rules`):**
   - Công khai chỉ trả danh mục `Active` (và `IsRecyclable = true` trừ khi truyền `includeNonRecyclable=true`); chỉ `Admin`/`Staff` mới xem được `includeInactive=true` hoặc `detailed=true` (`SortingRuleDetailDto` kèm `DRAFT`).
2. **Tạo / Sửa / Bật-Tắt Danh mục (`RecyclerManagementService`):**
   - `CreateWasteCategoryAsync`: kiểm tra trùng `Code` (trùng $\rightarrow$ `ConflictException("BR-SRT-02", "MSG-SRT-02", ...)`), thêm `WasteCategory` (`Status = "Active"`) kèm 1 `SortingRule` ở trạng thái `"DRAFT"`, ghi `AuditLog`.
   - `UpdateWasteCategoryAsync`: cập nhật `WasteCategory`, gọi `_ruleEngine.InvalidateRuleCacheAsync(entity.Code, ct)` và ghi `AuditLog`.
   - `ToggleWasteCategoryStatusAsync`: chuyển `Active`/`Inactive` (không xóa cứng theo `BR-SRT-04`), gọi `InvalidateRuleCacheAsync` (tự gọi `AiVisionHttpClient.SyncCategoryRuleStatusAsync` sang FastAPI `PUT /api/v1/rules` để set `is_active`) và ghi `AuditLog`.
3. **Lưu & Xuất bản Luật Phân loại (`WasteRuleEngineService`):**
   - `UpsertSortingRuleAsync`: tạo mới hoặc cập nhật `SortingRule` với `Status = "DRAFT"` (`BR-SRT-03`), gỡ key khỏi `_ruleCache` để bản nháp chưa duyệt không ảnh hưởng người dùng, ghi `AuditLog`. Trả `"MSG-SRT-RULE-SAVED"`.
   - `PublishSortingRuleAsync`: kiểm tra danh mục phải đang `"Active"` (`BR-SRT-04`, `"MSG-SRT-04"`), kiểm tra đủ nội dung `PreparationSteps` & `HandlingAction` (`BR-SRT-03`, `"MSG-SRT-03"`), chuyển `Status = "ACTIVE"`, cập nhật `_ruleCache`, ghi `AuditLog`, và gọi `_aiVisionClient.SyncSortingRuleAsync(...)` (`PUT /api/v1/rules`) đồng bộ tức thời sang Python AI Service. Trả `PublishSortingRuleResultDto` (`"MSG-SRT-RULE-PUBLISHED"`).

---

## 6. Giao tiếp Liên Module & Tổng hợp `BR-*` / `MSG-*`

### 6.1. Giao tiếp Liên Module (Inter-Module Communication)

| Hướng giao tiếp | Thành phần / Module liên kết | Cơ chế & Mục đích |
| :--- | :--- | :--- |
| **M-03 $\rightarrow$ AIS (Python)** | `AiVisionHttpClient` $\leftrightarrow$ `Ecolink.AiService` (`app.py`) | Gửi ảnh phân loại (`POST /api/v1/classify`), lấy model (`GET /api/v1/models`), đồng bộ phản hồi (`POST /api/v1/feedback`) và đồng bộ luật/trạng thái (`PUT /api/v1/rules`). |
| **M-03 $\rightarrow$ M-13 (AI Curation)** | `AiFeedbackService` (`RecordScanHistoryAsync`, `SubmitFeedbackAsync`), `AiDatasetItems`, `AIFeedbackLogs` | Mọi phiên quét được lưu vào `AiScanHistories`; mẫu OOD tự động đẩy vào hàng đợi `AiDatasetItems` (`LowConfidenceAuto`); báo cáo sai tạo `AIFeedbackLog` cho Staff thẩm định tại `M-13`. |
| **M-03 $\rightarrow$ M-10 (Gamification)** | `TreeCareShared.TryAwardDailyScanFertilizerAsync` | Khi Citizen quét ảnh rác hợp lệ (không OOD, không `unknown`), tự động thưởng **+1 túi phân bón/ngày** cho Cây Ảo trong `VirtualTreeProgresses`. |
| **M-03 $\rightarrow$ M-04 / M-05 / M-06** | `WasteCategories`, `RecyclerManagementService` | Danh mục `WasteCategories` (và trạng thái `Active`/`Inactive`) là danh mục gốc dùng chung cho bảng giá thu mua (`M-04`), lọc tìm kiếm (`M-05`) và tạo đơn bàn giao (`M-06`). |
| **M-03 $\rightarrow$ M-15 (Audit) & M-02 (R2)** | `IAuditLogService`, `IFileStorageService` (`CloudflareR2StorageService`) | Lưu ảnh phiên quét lên R2 (`ai-scans/yyyy/MM`) và ghi vết bất biến `AuditLog` khi Admin thêm/sửa danh mục hoặc xuất bản `SortingRule`. |

### 6.2. Tổng hợp Quy tắc Nghiệp vụ (`BR-*`) & Mã Thông điệp (`MSG-*`)

- **Business Rules:** `BR-CLS-01`..`03` (Ngưỡng tin cậy 0.60, cờ OOD, tự nạp mẫu OOD vào hàng đợi Active Learning, kiểm tra nhãn hoạt động), `BR-CLS-05` (Chống báo sai trùng `ScanId`), `BR-CLS-07` (Kiểm tra split 70/20/10 & không trùng SHA-256 trên AI Service), `BR-CLS-08` (Cô lập lịch sử quét & báo cáo cá nhân theo `UserId`), `BR-SRT-01`..`04` (10 danh mục gốc, quản trị danh mục duy nhất, quy trình `DRAFT` $\rightarrow$ `ACTIVE`, vô hiệu hóa mềm & đồng bộ trạng thái sang AI Service).
- **Message Codes:** `MSG-CLS-01`, `MSG-CLS-02`, `MSG-CLS-03`, `MSG-CLS-04`, `MSG-CLS-05`, `MSG-CLS-06`, `MSG-CLS-HISTORY-OK`, `MSG-SRT-LIST-OK`, `MSG-SRT-CREATED`, `MSG-SRT-UPDATED`, `MSG-SRT-STATUS-UPDATED`, `MSG-SRT-RULE-LIST-OK`, `MSG-SRT-RULE-SAVED`, `MSG-SRT-RULE-PUBLISHED`, `MSG-SRT-02`, `MSG-SRT-03`, `MSG-SRT-04`, `MSG-GEN-01`, `MSG-SYS-503`.
