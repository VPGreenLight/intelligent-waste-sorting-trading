# BÁO CÁO SỰ CỐ #15: TỔNG HỢP LỖI PHÁT HIỆN TRONG ĐỢT KIỂM THỬ E2E TOÀN HỆ THỐNG & PHÂN CÔNG XỬ LÝ

- **Ngày ghi nhận:** `2026-12-10`
- **Phạm vi kiểm thử:** Toàn bộ luồng chính (`AI Classification -> Matching -> Negotiation -> Order -> Transaction -> Review -> Feedback`) và các luồng phụ (`Gamification`, `EcoFact`, `Rewards`, `Leaderboard`, `Blog`, `Payment`, `Staff Management`, `Admin Management & Reports`) trên `https://localhost:5173/`.
- **Môi trường:** Web (`ecolink-web`), Core Web API (`Ecolink.WebApi`), AI Service (`Ecolink.AiService`), PostgreSQL 16 (`ecolink-db`).

---

## 1. BẢNG PHÂN LOẠI LỖI THEO CẤP ĐỘ KIỂM THỬ

| Mã lỗi | Mô tả ngắn gọn | Cấp độ kiểm thử phát hiện | Thành phần ảnh hưởng | Mức độ | Trạng thái |
| :--- | :--- | :--- | :--- | :---: | :---: |
| **BUG-E2E-01** | Lọc Blog theo Tag tiếng Việt (vd `#Rác điện tử`) trả về `0` bài viết dù có bài gắn tag đó | **Integration Test** *(API `GET /api/v1/blogs?tag=` vs PostgreSQL JSON serialization)* | `BlogPostService.cs` (`JsonOptions` escape Unicode `\uXXXX` không khớp `ILike` raw UTF-8) | **Trung bình** | Cần vá ngay |
| **BUG-E2E-02** | Trang `/admin/reconciliation`: thẻ `"Tổng chênh lệch phát hiện"` ghi `"Giá trị tuyệt đối các khoản lệch"` nhưng hiển thị số âm (`-441.000 đ`) | **System Test** *(Logic tổng hợp số liệu nghiệp vụ toàn hệ thống)* | `AdminReconciliationService.cs` (`TotalDiscrepancyVnd` cộng có dấu thay vì `Math.Abs`) | **Trung bình** | Cần vá ngay |
| **BUG-E2E-03** | Trang `/admin/reconciliation`: đơn VietQR đã bị Người dân chủ động hủy (`Cancelled`) vẫn hiển thị trạng thái `Pending` trong `"Đơn chờ chuyển"` | **Integration Test / System Test** *(Đồng bộ trạng thái hủy đơn `ServicePayment` ↔ `Reconciliation`)* | `AdminReconciliationService.cs` / `ServicePaymentService.cs` | **Trung bình** | Cần vá ngay |
| **BUG-E2E-04** | Chuyển từ `/map?category=plastic` sang `/chat?newHandover=1&partnerId=...&waste=pet`: Modal đặt lịch không pre-fill đúng loại rác (`pet` vs `plastic`) và hiển thị tạm tiền âm (`-25.000 đ`) khi gõ số kg âm | **User Acceptance Test (UAT)** *(Trải nghiệm luồng liên trang & hiển thị nhập liệu)* | `ecolink-web/src/pages/Chat.tsx` (hoặc `MapPage.tsx`) | **Nhỏ** | Cần vá ngay |
| **BUG-E2E-05** | Trang `/leaderboard`: Avatar `initials()` lấy nhầm dấu ngoặc `(`, đơn vị thưởng hiển thị `đ` thay vì `điểm`, skeleton loading ghi `TOP 8` thay vì `TOP 10` | **User Acceptance Test (UAT)** *(Hiển thị giao diện & ngữ nghĩa đơn vị)* | `ecolink-web/src/components/Leaderboard.tsx` | **Nhỏ** | Cần vá ngay |
| **BUG-E2E-06** | Trang `/blog`: Tiêu đề mục ghi `4 bài đã xuất bản` trong khi thanh phân trang ghi `Tổng 3 bài viết` (do tách bài nổi bật ở trang 1) | **User Acceptance Test (UAT)** *(Tính nhất quán số đếm hiển thị)* | `ecolink-web/src/pages/Blog.tsx` | **Nhỏ** | Cần vá ngay |
| **BUG-E2E-07** | Route `/partners` trả về `404` (đã hợp nhất vào `/map`) | **System Test** *(Routing & điều hướng)* | `ecolink-web/src/App.tsx` (tùy chọn redirect `/partners` → `/map` để tương thích ngược) | **Nhỏ** | Cần vá ngay |
| **BUG-E2E-08** | Dữ liệu seed ảnh (`example.com`, `unsplash.com`) bị `ERR_BLOCKED_BY_ORB`, trùng mã hiển thị `HS-2026-999999` / `BL-B10900` và log SignalR khi chuyển trang nhanh | **System Test / UAT** *(Môi trường dev & dữ liệu seed)* | Seed data / SignalR cleanup | **Thông tin / Theo dõi** | Ghi nhận |

