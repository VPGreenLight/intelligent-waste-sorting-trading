# TÀI LIỆU LUỒNG CODE MODULE M-13: PHẢN HỒI AI NHẬN DIỆN SAI, GÁN NHÃN & ĐÓNG GÓI DATASET HUẤN LUYỆN

**Mã Module:** `M-13` (`FE-15`: `U-04`, `S-01`, `S-02`, `S-03`)  
**Vai trò tham gia (RBAC):** `Authenticated` (`POST /api/v1/waste-scan/feedback`, `GET /api/v1/waste-scan/feedback/me`), `Staff / Admin` có quyền `REVIEW_AI` (`StaffAiFeedbackController`) và `CURATE_DATASET` (`StaffDatasetCurationController`).

---

## 1. Bản đồ Thành phần Mã nguồn theo Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `WasteScanController` (`SubmitFeedback`, `GetMyFeedbackReports`), `StaffAiFeedbackController`, `StaffDatasetCurationController` | `Ecolink.WebApi/Controllers/WasteScanController.cs`, `StaffAiFeedbackController.cs`, `StaffDatasetCurationController.cs` |
| **`Ecolink.Application`** | `IAiFeedbackService`, `IAiDatasetCurationService`, `IAiVisionClient`, `AiCurationDtos`, `AiCurationValidators` | `Ecolink.Application/Interfaces/IAiCurationServices.cs`, `Dtos/AiCurationDtos.cs`, `Validators/AiCurationValidators.cs` |
| **`Ecolink.Infrastructure`** | `AiFeedbackService`, `AiDatasetCurationService`, `AiDatasetExportBuilder`, `AiVisionHttpClient`, `AiCategoryNormalizer`, `CloudflareR2StorageService` | `Ecolink.Infrastructure/Services/AiFeedbackService.cs`, `AiDatasetCurationService.cs`, `AiDatasetExportBuilder.cs` |
| **`Ecolink.Domain`** | `AiScanHistory`, `AIFeedbackLog`, `AiDatasetItem`, `AiDatasetVersion`, `AiDatasetVersionItem`, `StaffPermissions.ReviewAi`, `StaffPermissions.CurateDataset` | `Ecolink.Domain/Entities/AiCurationEntities.cs`, `GamificationAndFeedbackEntities.cs` |

---

