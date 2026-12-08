# AI Quality Gates — EcoLink (`SEP490_G141`)

Tài liệu này quy định các **Chốt chặn chất lượng bắt buộc (Quality Gates)** tại mọi điểm chuyển pha của dự án EcoLink, tách bạch rạch ròi giữa:
- **Hướng A:** Kiểm soát quy trình phát triển phần mềm có AI hỗ trợ (SDLC Engineering Gates).
- **Hướng B:** Kiểm soát mô hình thị giác máy tính và vòng lặp dữ liệu học chủ động **Unified YOLO26 Two-Stage + Active Learning (`M-13`)**.

---

## HƯỚNG A: QUALITY GATES CHO CODE & TÀI LIỆU DO AI HỖ TRỢ TRONG SDLC

| Cổng kiểm soát | Pha SDLC | Đầu vào | Điều kiện vượt cổng bắt buộc (Pass Criteria) | Minh chứng cụ thể trên EcoLink |
| :--- | :--- | :--- | :--- | :--- |
| **Gate 1: Evidence & Spec Integrity** | Requirements & SRS | Tài liệu yêu cầu (`Report-1`, `Report-3`), Business Rules (`BR-*`) | - Tuyệt đối không chứa số liệu giả định, không mâu thuẫn giữa tên công nghệ thực tế và tài liệu (ví dụ `YOLOv8` cũ vs `YOLO26`, `Citizen` vs `User`).<br>- Mọi yêu cầu mới có Business Rule code (`BR-CLS-*`, `BR-PAY-*`, `BR-ADM-*`) gắn với acceptance criteria đo được. | Khắc phục phản hồi review `25/11/2026` ([Review tài liệu](../../report/Review%20t%C3%A0i%20li%E1%BB%87u%20SEP490_G141_FA26.md)); chuẩn hóa `Citizen -> User` (`ca1e7a9f`). |
| **Gate 2: Architectural Trade-off** | System Design | Đề xuất thay đổi luồng nghiệp vụ hoặc kiến trúc | - Ghi nhận tối thiểu 2–3 phương án (`Option A/B/C`) với ưu/nhược điểm cụ thể.<br>- Phê duyệt thay đổi luồng trên Draw.io/Swimlane (`01..06`) và/hoặc ADR trước khi sửa code lõi. | Bộ `4` ADR chuẩn hóa tại [`adr/`](./adr/ADR-0001-unified-yolo26-two-stage-and-rule-engine.md) & các sơ đồ `documents/diagram/`. |
| **Gate 3: Build & Type-Safety Verification** | Implementation | Mã nguồn C# `.NET 10`, TypeScript/React, Python FastAPI | - Backend biên dịch 0 lỗi (`dotnet build Ecolink.slnx`).<br>- Frontend đạt `npm run build` (`tsc --noEmit` + Vite bundling), `npm run check` (SSR smoke) và `npm run check:routes`.<br>- Không tự ý tắt kiểm tra kiểu bằng `any` hoặc bỏ qua migration EF Core. | Lệnh kiểm tra tích hợp tại [`ecolink-web/package.json`](../../../../ecolink-web/package.json) & `Ecolink.slnx`; chunk chính tối ưu `321 KB` (`94` chunks). |
| **Gate 4: Automated Test Pyramid** | Verification | PR / Commit chức năng hoặc sửa lỗi | - **Unit Test:** Toàn bộ `1,135 / 1,135` test cases thuộc `14` module chạy qua `dotnet test` với `0 Failed, 0 Skipped`.<br>- **Integration API Test:** Kiểm chứng luồng đa người dùng & DB trên `EcoLink.ApiTests` (`708` Kịch bản trong `Report-5.2 v2.0`).<br>- **System Test:** Hoàn tất `9` Business Flows / `105` kịch bản đen (`Report-5.3 v2.0`). | [`Ecolink.UnitTests`](../../../src/Ecolink.Backend/Ecolink.UnitTests), [`EcoLink.ApiTests`](../../../src/Ecolink.Backend/EcoLink.ApiTests), `Report-5.0..5.3`. |
| **Gate 5: Security & Hygiene Audit** | Release & Defense | Cấu hình môi trường, controller API, tài liệu đẩy Git | - Không lộ mật khẩu SMTP, ConnectionString, API Key trên Git (`appsettings.Testing.json`, `.claude/` nằm trong `.gitignore`).<br>- Áp dụng phân quyền `[Authorize]` / `[HasPermission]`, kiểm tra chữ ký Webhook (`HMAC-SHA256`), bất biến `AuditLog`, và ẩn PII trong CSV/Notification (`BR-ADM-06`). | Commits `40e2e5d1`, `1bfb6e36`, `5153ffcd`; đối chiếu [`threat-model.md`](./threat-model.md). |

