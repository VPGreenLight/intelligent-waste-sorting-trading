# TÀI LIỆU LUỒNG CODE MODULE M-03 & AIS: NHẬN DIỆN RÁC AI & RULE ENGINE PHÂN LOẠI

**Mã Module:** `M-03` (`FE-03`: `G-01`, `U-02`, `U-03`, `A-05`, `A-06`) & `AIS` (Dedicated AI Vision Service)  
**Vai trò tham gia (RBAC):** `Public / AllowAnonymous` (`GET models`, `GET rules`, `GET waste-categories`), `Authenticated` (`POST classify`, `GET history`, `POST/GET feedback`), `Admin Only` (`PUT/PATCH rules`, `POST/PUT/PATCH waste-categories`).

---

## 1. Bản đồ Thành phần Mã nguồn theo Clean Architecture & AI Service

| Tầng / Dịch vụ | Thành phần | Đường dẫn tương đối |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `WasteScanController`, `WasteCategoryController` | `src/Ecolink.Backend/Ecolink.WebApi/Controllers/WasteScanController.cs`, `WasteCategoryController.cs` |
| **`Ecolink.Application`** | `IAiVisionClient`, `IWasteRuleEngineService`, `WasteScanDtos`, `WasteCatalogValidators` | `src/Ecolink.Backend/Ecolink.Application/Interfaces/ApplicationInterfaces.cs`, `Dtos/WasteScanDtos.cs` |
| **`Ecolink.Infrastructure`** | `AiVisionHttpClient`, `WasteRuleEngineService`, `AiCategoryNormalizer`, `AiFeedbackService`, `RecyclerManagementService` | `src/Ecolink.Backend/Ecolink.Infrastructure/Services/AiVisionHttpClient.cs`, `WasteRuleEngineService.cs`, `AiCategoryNormalizer.cs` |
| **`Ecolink.Domain`** | `WasteCategory`, `SortingRule`, `AiScanHistory` | `src/Ecolink.Backend/Ecolink.Domain/Entities/WasteEntities.cs`, `AiCurationEntities.cs` |
| **`Ecolink.AiService` (Python)** | `app.py` (FastAPI), `model_manager.py` (Unified YOLO26 Two-Stage Engine) | `src/Ecolink.AiService/app.py`, `src/Ecolink.AiService/model_manager.py` |

---

## 2. Sơ đồ Luồng Nhận diện Ảnh AI Hai Giai đoạn (Two-Stage YOLO26 + Rule Engine)

```mermaid
sequenceDiagram
    autonumber
    actor User
    participant Ctrl as WasteScanController
    participant Client as AiVisionHttpClient
    participant FastAPI as Ecolink.AiService (FastAPI)
    participant MM as ModelManager (YOLO26)
    participant Rule as WasteRuleEngineService
    participant Hist as AiFeedbackService
    participant DB as PostgreSQL

    User->>Ctrl: POST /api/v1/waste-scan/classify (file + model="yolo26_detect")
    Ctrl->>Ctrl: Kiểm tra định dạng (.jpg/.png/.webp/.bmp) & model hợp lệ
    Ctrl->>Client: ClassifyWasteAsync(stream, fileName, model)
    Client->>FastAPI: POST /api/v1/classify (multipart/form-data)
    FastAPI->>MM: Stage 1: yolo26n_waste_detect.pt + COCO yolo26n.pt (lọc person, merge boxes)
    MM->>MM: Crop +6% padding -> Stage 2: yolo26s_cls.pt (batch 10 classes)
    MM->>MM: _deduplicate_candidates -> compute_center_weighted_score -> OOD (< 0.60)
    FastAPI-->>Client: AiScanResultDto (DetectedObjects[], PredictedLabel, Confidence, IsOod)

    Client-->>Ctrl: AiScanResultDto
    Ctrl->>Hist: RecordScanHistoryAsync (SHA-256, upload R2, lưu AiScanHistory, auto-enqueue OOD)
    Ctrl->>Rule: GetSortingGuideAsync(categoryCode) (ConcurrentDictionary + DB Fallback)
    Ctrl-->>User: HTTP 200 ApiResponse<WasteScanResponseDto> (MSG-CLS-01..06)
```

---

## 3. Chi tiết Luồng Code Từng Chức năng Cốt lõi

### 3.1. Phân loại Rác đa vật thể (`WasteScanController.ClassifyImage`)
1. **Tiếp nhận & Validate đầu vào (`POST /api/v1/waste-scan/classify`):**
   - Cho phép các đuôi ảnh `.jpg`, `.jpeg`, `.png`, `.webp`, `.bmp`.
   - Danh sách model hợp lệ: `yolo26_detect` (mặc định), `yolo26s_cls`, `yolo26n_cls`, `yolo26s`, `yolo26n`, `yolo26`, `yolov8_detect`, `mobilenet_v3`, `efficientnet_b0`, `yolov8n`.
