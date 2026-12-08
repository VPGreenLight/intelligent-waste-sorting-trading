# ADR-0001: Chọn kiến trúc Unified YOLO26 Two-Stage kết hợp Deterministic Rule Engine

- **Trạng thái:** Accepted (`2026-11-22`, nâng cấp từ baseline v1.5–v2.0)
- **Người quyết định:** Toàn nhóm EcoLink (`SEP490_G141`), triển khai lõi bởi Nguyễn Hoàng Thắng
- **Tài liệu liên quan:** [Cơ sở Khoa học AI](../CO_SO_KHOA_HOC_VA_KIEN_TRUC_AI_ECOLINK.md) · [Hồ sơ Minh chứng AI](../../ai_models_dataset_backend_and_retraining_evidence.md)

## Bối cảnh (Context)
Bài toán EcoLink AI Waste Scanner yêu cầu:
1. Nhận diện được rác trong ảnh điện thoại chụp tự nhiên (có tay người, nền phức tạp, nhiều món rác trong cùng một khung hình).
2. Phân loại đủ **10 danh mục rác chuẩn EcoLink** (trong đó 3 màu thủy tinh `brown/green/white-glass` cần phân biệt chi tiết ở mức mô hình rồi gộp về `glass`).
3. Phản hồi nhanh trên máy chủ phổ thông/CPU (`< 500 ms`) để đảm bảo khả năng demo ngoại tuyến và chi phí vận hành thấp, đồng thời tách biệt nhãn AI khỏi luật thương mại (`IsRecyclable`, `IsActive`).

## Các phương án đã cân nhắc (Options Considered)

| Phương án | Mô tả | Ưu điểm | Nhược điểm / Lý do bác bỏ hoặc chọn |
| :--- | :--- | :--- | :--- |
| **Option A: Single-Stage Image Classification** (`MobileNetV3` / `EfficientNet-B0` / `YOLO26n-cls`) | Đưa thẳng toàn bộ ảnh vào mạng phân loại 1 bước. | Tốc độ rất nhanh trên CPU (`25.95 – 67.79 ms`); đạt `92.32%` trên tập TrashNet ảnh nền sạch (`508` ảnh). | Gãy trên ảnh tự nhiên nhiều vật thể hoặc nhiều phông nền; không vẽ được Bounding Box từng món rác; không tách được vật thể chính ở tâm khung ngắm. |
| **Option B: Gọi Multimodal Cloud LLM Vision** (GPT-4o / Gemini Vision API) | Gửi thẳng ảnh chụp lên Cloud LLM qua prompt phân loại. | Hiểu ngữ cảnh linh hoạt, không cần tự train mô hình. | Chi phí token cao theo từng lượt quét, phụ thuộc mạng Internet khi bảo vệ/demo, latency khó kiểm soát (`1–4s`), không chủ động được trọng số/Active Learning (`M-13`). |
| **Option C: Unified YOLO26 Two-Stage Engine + Core Rule Engine *(Được chọn)*** | Stage-1 `yolo26n_waste_detect.pt` (`640px`, End-to-End NMS-Free) + phụ trợ COCO `yolo26n.pt` (`320px`) $\rightarrow$ Crop vùng rác (`<= 288px`) $\rightarrow$ Stage-2 `yolo26s_waste_cls.pt` (`256px` True Batch) $\rightarrow$ Hậu kiểm Rule Engine C#. | - Stage-1 đạt **`90.78% mAP@0.5`**, Stage-2 đạt **`97.10% Val / 96.17% Blind`**.<br>- Định vị nhiều vật thể, chạy CPU ổn định ở **`144.93 – 309.78 ms`**.<br>- Hỗ trợ lọc OOD `0.60`, Center-Weighted ROI, Full-Bleed `0.88`, `0.55x` zero-detection và luật `IsRecyclable` / `IsActive` tường minh ở `.NET`. | Phức tạp hơn ở tầng hậu xử lý kết hợp Stage-1/Stage-2 (`model_manager.py` + `WasteScanController.cs`). |

## Quyết định & Đánh đổi chấp nhận (Decision & Trade-offs)
Chọn **Option C** với `yolo26_detect` là pipeline mặc định trên cả Web (`Scanner.tsx`), Backend (`WasteScanController.cs`) và FastAPI (`app.py`), giữ lại alias tương thích ngược (`yolov8_detect -> yolo26_detect`, `yolov8n -> yolo26n_cls`) và giữ các model benchmark (`efficientnet_b0`, `mobilenet_v3`) phục vụ đối chiếu học thuật.

## Kiểm chứng thực thi (Verification)
- Đo benchmark 5 mô hình qua [`evaluate_models.py`](../../../../evaluate_models.py) & 6 ảnh thực tế: đạt `90.78% mAP@0.5` (Stage-1), `96.17%` Blind Test 12 lớp (Stage-2), `144.93 – 309.78 ms` trên CPU Intel Core i9-12900KF.
- Kiểm thử tích hợp & đơn vị: `Ecolink.UnitTests/Module02_AiClassification/*` (`AiClassificationUnitTests.cs`, `AiCategoryNormalizerTests.cs`) & `EcoLink.ApiTests/WasteScanTests.cs`.