---

## 2. PHÂN TÍCH NGUYÊN NHÂN GỐC RỄ & KẾ HOẠCH VÁ LỖI

### Nhóm A — Backend (`intelligent-waste-sorting-trading`, giao `codex_exec`)
1. **`BUG-E2E-01` (`BlogPostService.cs`):**
   - `JsonOptions` dùng `new(JsonSerializerDefaults.Web)` nên `System.Text.Json` mã hóa ký tự tiếng Việt có dấu thành `\uXXXX` (vd `"R\u00E1c \u0111i\u1EC7n t\u1EED"`). Khi `ListPublicAsync` tìm bằng `EF.Functions.ILike(r.Post.Tags, "%\"Rác điện tử\"%")`, chuỗi UTF-8 không khớp với chuỗi đã escape trong PostgreSQL.
   - **Hướng sửa:** Thêm `Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping` vào `JsonOptions`, đồng thời trong `ListPublicAsync` khớp cả `tagTrim` lẫn dạng JSON-escaped (`JsonSerializer.Serialize(tagTrim).Trim('"')`) để tương thích cả dữ liệu đã seed trước đó. Bổ sung Unit Test kiểm chứng lọc tag tiếng Việt có dấu.
2. **`BUG-E2E-02` & `BUG-E2E-03` (`AdminReconciliationService.cs`):**
   - `TotalDiscrepancyVnd` hiện tính `.Sum(i => i.DiscrepancyVnd)` (có dấu) thay vì `.Sum(i => Math.Abs(i.DiscrepancyVnd))` (giá trị tuyệt đối).
   - Kiểm tra nguyên nhân đơn đã hủy (`Cancelled`) vẫn đếm vào `PendingOrdersCount` hoặc hiện trạng thái `Pending` trên bảng đối soát và đồng bộ lại bộ lọc/status. Bổ sung Unit Test xác nhận `TotalDiscrepancyVnd >= 0` và đơn `Cancelled` không tính vào `PendingOrdersCount`.

### Nhóm B — Frontend (`ecolink-web`, giao `codex_exec`)
1. **`BUG-E2E-04` (`Chat.tsx` / `MapPage.tsx`):**
   - Đồng bộ mapping `?waste=pet` ↔ `"plastic"` (hoặc mã category chuẩn) khi mở modal đặt lịch trong `Chat.tsx`.
   - Clamp `Math.max(0, weight)` khi tính hiển thị `Ước tính nhận được` để không hiện số tiền âm trước khi validation chạy.
2. **`BUG-E2E-05` (`Leaderboard.tsx`):**
   - Trong `initials(name)`: loại bỏ phần chú thích trong ngoặc `(...)` trước khi tách từ đầu/cuối.
   - Đổi hậu tố giải thưởng `+...đ` thành `+... điểm`.
   - Đồng bộ tiêu đề skeleton loading từ `TOP 8` sang `TOP 10`.
3. **`BUG-E2E-06` (`Blog.tsx`):**
   - Đồng bộ số đếm hiển thị ở `PaginationBar` / header để nhất quán tổng số bài viết đã xuất bản.
4. **`BUG-E2E-07` (`App.tsx`):**
   - Thêm `<Route path="/partners" element={<Navigate to="/map" replace />} />` để tránh 404 nếu người dùng truy cập đường dẫn cũ `/partners`.

---

## 3. KẾ HOẠCH KIỂM CHỨNG SAU VÁ LỖI
- **Backend:** `dotnet build Ecolink.slnx` (`0` lỗi, `0` cảnh báo) + `dotnet test Ecolink.UnitTests.csproj` (100% pass).
- **Frontend:** `npm run typecheck`, `npm run check`, `npm run check:routes`, `npm run build` đều exit code `0`.
- **Review chéo:** `codex_review` trên cả 2 repo.
- **Browser Confirm:** Kiểm tra lại trực tiếp trên `https://localhost:5173/` các màn hình đã vá (`/blog`, `/leaderboard`, `/chat`, `/partners`, `/admin/reconciliation`).
