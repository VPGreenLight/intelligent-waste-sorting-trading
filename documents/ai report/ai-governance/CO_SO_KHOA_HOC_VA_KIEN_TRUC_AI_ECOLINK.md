# CƠ SỞ KHOA HỌC, TOÁN HỌC & KIẾN TRÚC PHÂN HỆ AI THỊ GIÁC ECOLINK (`SEP490_G141`)

> **Tài liệu này chứng minh cơ sở toán học, thống kê và thiết kế kỹ thuật cho toàn bộ các hằng số vận hành thực tế trong [`src/Ecolink.AiService/model_manager.py`](../../../src/Ecolink.AiService/model_manager.py), [`src/Ecolink.AiService/app.py`](../../../src/Ecolink.AiService/app.py), [`WasteScanController.cs`](../../../src/Ecolink.Backend/Ecolink.WebApi/Controllers/WasteScanController.cs) và [`AiDatasetCurationService.cs`](../../../src/Ecolink.Backend/Ecolink.Infrastructure/Services/AiDatasetCurationService.cs).**

---

## 1. BẢN CHẤT BÀI TOÁN & TÁCH BIỆT NHẬN DIỆN VS LUẬT THƯƠNG MẠI

Khác với bài toán phân loại ảnh tĩnh trong phòng thí nghiệm (*TrashNet*, nền trắng đồng nhất), bài toán **EcoLink Waste Scanner** đối mặt 3 thách thức hiện trường:
1. **Phông nền tự nhiên phức tạp (*Natural Scene Clutter*):** Ảnh người dân chụp bằng điện thoại thường chứa bàn tay cầm rác, bàn làm việc, laptop/bàn phím hoặc nhiều món rác cạnh nhau. Mạng Classification 1 bước truyền thống dễ lấy đặc trưng phông nền để suy đoán sai.
2. **Ranh giới Out-of-Distribution (OOD):** Nếu người dùng chụp vật thể không phải rác (mặt người, màn hình máy tính, vật mờ nhiễu), mô hình Softmax bắt buộc vẫn xuất phân phối có tổng bằng `1.0`, dễ gây hiểu nhầm nếu không có ngưỡng từ chối khoa học.
3. **An toàn Môi trường & Thương mại (`IsRecyclable` & `IsActive`):** Một mô hình AI thị giác vẫn phải nhận diện được `battery` (pin/rác nguy hại), `biological` (hữu cơ), `clothes`, `shoes`, `trash`, nhưng **hệ thống không được phép biến tất cả các loại này thành đơn hàng mua bán phế liệu** nếu vi phạm chính sách môi trường hoặc Admin vừa tắt danh mục đó (`IsActive = false`).

Do đó, EcoLink thiết kế kiến trúc **Hybrid Vision + Deterministic Rule Engine**:
- **Tầng Học sâu (`Ecolink.AiService`):** Đảm nhiệm định vị đa vật thể + phân loại xác suất + lọc OOD/nhiễu hình học.
- **Tầng Luật nghiệp vụ (`Ecolink.Backend` + PostgreSQL 16):** Quyết định quyền giao dịch (`5` nhóm `IsRecyclable = true` vs `5` nhóm `false`), hướng dẫn xử lý/màu thùng rác, và lọc bỏ danh mục `Inactive`.

---

## 2. PHÂN TÍCH ĐỊNH LƯỢNG HỆ THỐNG THAM SỐ TOÁN HỌC TRONG `model_manager.py`

### 2.1. Tổng hợp xác suất 12 lớp thô về 10 danh mục chuẩn (Probability Mass Conservation)

Cả Stage-1 (`yolo26n_waste_detect.pt`) và Stage-2 (`yolo26s_waste_cls.pt`) được huấn luyện trên bộ dữ liệu 12 lớp chi tiết để bảo toàn phân biệt thị giác giữa các loại thủy tinh khác màu (`brown-glass`, `green-glass`, `white-glass`). Khi ánh xạ về 10 danh mục EcoLink (`CLASS_NAMES` / `AiCategoryNormalizer.YoloClassOrder` `0..9`), xác suất nhóm thủy tinh được bảo toàn bằng phép cộng rời rạc trên các biến cố xung khắc:

$$P(\text{glass} \mid x) = P(\text{brown-glass} \mid x) + P(\text{green-glass} \mid x) + P(\text{white-glass} \mid x)$$

Với $K_{\text{raw}} = 12$ lớp đầu ra Softmax $\sum_{i=1}^{12} p_i = 1$, tổng xác suất sau khi gộp về $K_{\text{eco}} = 10$ lớp vẫn giữ đúng tính chất phân phối chuẩn tắc $\sum_{j=1}^{10} P_j = 1$.

---

### 2.2. Lý thuyết Ngưỡng Từ Chối Out-of-Distribution (`DEFAULT_THRESHOLD = 0.60`)