2. **Gọi Dedicated AI Service (`AiVisionHttpClient` $\rightarrow$ `FastAPI app.py`):**
   - Pipeline **Unified YOLO26 Two-Stage (`ModelManager`)**:
     - **Stage 1 (Detection):** Chạy `yolo26n_waste_detect.pt` kết hợp mô hình phụ trợ COCO `yolo26n.pt` (lọc bỏ vùng người/tay và bổ sung gợi ý vật thể trong suốt), gộp các box bị tách dọc (`_merge_vertically_split_boxes`).
     - **Stage 2 (Classification):** Cắt vùng ảnh kèm **+6% square padding** (`_crop_with_padding`), chạy `yolo26s_cls.pt` hàng loạt trên 10 nhãn rác chuẩn (`AiCategoryNormalizer.YoloClassOrder`: `plastic`, `paper`, `glass`, `metal`, `cardboard`, `trash`, `battery`, `biological`, `clothes`, `shoes`).
     - **Ranking & OOD:** Khử trùng lặp ứng viên (`_deduplicate_candidates`), chấm điểm ưu tiên vật thể gần tâm khung ngắm (`compute_center_weighted_score`), phát hiện fallback single-stage nếu Stage 1 có 0 box, và gắn cờ **Out-of-Distribution (`IsOod = true`)** khi `confidence < threshold` (mặc định `0.60`) hoặc danh mục đang bị tắt (`is_active == false`).
3. **Hậu xử lý & Rule Engine tại `.NET`:**
   - Chuẩn hóa mã danh mục qua `AiCategoryNormalizer.NormalizeCode`.
   - `WasteRuleEngineService.GetSortingGuideAsync`: Đọc từ cache `ConcurrentDictionary<string, WasteSortingGuideDto>` hoặc DB (`WasteCategories` + `SortingRules`) để ghép hướng dẫn phân loại (màu thùng, các bước sơ chế, cảnh báo nguy hại, có tái chế hay không).
   - `AiFeedbackService.RecordScanHistoryAsync`: Băm SHA-256, lưu ảnh lên R2, ghi `AiScanHistory` và tự động đưa các mẫu OOD / độ tin cậy thấp vào hàng đợi `AiDatasetItems` phục vụ Active Learning (`M-13`).
   - Trả về `WasteScanResponseDto` với các mã thông điệp `MSG-CLS-01..06`.

### 3.2. Quản trị Danh mục Rác & Luật Phân loại (`WasteCategoryController` & `WasteScanController`)
- **Khởi tạo 10 danh mục gốc (`WasteRuleEngineService.DefaultSeeds`):** `plastic`, `paper`, `glass`, `metal`, `cardboard`, `trash`, `battery`, `biological`, `clothes`, `shoes`.
- **Quản trị Danh mục (`WasteCategoryController` — `/api/v1/waste-categories`):**
  - `GET /`: Công khai trả danh mục đang hoạt động (`includeInactive` chỉ áp dụng cho Admin/Staff).
  - `POST /`, `PUT /{categoryId}`, `PATCH /{categoryId}/status` (`Admin Only`): Tạo mới (tự tạo kèm 1 `SortingRule` bản `DRAFT`), cập nhật, bật/tắt trạng thái; tự ghi `AuditLog` và gọi `InvalidateRuleCacheAsync()`.
- **Quản trị Rule Engine (`WasteScanController`):**
  - `GET /api/v1/waste-scan/rules`: Trả `SortingRuleDetailDto` nếu `detailed=true` và caller là Admin/Staff, ngược lại trả `WasteSortingGuideDto`.
  - `PUT /api/v1/waste-scan/rules/{categoryId}` (`Admin`): Lưu cấu hình luật ở trạng thái `DRAFT`, xóa cache và ghi `AuditLog`.
  - `PATCH /api/v1/waste-scan/rules/{ruleId}/publish` (`Admin`): Chuyển trạng thái sang `ACTIVE`, cập nhật cache, ghi `AuditLog`, và gọi `IAiVisionClient.SyncSortingRuleAsync` gửi `PUT /api/v1/rules` sang Python FastAPI để đồng bộ quy tắc tức thời.

---

## 4. Tổng hợp Quy tắc Nghiệp vụ & Mã Thông điệp (`BR-*`, `MSG-*`)

- **Business Rules:** `BR-SRT-01` (Quy tắc xử lý 10 danh mục rác), `BR-SRT-02` (Quản lý danh mục & trạng thái tái chế), `BR-SRT-03` (Xuất bản Rule Engine từ Draft -> Active), `BR-SRT-04` (Đồng bộ danh mục tắt sang AI & đơn thu gom), `BR-CLS-01..03` (Ngưỡng tin cậy & cờ OOD), `BR-CLS-07` (Kiểm tra split 70/20/10 & không trùng SHA-256 trên AI Service).
- **Message Codes:** `MSG-CLS-01`, `MSG-CLS-02`, `MSG-CLS-03`, `MSG-CLS-04`, `MSG-CLS-05`, `MSG-CLS-06`, `MSG-CLS-HISTORY-OK`, `MSG-SRT-LIST-OK`, `MSG-SRT-CREATED`, `MSG-SRT-UPDATED`, `MSG-SRT-STATUS-UPDATED`, `MSG-SRT-RULE-LIST-OK`, `MSG-SRT-RULE-SAVED`, `MSG-SRT-RULE-PUBLISHED`, `MSG-SRT-02`, `MSG-SRT-03`, `MSG-SRT-04`, `MSG-GEN-01`.
