# Pre-Defense & AI Governance Readiness Checklist — EcoLink (`SEP490_G141`)

Sử dụng checklist này để rà soát toàn bộ minh chứng kỹ thuật, bảo mật và năng lực bảo vệ trước Hội đồng đồ án (đặc biệt khi trả lời không có trợ lý AI bên cạnh).

---

## PHẦN 1: KIỂM KÊ HỒ SƠ & MINH CHỨNG MÃ NGUỒN (PRE-DEFENSE AUDIT)

### 1. Bộ tài liệu Quản trị AI (`documents/ai report/ai-governance/`)
- [x] [`ai-log.md`](./ai-log.md) phản ánh trung thực toàn bộ các mốc commit thực tế (`09/2026 – 12/2026`), có đủ mục trống để thành viên chưa log tự điền & ký xác nhận trước khi nộp.
- [x] [`quality-gates.md`](./quality-gates.md) phân định rõ Gate SDLC (`.NET 10`, React/Vite, `1,135` Unit / `708` IT / `105` E2E) và Gate cho AI (`YOLO26 Two-Stage`, `0.60` OOD, `Inactive` Rule Engine, `70/20/10` Sticky Split).
- [x] [`threat-model.md`](./threat-model.md) có sơ đồ DFD Trust Boundaries và 8 mối đe dọa STRIDE ánh xạ trực tiếp tới file code & file test có thật trên đĩa.
- [x] [`CO_SO_KHOA_HOC_VA_KIEN_TRUC_AI_ECOLINK.md`](./CO_SO_KHOA_HOC_VA_KIEN_TRUC_AI_ECOLINK.md) chứng minh được các hằng số toán học thực tế đang chạy trong [`model_manager.py`](../../../src/Ecolink.AiService/model_manager.py).
- [x] Bộ `4` file [`adr/`](./adr/ADR-0001-unified-yolo26-two-stage-and-rule-engine.md) giải thích rõ Trade-off Option A/B/C và hậu quả chấp nhận cho từng quyết định thiết kế lớn.
- [x] Bộ `5` file [`ai-transcripts/`](./ai-transcripts/2026-11-21-auth-compact-ui-and-waste-policy.md) tái hiện đúng ngữ cảnh phản biện & kiểm chứng thật từ nhật ký nhóm (`2026-11-21` tới `2026-12-08`), đã lược bỏ hoàn toàn credentials/PII.

### 2. Đồng bộ giữa Báo cáo Capstone & Mã nguồn thực tế
- [x] Khắc phục triệt để các điểm Hội đồng/Giảng viên đã lưu ý ngày `25/11/2026` ([Review tài liệu](../../report/Review%20t%C3%A0i%20li%E1%BB%87u%20SEP490_G141_FA26.md)):
  - Loại bỏ toàn bộ số liệu ước lượng chưa kiểm chứng ở bản nháp cũ.
  - Đồng bộ kiến trúc **Unified YOLO26 Two-Stage Engine** thay thế các đoạn text cũ còn ghi YOLOv8 là chính.
  - Chuẩn hóa đồng bộ thuật ngữ vai trò **`User`** thay cho `Citizen` xuyên suốt Database Migration, Backend `.NET`, Test Suites (`1f729ce4`), Frontend (`24c7e9a`) và bộ tài liệu SRS / Report 5.0 (`ca1e7a9f`).
- [ ] **Kiểm tra thủ công trước ngày bảo vệ:** Chạy lại kiểm tra phụ thuộc bảo mật cho cả 3 stack (`.NET`, `Node`, `Python`) nếu mở mạng ở máy deploy:
  - Backend: `dotnet list src\Ecolink.Backend\Ecolink.slnx package --vulnerable`
  - Frontend: `npm audit --omit=dev` (trong `ecolink-web/`)
  - AI Service: `pip list --outdated` hoặc kiểm tra pin version trong `requirements.txt`.
- [ ] **Chốt chữ ký thành viên:** Các thành viên còn lại rà soát lại phần tên mình trong [`ai-log.md`](./ai-log.md), bổ sung ghi chú prompt cá nhân (nếu có) và ký xác nhận.

---