Để kiểm chứng tính chặt chẽ của ngưỡng từ chối `0.60` (`60%`) trong `app.py`, ta đối chiếu với các mốc toán học trên hệ $K_{\text{raw}} = 12$ lớp (và $K_{\text{eco}} = 10$ lớp):

1. **Đường cơ sở ngẫu nhiên (*Uniform Random Baseline*):**
   $$B_{\text{rand}}^{(12)} = \frac{1}{12} \approx 8.33\% \quad \Big(\text{sau gộp 10 lớp: } B_{\text{rand}}^{(10)} = \frac{1}{10} = 10.0\%\Big)$$
   Ngưỡng `0.60` yêu cầu xác suất dự đoán phải cao gấp **$7.2\times$** mức ngẫu nhiên 12 lớp (và **$6.0\times$** mức 10 lớp).

2. **Thống trị tuyệt đối trên tổng không gian mẫu (*Absolute Majority Bound*):**
   Vì tổng xác suất bằng $1.0$, khi ứng viên top-1 đạt $p_1 \ge 0.60$, tổng xác suất của **tất cả các lớp còn lại cộng dồn** bị chặn trên bởi:
   $$\sum_{k=2}^{K} p_k = 1 - p_1 \le 0.40 \implies p_2 \le 0.40$$
   Suy ra biên độ chênh lệch tối thiểu so với đối thủ bám đuổi mạnh nhất (*Competitive Margin*) luôn đạt ít nhất:
   $$\Delta_{\min} = p_1 - p_2 \ge 0.60 - 0.40 = 0.20 \; (20\%)$$
   Và tỷ số thống trị (*Scale-Invariant Dominance Ratio*) giữa lớp đứng đầu và lớp á quân luôn đạt tối thiểu:
   $$R_{\min} = \frac{p_1}{p_2} \ge \frac{0.60}{0.40} = 1.50\times$$

3. **Ý nghĩa về Entropy (Chỉ số hỗn loạn phân phối):** Khi một ảnh không phải rác (ví dụ bàn phím máy tính hoặc tường gạch) đi qua mô hình phân loại, xác suất thường phân tán ra 3–5 lớp (`0.28`, `0.24`, `0.19`...) khiến Entropy Shannon tăng cao và $p_{\max} < 0.60 \implies$ **Kích hoạt cờ `is_ood = true` (`MSG-CLS-02`)** thay vì trả lời liều.

---

### 2.3. Hệ số suy giảm khi Stage-1 không định vị được rác (`zero_det_factor = 0.55`)

