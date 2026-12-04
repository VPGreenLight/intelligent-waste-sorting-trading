# Tài Liệu Đặc Tả: Luồng Xử Lý AI & Cơ Chế Huấn Luyện Lại (Retrain)

> **Dự án:** EcoLink – Hệ thống hỗ trợ phân loại và kết nối thu mua rác thải tái chế thông minh (`SEP490_G141`)  
> **Phiên bản:** `3.0`  
> **Ngày cập nhật:** `2026-12-04`  
> **Tài liệu liên quan:** [Minh chứng kỹ thuật Models, Dataset, Backend & Retrain (`v1.0`)](./ai_models_dataset_backend_and_retraining_evidence.md) · [Báo cáo tổng kết huấn luyện YOLO26](./B%C3%A1o%20c%C3%A1o%20t%E1%BB%95ng%20k%E1%BA%BFt%20qu%C3%A1%20tr%C3%ACnh%20hu%E1%BA%A5n%20luy%E1%BB%87n.md) · [Module 03 AI Classification API](../api%20contact/03_module_ai_waste_classification_api.md) · [Module 11 AI Feedback & Dataset Curation API](../api%20contact/11_module_ai_misclassification_feedback_dataset_curation_api.md)  
> **Mục đích:** Trình bày đồng bộ kiến trúc AI **Unified YOLO26 Two-Stage (10 danh mục)**, luồng xử lý phân loại + lọc danh mục `Inactive`, quy trình vòng đời dữ liệu **Active Learning (`70/20/10` Sticky Stratified Split)**, cơ chế retrain và kịch bản dự phòng đúng với mã nguồn hiện hành.

---

## Mục Lục