## PHẦN 2: DIỄN TẬP BẢO VỆ KHÔNG CÓ AI (NO-AI ORAL DEFENSE REHEARSAL)

Mỗi thành viên phải tự trả lời trôi chảy **không nhìn màn hình code hay AI** các câu hỏi cốt lõi sau theo đúng module:

### A. Câu hỏi Liên module (Cả nhóm phải nắm)
- [ ] Giải thích vì sao EcoLink chuyển từ "bộ phân loại 1 bước YOLOv8n/TrashNet 6 lớp" sang **Unified YOLO26 Two-Stage Engine (`yolo26n_waste_detect` + `yolo26s_waste_cls`) với 12 lớp gộp thành 10 danh mục**?
- [ ] Tại sao 5 danh mục (`battery`, `biological`, `clothes`, `shoes`, `trash`) có **`IsRecyclable = false`** dù AI vẫn nhận diện được? Ý nghĩa về an toàn môi trường & thương mại là gì?
- [ ] Khi Admin tắt một danh mục rác (`IsActive = false`), hệ thống xử lý ra sao qua cả 2 lớp (`rules.json` tại Python và `WasteScanController` tại `.NET`)?
- [ ] Trình bày luồng từ lúc người dân quét ảnh rác $\rightarrow$ OOD `< 60%` / Báo sai $\rightarrow$ Staff `[REVIEW_AI]` duyệt box $\rightarrow$ Đóng gói `70/20/10` $\rightarrow$ `train.py` $\rightarrow$ `POST /api/v1/models/reload` không cần tắt server.

### B. Câu hỏi Khoa học Dữ liệu & Toán học AI (Đội Backend + AI)
- [ ] Tại sao ngưỡng từ chối OOD lại chọn **`0.60` (`60%`)** trên 12 lớp (gấp $> 7.2$ lần Random Baseline $1/12 = 8.33\%$)? Vì sao dùng `zero_det_factor = 0.55` khi Stage-1 không thấy vật thể?
- [ ] Công thức **`compute_center_weighted_score`** giải quyết bài toán gì khi người dân cầm chai nhựa giơ trước camera giữa phông nền phòng làm việc lộn xộn? (Nêu được vai trò suy giảm Gaussian $\exp(-2.4 \cdot d^2)$, kìm hãm diện tích $\text{area}^{0.15}$, và `handheld_boost`).
- [ ] Giải thích cơ chế **Sticky Stratified Split `70/20/10` + `SHA-256` + `dHash (8×8)`** chống Data Leakage qua nhiều đợt Retrain như thế nào?

### C. Câu hỏi Kiến trúc, Giao dịch & Bảo mật (Đội Backend + Frontend)
- [ ] Giải thích cơ chế **Token Rotation & Replay Attack Detection** trong `AuthService.RefreshTokenAsync` khi một `RefreshToken` đã thu hồi bị dùng lại.
- [ ] Tại sao EcoLink **không thu tiền phế liệu hộ qua sàn** (Non-Custodial Trading Settlement) mà dùng đối soát **Biên nhận bất biến (`HandoverReceipt`) + Khiếu nại song phương (`7` ngày)**, và chỉ thu phí qua VietQR/PayOS đối với Gói Dịch vụ?
- [ ] Vì sao gói **PRO Tích xanh** bắt buộc đồng thời `KYB Đạt`, `WarningCount <= 5`, **`>= 50` đánh giá** và **`>= 4.0★`**, không cho cộng dồn?
- [ ] Làm thế nào `AuditLogImmutabilityInterceptor` chặn được việc sửa/xóa vết kiểm toán ngay cả ở tầng ORM EF Core?

### D. Kịch bản Demo Live Dự phòng (Contingency Verification)
- [ ] Đã chuẩn bị sẵn `8` tệp trọng số tại `src/Ecolink.AiService/models/` để demo offline ngay trên CPU (`~145–310 ms`) không phụ thuộc mạng ngoài hay GPU cloud.
- [ ] Hiểu rõ thứ tự tắt/bật dịch vụ trong [`run_all_services.bat`](../../../run_all_services.bat) (và lý do có thể chạy BE nội bộ không cần mở public tunnel khi demo tại phòng hội đồng nếu Vite proxy đã trỏ về localhost:5000).
