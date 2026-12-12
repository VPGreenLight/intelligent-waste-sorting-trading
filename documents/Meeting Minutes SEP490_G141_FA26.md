# Meeting Minutes & Review Notes — SEP490_G141 (FA26)

## 0. Bảng Thống Nhất Số Liệu Chuẩn Toàn Dự Án (Single Source of Truth)

Để tránh mâu thuẫn chéo giữa **Report 1 – Report 7**, toàn bộ nhóm thống nhất áp dụng các con số chuẩn dưới đây (đối chiếu từ mã nguồn và tài liệu gốc trong repository):

| Hạng mục | Con số chuẩn thống nhất | Giải thích / Nguồn đối chiếu chuẩn |
| :--- | :--- | :--- |
| **Số lượng API (Endpoints)** | **`222` Canonical Endpoints** (`206` Core `.NET 10` + `16` Python `FastAPI`; `257` Route Bindings gồm `35` aliases) | Theo `00_api_inventory_and_endpoint_statistics.md` (`v2.8.0`). Con số `218` (Report 2, 4 cũ) bị thiếu 4 API mới ở `M-10`; con số `223` (Report 5, 7) bị lệch 1 endpoint so với Master API Inventory — cần đồng bộ về **`222`** trên cả Report 2, 4, 5, 7 (hoặc đối chiếu lại nếu giữ `223`). |
| **Unit Test** | **`1,135` Executed Unit Test Cases** *(bản Report 5.1 v3.0 — 100% Pass Round 2; code hiện tại đạt `1,140/1,140` sau bổ sung module Complaint)* | Theo `Report-5.1_Unit_Test_Specification.md` (`v3.0`). Con số `228` trong Changelog Report 2 là số liệu **phiên bản trung gian cũ (`v2.4`)**, chỉ giữ kèm ghi chú lịch sử để tránh hiểu nhầm. |
| **Integration Test** | **`708` Executed Integration Test Cases** (`28` test classes / `14` modules, 100% Pass Round 2) | Theo `Report-5.2_Integration_Test_Specification.md` (`v2.0`). Kèm `12` kịch bản truy vết bảo mật chéo `SecurityTest` (không cộng trùng vào tổng `708`). |
| **Main Business Flows (BF)** | **`7` luồng nghiệp vụ chính (`BF01–BF07`)** | Khớp với SRS (Report 3) và Report 7. Không tồn tại `BF08`, `BF09` trong phạm vi EcoLink — xóa bỏ `BF08`, `BF09` khỏi phần kiểm thử ở Report 5 và Report 7. |
| **Model AI chính thức** | **Unified YOLO26 Two-Stage (`yolo26_detect`)** | Gồm Stage-1 (`yolo26n_waste_detect.pt` + phụ trợ `yolo26n.pt`) và Stage-2 (`yolo26s_waste_cls.pt`). Theo `ADR-0001`, `YOLOv8` (`yolov8_detect`, `yolov8n`) chỉ là **alias tương thích ngược** và mô hình benchmark đối chiếu học thuật, **không phải 2 hệ thống AI riêng biệt**. |

---

## 1. Chi Tiết Review & Hành Động Sửa Theo Từng Report

### **Report 1**

* **Trang bìa:** Cập nhật lại thời gian đang bị cũ (`November 2026`) sang tháng chỉnh sửa lần cuối (`December 2026`).
* **Mục III — Existing Solution:** Xóa khoảng trắng thừa (*double space*) ở tiêu đề section các sản phẩm so sánh (ví dụ sau `4. VK`).

### **Report 2**

* **Trang bìa:** Cập nhật lại thời gian từ `November 2026` sang tháng chỉnh sửa lần cuối (`December 2026`).
* **Mục I.5 (Số lượng API):** Cập nhật con số mục tiêu cũ `218` API sang con số chuẩn **`222` Canonical Endpoints** (`206` Core `.NET 10` + `16` FastAPI) để đồng bộ với Master API Inventory, Report 4, Report 5 và Report 7.
* **Changelog (Số liệu test):** Sửa/thêm ghi chú cho dòng `100% pass across 228` để làm rõ đây là **số liệu của phiên bản trung gian cũ (`v2.4`)**, tránh gây hiểu nhầm dự án chỉ có `228` unit test (số liệu chuẩn theo Report 5.1 v3.0 là **`1,135` unit test**, và `708` integration test theo Report 5.2 v2.0).
* **Tên model AI:** Thống nhất dùng tên **YOLO26** (`yolo26_detect` Two-Stage) và giải thích rõ `YOLOv8` chỉ là alias tương thích ngược / baseline đối chiếu (theo `ADR-0001`), không phải 2 hệ thống AI riêng biệt.

### **Report 3**

* **Trang bìa:** Cập nhật lại thời gian từ `November 2026` sang tháng chỉnh sửa lần cuối (`December 2026`).
* **Mục I.2 — Main Business Flow:** Giữ nguyên **`7` luồng nghiệp vụ (`BF01–BF07`)** làm chuẩn thống nhất toàn bộ tài liệu (đồng bộ xóa `BF08`, `BF09` bên phần kiểm thử của Report 5 và Report 7).
* **Mục Screen Inventory:** Xử lý placeholder `content #3` còn sót (bổ sung nội dung thực tế hoặc xóa hẳn dòng này).
* **Mục lục:** Sửa lỗi thiếu dấu cách (*space*) trước ký hiệu `BF` ở 3 mục (sửa trực tiếp ở tiêu đề gốc trong bài rồi cập nhật lại mục lục).