---

## HƯỚNG B: QUALITY GATES CHO PHÂN HỆ AI THỊ GIÁC & VÒNG LẶP RETRAIN (`Ecolink.AiService` + `M-13`)

### 1. Chốt chặn Suy luận Thời gian thực (Runtime Inference Gates)

Mọi ảnh gửi lên `POST /api/v1/waste-scan/classify` đều phải vượt qua **4 hàng rào kiểm soát liên tiếp**:

1. **Input Sanitization & Payload Gate (Chống DoS tài nguyên):**
   - Giới hạn kích thước tệp tối đa **`10 MB`** (`10 * 1024 * 1024` bytes) được khóa ở **cả 3 tầng**: Frontend (`Scanner.tsx`), Core Backend ([`WasteScanController.cs`](../../../src/Ecolink.Backend/Ecolink.WebApi/Controllers/WasteScanController.cs): `[RequestSizeLimit(12 MB)]` + check `MaxScanImageBytes` trả `400 MSG-CLS-04`), và FastAPI ([`app.py`](../../../src/Ecolink.AiService/app.py): `MAX_IMAGE_SIZE_BYTES`).
   - Chỉ chấp nhận định dạng ảnh hợp lệ (`.jpg`, `.jpeg`, `.png`, `.webp`, `.bmp`) chuyển được về không gian màu RGB qua PIL.
2. **Stage-1 & Stage-2 Physical Grounding Gate (Chống nhiễu nền & vật thể giả):**
   - Loại bỏ vùng bao quá nhỏ (`area_ratio < 0.006`), lọc người (`person` từ COCO `yolo26n.pt` với `iou >= 0.30`) để tránh nhận diện nhầm quần áo/người cầm rác thành phế liệu, trừ vật chứa cầm tay hợp lệ (`COCO_CONTAINER_HINTS`).
   - Áp dụng **Full-Bleed OOD Filter:** Nếu khung bao chiếm `>= 88%` khung hình (`cand_area_ratio >= 0.88`) nhưng xác suất đồng thuận của Stage-2 `< 0.03` (và không thuộc cặp sợi giấy/bìa `fiber_prob_raw >= 0.50`), hệ thống lập tức hủy khung nhiễu thay vì gán nhãn bừa.
   - Khi `detected_count == 0` (Stage-1 không tìm thấy rác), hệ thống nhân hệ số giảm nhiễu **`zero_det_factor = 0.55`** lên điểm phân loại toàn khung để ngăn ảnh nền lạ vượt ngưỡng OOD.
3. **Out-of-Distribution Threshold Gate (`DEFAULT_THRESHOLD = 0.60`):**
   - Với bài toán `12` lớp thô (`10` lớp chuẩn EcoLink), xác suất ngẫu nhiên đều là $1/12 = 8.33\%$. Ngưỡng **`0.60`** tương đương mức tin cậy cao gấp $> 7.2$ lần mức ngẫu nhiên (chi tiết chứng minh toán học xem tại [`CO_SO_KHOA_HOC_VA_KIEN_TRUC_AI_ECOLINK.md`](./CO_SO_KHOA_HOC_VA_KIEN_TRUC_AI_ECOLINK.md)).
   - Mọi dự đoán có điểm tin cậy `< 0.60` bị ép thành `is_ood = true`, ẩn hướng dẫn tái chế sai lệch và tự động ghi ứng viên `LowConfidenceAuto` vào kho Active Learning `ai_dataset_items`.