1. [Tổng Quan Kiến Trúc AI](#1-tổng-quan-kiến-trúc-ai)
2. [Luồng Xử Lý Phân Loại Rác (AI Classification Workflow)](#2-luồng-xử-lý-phân-loại-rác-ai-classification-workflow)
3. [Luồng Xử Lý Ngoại Lệ (Exception Handling)](#3-luồng-xử-lý-ngoại-lệ-exception-handling)
4. [Vòng Đời Dữ Liệu & Data Loop (Active Learning & M-13)](#4-vòng-đời-dữ-liệu--data-loop-active-learning--m-13)
5. [Cơ Chế Huấn Luyện Lại (Retraining Mechanism)](#5-cơ-chế-huấn-luyện-lại-retraining-mechanism)
6. [Thông Số Kỹ Thuật Mô Hình (Model Technical Specifications)](#6-thông-số-kỹ-thuật-mô-hình-model-technical-specifications)
7. [Thông Số Sau Mỗi Lần Retrain (Post-Retrain Metrics)](#7-thông-số-sau-mỗi-lần-retrain-post-retrain-metrics)
8. [Use Case Liên Quan Đến AI Lifecycle](#8-use-case-liên-quan-đến-ai-lifecycle)
9. [Kịch Bản Dự Phòng (Backup & Fallback Plan)](#9-kịch-bản-dự-phòng-backup--fallback-plan)
10. [Ma Trận Trách Nhiệm (RACI Matrix)](#10-ma-trận-trách-nhiệm-raci-matrix)

---

## 1. Tổng Quan Kiến Trúc AI

### 1.1 Nguyên Tắc Thiết Kế & Phân Định 10 Danh Mục Chuẩn

EcoLink tách biệt rõ ràng hai tầng trách nhiệm:

| Thành phần | Trách nhiệm | Đặc điểm triển khai |
|:---|:---|:---|
| **AI Vision Microservice (`FastAPI v3.0.0`)** | `Image → Bounding Boxes + 10-Class Waste Label + Confidence` | Nhận diện đa vật thể **YOLO26 Two-Stage**, thay đổi qua retrain |
| **Rule Engine (`PostgreSQL 16` + `.NET 10`)** | `WasteCategory (Active/Inactive) → SortingRule + Safety Policy` | Quản lý bởi `Admin` (`A-05`, `A-06`), đồng bộ qua `PUT /api/v1/rules` mà không cần retrain |

> **Tại sao không để AI tự sinh hướng dẫn xử lý?**  
> Quy định thu gom, màu thùng rác và danh mục tạm ngưng (`Inactive`) thay đổi theo địa phương và đối tác thu mua. Việc tách Rule Engine giúp Admin bật/tắt danh mục (`PATCH /api/v1/waste-categories/{categoryId}/status`) hoặc phát hành hướng dẫn mới (`PATCH /api/v1/waste-scan/rules/{ruleId}/publish`) có hiệu lực tức thời.

**10 danh mục rác chuẩn EcoLink (`AiCategoryNormalizer.YoloClassOrder` `0..9`):**
* **5 nhóm phế liệu thương mại (`IsRecyclable = true`):** `cardboard` (`2`), `glass` (`4` — gộp xác suất `brown-glass`, `green-glass`, `white-glass`), `metal` (`5`), `paper` (`6`), `plastic` (`7`) — hỗ trợ niêm yết bảng giá thu mua, tìm vựa GPS và tạo đơn bàn giao.
* **5 nhóm chỉ áp dụng chính sách hướng dẫn xử lý (`IsRecyclable = false`):** `battery` (`0` — kèm cảnh báo rác nguy hại), `biological` (`1`), `clothes` (`3`), `shoes` (`8`), `trash` (`9`) — hiển thị hướng dẫn sơ chế/xử lý an toàn, bị chặn khỏi bảng giá và giao dịch thu mua.

### 1.2 Kiến Trúc Đa Mô Hình Hợp Nhất (`Ecolink.WebApi` + `Ecolink.AiService`)

```mermaid
flowchart TD
    Client["Client Web / Mobile (Ảnh ≤ 10 MB)"] -->|"POST /api/v1/waste-scan/classify"| Gateway["Core Backend .NET 10 (WasteScanController)"]
    Gateway -->|"Validate ≤ 10 MB, đuôi file, model ID"| HttpAI["AiVisionHttpClient (POST /api/v1/classify)"]
    HttpAI -->|"FastAPI v3.0.0 (Port 8000)"| Alias["Alias Resolver (yolov8_detect -> yolo26_detect, yolov8n -> yolo26n_cls)"]
    Alias --> MM["ModelManager (Lazy Load & Cache RAM)"]
    MM -->|"Mặc định: yolo26_detect"| S1["Stage 1: yolo26n_waste_detect.pt (640px NMS-Free) + COCO yolo26n.pt (320px)"]
    S1 -->|"Square Context Crop <= 288px"| S2["Stage 2: yolo26s_waste_cls.pt (256px True Batch 12c -> 10c)"]
    MM -->|"Single-Model / Benchmark"| Legacy["yolo26s_cls / yolo26n_cls / efficientnet_b0 / mobilenet_v3"]
    S2 --> Guards["Guards: Center-ROI + Backlit PET + Battery + Ruled-Paper + Full-Bleed OOD + is_active"]
    Legacy --> Guards
    Guards -->|"AiScanResultDto"| Gateway
    Gateway -->|"Lọc danh mục Inactive + Fallback Active Object + OOD 60%"| RuleDB["WasteRuleEngineService (PostgreSQL 16)"]
    RuleDB -->|"RecordScanHistoryAsync (SHA-256 + R2) + LowConfidenceAuto OOD"| DB[("AiScanHistories & AiDatasetItems")]
    Gateway -->|"ApiResponse<WasteScanResponseDto>"| Client
```

---

## 2. Luồng Xử Lý Phân Loại Rác (AI Classification Workflow)

### 2.1 Chi Tiết Từng Bước Đầu Cuối (End-to-End)

| Bước | Tên bước | Thành phần xử lý | Đầu vào / Ràng buộc | Đầu ra | Thời gian ước tính |
|:---:|:---|:---|:---|:---|:---:|
| **1** | Upload / Chụp ảnh | User (`Web` / `Mobile`) | `.jpg`, `.jpeg`, `.png`, `.webp`, `.bmp`; tối đa **`10 MB`** | Request `multipart/form-data` (`file`, `model?`) | < 1s |
| **2** | Validation Backend | [`WasteScanController.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.WebApi/Controllers/WasteScanController.cs) | `[RequestSizeLimit(12 MB)]`, `MaxScanImageBytes = 10 MB`, kiểm tra model hợp lệ | `byte[]` ảnh sạch hoặc `400` (`MSG-CLS-04/05/06`) | < 20ms |
| **3** | Validation & Tiền xử lý AI | [`app.py`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.AiService/app.py) | `MAX_IMAGE_SIZE_BYTES = 10 MB`, chuyển `RGB`, kiểm tra không rỗng | `PIL.Image` chuẩn hóa | < 30ms |
| **4** | Suy luận Two-Stage / Single | [`model_manager.py`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.AiService/model_manager.py) | Stage-1 `640×640` NMS-Free (+ COCO `320px` điều kiện); Stage-2 `256×256` True Batch (hoặc `224×224` cho model legacy) | `top_prediction`, `predictions[top-3]`, `detected_objects[]`, `cropped_bbox` | **`144.93 – 309.78 ms`** (warm CPU Two-Stage) |
| **5** | Guards & `is_active` AI | `ModelManager` + `app.py` | Center-Weighted ROI, `Backlit PET`, `False-Hazard Battery`, `Ruled-Paper`, `Full-Bleed OOD`, kiểm tra `rules.json.is_active` | Xác định cờ `is_ood` / `0.55x` khi `detected_count == 0` | < 10ms |
| **6** | Lọc danh mục `Inactive` & Rule Engine | `WasteScanController` + `WasteRuleEngineService` | Hydrate `SortingGuide` theo `waste_categories` (`Active`); lọc vật thể `Inactive` thành `unknown`; fallback vật thể `Active` $\ge 0.60$ | `TopPrediction` hợp lệ hoặc OOD `MSG-CLS-02`, tính lại `categorySummary` & `detectedCount` | < 30ms |
| **7** | Lưu vết & Nạp OOD Pool | `AiFeedbackService.RecordScanHistoryAsync` | Thực hiện **sau Bước 6**: băm `SHA-256`, upload `Cloudflare R2` (`ai-scans/yyyy/MM/...`), ghi `AiScanHistories` | `scanId`, `imageUrl`; nếu OOD/Confidence $< 0.60$ $\rightarrow$ tự nạp `AiDatasetItems` (`LowConfidenceAuto`) | < 80ms |
| **8** | Phản hồi & Tương tác | Frontend (`Scanner.tsx`) | `WasteScanResponseDto` (`MSG-CLS-01` hoặc `MSG-CLS-02`) | Vẽ khung đa vật thể, hiển thị hướng dẫn, nút "Báo cáo sai" | < 50ms |

### 2.2 Sơ Đồ Quyết Định Confidence, OOD & Danh Mục `Inactive`

```mermaid
flowchart TD
    AI["Kết quả AI (topPrediction, detectedObjects, threshold = 0.60)"] --> CheckOOD{"isOutOfDistribution || top.confidence < 0.60?"}
    CheckOOD -->|"Có"| MarkOOD["OOD = true, sortingGuide = null"]
    CheckOOD -->|"Không"| CheckActive{"Danh mục topPrediction có Active trong DB?"}
    CheckActive -->|"Có"| Hydrate["Gắn SortingGuide Active + lọc detectedObjects Active (>= 0.60)"]
    CheckActive -->|"Không (Inactive)"| FindAlt{"Còn vật thể phụ Active có conf >= 0.60?"}
    FindAlt -->|"Có"| Promote["Đôn vật thể Active cao nhất lên TopPrediction & IsPrimary = true"]
    FindAlt -->|"Không"| ForceOOD["Ép isOutOfDistribution = true, label = 'unknown', categorySummary = {}"]
    Hydrate --> Persist["Lưu AiScanHistory (SHA-256 + R2)"]
    Promote --> Persist
    MarkOOD --> Persist
    ForceOOD --> Persist
    Persist --> IsFinalOOD{"Cuối cùng là OOD?"}
    IsFinalOOD -->|"Có"| Enqueue["Tự động thêm vào AiDatasetItem (LowConfidenceAuto, Unlabeled)"]
    Enqueue --> Resp02["Trả 200 OK (MSG-CLS-02, sortingGuide = null)"]
    IsFinalOOD -->|"Không"| Resp01["Trả 200 OK (MSG-CLS-01, sortingGuide + đa vật thể)"]
```

---

## 3. Luồng Xử Lý Ngoại Lệ (Exception Handling)

| Mã | Kịch bản ngoại lệ | Nguyên nhân / Điều kiện | Cách Backend & AI Service xử lý | Phản hồi tới Client |
|:---:|:---|:---|:---|:---|
| **E1** | Ảnh mờ, tối hoặc góc khuất | `confidence < 0.60` (`DEFAULT_THRESHOLD = 0.60`) | Giữ nguyên ngưỡng an toàn OOD; tự lưu mẫu `LowConfidenceAuto` vào `AiDatasetItems` để Staff gán nhãn | `200 OK` (`MSG-CLS-02`, `sortingGuide = null`) — gợi ý chụp lại rõ nét hơn |
| **E2** | Vật thể lạ / ảnh nhiễu toàn khung | Out-of-Distribution hoặc khung nền $\ge 88\%$ bị Stage-2 bác bỏ (`Full-Bleed OOD Filter`) | Loại bỏ bounding box rác, giảm điểm tin cậy `0.55x` khi `detected_count == 0`, đánh dấu `isOutOfDistribution = true` | `200 OK` (`MSG-CLS-02`, `sortingGuide = null`) |
| **E3** | Ảnh chứa nhiều vật thể rác | Nhiều món rác cùng khung hình | Stage-1 (`yolo26_detect`) khoanh tất cả khung hợp lệ, xếp hạng bằng `compute_center_weighted_score`, đính kèm `sortingGuide` riêng cho từng `DetectedWasteObjectDto` | `200 OK` (`MSG-CLS-01`) — hiển thị vật thể chính `#1` + bộ đếm `categorySummary` |
| **E4** | Danh mục bị Admin tạm ngưng (`Inactive`) | Admin tắt danh mục qua `A-05` hoặc `is_active = false` ở FastAPI | FastAPI đánh dấu OOD nếu rule tắt; Backend lọc vật thể `Inactive`, đôn vật thể `Active` đạt ngưỡng lên thay hoặc chuyển OOD trước khi ghi `AiScanHistory` | `200 OK` (`MSG-CLS-02`) — thông báo loại rác hiện chưa nằm trong danh mục hỗ trợ |
| **E5** | File rỗng, sai định dạng hoặc `> 10 MB` | Vi phạm `BR-CLS-01` (`file.Length > 10 MB` / ngoài `.jpg/.jpeg/.png/.webp/.bmp`) | Chặn ngay ở `WasteScanController` (`[RequestSizeLimit(12 MB)]` & `MaxScanImageBytes`) và `app.py` (`MAX_IMAGE_SIZE_BYTES`) | `400 Bad Request` (`MSG-CLS-04` / `MSG-CLS-05`) |
| **E6** | Tham số `model` không hợp lệ | Tên model không thuộc danh sách hỗ trợ hoặc alias hợp lệ | Chặn ở `WasteScanController` trước khi gửi sang AI Service | `400 Bad Request` (`MSG-CLS-06`) kèm danh sách model hỗ trợ |
| **E7** | AI Vision Service tắt hoặc timeout | Microservice cổng `8000` không phản hồi | `AiVisionHttpClient` bắt ngoại lệ và trả `Success = false` | `400 Bad Request` (`MSG-CLS-03`: `"Không thể phân tích hình ảnh từ AI Vision Service."`), Client chuyển sang chọn danh mục thủ công |
| **E8** | User báo cáo AI nhận diện sai | Người dùng bấm phản hồi trên kết quả quét (`U-04`) | `POST /api/v1/waste-scan/feedback` chuẩn hóa nhãn qua `AiCategoryNormalizer`, kiểm tra `Active`, chặn trùng `scanId` (`409 BR-CLS-05`), đồng bộ `feedback.json` | `200 OK` (`MSG-CLS-06`) + xếp hàng đợi `Staff [REVIEW_AI]` |

---

## 4. Vòng Đời Dữ Liệu & Data Loop (Active Learning & M-13)

EcoLink vận hành vòng lặp dữ liệu khép kín **Human-in-the-Loop Active Learning** thuộc phân hệ **`M-13` / `FE-15`**, kết nối chặt chẽ giữa quét thực tế, thẩm định của Staff và đóng gói Dataset chống rò rỉ dữ liệu:

```mermaid
flowchart LR
    Scan["1. Quét ảnh AI (STT 021)\nSHA-256 + R2 Storage"] -->|"Confidence < 60% / OOD"| AutoPool["AiDatasetItems\n(LowConfidenceAuto, Unlabeled)"]
    Scan -->|"User nhấn Báo sai (STT 024)"| FeedbackQ["AIFeedbackLogs (Pending)\nChặn trùng scanId (409)"]
    FeedbackQ -->|"Staff [REVIEW_AI] (STT 149-151)\nApproveAndLabel / ApproveToQueue"| AutoPool
    FeedbackQ -->|"Reject + reviewNote >= 5 ký tự (BR-CLS-06)"| Rejected["Khóa khỏi mọi Dataset"]
    AutoPool -->|"Staff [REVIEW_AI] (STT 152-154)\nGán nhãn 10 lớp + BBox YOLO [0,1]"| Verified["AiDatasetItems (VerifiedLabeled)"]
    Verified -->|"Staff [CURATE_DATASET] (STT 155-156)\nSticky Stratified Split 70/20/10 (BR-CLS-07)"| Version["AiDatasetVersion (Published)\nPOST /api/v1/datasets/curate -> manifest.json"]
    Version -->|"Export .zip (YOLO/ImageFolder, STT 157)"| Train["Developer Retrain\n(train.py + evaluate_models.py)"]
    Train -->|"Cập nhật models/ & POST /api/v1/models/reload (STT 217)"| Deploy["Hot-Reload Zero-Downtime\nPhục vụ phiên quét mới"]
    Deploy --> Scan
```

### Chi Tiết Các Giai Đoạn & Thực Thể Dữ Liệu (`AiCurationEntities.cs`)

| Giai đoạn | Actor / Quyền | API / Công cụ thực hiện | Quy tắc toàn vẹn & CSDL |
|:---|:---|:---|:---|
| **1. Thu thập & Lưu vết (`U-01`)** | User + Hệ thống | `POST /api/v1/waste-scan/classify` (`STT 021`) | Tính `ImageSha256` (64 hex), lưu ảnh lên R2 (`ai-scans/...`), ghi `ai_scan_histories`. Nếu OOD (`< 60%`) tự nạp `ai_dataset_items` (`SourceType = LowConfidenceAuto`, khử trùng theo `ImageSha256`). |
| **2. Phản hồi lỗi (`U-04`)** | User (`[Authorize]`) | `POST /api/v1/waste-scan/feedback` (`STT 024`)<br>`GET /api/v1/waste-scan/feedback/me` (`STT 148`) | Chuẩn hóa alias qua `AiCategoryNormalizer` (`plastic_bottle`, `pin`, `organic`, `brown-glass`...), kiểm tra `WasteCategory` `Active`, chống trùng `scanId` (`409`). |
| **3. Thẩm định báo cáo (`S-01`)** | `Staff [REVIEW_AI]` / `Admin` | `GET /api/v1/staff/ai-feedback` (`STT 149-150`)<br>`PATCH /api/v1/staff/ai-feedback/{id}/review` (`STT 151`) | Hỗ trợ 3 quyết định: `ApproveAndLabel` (duyệt + gán nhãn ngay), `ApproveToQueue` (chuyển kho chờ), `Reject` (bắt buộc `reviewNote >= 5` ký tự, khóa khỏi tập train theo `BR-CLS-06`). |
| **4. Gán nhãn chuẩn (`S-02`)** | `Staff [REVIEW_AI]` / `Admin` | `GET /api/v1/staff/ai-labeling/queue` (`STT 152`)<br>`PUT /api/v1/staff/ai-labeling/{id}` (`STT 153`)<br>`POST /api/v1/staff/ai-labeling/batch-assign` (`STT 154`) | Gán `groundTruthLabel` thuộc 10 lớp YOLO (`0..9`), có thể kèm mảng `yoloAnnotations` tọa độ chuẩn hóa `[xCenter, yCenter, width, height]` trong `(0, 1]`, hoặc đánh dấu `excludeFromDataset = true`. |
| **5. Đóng gói & Chống rò rỉ (`S-03`)** | `Staff [CURATE_DATASET]` / `Admin` | `GET /api/v1/staff/ai-datasets` (`STT 155`)<br>`POST /api/v1/staff/ai-datasets/versions` (`STT 156`)<br>`GET /.../export?format=yolo\|imagefolder` (`STT 157`) | Chỉ lấy mẫu `VerifiedLabeled`; **Sticky Stratified Split `70% Train / 20% Val / 10% Test`** (`AiDatasetVersion`): mẫu cũ giữ nguyên `StickySplit`, mẫu mới chia phân tầng theo lớp; kiểm tra `imbalanceRatio <= 2.50`; đồng bộ `POST /api/v1/datasets/curate` tạo `manifest.json` (từ chối `400` nếu giao tập theo `SHA-256`). |
| **6. Retrain & Hot-Reload (`S-03`)** | Developer / Admin | [`train.py`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/train.py), [`evaluate_models.py`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/evaluate_models.py)<br>`POST /api/v1/models/reload` (`STT 217`) | Fine-tune `yolo26s-cls` (hoặc `yolo26n` detection), kiểm định blind test & mAP, đồng bộ checkpoint vào `src/Ecolink.AiService/models/`, gọi `POST /api/v1/models/reload` nạp nóng không gián đoạn dịch vụ. |

---

## 5. Cơ Chế Huấn Luyện Lại (Retraining Mechanism)

### 5.1 Phương Thức: Huấn Luyện Theo Đợt (Batch Retraining) – Bán Tự Động

EcoLink áp dụng **Batch Retraining theo phiên bản (`AiDatasetVersion`)** thay vì tự động retrain liên tục:

| Tiêu chí | Auto-Retraining liên tục | Batch Retraining có kiểm soát (EcoLink ✓) |
|:---|:---|:---|
| Chất lượng nhãn | Rủi ro nhiễm nhãn sai / spam | Chỉ mẫu `VerifiedLabeled` qua `Staff [REVIEW_AI]` được đóng gói |
| Tính tái lập & Chống rò rỉ | Khó kiểm soát data leakage | Gắn phiên bản `AiDatasetVersion` + `StickySplit 70/20/10` theo `SHA-256` + `dHash 8×8` |
| Tài nguyên phần cứng | Tốn GPU 24/7 | Chỉ sử dụng GPU (Kaggle T4 / RTX) khi kích hoạt đợt retrain |
| Rollback | Khó quay lui trọng số | Đổi file trong `models/` + gọi `POST /api/v1/models/reload` |

### 5.2 Điều Kiện Kích Hoạt Một Đợt Retrain Mới

| Điều kiện kích hoạt | Ngưỡng khuyến nghị | Ý nghĩa vận hành |
|:---|:---|:---|
| Số mẫu `VerifiedLabeled` mới tích lũy | $\ge 200$ ảnh (hoặc khi thiếu mẫu ở `weakestCategory`) | Đủ dữ liệu cải thiện biên phân tách và cân bằng `imbalanceRatio <= 2.50` |
| Tỷ lệ phản hồi sai / OOD tăng cao | $\ge 10\%$ lượt quét trong 30 ngày hoặc `ood_rate_percent` tăng bất thường trên `/api/v1/stats` | Dấu hiệu lệch phân phối dữ liệu thực tế (Concept / Data Drift) |
| Thay đổi danh mục từ Admin (`A-05`) | Khi Admin thêm danh mục mới ngoài 10 lớp hiện tại | Cần bổ sung mẫu và huấn luyện lại đầu ra mô hình |
| Bảo trì định kỳ | Tối thiểu 1 lần / quý | Cập nhật ánh sáng, bao bì mới trên thị trường |

### 5.3 Quy Trình 4 Pha Huấn Luyện Lại Chi Tiết

```text
+-------------------------------------------------------------------------+
|               QUY TRÌNH HUẤN LUYỆN LẠI YOLO26 (RETRAIN LOOP)            |
+-------------------------------------------------------------------------+
| Pha 1: ĐÓNG GÓI & XUẤT DỮ LIỆU (Staff [CURATE_DATASET] - STT 156, 157)  |
|   1. Tạo AiDatasetVersion với Sticky Stratified Split 70 / 20 / 10      |
|   2. Kiểm tra ImbalanceRatio (<= 2.50) & không rò rỉ SHA-256            |
|   3. Đồng bộ manifest.json sang FastAPI (POST /api/v1/datasets/curate)  |
|   4. Xuất file .zip (format=yolo kèm data.yaml 10 lớp hoặc imagefolder) |
+------------------------------------+------------------------------------+
                                     |
                                     v
+-------------------------------------------------------------------------+
| Pha 2: HUẤN LUYỆN MÔ HÌNH (train.py / Kaggle Tesla T4 GPU)              |
|   - Stage-2 Classifier (yolo26s-cls):                                   |
|     imgsz=256, AdamW (lr0=0.0005, lrf=0.01), cos_lr=True, dropout=0.1,  |
|     erasing=0.1, hsv_s=0.3, hsv_v=0.3, degrees=15.0, patience=12        |
|   - Stage-1 Detector (nếu retrain box từ format=yolo):                  |
|     python train.py --task detect --data data.yaml --imgsz 640          |
+------------------------------------+------------------------------------+
                                     |
                                     v
+-------------------------------------------------------------------------+
| Pha 3: ĐÁNH GIÁ & NGHIỆM THU (evaluate_models.py & Blind Test)          |
|   1. Đánh giá Stage-1 (mAP@0.5 >= 88%), Stage-2 (Val + 10% Blind Test)  |
|   2. Đối chiếu chéo 5 mô hình trên TrashNet Val (508 ảnh)               |
|   3. Kiểm tra 6 ảnh thực tế + nhiễu OOD qua FastAPI Two-Stage CPU       |
+------------------------------------+------------------------------------+
                                     |
                                     v
+-------------------------------------------------------------------------+
| Pha 4: TRIỂN KHAI & HOT-RELOAD (Zero-Downtime Deployment)               |
|   1. Copy checkpoint tốt nhất vào src/Ecolink.AiService/models/         |
|   2. Gọi POST /api/v1/models/reload để xóa cache RAM và nạp trọng số    |
|   3. Smoke test GET /health, GET /api/v1/models, POST /api/v1/classify  |
|   4. Nếu FAIL tiêu chí -> khôi phục checkpoint cũ và reload lại         |
+-------------------------------------------------------------------------+
```

---

## 6. Thông Số Kỹ Thuật Mô Hình (Model Technical Specifications)

### 6.1 Thông Tin Kiến Trúc & Dữ Liệu Chung

| Thông số | Giá trị triển khai thực tế |
|:---|:---|
| **Framework & Runtime** | PyTorch 2.x + Ultralytics (`YOLO26` End-to-End NMS-Free & DFL-Free) + Torchvision (Legacy benchmark) |
| **AI Serving** | Python 3.11 + FastAPI (`Ecolink.AiService v3.0.0`, Port `8000`) |
| **Số lượng model đăng ký** | **`5` models** (`yolo26_detect`, `yolo26s_cls`, `yolo26n_cls`, `efficientnet_b0`, `mobilenet_v3`) + **5 aliases** (`yolov8_detect`, `yolo26`, `yolo26s`, `yolov8n`, `yolo26n`) |
| **Hệ thống nhãn** | **10 danh mục chuẩn EcoLink (`0..9`)**, huấn luyện Stage-2 trên **12 lớp Garbage Classification** (gộp 3 màu thủy tinh thành `glass`) |
| **Kích thước ảnh đầu vào** | Stage-1 Detect: `640×640` (COCO phụ trợ: `320×320`) · Stage-2 `yolo26s_cls`: `256×256` · `yolo26n_cls`/Legacy: `224×224` |
| **Bộ dữ liệu huấn luyện** | **12 lớp đa nền (lọc trùng SHA-256 + gom nhóm dHash `8×8`, cắt trần `1,050` ảnh/lớp):** `7,708` train / `1,542` val / `1,045` blind test; cộng tập đối chiếu TrashNet `508` val |

### 6.2 Chi Tiết 5 Mô Hình Trong `ModelManager`

| Thuộc tính | `yolo26_detect` *(Mặc định)* | `yolo26s_cls` | `yolo26n_cls` | `mobilenet_v3` *(Legacy)* | `efficientnet_b0` *(Legacy)* |
|:---|:---:|:---:|:---:|:---:|:---:|
| **Kiến trúc** | YOLO26n Detect + YOLO26s-cls Two-Stage | YOLO26-cls (`C3k2` + `C2PSA`) | YOLO26-cls Nano | Depthwise Separable CNN | Compound Scaling CNN |
| **Tệp trọng số chính** | `yolo26n_waste_detect.pt` (+ `yolo26s_waste_cls.pt`) | `yolo26s_waste_cls.pt` | `yolo26n_waste_cls.pt` | `mobilenet_v3_best.pth` | `efficientnet_b0_best.pth` |
| **Số tham số** | `2.58M` (Detect) + `5.46M` (Cls) | `5.46M` | `1.52M` | `2.54M` | `5.29M` |
| **Dung lượng checkpoint** | `5.19 MB` (+ `10.54 MB`) | `10.54 MB` | `3.05 MB` | `5.94 MB` | `15.60 MB` |
| **Độ phân giải suy luận** | `640px` $\rightarrow$ `256px` | `256 × 256` | `224 × 224` | `224 × 224` | `224 × 224` |
| **Vai trò thực tế** | Pipeline chính cho app & web | Phân loại chi tiết 12c $\rightarrow$ 10c | Webcam/xử lý lô tốc độ cao | Đối chiếu thiết bị nhúng | Đối chiếu ảnh tĩnh 6 lớp cũ |

### 6.3 Siêu Tham Số & Augmentation (`train.py`)

| Tham số / Kỹ thuật | Cấu hình Stage-2 (`train_classify`) | Cấu hình Stage-1 (`train_detect`) |
|:---|:---|:---|
| **Optimizer & LR** | `AdamW`, `lr0 = 0.0005`, `lrf = 0.01`, `cos_lr = True` | `AdamW`, `cos_lr = True` |
| **Regularization & Early Stop** | `dropout = 0.1`, `erasing = 0.1`, `patience = 12` (Kaggle `epochs = 40`, đạt đỉnh epoch `26`) | `epochs = 30` (mặc định), `batch = 16`, `imgsz = 640` |
| **Data Augmentation** | `hsv_s = 0.3`, `hsv_v = 0.3`, `degrees = 15.0` | Chuẩn augmentation phát hiện vật thể Ultralytics |
| **Phân chia chống rò rỉ** | `SHA-256` + `dHash 8×8` (Kaggle `75/15/10`); dữ liệu M-13 Curation dùng **Sticky Stratified `70/20/10`** | Xuất định dạng `YOLO` kèm `data.yaml` 10 lớp |

---

## 7. Thông Số Sau Mỗi Lần Retrain (Post-Retrain Metrics)

### 7.1 Baseline Nghiệm Thu Thực Tế (Phiên Bản Hiện Tại – `YOLO26 Unified v3.0`)

1. **Stage-1 Object Detector (`yolo26n_waste_detect.pt`, `5.19 MB`, `640×640`):**
   * **`mAP@0.5 = 90.78%`**, **`mAP@0.5:0.95 = 83.27%`**, **`Precision = 84.71%`**, **`Recall = 85.28%`**.
2. **Stage-2 Classifier (`yolo26s_waste_cls.pt`, `10.54 MB`, `256×256`, 12 lớp $\rightarrow$ 10 danh mục):**
   * **Validation Set (`1,542` ảnh):** `Top-1 Accuracy = 97.10%`, `Top-5 Accuracy = 99.8%` (tốt nhất tại epoch 26).
   * **Blind Test độc lập (`1,045` ảnh chưa từng dùng khi train/val):** **`96.17%`** (đủ 12 lớp chi tiết) / **`96.65%`** (khi gộp về 6 nhóm chuẩn).
3. **Đo tốc độ End-to-End Two-Stage trên CPU (`Ecolink.AiService v3.0.0`):**
   * Thời gian xử lý thực tế các ca kiểm thử đa vật thể & ảnh 12MP (`Chai nhựa.jpg`, `Chai nhựa lỗi Carton.jpg`, `Chai nhựa lỗi Thủy tinh.jpg`, `giấy bìa cứng.jpg`, `giấy.jpg`): **`144.93 – 309.78 ms`**.
4. **Bảng đối chiếu chéo 5 mô hình trên tập cũ TrashNet Validation (`508` ảnh, CPU Intel Core i9-12900KF):**

| Chỉ số | `YOLO26s-cls (12c, 256px)` | `YOLO26n-cls (224px)` | `YOLOv8n-cls` | `MobileNetV3-Small` | `EfficientNet-B0` |
|:---|:---:|:---:|:---:|:---:|:---:|
| **Top-1 Acc (TrashNet 508 val)** | 91.73% | 89.37% | 91.73% | 91.14% | **92.32%** |
| **Cardboard** | **98.8%** | 91.4% | 90.1% | 96.3% | 91.4% |
| **Glass** | **94.1%** | 81.2% | 88.1% | 82.2% | 85.1% |
| **Metal** | 96.3% | 91.5% | 97.6% | 90.2% | **98.8%** |
| **Paper** | 96.6% | 95.0% | 95.8% | 95.8% | **97.5%** |
| **Plastic** | **97.9%** | 90.7% | 88.7% | 94.8% | 91.8% |
| **Trash (TrashNet 28 ảnh)** | 7.1% *(phân chi tiết sang `plastic`/`paper`)* | 78.6% | **85.7%** | 78.6% | 82.1% |
| **Latency 1-ảnh CPU** | 43.57 ms | **25.95 ms** | 29.20 ms | 30.95 ms | 67.79 ms |

*(Chi tiết phân tích từng ca kiểm thử thực tế xem tại [Báo cáo tổng kết quá trình huấn luyện.md](./B%C3%A1o%20c%C3%A1o%20t%E1%BB%95ng%20k%E1%BA%BFt%20qu%C3%A1%20tr%C3%ACnh%20hu%E1%BA%A5n%20luy%E1%BB%87n.md).)*

### 7.2 Mẫu Báo Cáo Ghi Nhận Sau Mỗi Lần Retrain

| Mục ghi nhận | Giá trị / Định dạng |
|:---|:---|
| **Dataset Version (`AiDatasetVersion`)** | `versionCode` (VD: `v1.2.0`), `TotalSamples`, `Train/Val/Test (70/20/10)`, `ImbalanceRatio` |
| **Model được retrain** | `yolo26_detect` (`yolo26n_waste_detect.pt`) / `yolo26s_cls` (`yolo26s_waste_cls.pt`) / `yolo26n_cls` |
| **Chỉ số Stage-1 (nếu train detect)** | `mAP@0.5`, `mAP@0.5:0.95`, `Precision`, `Recall` |
| **Chỉ số Stage-2 (nếu train cls)** | `Val Top-1 Acc`, `Blind Test Acc (12c & 10c)`, Δ so với bản trước |
| **Độ chính xác từng nhóm (10 lớp)** | Bảng chi tiết 10 danh mục (`battery` .. `trash`) |
| **Inference Latency (Two-Stage CPU)** | Độ trễ trung bình & dải `min – max` (ms) |
| **Kết quả Smoke Test & Quyết định** | PASS / FAIL (nếu FAIL $\rightarrow$ Rollback checkpoint cũ) |

### 7.3 Tiêu Chí Chấp Nhận Model Mới (Acceptance Criteria)

| # | Tiêu chí | Ngưỡng bắt buộc | Hành động khi FAIL |
|:---:|:---|:---|:---|
| **1** | Stage-1 `mAP@0.5` | $\ge 88.0\%$ và không thấp hơn bản cũ (`90.78%`) | Điều chỉnh augmentation / cân bằng box và train lại |
| **2** | Stage-2 Blind Test Accuracy | $\ge$ Accuracy bản hiện hành (`96.17%` 12c) | Kiểm tra nhãn nhiễu từ `AiDatasetItems`, rollback |
| **3** | Accuracy từng danh mục (10 lớp) | Không lớp nào tụt $> 3\%$ so với bản cũ | Bổ sung mẫu cho `weakestCategory` và retrain |
| **4** | Độ trễ Two-Stage CPU | $\le 350\text{ ms}$ (bảo toàn mức `< 310 ms`) | Kiểm tra kích thước ảnh `imgsz` / batch inference |
| **5** | Smoke Test E2E + OOD | Đạt 100% các ca mẫu (`plastic`, `cardboard`, `paper`, `SYNTHETIC_NOISE_OOD`) | Khôi phục checkpoint cũ + gọi `POST /api/v1/models/reload` |

---

## 8. Use Case Liên Quan Đến AI Lifecycle

| Mã SRS | Tên Use Case | Actor & Quyền | API Chính & Mô Tả Ngắn |
|:---:|:---|:---|:---|
| **`U-01`..`U-03`** | Quét rác AI & Xem hướng dẫn phân loại | Citizen / Recycler (`[Authorize]`) | `POST /api/v1/waste-scan/classify`, `GET /api/v1/waste-scan/rules`, `GET /api/v1/waste-scan/history`, `GET /api/v1/waste-categories` — nhận diện đa vật thể, lọc `Inactive`, lưu `SHA-256` & R2. |
| **`U-04`** | Báo cáo AI phân loại sai & Theo dõi | Citizen / Recycler (`[Authorize]`) | `POST /api/v1/waste-scan/feedback`, `GET /api/v1/waste-scan/feedback/me` — gửi nhãn đúng đề xuất, chuẩn hóa 10 lớp YOLO, chống gửi trùng `scanId`. |
| **`S-01`** | Duyệt báo cáo phân loại sai | `Staff [REVIEW_AI]` / `Admin` | `GET /api/v1/staff/ai-feedback`, `GET /.../{id}`, `PATCH /.../{id}/review` — quyết định `ApproveAndLabel`, `ApproveToQueue` hoặc `Reject` (`BR-CLS-06`). |
| **`S-02`** | Gán nhãn Ground-Truth & Mẫu OOD `< 60%` | `Staff [REVIEW_AI]` / `Admin` | `GET /api/v1/staff/ai-labeling/queue`, `PUT /api/v1/staff/ai-labeling/{id}`, `POST /api/v1/staff/ai-labeling/batch-assign` — gán nhãn 10 lớp & box YOLO `[0, 1]`. |
| **`S-03`** | Đóng gói Dataset & Nạp nóng Model | `Staff [CURATE_DATASET]` / `Admin` / Dev | `GET /api/v1/staff/ai-datasets`, `POST /api/.../versions` (`70/20/10`), `GET /.../export`, `POST /api/v1/datasets/curate`, `POST /api/v1/models/reload`. |
| **`A-05` & `A-06`** | Quản trị Danh mục rác & Rule Engine | `Admin` | `POST/PUT/PATCH /api/v1/waste-categories*`, `PUT /api/v1/waste-scan/rules/{id}`, `PATCH /.../publish` — cập nhật luật và đồng bộ `PUT /api/v1/rules` (`is_active`). |

---

## 9. Kịch Bản Dự Phòng (Backup & Fallback Plan)

### 9.1 Fallback Đa Tầng Khi Gặp Sự Cố

| Tình huống sự cố | Cơ chế dự phòng trong mã nguồn | Hành vi đảm bảo an toàn |
|:---|:---|:---|
| AI Service quá tải / ngoại tuyến khi quét | `AiVisionHttpClient` bắt timeout/HTTP error | Trả `400 MSG-CLS-03`; Frontend chuyển người dùng sang chọn danh mục thủ công từ `/api/v1/waste-categories`. |
| AI Service ngoại tuyến khi đóng gói Dataset / Publish Rule | Try-catch cô lập ở `AiFeedbackService` & `WasteScanController` | Dữ liệu vẫn lưu trạng thái `Published` / `ACTIVE` trong PostgreSQL kèm trường cảnh báo `aiSyncWarning` để đồng bộ lại sau. |
| Thiếu tệp trọng số mới trong `models/` | `ModelManager._resolve_weight_path` có chuỗi `fallback_files` | `yolo26_detect`: `yolo26n_waste_detect.pt` $\rightarrow$ `yolov8n_waste_detect.pt` $\rightarrow$ `yolo26n.pt`.<br>`yolo26s_cls`: `yolo26s_waste_cls.pt` $\rightarrow$ `yolo26n_waste_cls.pt` $\rightarrow$ `best.pt`. |
| Model mới sau retrain giảm chất lượng | Hot-swap tệp trọng số + `POST /api/v1/models/reload` | Xóa cache `ModelManager._loaded_models` trong RAM và quay lại trọng số ổn định trước đó mà không cần build lại Backend. |

### 9.2 Cấu Trúc Lưu Trữ Trọng Số Hiện Hành (`src/Ecolink.AiService/models/`)

```text
src/Ecolink.AiService/models/
├── yolo26n_waste_detect.pt    (5.19 MB — Stage-1 Detector chính)
├── yolo26s_waste_cls.pt       (10.54 MB — Stage-2 Classifier 12c -> 10c chính)
├── yolo26n_waste_cls.pt       (3.05 MB — YOLO26 Nano Classifier + fallback Stage-2)
├── yolo26n.pt                 (5.29 MB — COCO container detector bổ trợ + fallback Stage-1)
├── yolov8n_waste_detect.pt    (48.84 MB — Legacy detector fallback)
├── efficientnet_b0_best.pth   (15.60 MB — Benchmark Torchvision)
├── mobilenet_v3_best.pth      (5.94 MB — Benchmark Torchvision)
└── best.pt                    (2.84 MB — Legacy YOLOv8n fallback)
```

---

## 10. Ma Trận Trách Nhiệm (RACI Matrix)

| Hoạt động | User (`Citizen`/`Recycler`) | Staff `[REVIEW_AI]` | Staff `[CURATE_DATASET]` | Developer | Admin |
|:---|:---:|:---:|:---:|:---:|:---:|
| Chụp / upload ảnh phân loại rác (`U-01`) | **R** | – | – | – | – |
| Gửi báo cáo AI nhận diện sai (`U-04`) | **R** | I | – | – | – |
| Thẩm định báo cáo & gán nhãn + Box YOLO (`S-01`, `S-02`) | I | **R/A** | I | – | I |
| Đóng gói `AiDatasetVersion` `70/20/10` & xuất `.zip` (`S-03`) | – | C | **R/A** | I | A |
| Chạy `train.py` & `evaluate_models.py` | – | – | I | **R/A** | I |
| Triển khai trọng số & `POST /api/v1/models/reload` | – | – | C | **R** | **A** |
| Rollback trọng số khi suy giảm hiệu năng | – | – | I | **R** | **A** |
| Bật/tắt danh mục (`A-05`) & phát hành Rule Engine (`A-06`) | I | I | I | – | **R/A** |
| Theo dõi thống kê `/api/v1/stats` & KPI | – | **R** | **R** | **R** | **R/A** |

> **R** = Responsible (Thực hiện) · **A** = Accountable (Chịu trách nhiệm cuối) · **C** = Consulted (Tham vấn) · **I** = Informed (Được thông báo)

---

## Phụ Lục: Mapping Yêu Cầu Hội Đồng $\rightarrow$ Tài Liệu

| Yêu cầu từ Hội đồng | Phần đáp ứng trong tài liệu |
|:---|:---|
| Mô hình hóa Pipeline AI Two-Stage rõ ràng hơn | §1, §2 (Kiến trúc `.NET 10` + `FastAPI v3.0.0` + Sơ đồ quyết định `Inactive` & OOD 60%) |
| Thông số huấn luyện + kết quả testing thực tế | §6, §7 (Stage-1 `90.78% mAP@0.5`, Stage-2 `97.10%` val / `96.17%` blind test, CPU `144.93–309.78 ms`) |
| Bổ sung luồng retrain vào sơ đồ nghiệp vụ | §4, §5 (Vòng đời dữ liệu Active Learning `M-13` + Quy trình retrain 4 pha) |
| Actor chịu trách nhiệm retrain theo đợt | §5.1, §10 (`Batch Retraining` + RACI với `Staff [REVIEW_AI]` / `[CURATE_DATASET]` / `Admin` / `Dev`) |
| Use Case / Luồng Retrain AI đồng bộ SRS | §8 (`U-01..U-04`, `S-01`, `S-02`, `S-03`, `A-05`, `A-06`) |
| Cơ chế retrain & chia tập chống rò rỉ dữ liệu | §4, §5.1 (`Sticky Stratified Split 70/20/10` theo `SHA-256` + `dHash 8×8`, `BR-CLS-07`) |
| Thông số kỹ thuật cụ thể (siêu tham số, thời gian suy luận) | §6.2, §6.3, §7.1 (`train.py`, `evaluate_models.py`, latency đo trực tiếp) |
| Kịch bản dự phòng khi ảnh mờ/tối/vật lạ/danh mục tắt | §3, §9 (Exception `E1–E8` + chuỗi `fallback_files` + hot-reload rollback) |
| Flow Confidence < 60% & Nạp OOD tự động | §2.2, §3 (`LowConfidenceAuto` vào `AiDatasetItem` + `MSG-CLS-02`) |