### **Report 4**

* **Trang bìa:** Cập nhật lại thời gian từ `November 2026` sang tháng chỉnh sửa lần cuối (`December 2026`).
* **Phần kiểm thử tích hợp (Integration Test):** Cập nhật số lượng `218` API sang con số chuẩn **`222` Canonical Endpoints** (cùng tổng **`708` Integration Test Cases**), đồng bộ với Report 2, Report 5 và Report 7 (SDS / BMB).
* **Frontend package:** Dịch toàn bộ 19 dòng mô tả package frontend đang viết bằng tiếng Việt sang tiếng Anh.
* **Tên model AI:** Thống nhất dùng tên **YOLO26** (`yolo26_detect` Two-Stage) và giải thích rõ mối quan hệ alias tương thích ngược / benchmark với `YOLOv8`.

### **Report 5**

* **Phạm vi kiểm thử luồng nghiệp vụ:** Sửa từ `9` luồng (`BF01–BF09`) về **`7` luồng (`BF01–BF07`)** (xóa `BF08`, `BF09` ở phần test) để khớp hoàn toàn với Report 3 (SRS) và Report 7.
* **Số lượng API & Test:** Thống nhất ghi **`708` integration test cases** bao phủ **`222` Canonical Endpoints** (sửa lệch `223` về `222` theo Master API Inventory, đồng bộ với Report 2, Report 4 và Report 7) và **`1,135` unit test cases** (v3.0; hoặc cập nhật `1,140` nếu chốt theo code mới nhất sau module Complaint).
* **Tên model AI:** Thống nhất dùng tên **YOLO26** (`yolo26_detect` Two-Stage) và giải thích rõ mối quan hệ alias / benchmark với `YOLOv8`.

### **Report 6**

* **Không có lỗi cần sửa:** Vị trí dòng changelog `06/12/2026` kiểm tra thực tế đã ổn; `52` dòng tiếng Việt đều là nhãn UI trong ngoặc đơn mô tả nút bấm nên giảng viên xác nhận giữ nguyên; tên model AI đã nhất quán dùng **YOLO26**.

### **Report 7**

* **Trang bìa:** Kiểm tra và bổ sung dòng địa điểm & thời gian (`Hà Nội, December 2026`) cho đồng nhất với Report 1–6.
* **Chương 3 — Mục 1.2 (Main Business Flow):** Thống nhất **`7` luồng (`BF01–BF07`)** giữa phần yêu cầu và phần kiểm thử (xóa `9 luồng` / `BF08–BF09` ở phần kiểm thử để đồng bộ với Report 3 và Report 5).
* **Số lượng API & Test:** Đồng bộ con số **`222` Canonical Endpoints** (thay cho `223`), **`1,135` unit test cases** và **`708` integration test cases** với Report 2, Report 4 và Report 5.
* **Mục 4 (Related...):** Sửa cách đánh số tiểu mục từ `1.`, `2.`, `3.`, `4.` thành `4.1`, `4.2`, `4.3`, `4.4`... (rà soát tương tự trên các report khác).
* **Chương 5 (Delivery Package):** Thay toàn bộ dấu gạch ngang dài (`—`, dấu đặc trưng của AI/template) sang dấu gạch ngang ngắn đồng nhất với các chương khác.
* **Đánh số section:** Điều chỉnh lại cách đánh số section tương đối (mỗi chương bắt đầu lại từ `1`, dễ gây hiểu nhầm như `Section 1: Project Overview`) cho rõ ràng và nhất quán.
* **Selected Core Use Cases:** Hiện chỉ trình bày `8` use case tiêu biểu trong tổng số `54` use case; cần thêm ghi chú chỉ rõ nơi xem danh sách đầy đủ `54` use case (dẫn chiếu sang **Report 3 — SRS**).
* **Tên model AI:** Thống nhất dùng tên **YOLO26** (`yolo26_detect` Two-Stage) và giải thích rõ mối quan hệ alias / benchmark với `YOLOv8`.

---

## 2. Yêu Cầu Chung Sau Khi Sửa

* Rà soát lại tính nhất quán chéo giữa 7 tài liệu ở 4 điểm chính:
  1. **Luồng nghiệp vụ:** **`7` Business Flows (`BF01–BF07`)**.
  2. **Số lượng API:** **`222` Canonical Endpoints** (`206` Core `.NET 10` + `16` FastAPI; `257` Route Bindings).
  3. **Số liệu Test:** **`1,135` Unit Tests** (`Report-5.1` v3.0; `228` chỉ là số liệu cũ `v2.4`; code mới nhất `1,140`) và **`708` Integration Tests** (`Report-5.2` v2.0).
  4. **Model AI:** **Unified YOLO26 Two-Stage (`yolo26_detect`)**; `YOLOv8` chỉ là alias tương thích ngược / benchmark đối chiếu.
* Xuất toàn bộ bộ tài liệu **Report 1 đến Report 7** sang định dạng **PDF** sau khi hoàn tất soát lỗi.
