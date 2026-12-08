# AI Transcript 02: Nâng cấp YOLO26 Two-Stage 12->10 Lớp & Sửa lỗi HMR Tunnel Reload (2026-11-22)

- **Thành viên điều phối:** Nguyễn Hoàng Thắng & Nguyễn Đức Giang
- **Phạm vi:** AI Vision (`Ecolink.AiService`), Kaggle Fine-Tuning `yolo26n_waste_detect` + `yolo26s_waste_cls`, Vite HMR qua Cloudflare Tunnel
- **Cấp độ AIAS:** Level 3–5 (Architecture Trade-off, Scientific Critique & Runtime ML Tuning)

---

## 1. Bối cảnh phiên làm việc
Phiên bản demo đầu sử dụng YOLOv8n (`6` lớp TrashNet) gặp 3 vấn đề thực tế: (1) chưa phân biệt được các nhóm rác quan trọng ngoài đời như `battery`, `biological`, `clothes`, `shoes`; (2) khi giơ vật thể hoặc chụp giấy kẻ ngang/thủy tinh dễ bị Stage-1 hoặc Stage-2 gán nhầm; (3) trên Frontend chạy demo qua Cloudflare Tunnel, người dùng thỉnh thoảng bị tự F5 mất trạng thái trang.

## 2. Trích đoạn đối thoại & Phản biện trọng tâm

### Lượt 1 — Nâng cấp Unified YOLO26 & Dataset 12 lớp gộp thành 10 danh mục chuẩn EcoLink
- **Prompt (Nhóm EcoLink):**
  > *"Hiện tại mình muốn nâng cấp model Yolo lên bản v26 có được không ? ... Mình đang hướng đến đổi dataset sang Garbage Classification (12 classes) để fine tune lại cho model Yolov26s. Bạn đánh giá thế nào ? ... Oh, GPU của mình là RX 5700XT :< nên mình mở sẵn notebook trên kaggle rồi ... Theo mình thì chỉ gộp xác suất các loại thủy tinh về thành 1, còn lại như Pin, Rác hữu cơ, ... thì hệ thống sẽ mở rộng thêm danh mục (thêm cả policy - hướng dẫn xử lí) nhưng bên đồng nát/thu gom có thể không thu mua."*
- **Phản hồi & Quyết định kiến trúc:**
  - Chốt chuyển hoàn toàn sang **Unified YOLO26 Two-Stage** (End-to-End NMS-Free & DFL-Free) gồm Stage-1 `yolo26n_waste_detect.pt` (`640×640`) và Stage-2 `yolo26s_waste_cls.pt` (`256×256` trên Kaggle GPU Tesla T4, `epochs=40, batch=64, AdamW, cos_lr=True`).
  - Áp dụng **Kaggle Cleaning Pipeline (`10,295` ảnh):** khử trùng `SHA-256` + `dHash (8×8)` Group Split + `Class Cap = 1,050` để chia sạch `7,708 Train / 1,542 Val / 1,045 Blind Test`.
  - Cộng bảo toàn xác suất `brown-glass + green-glass + white-glass -> glass` (`12c -> 10c`), tách `IsRecyclable = true` (`5` nhóm tái chế thương mại) vs `false` (`battery`, `biological`, `clothes`, `shoes`, `trash` chỉ hướng dẫn an toàn).

### Lượt 2 — Phản biện sai lệch Paper vs Cardboard & Ưu tiên vật thể trung tâm
- **Prompt (Nhóm EcoLink):**
  > *"Cùng là giấy nhưng ảnh đầu thì lại thành Bìa Carton (Cardboard) ảnh sau thì đúng chuẩn Giấy báo & Sách vở (Paper) ... Ở bước thứ 2 nếu chỉ chỉnh riêng ảnh thì làm sao có thể phân biệt ở những ảnh khác tương tự nếu không train?"*
- **Phản biện & Tinh chỉnh thuật toán tổng quát hóa (`model_manager.py`):**
  - Không hard-code theo từng ảnh mẫu! Xây dựng 3 cơ chế tổng quát:
    1. **`compute_center_weighted_score`:** `conf * clamped_area**0.15 * exp(-2.4 * d_center**2) * handheld_boost` để ưu tiên vật thể cầm ngay chính giữa khung ngắm.
    2. **Full-Frame Cross-Check (`c0_area_ratio >= 0.30` & Stage-1 != Stage-2):** pha `0.65 * crop_dist + 0.35 * full_dist` để tránh mất ngữ cảnh toàn trang giấy khi cắt quá sát.
    3. **Guards tổng quát theo nhóm vật lý:** `Ruled-Paper vs Clothes Guard`, `Backlit PET Guard` (`det_conf >= 0.72`), `False-Hazard Battery Guard`, và **Full-Bleed OOD Filter** (`cand_area_ratio >= 0.88 & cls_dist < 0.03`).

### Lượt 3 — Chẩn đoán & Tắt triệt để WebSocket Reload của `/@vite/client` qua Tunnel
- **Prompt (Nhóm EcoLink):**
  > *"Hiện tại cơ chế tự reload lại trang trên FE vẫn còn, bạn nghiên cứu lí do tại sao ? ... tắt WebSocket có ảnh hưởng đến chức năng chat không ? ... cập nhật luôn bản vá ws: false + ngắt auto-reload của /@vite/client vào vite.config.ts và kiểm tra đủ 4 bước typecheck, check, check:routes, build"*
- **Phản hồi & Khắc phục:**
  - Phân biệt rạch ròi 2 loại WebSocket: WebSocket của **`/@vite/client` HMR** (gây reload khi tunnel rớt gói) vs **SignalR Chat WebSocket** (`src/lib/chatApi.ts` tới BE `:5000`, hoàn toàn không bị ảnh hưởng khi tắt HMR Vite).
  - Áp dụng cấu hình `ws: false` / ngắt auto-reload HMR trong `vite.config.ts`, xác minh SignalR chat giữ nguyên kết nối.

## 3. Kết quả kiểm chứng
- Checkpoint thật đo được: Stage-1 `yolo26n_waste_detect.pt` đạt **`90.78% mAP@0.5`**, Stage-2 `yolo26s_waste_cls.pt` đạt **`97.10% Val / 96.17% Blind Test`**, latency CPU **`144.93 – 309.78 ms`**.
- FE vượt qua đủ 4 lệnh `typecheck`, `check`, `check:routes`, `build` với 0 lỗi.