Tại [`model_manager.py#L1089-L1103`](../../../src/Ecolink.AiService/model_manager.py#L1089-L1103), trong pipeline mặc định `yolo26_detect` (Two-Stage), nếu Stage-1 (`yolo26n_waste_detect` + `yolo26n` COCO) tìm thấy **`0` vật thể rác** (`detected_objects == []`), hệ thống chạy phân loại toàn khung bằng Stage-2 và nhân trọng số phạt:

$$c_{\text{final}}(k) = 0.55 \times p_{\text{stage2}}(k)$$

**Hệ quả toán học trực tiếp:**
- Vì $\max_k p_{\text{stage2}}(k) \le 1.0 \implies c_{\text{final}} \le 0.55 < 0.60 = \text{DEFAULT\_THRESHOLD}$.
- Điều này đảm bảo về mặt toán học: **bất kỳ ảnh nào Stage-1 không xác nhận được sự tồn tại vật lý của rác (`detected_count == 0`) sẽ luôn bị ép dưới ngưỡng `0.60` (`is_ood = true`)** trong luồng Two-Stage mặc định, dù cho lớp Softmax toàn khung có tự tin cục bộ tới `99%` trên một nền cảnh lạ! Đây là chốt chặn quan trọng nhất ngăn ảo giác nhận diện (*False Positive*) trên nền không có rác.

---

### 2.4. Bộ chấm điểm Ưu tiên Tâm khung ngắm (`compute_center_weighted_score`)

Khi một khung hình chứa nhiều vật thể nền hoặc có nhiều rác xung quanh món rác người dùng đang giơ trước camera, EcoLink không xếp hạng `#1` thuần theo `confidence * box_area` (vì phông nền/túi/bàn lớn sẽ áp đảo vật thể nhỏ cầm trên tay). Hàm [`compute_center_weighted_score`](../../../src/Ecolink.AiService/model_manager.py#L152-L173) định nghĩa:

$$S(b) = c \cdot \big(\tilde{A}(b)\big)^{0.15} \cdot \exp\big(-2.4 \cdot d_{\text{center}}^2\big) \cdot \beta_{\text{hand}}$$

Trong đó:
- $c \in [0, 1]$: Độ tin cậy hợp nhất của ứng viên $b$.
- $d_{\text{center}} = \frac{\sqrt{(c_x - W/2)^2 + (c_y - H/2)^2}}{\sqrt{(W/2)^2 + (H/2)^2}} \in [0, 1]$: Khoảng cách Euclid chuẩn hóa theo nửa đường chéo khung hình.
- $\tilde{A}(b) = \mathrm{clip}(A_{\text{ratio}},\, 0.008,\, 0.18)$: Diện tích chuẩn hóa được **kẹp trần ở `0.18`** và **nén phi tuyến bằng lũy thừa `0.15`**.
  - Kiểm chứng tỷ số nén diện tích: một vùng nền có diện tích lớn hơn $22.5\times$ so với chai nhựa nhỏ (`0.18` vs `0.008`) chỉ nhận hệ số khuếch đại:
    $$\left(\frac{0.18}{0.008}\right)^{0.15} = 22.5^{0.15} \approx 1.59\times$$
- Trọng số Gaussian tâm khung $\exp(-2.4 \cdot d_{\text{center}}^2)$:
  - Ở chính giữa reticle ($d_{\text{center}} = 0$): trọng số $= 1.000$.
  - Lệch nửa bán kính ra rìa ($d_{\text{center}} = 0.5$): trọng số giảm còn $\exp(-0.6) \approx 0.549$.
  - Nằm sát góc rìa khung ảnh ($d_{\text{center}} = 0.8$): trọng số giảm mạnh còn $\exp(-1.536) \approx 0.215$.
- Kết quả: vật thể nằm gọn trong khung ngắm chính diện người dùng đưa vào luôn giữ vị trí `#1` (`primary`) ổn định hơn hẳn vật thể nhiễu ở góc xa dù có box lớn.

---

### 2.5. Hợp nhất xác suất Hai Giai đoạn & Bộ lọc Full-Bleed / Mâu thuẫn vật lý

1. **Hợp nhất Noisy-OR (khi Stage-1 & Stage-2 đồng thuận `best_cls == det_lbl` ở chế độ `strict_stage2`):**
   $$c_{\text{fused}} = 1 - (1 - c_{\text{det}}) \cdot (1 - 0.55 \cdot p_{\text{cls}})$$
   Mô hình *Noisy-OR* đảm bảo xác suất hợp nhất luôn nằm gọn trong $(0, 1)$, tăng monotonic khi cả hai bộ đều đồng thuận (ví dụ $c_{\text{det}} = 0.80, p_{\text{cls}} = 0.90 \implies c_{\text{fused}} = 1 - 0.20 \times (1 - 0.495) = 0.899$) mà không bị bão hòa cứng như phép lấy `max`.
2. **Chống nhiễu tràn viền (*Full-Bleed OOD Filter*):** Nếu box chiếm `cand_area_ratio >= 0.88` diện tích ảnh nhưng xác suất nhãn đó từ Stage-2 `cls_dist.get(det_lbl, 0.0) < 0.03` (và không phải nhóm sợi giấy/carton đồng dạng), hệ thống loại bỏ ứng viên vì đây là đặc trưng điển hình của Detector gán khung nhầm toàn màn hình nền tường/bàn.
3. **Các Guard chuyên biệt theo lỗi thực nghiệm (*Domain Error Guards*, [`model_manager.py#L909-L930`](../../../src/Ecolink.AiService/model_manager.py#L909-L930)):**
   - **Backlit PET Guard:** Ngăn chai nhựa PET chụp ngược sáng bị Stage-2 đẩy nhầm thành thủy tinh (`det_lbl == "plastic" and best_cls == "glass" and det_conf >= 0.72`).
   - **False-Hazard Battery Guard:** Ngăn giấy/bìa/vật thể thường bị đẩy nhầm nhãn nguy hại `battery` khi tỷ trọng xác suất sợi hoặc độ tự tin Stage-2 chưa vượt `0.88`.
   - **Ruled-Paper vs Clothes Guard:** Ngăn trang vở/tài liệu có đường kẻ bị nhầm họa tiết vải `clothes`.
   - **Conditional COCO Container Assist (`yolo26n.pt`, `320px`):** Chỉ kích hoạt khi Stage-1 chưa chắc chắn (`< 0.75` hoặc box lớn bất thường `> 0.25`) hoặc không có kết quả, giúp bắt chai thủy tinh/nhựa trong suốt cầm trên tay (`person` filter `iou >= 0.30`).

---

## 3. CƠ SỞ KHOA HỌC DỮ LIỆU & CHỐNG RÒ RỈ (DATA INTEGRITY)

1. **Pipeline làm sạch Offline (`10,295` ảnh từ Kaggle Garbage Classification 12 lớp):**
   - Khử trùng khớp tuyệt đối bằng **`SHA-256`** + gom nhóm ảnh chụp gần nhau/xoay góc bằng Perceptual Hash **`dHash (8×8)`** (`Group Split`) nhằm loại bỏ hoàn toàn *Near-Duplicate Data Leakage* trước khi chia **`7,708` Train / `1,542` Val / `1,045` Blind Test**.
   - Áp trần cân bằng **`Class Cap = 1,050` ảnh/lớp** tránh hiện tượng mô hình thiên lệch đa số (*majority-class collapse* khi dữ liệu gốc có tới `5,325` ảnh quần áo và `1,977` ảnh giày).
2. **Vòng lặp Active Learning (`M-13`) — Thuật toán `Sticky Stratified Split 70/20/10`:**
   - Mỗi ảnh người dùng quét thực tế được băm `ImageSha256` (ràng buộc duy nhất `uq_ai_dataset_items_sha256`).
   - Khi đóng gói các đợt retrain nối tiếp (`v1.0 -> v1.1 -> ...`), `StickySplit` giữ cố định phân vùng của các ảnh đã từng có mặt, không bao giờ chuyển một ảnh từ `Test` sang `Train`. Các mẫu `VerifiedLabeled` mới bổ sung được phân bổ phân tầng theo khóa băm tất định `SHA256("{versionCode}:{ImageSha256}")` để hội tụ về `70/20/10` và cảnh báo mất cân bằng lớp khi `ImbalanceRatio > 2.50`.
   - Hậu kiểm tầng 2 tại FastAPI `POST /api/v1/datasets/curate` bác bỏ ngay (HTTP `400`) nếu $\text{SHA256}(\text{Train}) \cap (\text{Val} \cup \text{Test}) \neq \emptyset$.

---

## 4. HƯỚNG DẪN TRẢ LỜI HỘI ĐỒNG ĐỒ ÁN (DEFENSE Q&A CHEAT-SHEET)

| Câu hỏi phản biện dự kiến | Trả lời ngắn gọn, trúng trọng tâm kỹ thuật (Kèm số liệu thật) |
| :--- | :--- |
| **"Vì sao nhóm chọn kiến trúc Two-Stage YOLO26 thay vì dùng 1 model YOLO hoặc ResNet/EfficientNet?"** | Single-stage classification (ví dụ `EfficientNet-B0` đạt `92.32%` trên TrashNet tĩnh) dễ gãy trên ảnh đời thực có phông nền phức tạp (tay cầm, bàn làm việc). Kết hợp `yolo26n_waste_detect` (`640×640`, End-to-End NMS-Free, **`90.78% mAP@0.5`**) để cắt sạch vùng rác theo `Square Context Crop` rồi chạy `yolo26s_waste_cls` (`256×256`, **`97.10% Val / 96.17% Blind`**) giúp vừa tách nhiều món rác cùng lúc, vừa giữ độ trễ CPU chỉ **`144.93 – 309.78 ms`**. |
| **"Khi người dân chụp một ảnh không phải rác (cái laptop, bàn tay) thì sao?"** | Hệ thống áp dụng 3 lớp phòng thủ: (1) Nếu Stage-1 không thấy vật thể (`detected_count == 0`), nhân hệ số phạt **`0.55x`** khiến điểm tối đa $\le 0.55 < 0.60$; (2) Lọc box tràn màn hình `>= 88%` có Stage-2 `< 0.03` (*Full-Bleed OOD*); (3) Kết quả dưới ngưỡng **`60%`** (gấp `7.2x` mức ngẫu nhiên $1/12$) bật cờ `is_ood = true` (`MSG-CLS-02`) và đẩy mẫu vào hàng đợi `LowConfidenceAuto` để Staff gán nhãn bổ sung. |
| **"Nếu Admin khóa loại rác `Pin` hay một loại khác (`IsActive = false`), AI có tự đoán lại không?"** | Không để lọt về FE: cả `rules.json` tại FastAPI và `WasteScanController.cs` tại `.NET 10` đều kiểm tra trạng thái `Active` trên `MasterWasteCategory`. Vật thể bị tắt bị loại khỏi kết quả chính, hệ thống fallback sang vật thể `Active` kế tiếp đủ `>= 60%` hoặc trả OOD, và lưu lịch sử `AiScanHistory` **sau bước lọc này**. |
| **"Làm sao đảm bảo sau khi thu thập thêm ảnh từ người dân và retrain thì không bị Data Leakage?"** | Thực thi cơ chế **2 tầng**: Backend khóa vĩnh viễn `StickySplit` dựa theo `ImageSha256` (`70/20/10`) để ảnh `Test` không bao giờ trượt vào `Train` ở các phiên bản sau; FastAPI `/api/v1/datasets/curate` hậu kiểm phép giao SHA-256 trước khi tạo `manifest.json`. |