4. **Rule Engine & Inactive Category Gate (`BR-CLS-02`):**
   - FastAPI kiểm tra cờ `is_active` trong `rules.json`; Core Backend tiếp tục đối chiếu từng `detectedObject` với bảng `MasterWasteCategory` trong PostgreSQL.
   - Nếu vật thể chính bị Staff tạm ngừng hoạt động (`IsActive = false`), hệ thống tự động hạ cờ `unknown`, đôn vật thể `Active` kế tiếp có `confidence >= 0.60` hoặc trả `OOD (MSG-CLS-02)` — đồng thời chỉ ghi `AiScanHistory` **sau bước lọc này**.

### 2. Chốt chặn Chất lượng Dữ liệu & Phiên bản Huấn luyện lại (`M-13 Curation Gates`)

Trước khi được phép đóng gói dataset và nạp nóng mô hình mới:

1. **Human-in-the-Loop Curation Gate:** Chỉ các mẫu ở trạng thái `VerifiedLabeled` đã được Staff có quyền `[REVIEW_AI]` gán nhãn chuẩn hóa qua `AiCategoryNormalizer.YoloClassOrder` (`0..9`) và tọa độ box chuẩn `[0, 1]` mới được đưa vào tập huấn luyện.
2. **Duplicate & Data Leakage Zero-Tolerance Gate (`BR-CLS-07`):**
   - **Offline Tiền xử lý Kaggle Pipeline:** Loại trùng byte bằng `SHA-256`, gom cụm ảnh liên tiếp bằng Perceptual Hash `dHash (8×8)` theo Group Split, cắt trần `Class Cap = 1,050` ảnh/lớp.
   - **Backend Sticky Stratified Split (`70/20/10`):** Giữ cố định trường `StickySplit` qua mọi phiên bản `v1.x`; chia phần bù bằng khóa băm tất định `SHA256("{versionCode}:{ImageSha256}")`.
   - **FastAPI Cross-Check:** `POST /api/v1/datasets/curate` kiểm tra giao tập `split_hashes["train"] & split_hashes["val"]` và `split_hashes["train"] & split_hashes["test"]`; nếu khác rỗng thì từ chối ngay (`400 Bad Request`).
3. **Class Imbalance Alert Gate:** Tính `ImbalanceRatio = maxClassCount / minClassCount`; tự động phát cảnh báo nếu vượt ngưỡng `MaxHealthyImbalanceRatio = 2.50` trong `AiDatasetCurationService.cs`.
4. **Offline Benchmark & Zero-Downtime Promotion Gate:**
   - Trọng số mới từ [`train.py`](../../../train.py) phải đạt vượt hoặc bằng baseline hiện hành (`Stage-1 mAP@0.5 >= 88%` — thực đạt **`90.78%`**; `Stage-2 Blind Acc >= 91.5%` — thực đạt **`96.17%`**; CPU latency `< 500 ms` — thực đạt **`144.93 – 309.78 ms`**).
   - Triển khai bằng chép file vào `src/Ecolink.AiService/models/` và gọi `POST /api/v1/models/reload` để nạp nóng cache RAM không gián đoạn; rollback tức thì bằng khôi phục file `.pt` cũ + gọi lại `/reload`.

---

## TRẠNG THÁI NGHIỆM THU QUALITY GATES HIỆN HÀNH (`2026-12-08`)

* **Gate 1–3 (Spec, ADR, Build & FE Check):** Đạt `100%` sau đợt chuẩn hóa `Citizen -> User`.
* **Gate 4 (Unit & System Tests):** Unit Tests `Ecolink.UnitTests` đạt **`1,135 / 1,135 Passed`** sau chỉnh sửa cuối cùng; đối chiếu Integration (`708` cases) và System Test (`105` cases) đạt `100%` ở vòng chạy `Report-5.2/5.3 v2.0`.
* **Khoảng trống minh bạch đã ghi nhận (Known Gap for Post-Capstone):** Microservice Python [`src/Ecolink.AiService`](../../../src/Ecolink.AiService) hiện được kiểm thử thông qua `evaluate_models.py` (`508` ảnh TrashNet + `1,045` ảnh Blind Test) và suite tích hợp `EcoLink.ApiTests/WasteScanTests.cs`, **chưa có bộ unit test `pytest` độc lập chuyên biệt trong thư mục Python** (đưa vào khuyến nghị hậu đồ án tại [`defense-checklist.md`](./defense-checklist.md)).
