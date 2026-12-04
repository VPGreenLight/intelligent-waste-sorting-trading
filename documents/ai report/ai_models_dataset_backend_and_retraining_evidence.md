# HỒ SƠ MINH CHỨNG KỸ THUẬT: THÔNG SỐ MODELS AI, BỘ DỮ LIỆU, LUỒNG XỬ LÝ BACKEND & QUY TRÌNH RETRAIN – UPDATE MODEL

> **Dự án:** EcoLink – Hệ thống hỗ trợ phân loại và kết nối thu mua rác thải tái chế thông minh (`SEP490_G141`)  
> **Phiên bản:** `1.0` | **Ngày lập hồ sơ:** `2026-12-04`  
> **Tài liệu cùng bộ:** [Đặc tả Luồng Xử Lý AI & Retrain (`v3.0`)](./ai_workflow_and_retraining_specification.md) · [Báo cáo Tổng kết Huấn luyện YOLO26 (`v3.1`)](./B%C3%A1o%20c%C3%A1o%20t%E1%BB%95ng%20k%E1%BA%BFt%20qu%C3%A1%20tr%C3%ACnh%20hu%E1%BA%A5n%20luy%E1%BB%87n.md) · [API Module 03](../api%20contact/03_module_ai_waste_classification_api.md) · [API Module 11 (`M-13`)](../api%20contact/11_module_ai_misclassification_feedback_dataset_curation_api.md)  
> **Mục đích:** Cung cấp bằng chứng kỹ thuật định lượng (trích xuất trực tiếp từ tệp trọng số nhị phân `.pt`/`.pth`, thư mục dữ liệu `data/`, mã nguồn `.NET 10` + `FastAPI v3.0.0`, CSDL `PostgreSQL 16` và bộ `266` test cases tự động) phục vụ đối chiếu và bảo vệ trước Hội đồng.

---

## Mục Lục