## 2. Sơ đồ Luồng Active Learning (Báo sai $\rightarrow$ Duyệt & Gán nhãn $\rightarrow$ Split 70/20/10 $\rightarrow$ Xuất YOLO ZIP)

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
    participant Builder as AiDatasetExportBuilder
    participant AI as Ecolink.AiService (FastAPI)
    participant DB as PostgreSQL

    User->>WSC: POST /api/v1/waste-scan/feedback (SubmitFeedbackDto)
    WSC->>FbSvc: SubmitFeedbackAsync(userId, request)
    FbSvc->>DB: Kiểm tra chống báo trùng trên ScanId, lưu AIFeedbackLog
    FbSvc--)AI: Sync feedback best-effort (POST /api/v1/feedback)
    WSC-->>User: HTTP 200 (MSG-CLS-06)

    Staff->>FbCtrl: PATCH /api/v1/staff/ai-feedback/{reportId}/review ([HasPermission("REVIEW_AI")])
    FbCtrl->>FbSvc: ReviewFeedbackAsync (ApproveAndLabel / ApproveToQueue / Reject)
    FbSvc->>DB: Upsert/Loại trừ AiDatasetItem, ghi AuditLog (REVIEW_AI_FEEDBACK)
    FbSvc--)User: Event "AI_FEEDBACK_REVIEWED"

    Staff->>FbCtrl: PUT /api/v1/staff/ai-labeling/{itemId} hoặc POST /batch-assign
    FbCtrl->>DsSvc: AssignGroundTruthLabelAsync / BatchAssignLabelsAsync (Transaction + BBox YOLO)

    Staff->>DsCtrl: POST /api/v1/staff/ai-datasets/versions ([HasPermission("CURATE_DATASET")])
    DsCtrl->>DsSvc: CreateDatasetVersionAsync -> Sticky Stratified Split 70/20/10 theo ImageSha256
    DsSvc->>AI: Sync curate dataset (POST /api/v1/datasets/curate)
    DsCtrl-->>Staff: HTTP 201 (MSG-CLS-08)

    Staff->>DsCtrl: GET /api/v1/staff/ai-datasets/versions/{versionId}/export?format=yolo
    DsCtrl->>Builder: BuildZipAsync -> Tạo data.yaml, labels/{split}/*.txt, images/{split}/*.url.txt, manifest.json
    DsCtrl-->>Staff: File .zip (application/zip, X-EcoLink-Message-Code: MSG-ADM-02)
```

---

## 3. Chi tiết Luồng Code Từng Chức năng Cốt lõi

### 3.1. Thu thập Lịch sử quét OOD & Phản hồi Sai (`AiFeedbackService`)
1. **Tự động ghi nhận mẫu khó từ lúc quét (`RecordScanHistoryAsync`):**
   - Mỗi lần gọi `POST /api/v1/waste-scan/classify`, backend tính mã băm **`ImageSha256`** của ảnh, upload ảnh lên R2 và lưu `AiScanHistory`.
   - Nếu AI trả về `IsOod == true` hoặc độ tin cậy thấp, mẫu ảnh tự động được đưa vào hàng đợi `AiDatasetItems` để Staff rà soát bổ sung dữ liệu huấn luyện.
2. **Người dùng gửi báo cáo sai (`POST /api/v1/waste-scan/feedback` $\rightarrow$ `SubmitFeedbackAsync`):**
   - Kiểm tra chống gửi trùng nhiều báo cáo trên cùng `ScanId`.
   - Lưu `AIFeedbackLog` và đồng bộ best-effort sang FastAPI AI Service (`POST /api/v1/feedback`). Trả `MSG-CLS-06`.
3. **Staff thẩm định phản hồi (`PATCH /api/v1/staff/ai-feedback/{reportId}/review` $\rightarrow$ `ReviewFeedbackAsync`):**
   - Yêu cầu quyền `REVIEW_AI`. Hỗ trợ 3 quyết định: `ApproveAndLabel` (duyệt và gán luôn nhãn chuẩn), `ApproveToQueue` (đưa vào hàng đợi gán nhãn chi tiết), `Reject` (loại bỏ).
   - Cập nhật/loại trừ bản ghi `AiDatasetItem`, ghi `AuditLog` (`REVIEW_AI_FEEDBACK`) và bắn sự kiện `"AI_FEEDBACK_REVIEWED"` thông báo kết quả cho người gửi (`MSG-CLS-07`).

### 3.2. Gán nhãn Ground-Truth & Bounding Box (`AssignGroundTruthLabelAsync`, `BatchAssignLabelsAsync`)
- Endpoints: `GET /api/v1/staff/ai-labeling/queue`, `PUT /api/v1/staff/ai-labeling/{itemId:guid}`, `POST /api/v1/staff/ai-labeling/batch-assign`.
- Cho phép Staff gán nhãn chuẩn `GroundTruthLabel` (trong 10 lớp chuẩn `AiCategoryNormalizer.YoloClassOrder`) và tọa độ `YoloBoundingBoxDto` (`classIndex`, `centerX`, `centerY`, `width`, `height`), có hỗ trợ gán nhãn hàng loạt nguyên tử trong DB transaction (`BatchAssignLabelsAsync`), ghi `AuditLog` (`ASSIGN_GROUND_TRUTH_LABEL` / `BATCH_ASSIGN_AI_LABELS`).

### 3.3. Thống kê Cân bằng Lớp, Phân chia Tập 70/20/10 & Đóng gói ZIP (`AiDatasetCurationService` + `AiDatasetExportBuilder`)
1. **Kiểm tra cân bằng tập dữ liệu (`GetDatasetOverviewAsync`):** Thống kê số lượng mẫu theo từng nhãn rác và cảnh báo nếu tỷ lệ mất cân bằng vượt ngưỡng `MaxHealthyImbalanceRatio = 2.50m`.
2. **Tạo Phiên bản Dataset (`POST /api/v1/staff/ai-datasets/versions` $\rightarrow$ `CreateDatasetVersionAsync`):**
   - Yêu cầu quyền `CURATE_DATASET`.
   - Thuật toán **Sticky Stratified Split (`70% Train / 20% Val / 10% Test`)** nhóm theo **`ImageSha256`**: mọi mẫu có cùng mã băm ảnh đều bị khóa cố định vào cùng một split để **chống tuyệt đối rò rỉ dữ liệu (Data Leakage)** giữa tập Train và tập Val/Test (`BR-CLS-07`).
   - Đồng bộ metadata tập dữ liệu sang FastAPI AI Service (`IAiVisionClient.CurateDatasetAsync`) và ghi `AuditLog` (`CREATE_AI_DATASET_VERSION`), trả `201 Created` (`MSG-CLS-08`).
3. **Xuất gói huấn luyện ZIP (`GET .../versions/{versionId}/export?format=yolo` $\rightarrow$ `AiDatasetExportBuilder.BuildZipAsync`):**
   - Định dạng `yolo`: sinh file `data.yaml`, `labels/{split}/{id}.txt`, `images/{split}/{id}.url.txt`, và `manifest.json`.
   - Định dạng `imagefolder`: sinh cấu trúc `{split}/{category}/{id}{ext}.url.txt` và `manifest.json`.
   - Gắn header `X-EcoLink-Message-Code: MSG-ADM-02`, `X-EcoLink-Sample-Count` và trả file `application/zip`.

---

## 4. Tổng hợp Quy tắc Nghiệp vụ & Mã Thông điệp (`BR-*`, `MSG-*`)

- **Business Rules:** `BR-CLS-02`, `BR-CLS-03`, `BR-CLS-05` (Phê duyệt phản hồi AI sai), `BR-CLS-06` (Gán nhãn Ground-Truth & Bounding Box), `BR-CLS-07` (Phân chia `70/20/10` chống Data Leakage theo `ImageSha256`), `BR-CLS-08` (Đóng gói ZIP chuẩn YOLO/ImageFolder), `BR-ADM-05`.
- **Message Codes:** `MSG-CLS-01..08`, `MSG-CLS-HISTORY-OK`, `MSG-ADM-02`, `MSG-GEN-01`, `MSG-SYS-503`.
