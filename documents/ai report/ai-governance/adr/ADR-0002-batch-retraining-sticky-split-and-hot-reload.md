# ADR-0002: Vòng lặp Huấn luyện lại theo Lô (Batch Retraining), Sticky Split 70/20/10 & Hot-Reload

- **Trạng thái:** Accepted (`2026-11-24`, đồng bộ `M-13` & `90b49757`)
- **Người quyết định:** Nguyễn Hoàng Thắng & Đội phát triển Backend/AI
- **Tài liệu liên quan:** [Quality Gates](../quality-gates.md) · [Đặc tả AI & Retrain](../../ai_workflow_and_retraining_specification.md)

## Bối cảnh (Context)
Khi đưa vào vận hành thực tế, người dùng quét nhiều ảnh mới chưa có trong tập dữ liệu gốc (góc chụp lạ, bao bì mới tại Việt Nam). Một số trường hợp rơi vào ngưỡng OOD (`< 60%`) hoặc bị phân loại nhầm. Hệ thống cần cơ chế học cải thiện từ phản hồi nhưng phải đảm bảo:
1. Không làm nhiễm độc mô hình (*Model Poisoning*) bởi người dùng báo sai bừa bãi hoặc gắn nhãn rác sai mục đích.
2. Không gây rò rỉ dữ liệu (*Data Leakage*) giữa các tập `Train` / `Validation` / `Test` qua nhiều phiên bản cập nhật.
3. Cập nhật được trọng số mới vào FastAPI đang chạy mà không ngắt kết nối hệ thống.

## Các phương án đã cân nhắc (Options Considered)

| Phương án | Mô tả | Ưu điểm | Nhược điểm / Lý do bác bỏ hoặc chọn |
| :--- | :--- | :--- | :--- |
| **Option A: Online Learning tự động sau mỗi feedback** | Ngay khi user bấm "Báo sai", cập nhật gradient/fine-tune trực tiếp vào checkpoint đang chạy. | Tự động 100%, không tốn công nhân viên duyệt. | Nguy cơ **Model Drift & Data Poisoning** cực cao; một nhóm user báo sai có thể phá hỏng độ chính xác toàn cục; không kiểm soát được Data Leakage khi tách tập test. |
| **Option B: Đóng gói thủ công ngoài DB, khởi động lại server** | Dev tự tải ảnh R2 về gán nhãn bằng tay hoàn toàn và restart FastAPI mỗi lần cập nhật file `.pt`. | Đơn giản ở giai đoạn POC ban đầu. | Thiếu truy vết `AiDatasetVersion`, khó đồng bộ `ImageSha256`, dễ lẫn ảnh `Test` cũ vào `Train` mới và làm gián đoạn dịch vụ khi restart. |
| **Option C: Human-in-the-Loop Batch Retraining + Sticky Split 70/20/10 + `/models/reload` *(Được chọn)*** | Thu thập `LowConfidenceAuto` / `UserReport` vào `ai_dataset_items` (`SHA-256`) $\rightarrow$ Staff `[REVIEW_AI]` gắn box `[0,1]` & nhãn `0..9` (`VerifiedLabeled`) $\rightarrow$ Đóng gói `Sticky Stratified Split 70/20/10` (`AiDatasetCurationService`) $\rightarrow$ Xuất `.zip` chạy [`train.py`](../../../../train.py) $\rightarrow$ `POST /api/v1/models/reload`. | - Chống nhiễm độc dữ liệu nhờ kiểm duyệt 2 quyền `[REVIEW_AI]` & `[CURATE_DATASET]`.<br>- Chống Data Leakage 2 tầng (`StickySplit` DB + kiểm tra giao SHA-256 ở FastAPI `curate_dataset_version`).<br>- Nạp nóng trọng số **Zero-Downtime** qua `model_manager.reload_models()`. | Yêu cầu Staff định kỳ kiểm duyệt hàng đợi trước khi bấm đóng gói phiên bản retrain theo lô. |

## Quyết định & Đánh đổi chấp nhận (Decision & Trade-offs)
Chọn **Option C**. Chấp nhận không cập nhật trọng số tức thời sau từng lượt phản hồi để đổi lấy tính kỷ luật khoa học dữ liệu (`Zero Data Leakage`), khả năng kiểm chứng benchmark trước khi đưa trọng số mới lên, và rollback an toàn trong vài giây bằng cách khôi phục tệp `.pt` cũ rồi gọi `/api/v1/models/reload`.

## Kiểm chứng thực thi (Verification)
- Logic phân tách & chuẩn hóa lớp: `Ecolink.UnitTests/Module13_AiFeedbackCuration/AiFeedbackCurationTests.cs`, `AiCurationValidatorTests.cs`, `Module02_AiClassification/AiCategoryNormalizerTests.cs`.
- E2E API Curation: `EcoLink.ApiTests/AiCurationTests.cs`.
- Script huấn luyện & trích xuất hộp Stage-1 thực tế: [`train.py`](../../../../train.py), [`scripts/export_stage1_boxes.py`](../../../../scripts/export_stage1_boxes.py).