1. [Minh Chứng Thông Số & Checkpoint Các Models AI](#1-minh-chứng-thông-số--checkpoint-các-models-ai)
2. [Minh Chứng Bộ Dữ Liệu (Dataset), Phân Bổ Lớp & Chống Rò Rỉ Dữ Liệu](#2-minh-chứng-bộ-dữ-liệu-dataset-phân-bổ-lớp--chống-rò-rỉ-dữ-liệu)
3. [Minh Chứng Luồng Xử Lý AI Ở Backend (`.NET 10`) & Microservice (`FastAPI`)](#3-minh-chứng-luồng-xử-lý-ai-ở-backend-net-10--microservice-fastapi)
4. [Minh Chứng Quy Trình Retrain & Update Model Lên Hệ Thống (Zero-Downtime)](#4-minh-chứng-quy-trình-retrain--update-model-lên-hệ-thống-zero-downtime)
5. [Bộ Lệnh Kiểm Chứng Trực Tiếp Trước Hội Đồng (Live Verification Cheat-Sheet)](#5-bộ-lệnh-kiểm-chứng-trực-tiếp-trước-hội-đồng-live-verification-cheat-sheet)

---

## 1. Minh Chứng Thông Số & Checkpoint Các Models AI

### 1.1. Kiểm Kê Vật Lý & Mã Băm `SHA-256` Của 8 Tệp Trọng Số Trên Đĩa

Toàn bộ các tệp trọng số hiện lưu trữ tại thư mục [`src/Ecolink.AiService/models/`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.AiService/models) và được đăng ký quản lý tập trung qua [`model_manager.py`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.AiService/model_manager.py#L204-L262):

| Tệp Checkpoint | Model ID trên API | Kích thước chính xác (Bytes / MB) | `SHA-256` (16 ký tự đầu) | Số tham số thực (`numel`) | Cấu trúc / Tensors | Input Size | Vai trò vận hành thực tế |
|:---|:---:|:---:|:---:|:---:|:---:|:---:|:---|
| **`yolo26n_waste_detect.pt`** | `yolo26_detect` *(Stage-1)* | `5,437,189` B (`5.19 MB`) | `2b31bf35099cba9d` | **`2,539,232`** | `24` top modules | `640 × 640` | **Stage-1 Detector chính** (End-to-End NMS-Free, 12 lớp phế liệu) |
| **`yolo26s_waste_cls.pt`** | `yolo26s_cls` *(Stage-2)* | `11,052,930` B (`10.54 MB`) | `e5a81eecc7075663` | **`5,458,380`** | `11` top modules | `256 × 256` | **Stage-2 Classifier chính** (`C3k2 + C2PSA`, 12c $\rightarrow$ 10 danh mục) |
| **`yolo26n_waste_cls.pt`** | `yolo26n_cls` | `3,197,371` B (`3.05 MB`) | `396522a5d8f05c5b` | `1,538,790` | `11` top modules | `224 × 224` | Phân loại nhanh theo lô (`classify/batch`) & fallback cho Stage-2 |
| **`yolo26n.pt`** | *(Auxiliary COCO)* | `5,544,453` B (`5.29 MB`) | `9b09cc8bf347f0fc` | `2,572,280` | `24` top modules | `320 × 320` | Bộ dò phụ trợ COCO 80 lớp bắt vật chứa trong suốt (`bottle`, `cup`, `wine glass`, `vase`, `bowl`, `book`) & fallback Stage-1 |
| **`best.pt`** | *(Fallback Cls)* | `2,974,280` B (`2.84 MB`) | `3036f5b85c9e174f` | `1,445,974` | `10` top modules | `224 × 224` | Checkpoint baseline `YOLOv8n-cls` (6 lớp TrashNet) & dự phòng tầng cuối |
| **`mobilenet_v3_best.pth`** | `mobilenet_v3` | `6,229,147` B (`5.94 MB`) | `c8c497a7e59f8f5a` | `1,536,152` *(state\_dict)* / `2.54M` *(arch)* | `244` state tensors | `224 × 224` | Mô hình Torchvision đối chiếu benchmark thiết bị di động / nhúng |
| **`efficientnet_b0_best.pth`** | `efficientnet_b0` | `16,359,237` B (`15.60 MB`) | `ebdd8866eb3f110e` | `4,057,299` *(state\_dict)* / `5.29M` *(arch)* | `360` state tensors | `224 × 224` | Mô hình Torchvision đối chiếu benchmark ảnh tĩnh 6 lớp |
| **`yolov8n_waste_detect.pt`** | *(Legacy Fallback)* | `51,208,530` B (`48.84 MB`) | `d6352fac85ac2b13` | — | Ultralytics Detect | `640 × 640` | Trọng số detector thế hệ cũ giữ làm fallback dự phòng tầng 2 |

> **Hỗ trợ tương thích ngược (`MODEL_ALIASES` tại `model_manager.py#L41-L47`):**  
> `yolov8_detect -> yolo26_detect`, `yolo26 -> yolo26_detect`, `yolo26s -> yolo26s_cls`, `yolov8n -> yolo26n_cls`, `yolo26n -> yolo26n_cls`.

---

### 1.2. Metadata Huấn Luyện (`train_args`, `train_metrics`, `model.names`) Trích Xuất Trực Tiếp Từ File `.pt` / `.pth`

Khi nạp trực tiếp các checkpoint bằng `torch.load(..., map_location="cpu", weights_only=False)`, siêu dữ liệu lưu cứng bên trong từng file nhị phân xác nhận chính xác thông số huấn luyện và kết quả đạt được:

#### A. Checkpoint Stage-1: `yolo26n_waste_detect.pt`
* **Timestamp đóng gói:** `2026-11-22T13:58:07.878438+00:00` (Ultralytics `v8.4.216`)
* **`train_args` lưu trong checkpoint:**
  * `task: "detect"`, `model: "yolo26n.pt"`, `imgsz: 640`, `epochs: 35`, `batch: 32`
  * `optimizer: "AdamW"`, `lr0: 0.001`, `lrf: 0.01`, `cos_lr: True`, `erasing: 0.4`, `patience: 10`, `hsv_s: 0.4`, `hsv_v: 0.4`, `degrees: 15.0`
* **`train_metrics` lưu trong checkpoint:**
  * `metrics/precision(B)` = **`0.84711`** (**`84.71%`**)
  * `metrics/recall(B)` = **`0.85275`** (**`85.28%`**)
  * `metrics/mAP50(B)` = **`0.90781`** (**`90.78%`** — vượt ngưỡng mục tiêu đồ án $\ge 88\%$)
  * `metrics/mAP50-95(B)` = **`0.83274`** (**`83.27%`**)
  * `val/box_loss: 0.42227`, `val/cls_loss: 0.58985`, `val/l1_loss: 0.01066`, `fitness: 0.83274`

#### B. Checkpoint Stage-2: `yolo26s_waste_cls.pt`
* **Timestamp đóng gói:** `2026-11-21T17:12:32.474503+00:00` (Ultralytics `v8.4.216`, huấn luyện trên Kaggle GPU Tesla T4)
* **`train_args` lưu trong checkpoint:**
  * `task: "classify"`, `model: "yolo26s-cls.pt"`, `imgsz: 256`, `epochs: 40`, `batch: 64`
  * `optimizer: "AdamW"`, `lr0: 0.0005`, `lrf: 0.01`, `cos_lr: True`, `dropout: 0.1`, `erasing: 0.1`, `patience: 12`, `hsv_s: 0.3`, `hsv_v: 0.3`, `degrees: 15.0`
* **`train_metrics` lưu trong checkpoint:**
  * `metrics/accuracy_top1` = **`0.97147`** (**`97.15%`** đỉnh nội bộ / **`97.10%`** nghiệm thu Validation `1,542` ảnh)
  * `metrics/accuracy_top5` = **`0.99870`** (**`99.87%`**)
  * `val/loss` = **`0.12142`**, `fitness: 0.98508`
  * **Kiểm thử mù độc lập (`1,045` ảnh Blind Test chưa từng xuất hiện trong Train/Val):** **`96.17%`** (đủ 12 lớp) và **`96.65%`** (khi gộp 6 nhóm).

#### C. Từ điển 12 lớp gốc nhúng trong cả `yolo26n_waste_detect.pt` & `yolo26s_waste_cls.pt` (`model.names`)
```python
{
  0: 'battery',    1: 'biological',  2: 'brown-glass',  3: 'cardboard',
  4: 'clothes',    5: 'green-glass', 6: 'metal',        7: 'paper',
  8: 'plastic',    9: 'shoes',      10: 'trash',       11: 'white-glass'
}
```
Tại tầng suy luận ([`model_manager.py#L77-L107`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.AiService/model_manager.py#L77-L107)), xác suất của 3 lớp thủy tinh (`2: brown-glass`, `5: green-glass`, `11: white-glass`) được **cộng gộp bảo toàn tổng xác suất** về nhãn chuẩn `glass`, tạo thành đúng **10 danh mục chuẩn EcoLink**.

#### D. Metadata các mô hình đối chiếu còn lại
* **`yolo26n_waste_cls.pt`:** `imgsz=224`, `epochs=12`, `batch=32`, `AdamW` $\rightarrow$ `accuracy_top1 = 0.89567` (`89.57%`), `val/loss = 0.3325` (`6` lớp TrashNet).
* **`best.pt` (`YOLOv8n-cls`):** `imgsz=224`, `epochs=15`, `batch=16` $\rightarrow$ `accuracy_top1 = 0.91732` (`91.73%`).
* **`mobilenet_v3_best.pth`:** Đạt đỉnh tại `epoch = 7`, `val_acc = 0.911417` (`91.14%`), `classes = ['cardboard', 'glass', 'metal', 'paper', 'plastic', 'trash']`.
* **`efficientnet_b0_best.pth`:** Đạt đỉnh tại `epoch = 9`, `val_acc = 0.923228` (`92.32%`), `classes = ['cardboard', 'glass', 'metal', 'paper', 'plastic', 'trash']`.

---

### 1.3. Tổng Hợp Đối Chiếu Benchmark 5 Mô Hình & Độ Trễ Thực Tế (`evaluate_models.py`)

Đo trực tiếp trên cùng máy chủ CPU `12th Gen Intel Core i9-12900KF` bằng [`evaluate_models.py`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/evaluate_models.py) (tập `508` ảnh `data/trashnet_split/val`) và pipeline End-to-End FastAPI:

| Chỉ số đánh giá | `yolo26_detect` *(Two-Stage 640→256)* | `yolo26s_cls` *(256px, 12c)* | `yolo26n_cls` *(224px)* | `YOLOv8n-cls` *(best.pt)* | `mobilenet_v3` *(224px)* | `efficientnet_b0` *(224px)* |
|:---|:---:|:---:|:---:|:---:|:---:|:---:|
| **Stage-1 Detection (`mAP@0.5` / `mAP@0.5:0.95`)** | **`90.78%` / `83.27%`** | — *(Single-stage)* | — | — | — | — |
| **Stage-2 Val (`1,542` ảnh) / Blind Test (`1,045` ảnh)** | *(Dùng `yolo26s_cls`)* | **`97.10%` / `96.17%`** | — | — | — | — |
| **TrashNet `508` Val (Top-1)** | — | `91.73%`* | `89.37%` | `91.73%` | `91.14%` | **`92.32%`** |
| **Độ chính xác `Cardboard` / `Glass` / `Plastic`** | — | **`98.8%` / `94.1%` / `97.9%`** | `91.4% / 81.2% / 90.7%` | `90.1% / 88.1% / 88.7%` | `96.3% / 82.2% / 94.8%` | `91.4% / 85.1% / 91.8%` |
| **Độ chính xác `Metal` / `Paper`** | — | `96.3%` / `96.6%` | `91.5%` / `95.0%` | `97.6%` / `95.8%` | `90.2%` / `95.8%` | **`98.8%` / `97.5%`** |
| **Độ trễ suy luận CPU (Warm)** | **`144.93 – 309.78 ms`** *(đa vật thể)* | `43.57 ms` | **`25.95 ms`** | `29.20 ms` | `30.95 ms` | `67.79 ms` |

*(\*Lưu ý: Trên `28` ảnh thư mục `trash` cũ của TrashNet vốn chứa túi nilon và giấy vụn nhầu, mô hình 12 lớp phân rã chính xác về `plastic`/`paper` nên chỉ số cột `trash` TrashNet giảm biểu kiến, trong khi trên tập Blind Test 12 lớp độc lập đạt **`96.17%`**).*

---

## 2. Minh Chứng Bộ Dữ Liệu (Dataset), Phân Bổ Lớp & Chống Rò Rỉ Dữ Liệu

### 2.1. Quy Mô & Kiểm Kê Thư Mục Dataset Thực Tế

Hệ thống kết hợp **3 nguồn dữ liệu có kiểm chứng chống rò rỉ**:

1. **Bộ dữ liệu huấn luyện chính 12 lớp (Garbage Classification – Kaggle Pipeline):**
   * **Xử lý sạch & chống rò rỉ trước khi chia:** Loại bỏ ảnh trùng byte tuyệt đối bằng **`SHA-256`**, gom nhóm các ảnh chụp liên tiếp cùng vật thể/góc máy bằng Perceptual Hash **`dHash (8×8)`** và chia theo nhóm (**Group Split**) để không bao giờ có 2 ảnh gần giống nhau nằm ở cả `Train` và `Val/Test`.
   * **Cắt trần cân bằng lớp (`Class Cap = 1,050` ảnh/lớp):** Khắc phục triệt để độ lệch mẫu gốc (`clothes = 5,325` ảnh, `shoes = 1,977` ảnh).
   * **Quy mô sau làm sạch & cân bằng (`10,295` ảnh):**
     * **`Train` (`75%`):** `7,708` ảnh
     * **`Validation` (`15%`):** `1,542` ảnh
     * **`Blind Test` (`10%`):** `1,045` ảnh (giữ kín hoàn toàn trong suốt quá trình train & chọn epoch).

2. **Bộ dữ liệu đối chiếu chuẩn tại kho lưu trữ cục bộ ([`data/trashnet_split/`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/data/trashnet_split)):**
   Kiểm đếm trực tiếp trên ổ cứng gồm **`2,525` tệp ảnh hợp lệ** (chia từ [`data/dataset-resized/`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/data/dataset-resized)):

| Thư mục lớp | `train` (`data/trashnet_split/train`) | `val` (`data/trashnet_split/val`) | Tổng cộng | Tỷ lệ `Val` |
|:---|:---:|:---:|:---:|:---:|
| `cardboard` | `322` | `81` | `403` | `20.1%` |
| `glass` | `399` | `101` | `500` | `20.2%` |
| `metal` | `327` | `82` | `409` | `20.0%` |
| `paper` | `475` | `119` | `594` | `20.0%` |
| `plastic` | `385` | `97` | `482` | `20.1%` |
| `trash` | `109` | `28` | `137` | `20.4%` |
| **Tổng cộng** | **`2,017` ảnh** | **`508` ảnh** | **`2,525` ảnh** | **`20.1%`** |

3. **Kho dữ liệu thực tế sinh ra trong vận hành (`Active Learning Pool` – `M-13`):**
   * Lưu trữ ảnh gốc trên **Cloudflare R2** (`ai-scans/yyyy/MM/{sha256[..16]}.{ext}`), quản lý metadata trên PostgreSQL (`ai_scan_histories`, `ai_dataset_items`, `ai_dataset_versions`) và xuất bản kê thực tế tại [`data/curated_datasets/`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/data/curated_datasets) (ví dụ `data/curated_datasets/v8.15.719/manifest.json`).

---

### 2.2. Chuẩn Hóa 10 Lớp YOLO (`YoloClassOrder` `0..9`) & Chính Sách Thương Mại

Mã nguồn [`AiCategoryNormalizer.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/AiCategoryNormalizer.cs#L15-L78) cố định thứ tự chỉ mục lớp YOLO `0..9` và từ điển `29` bí danh (`LabelAliases`) để đồng bộ tuyệt đối giữa C# Backend, file `data.yaml` khi xuất `.zip` và Python FastAPI:

| YOLO Index | Mã chuẩn (`Code`) | Tên hiển thị tiếng Việt | `IsRecyclable` (Thương mại) | Các Alias tự động quy chuẩn về mã này (`LabelAliases`) |
|:---:|:---|:---|:---:|:---|
| **`0`** | `battery` | Pin & Rác nguy hại | `false` *(Chỉ hướng dẫn an toàn)* | `battery`, `pin`, `ewaste`, `ewaste_disposal` |
| **`1`** | `biological` | Rác hữu cơ & Thực phẩm | `false` *(Chỉ hướng dẫn xử lý)* | `biological`, `organic`, `huu_co` |
| **`2`** | `cardboard` | Bìa Carton | **`true`** *(Cho phép mua bán)* | `cardboard`, `cardboard_box`, `carton`, `corrugated` |
| **`3`** | `clothes` | Vải vóc & Quần áo cũ | `false` *(Chỉ hướng dẫn quyên góp/xử lý)* | `clothes`, `textile`, `quan_ao` |
| **`4`** | `glass` | Thủy tinh | **`true`** *(Cho phép mua bán)* | `glass`, `glass_bottle`, `brown-glass`, `green-glass`, `white-glass`, `thuy_tinh` |
| **`5`** | `metal` | Kim loại & Vỏ lon | **`true`** *(Cho phép mua bán)* | `metal`, `metal_can`, `aluminum`, `steel`, `kim_loai` |
| **`6`** | `paper` | Giấy báo & Sách vở | **`true`** *(Cho phép mua bán)* | `paper`, `office-paper`, `newspaper`, `giay` |
| **`7`** | `plastic` | Nhựa tái chế | **`true`** *(Cho phép mua bán)* | `plastic`, `plastic_bottle`, `pet`, `hdpe`, `pp`, `nhua` |
| **`8`** | `shoes` | Giày dép cũ | `false` *(Chỉ hướng dẫn xử lý)* | `shoes`, `giay_dep` |
| **`9`** | `trash` | Rác thải không tái chế | `false` *(Chỉ hướng dẫn bỏ thùng)* | `trash` |

---

### 2.3. Minh Chứng Thuật Toán `Sticky Stratified Split 70/20/10` Chống Rò Rỉ Hai Tầng (`BR-CLS-07`)

Khi đóng gói phiên bản Dataset mới để retrain, EcoLink kiểm soát chống rò rỉ dữ liệu ở **cả 2 tầng**:

1. **Tầng 1 – Phân chia cố định theo mã băm tại Backend ([`AiDatasetCurationService.cs#L631-L748`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/AiDatasetCurationService.cs#L631-L748)):**
   * **Bước 1 (Gom nhóm `SHA-256`):** Gom toàn bộ mẫu `VerifiedLabeled` theo `ImageSha256` (`uq_ai_dataset_items_sha256`) để mọi bản sao vật lý luôn đi cùng nhau.
   * **Bước 2 (Khóa vĩnh viễn `StickySplit`):** Nếu một mẫu đã từng được gán vào `Train`, `Validation` hoặc `Test` ở phiên bản `v1.0`, trường `AiDatasetItem.StickySplit` giữ cố định tập đó ở mọi phiên bản `v1.1`, `v1.2`... — **tuyệt đối không xảy ra hiện tượng ảnh `Test` của bản trước lọt vào `Train` của bản sau**.
   * **Bước 3 (Phân tầng phần bù có hạt giống tất định):** Các mẫu mới chưa có `StickySplit` được sắp xếp bằng khóa băm tất định `SHA256("{versionCode}:{ImageSha256}")` và rót vào từng lớp theo hạn ngạch thiếu hụt để tổng mỗi lớp hội tụ đúng tỷ lệ **`70% Train / 20% Validation / 10% Test`**, đồng thời tính `ImbalanceRatio = maxClassCount / minClassCount` (cảnh báo nếu `> 2.50`, hằng số `MaxHealthyImbalanceRatio = 2.50m`).
2. **Tầng 2 – Hậu kiểm giao tập độc lập tại FastAPI ([`app.py#L677-L685`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.AiService/app.py#L677-L685)):**
   * Endpoint `POST /api/v1/datasets/curate` kiểm tra trực tiếp phép giao tập hợp mã băm `split_hashes["train"] & split_hashes["test"]` và `split_hashes["train"] & split_hashes["val"]`. Nếu khác rỗng, AI Service lập tức từ chối với HTTP **`400 Bad Request`** (`"Phát hiện rò rỉ dữ liệu (trùng image_sha256 giữa tập Train và Validation/Test)."`).

---

## 3. Minh Chứng Luồng Xử Lý AI Ở Backend (`.NET 10`) & Microservice (`FastAPI`)

### 3.1. Sơ Đồ Tuần Tự (Sequence Diagram) Cấp Độ Class & Method

```mermaid
sequenceDiagram
    autonumber
    actor U as "Người dùng (Web/Mobile)"
    participant WC as "WasteScanController (.NET 10)"
    participant HC as "AiVisionHttpClient"
    participant FA as "FastAPI app.py (Port 8000)"
    participant MM as "ModelManager (YOLO26)"
    participant RE as "WasteRuleEngineService"
    participant FS as "AiFeedbackService"
    participant R2 as "Cloudflare R2 & PostgreSQL 16"

    U->>WC: "POST /api/v1/waste-scan/classify (file <= 10 MB, model=yolo26_detect)"
    WC->>WC: "Kiểm tra file != null, Length <= 10 MB, đuôi .jpg/.png/.webp/.bmp, model hợp lệ"
    WC->>HC: "ClassifyWasteImageAsync(stream, fileName, model)"
    HC->>FA: "POST /api/v1/classify (multipart/form-data)"
    FA->>FA: "Kiểm tra MAX_IMAGE_SIZE_BYTES (10 MB) & PIL RGB"
    FA->>MM: "predict(pil_image, yolo26_detect, threshold=0.60)"
    MM->>MM: "Stage-1 yolo26n_waste_detect.pt (640px) + COCO yolo26n.pt (320px)"
    MM->>MM: "Square Context Crop (<=288px) -> Stage-2 yolo26s_waste_cls.pt (256px batch)"
    MM->>MM: "Center-Weighted ROI + PET/Battery/Ruled-Paper Guards + Full-Bleed OOD Filter"
    MM-->>FA: "top_prediction, detected_objects[], category_summary"
    FA->>FA: "Kiểm tra rules.json[label].is_active (false -> is_ood = true)"
    FA-->>HC: "WasteClassificationResponse (JSON)"
    HC-->>WC: "AiScanResultDto"
    WC->>RE: "GetSortingGuideAsync(label) cho từng detectedObject & topPrediction"
    WC->>WC: "Che nhãn Inactive -> unknown; đôn vật thể Active >= 0.60 hoặc ép OOD"
    WC->>FS: "RecordScanHistoryAsync(imageBytes, callerId, filteredAiResult)"
    FS->>R2: "Upload R2 (ai-scans/yyyy/MM/sha256) + INSERT ai_scan_histories"
    alt "Nếu OOD hoặc Confidence < 0.60"
        FS->>R2: "Tự động UPSERT ai_dataset_items (LowConfidenceAuto, Unlabeled)"
        WC-->>U: "200 OK (MSG-CLS-02, sortingGuide = null, scanId, imageUrl)"
    else "Hợp lệ & Active (Confidence >= 0.60)"
        FS->>R2: "TryAwardDailyScanFertilizerAsync (tặng phân bón quét rác ngày)"
        WC->>WC: "Tính lại categorySummary & detectedCount trên các vật thể Active >= 0.60"
        WC-->>U: "200 OK (MSG-CLS-01, sortingGuide, detectedObjects[], scanId, imageUrl)"
    end
```

---

### 3.2. Bảng Đối Chiếu Mã Nguồn Thực Thi & Thuật Toán Cốt Lõi

| Tầng | Tệp mã nguồn & Dòng lệnh | Hàm / Thành phần chính | Cơ chế kỹ thuật & Công thức thực thi trong code |
|:---:|:---|:---|:---|
| **BE** | [`WasteScanController.cs#L46-L244`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.WebApi/Controllers/WasteScanController.cs#L46-L244) | `ClassifyImage` | • Giới hạn `[RequestSizeLimit(12 MB)]` & `MaxScanImageBytes = 10 MB` (`MSG-CLS-04`).<br>• Gắn `SortingGuide` từng vật thể (`L116-L139`); nếu danh mục bị Admin tắt (`objGuide == null`) thì đổi `label = "unknown"`, `isPrimary = false`.<br>• Nếu `TopPrediction` rơi vào danh mục `Inactive`, tự tìm vật thể `Active` có `Confidence >= ConfidenceThreshold` cao nhất đôn lên đầu (`L155-L178`); nếu không còn thì ép `IsOutOfDistribution = true` (`L179-L190`).<br>• Chỉ gọi `RecordScanHistoryAsync` **sau khi lọc xong** (`L196-L207`) để tránh ghi sai nhãn lịch sử hoặc cộng nhầm túi phân bón Cây ảo. |
| **BE** | [`AiVisionHttpClient.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/AiVisionHttpClient.cs) | `ClassifyWasteImageAsync`, `CurateDatasetAsync`, `SyncRulesAsync` | Giao tiếp HTTP bất đồng bộ sang FastAPI cổng `8000`, ánh xạ JSON snake\_case $\leftrightarrow$ DTO C#, bắt lỗi kết nối trả `AiScanResultDto { Success = false }` an toàn. |
| **BE** | [`WasteRuleEngineService.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/WasteRuleEngineService.cs) | `GetSortingGuideAsync`, `PublishSortingRuleAsync` | Đọc/cache quy tắc phân loại đang `ACTIVE` của các `WasteCategory` có `Status == "Active"`; khi Admin publish luật mới sẽ xóa cache và gọi `PUT /api/v1/rules` sang FastAPI. |
| **BE** | [`AiFeedbackService.cs#L49-L160`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/AiFeedbackService.cs#L49-L160)<br>[`#L545-L645`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/AiFeedbackService.cs#L545-L645) | `RecordScanHistoryAsync`, `SubmitFeedbackAsync`, `ReviewFeedbackAsync` | • Băm `SHA-256` ảnh gốc, lưu R2 (`fallback local://` nếu mất mạng R2), tự thêm `LowConfidenceAuto` khi `isOod`.<br>• Hỗ trợ 3 quyết định duyệt của Staff: `ApproveAndLabel`, `ApproveToQueue`, `Reject` (bắt buộc `reviewNote >= 5` ký tự và tự khóa mẫu `Excluded` khỏi Dataset theo `BR-CLS-06`). |
| **BE** | [`AiDatasetCurationService.cs#L359-L617`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/AiDatasetCurationService.cs#L359-L617)<br>[`AiDatasetExportBuilder.cs#L21-L160`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/AiDatasetExportBuilder.cs#L21-L160) | `CreateDatasetVersionAsync`, `ExportDatasetVersionAsync`, `BuildZipAsync` | Chia `Sticky Stratified Split 70/20/10` trong Transaction, ghi `AuditLog`, đồng bộ FastAPI (có fallback `aiSyncWarning` nếu AI offline), nén `.zip` luồng bộ nhớ (`yolo` kèm `data.yaml` 10 lớp hoặc `imagefolder`). |
| **AI** | [`model_manager.py#L149-L173`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.AiService/model_manager.py#L149-L173) | `compute_center_weighted_score` | Chấm điểm ưu tiên vật thể người dùng cầm gần tâm camera thay vì vật cản nền:<br>$$S = \text{conf} \times \left(\text{clamp}(A_{\text{ratio}}, 0.008, 0.18)\right)^{0.15} \times e^{-2.4 \, d_{\text{center}}^2} \times b_{\text{handheld}}$$ |
| **AI** | [`model_manager.py#L460-L1004`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.AiService/model_manager.py#L460-L1004) | `_extract_multi_object_candidates`, `_classify_crops_batch` | • Cắt **Square Context Crop** (giới hạn cạnh `<= 288px` trước khi letterbox vuông) đưa vào batch `yolo26s_cls` (`imgsz=256`).<br>• **4 lớp bảo vệ chuyên biệt:** `Backlit PET Guard` (chai nhựa ngược sáng), `False-Hazard Battery Guard` (chống báo giả pin nguy hại), `Ruled-Paper vs Clothes Guard` (giấy kẻ ngang không bị nhầm thành sọc vải), `Full-Bleed OOD Filter` (loại khung nhiễu tràn $\ge 88\%$ khung hình) và giảm `0.55x` khi `detected_count == 0`. |
| **AI** | [`app.py#L312-L410`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.AiService/app.py#L312-L410)<br>[`#L550-L725`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.AiService/app.py#L550-L725) | `classify_waste_image`, `update_rules`, `curate_dataset_version`, `reload_ai_models` | Thực thi `MAX_IMAGE_SIZE_BYTES = 10 MB`, kiểm tra `is_active` trong `rules.json`, đồng bộ luật (`List[str] \| str`), kiểm định chống rò rỉ `SHA-256` và nạp nóng trọng số. |

---

### 3.3. Minh Chứng Lược Đồ CSDL PostgreSQL (`7` Bảng AI & Các Ràng Buộc Duy Nhất)

Định nghĩa tại [`AiCurationConfigurations.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Data/Configurations/AiCurationConfigurations.cs) và [`WasteAndAiConfigurations.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Data/Configurations/WasteAndAiConfigurations.cs):

| Bảng vật lý PostgreSQL | Entity C# | Khóa duy nhất (`UNIQUE`) & Chỉ mục hiệu năng | Mục đích bảo toàn dữ liệu |
|:---|:---|:---|:---|
| `waste_categories` | `WasteCategory` | `uq_waste_categories_code` (`code` UNIQUE) | Danh mục gốc 10 lớp rác (`Active`/`Inactive`, `IsRecyclable`) |
| `sorting_guidance_rules` | `SortingGuidanceRule` | `uq_sorting_guidance_rules_category_id` (`1-1` với danh mục) | Quy tắc màu thùng, bước sơ chế & cảnh báo nguy hại (`DRAFT`/`ACTIVE`) |
| `ai_scan_histories` | `AiScanHistory` | `idx_ai_scan_histories_sha256`, `idx_ai_scan_histories_ood` | Lưu lịch sử mọi lượt quét, tọa độ `DetectedObjectsJson` & mã băm ảnh |
| `ai_feedback_logs` | `AIFeedbackLog` | **`uq_ai_feedback_logs_scan_id`** (`ScanId` UNIQUE), `idx_ai_feedback_logs_status_created` | Chặn báo cáo trùng 1 lượt quét (`409 Conflict` – `BR-CLS-05`) |
| `ai_dataset_items` | `AiDatasetItem` | **`uq_ai_dataset_items_sha256`** (`ImageSha256` UNIQUE), Index `(StickySplit, GroundTruthLabel)` | Khử trùng lặp tuyệt đối kho mẫu huấn luyện & khóa cứng `StickySplit` |
| `ai_dataset_versions` | `AiDatasetVersion` | **`uq_ai_dataset_versions_code`** (`VersionCode` UNIQUE) | Quản lý phiên bản Dataset (`70/20/10`), `ImbalanceRatio`, `SyncedToAiAt` |
| `ai_dataset_version_items` | `AiDatasetVersionItem` | UNIQUE `(VersionId, DatasetItemId)`, Index `(VersionId, AssignedSplit, CategoryCodeSnapshot)` | Chụp nhanh bất biến nhãn & hộp bao YOLO của từng mẫu tại thời điểm đóng gói |

---

### 3.4. Minh Chứng Kiểm Thử Tự Động (`266` Test Cases Bảo Vệ Luồng AI)

Toàn bộ logic phân loại AI, chuẩn hóa 10 nhãn, lọc danh mục `Inactive`, phản hồi sai và đóng gói Dataset `70/20/10` đều được kiểm chứng tự động qua **`266` test cases** (`100% Pass`):

| Cấp kiểm thử | Tệp Test thực tế | Số lượng Test Cases | Phạm vi kiểm chứng chính |
|:---:|:---|:---:|:---|
| **Unit Test** | [`AiClassificationUnitTests.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.UnitTests/Module02_AiClassification/AiClassificationUnitTests.cs) | **`34`** (`34 [Fact]`) | `WasteScanController` (`10 MB` limit, đuôi file, OOD `< 60%`, fallback danh mục `Inactive`, Rule Engine publish) |
| **Unit Test** | [`AiCategoryNormalizerTests.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.UnitTests/Module02_AiClassification/AiCategoryNormalizerTests.cs) | **`62`** (`4 [Fact] + 58 [InlineData]`) | Ánh xạ 29 alias về 10 lớp chuẩn, thứ tự `YoloClassOrder` `0..9`, băm `SHA-256` |
| **Unit Test** | [`WasteCatalogValidatorTests.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.UnitTests/Module02_AiClassification/WasteCatalogValidatorTests.cs) | **`36`** (`2 [Fact] + 34 [InlineData]`) | Ràng buộc FluentValidation tạo/sửa danh mục rác và quy tắc phân loại |
| **Unit Test** | [`AiFeedbackCurationTests.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.UnitTests/Module13_AiFeedbackCuration/AiFeedbackCurationTests.cs) | **`22`** (`22 [Fact]`) | Thu thập OOD tự động, chặn trùng `scanId`, duyệt 3 chế độ, **Sticky Stratified Split `70/20/10`**, xuất `.zip` |
| **Unit Test** | [`AiCurationValidatorTests.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.UnitTests/Module13_AiFeedbackCuration/AiCurationValidatorTests.cs) | **`70`** (`6 [Fact] + 64 [InlineData]`) | Kiểm tra tọa độ hộp bao YOLO `(0, 1]`, tổng tỷ lệ `Train+Val+Test == 100`, độ dài `reviewNote` |
| **Integration** | [`WasteScanTests.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/EcoLink.ApiTests/WasteScanTests.cs) | **`26`** (`22 [Fact] + 4 [InlineData]`) | Luồng HTTP thực tế qua pipeline `.NET 10`: phân quyền, quét ảnh, lọc danh mục `Inactive`, lịch sử quét |
| **Integration** | [`AiCurationTests.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/EcoLink.ApiTests/AiCurationTests.cs) | **`16`** (`16 [Fact]`) | Luồng E2E từ Citizen gửi báo sai $\rightarrow$ `Staff [REVIEW_AI]` gán nhãn $\rightarrow$ `Staff [CURATE_DATASET]` đóng gói & tải `.zip` |
| **TỔNG CỘNG** | **7 Test Suites (`Module 02` + `Module 13` + `ApiTests`)** | **`266` Cases** | **`224` Unit Tests + `42` Integration API Tests** |

---

## 4. Minh Chứng Quy Trình Retrain & Update Model Lên Hệ Thống (Zero-Downtime)

### 4.1. Sơ Đồ Tổng Thể Pipeline Retrain & Hot-Reload 6 Bước

```mermaid
flowchart LR
    B1["Bước 1: Duyệt & Gán nhãn\nStaff REVIEW_AI\n(PATCH /review, PUT /ai-labeling)"] --> B2["Bước 2: Đóng gói & Xuất ZIP\nStaff CURATE_DATASET\n(70/20/10 + data.yaml)"]
    B2 --> B3["Bước 3: Tải ảnh & Huấn luyện\ntrain.py (--task classify / detect)\nsync_weight_targets()"]
    B3 --> B4["Bước 4: Cổng nghiệm thu\nevaluate_models.py\n(mAP >= 88%, Blind >= 96.17%)"]
    B4 -->|"PASS"| B5["Bước 5: Update & Hot-Reload\nCopy .pt -> models/ +\nPOST /api/v1/models/reload"]
    B4 -->|"FAIL"| B6["Bước 6: Giữ / Rollback bản cũ\nKhôi phục backup .pt +\nPOST /api/v1/models/reload"]
```

---

### 4.2. Hướng Dẫn & Minh Chứng Thực Thi Chi Tiết Từng Bước

#### Bước 1: Nhân viên thẩm định báo cáo sai & gán nhãn chuẩn + hộp bao YOLO (`S-01`, `S-02`)
* Nhân viên có quyền `REVIEW_AI` mở màn hình thẩm định hoặc gọi API `PATCH /api/v1/staff/ai-feedback/{reportId}/review` với chế độ `ApproveAndLabel` (hoặc gán nhãn hàng loạt mẫu OOD tại `PUT /api/v1/staff/ai-labeling/{itemId}`):
```json
{
  "decision": "ApproveAndLabel",
  "verifiedLabel": "plastic",
  "reviewNote": "Chai nhựa PET trong suốt chụp ngược sáng",
  "yoloAnnotations": [
    { "categoryCode": "plastic", "xCenter": 0.512, "yCenter": 0.488, "width": 0.340, "height": 0.625 }
  ]
}
```
* Bản ghi `AiDatasetItem` chuyển sang trạng thái **`VerifiedLabeled`** và lưu vết vào `AuditLog`.

#### Bước 2: Đóng gói phiên bản Dataset `70/20/10` & Xuất gói `.zip` (`S-03`)
1. **Tạo phiên bản Dataset:** Gọi `POST /api/v1/staff/ai-datasets/versions` (quyền `CURATE_DATASET`):
   ```json
   {
     "versionCode": "v1.2.0",
     "versionName": "Dataset Retrain Q4/2026",
     "trainRatio": 70,
     "valRatio": 20,
     "testRatio": 10,
     "syncToAiService": true
   }
   ```
   Backend chạy `ComputeStickyStratifiedSplits`, khóa `StickySplit` và đồng bộ sang FastAPI tạo tệp `data/curated_datasets/v1.2.0/manifest.json` (đã có sẵn 19 bản kê thực tế trong [`data/curated_datasets/`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/data/curated_datasets)).
2. **Xuất gói nén huấn luyện:** Gọi `GET /api/v1/staff/ai-datasets/versions/{versionId}/export?format=yolo` (hoặc `?format=imagefolder` khi train classifier). Theo [`AiDatasetExportBuilder.cs`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.Backend/Ecolink.Infrastructure/Services/AiDatasetExportBuilder.cs#L34-L160), gói `ecolink-dataset-v1.2.0-yolo.zip` sinh ra cấu trúc chuẩn Ultralytics:
   ```text
   ecolink-dataset-v1.2.0-yolo.zip
   ├── data.yaml                                 # Khai báo nc: 10 và names 0..9 khớp YoloClassOrder
   ├── manifest.json                             # Bảng kê SHA-256, URL gốc trên R2, split & hộp bao
   ├── labels/
   │   ├── train/{datasetItemId}.txt             # Định dạng: <classId 0..9> <xCenter> <yCenter> <w> <h>
   │   ├── val/{datasetItemId}.txt
   │   └── test/{datasetItemId}.txt
   └── images/
       ├── train/{datasetItemId}.url.txt         # URL ảnh gốc trên Cloudflare R2 để script tải về
       ├── val/{datasetItemId}.url.txt
       └── test/{datasetItemId}.url.txt
   ```
3. **Đồng bộ tệp ảnh vật lý trước khi train:** Giải nén gói `.zip`, tải ảnh từ danh sách `manifest.json` (hoặc `.url.txt`) thành tệp `.jpg` tương ứng vào `images/{train,val,test}/` (với `format=yolo`) hoặc gộp cùng tập nền vào `data/trashnet_split/` (với `format=imagefolder`).

#### Bước 3: Chạy Script Huấn luyện lại ([`train.py`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/train.py))
Script `train.py` ở thư mục gốc hỗ trợ đầy đủ cả **2 bài toán** và tự động gọi hàm `sync_weight_targets()` ([`train.py#L33-L38`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/train.py#L33-L38)) để chép trọng số tốt nhất (`best.pt`) thẳng vào `src/Ecolink.AiService/models/`:

* **Huấn luyện lại Stage-2 Classifier (`yolo26s_waste_cls.pt`, `256×256`):**
  ```powershell
  .\venv\Scripts\python.exe train.py --task classify --model yolo26s-cls --epochs 35 --batch 32 --imgsz 256
  # Kết quả tự động chép về: src/Ecolink.AiService/models/yolo26s_waste_cls.pt
  ```
* **Huấn luyện lại Stage-1 Object Detector (`yolo26n_waste_detect.pt`, `640×640`):**
  ```powershell
  .\venv\Scripts\python.exe train.py --task detect --data data/curated_datasets/v1.2.0/data.yaml --epochs 30 --batch 16 --imgsz 640
  # Kết quả tự động chép về: src/Ecolink.AiService/models/yolo26n_waste_detect.pt
  ```

#### Bước 4: Kiểm định Nghiệm thu Trước Triển khai ([`evaluate_models.py`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/evaluate_models.py))
```powershell
.\venv\Scripts\python.exe evaluate_models.py
```
Chỉ cho phép cập nhật lên môi trường chạy thật khi đạt đủ **5 cổng kiểm định (Quality Gates)**:
1. Stage-1 `mAP@0.5 >= 88.0%` (và không thấp hơn mốc hiện hành `90.78%` khi train lại tập đầy đủ).
2. Stage-2 Blind Test Accuracy không tụt so với mốc hiện hành (`96.17%` trên 12 lớp).
3. Không có bất kỳ lớp nào trong 10 danh mục bị giảm độ chính xác quá `3.0%`.
4. Độ trễ Two-Stage ấm trên CPU duy trì `<= 350 ms`.
5. Vượt qua bài kiểm thử nhiễu `SYNTHETIC_NOISE_OOD` (`is_out_of_distribution == true`).

#### Bước 5: Cập nhật (Update) Model lên Hệ thống Đang Chạy – **Zero-Downtime Hot-Reload**

Hệ thống **không cần tắt hay khởi động lại** `.NET Backend` hay `FastAPI` nhờ cơ chế xóa cache RAM trong [`ModelManager.reload_models()` (`model_manager.py#L1171-L1182`)](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.AiService/model_manager.py#L1171-L1182) gắn với endpoint [`POST /api/v1/models/reload` (`app.py#L717-L720`)](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/src/Ecolink.AiService/app.py#L717-L720):

* **Trường hợp A – Triển khai trực tiếp trên máy chủ / Local Host:**
  1. Sao lưu bản hiện tại trước khi ghi đè:
     ```powershell
     Copy-Item src\Ecolink.AiService\models\yolo26s_waste_cls.pt src\Ecolink.AiService\models\yolo26s_waste_cls.bak.pt -Force
     ```
  2. Chép trọng số mới vào `src/Ecolink.AiService/models/` (nếu huấn luyện trên Kaggle/máy GPU rời; nếu chạy `train.py` tại chỗ thì `sync_weight_targets` đã tự chép sẵn).
  3. Kích hoạt **Hot-Reload** không gián đoạn:
     ```powershell
     Invoke-RestMethod -Method Post -Uri "http://127.0.0.1:8000/api/v1/models/reload" | ConvertTo-Json -Depth 5
     ```
     `ModelManager` lập tức thực thi `self._loaded_models.clear()` và `self._loaded_weight_names.clear()`. Ngay ở request quét ảnh kế tiếp, `_get_or_load_model()` sẽ tự động nạp tệp `.pt` mới từ đĩa lên RAM/GPU.

* **Trường hợp B – Triển khai trên Docker Compose (`ecolink-ai-service` trong [`docker-compose.yml`](file:///c:/Projects/EcoLink/intelligent-waste-sorting-trading/docker-compose.yml#L31-L43)):**
  1. Đẩy tệp trọng số mới thẳng vào container đang chạy (hoặc mount volume `./src/Ecolink.AiService/models:/app/models`):
     ```powershell
     docker cp src\Ecolink.AiService\models\yolo26s_waste_cls.pt ecolink-ai-service:/app/models/yolo26s_waste_cls.pt
     ```
  2. Gọi lệnh nạp nóng:
     ```powershell
     Invoke-RestMethod -Method Post -Uri "http://localhost:8000/api/v1/models/reload" | ConvertTo-Json -Depth 5
     ```
  3. Phản hồi JSON xác nhận cập nhật thành công tức thì:
     ```json
     {
       "success": true,
       "reloaded_at": "2026-12-04 23:05:00",
       "ready_count": 5,
       "models": [
         { "id": "yolo26_detect", "is_ready": true, "active_weight": "yolo26n_waste_detect.pt", "file_size_mb": 5.19 },
         { "id": "yolo26s_cls", "is_ready": true, "active_weight": "yolo26s_waste_cls.pt", "file_size_mb": 10.54 }
       ]
     }
     ```

#### Bước 6: Quy trình Rollback Tức Thời (`< 30 giây`) & Chuỗi Trọng Số Dự Phòng
* **Rollback chủ động khi phát hiện suy giảm chất lượng:** Khôi phục bản sao lưu `.bak.pt` đè lại tên chuẩn rồi gọi lại `POST /api/v1/models/reload` — toàn bộ quá trình quay lui hoàn tất trong **dưới 30 giây** mà không rớt bất kỳ kết nối người dùng nào:
  ```powershell
  Copy-Item src\Ecolink.AiService\models\yolo26s_waste_cls.bak.pt src\Ecolink.AiService\models\yolo26s_waste_cls.pt -Force
  Invoke-RestMethod -Method Post -Uri "http://127.0.0.1:8000/api/v1/models/reload"
  ```
* **Tự phục hồi khi thiếu file (`_resolve_weight_path` tại `model_manager.py#L276-L286`):** Ngay cả khi một tệp trọng số chính vô tình bị xóa, `ModelManager` tự động dò sang chuỗi `fallback_files` (`yolo26n_waste_detect.pt -> yolov8n_waste_detect.pt -> yolo26n.pt` và `yolo26s_waste_cls.pt -> yolo26n_waste_cls.pt -> best.pt`) để dịch vụ không bao giờ bị sập.

---

## 5. Bộ Lệnh Kiểm Chứng Trực Tiếp Trước Hội Đồng (Live Verification Cheat-Sheet)

Khi Hội đồng yêu cầu kiểm chứng trực tiếp trên máy demo, có thể chạy ngay **5 lệnh độc lập** dưới đây trên PowerShell tại thư mục gốc `intelligent-waste-sorting-trading`:

### Lệnh 1 – Đọc trực tiếp thông số & `train_metrics` đóng gói bên trong file `.pt`
```powershell
.\venv\Scripts\python.exe -c "import os,tempfile; os.environ['YOLO_CONFIG_DIR']=os.path.join(tempfile.gettempdir(),'ecolink_ultralytics'); import torch; [print(fn, '-> params:', sum(p.numel() for p in c['model'].parameters()), '| metrics:', c.get('train_metrics')) for fn in ('yolo26n_waste_detect.pt','yolo26s_waste_cls.pt') for c in [torch.load('src/Ecolink.AiService/models/'+fn, map_location='cpu', weights_only=False)]]"
```

### Lệnh 2 – Kiểm tra trạng thái sống, 5 mô hình & 10 danh mục trên FastAPI
```powershell
Invoke-RestMethod -Uri "http://127.0.0.1:8000/api/v1/models" | ConvertTo-Json -Depth 5
```

### Lệnh 3 – Chạy bộ Automated Unit & Integration Tests riêng cho Phân hệ AI (`266` TCs)
```powershell
dotnet test src\Ecolink.Backend\Ecolink.UnitTests\Ecolink.UnitTests.csproj --filter "FullyQualifiedName~Module02_AiClassification|FullyQualifiedName~Module13_AiFeedbackCuration"
```

### Lệnh 4 – Kiểm tra thực tế bản kê `manifest.json` (`70/20/10`) đã đồng bộ tại `data/curated_datasets`
```powershell
Get-ChildItem data\curated_datasets -Recurse -Filter manifest.json | Select-Object -Last 1 | Get-Content -TotalCount 35
```

### Lệnh 5 – Demo nạp nóng trọng số (`Hot-Reload`) không cần khởi động lại dịch vụ
```powershell
Invoke-RestMethod -Method Post -Uri "http://127.0.0.1:8000/api/v1/models/reload" | ConvertTo-Json -Depth 4
```
