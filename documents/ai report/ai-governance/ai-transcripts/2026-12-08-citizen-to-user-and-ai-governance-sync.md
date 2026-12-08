# AI Transcript 05: Chuẩn hóa `Citizen -> User` từ DB tới FE, Giới hạn 10MB & Bộ Quản trị AI (2026-12-01 – 12-08)

- **Thành viên điều phối:** Nguyễn Hoàng Thắng & Nguyễn Đức Giang
- **Phạm vi:** Hardening 3 tầng (`f96c0666`, `5153ffcd`), Receipt & Review UI (`954b505`, `106ded9`), Chuẩn hóa `Citizen -> User` (`40ded5c1..ca1e7a9f`, `c2e446c..24c7e9a`), Hồ sơ Quản trị AI
- **Cấp độ AIAS:** Level 1–4 (Security Audit, Cross-Layer DB Refactoring & Independent Verification)

---

## 1. Bối cảnh phiên làm việc
Trong chặng nước rút bảo vệ đồ án (`01/12 – 08/12/2026`), nhóm rà soát toàn diện các lỗ hổng kỹ thuật, thu thập phản biện giao diện từ đồng đội, và xử lý dứt điểm phản ánh về sự không đồng nhất thuật ngữ vai trò `Citizen` (trong code cũ/DB) vs `User` (trên tài liệu/giao diện).

## 2. Trích đoạn đối thoại & Phản biện trọng tâm

### Lượt 1 — Kiểm tra giới hạn Upload 10 MB & Vá lỗ hổng toàn hệ thống (`f96c0666`, `5153ffcd`)
- **Prompt (Nhóm EcoLink):**
  > *"Tính năng giới hạn upload ảnh trên 10 Mb có đang hoạt động không ? ... Làm một vòng kiểm tra luồng chức năng toàn bộ hệ thống để xem có lỗ hổng gì không ? ... Giúp mình vá lại toàn bộ."*
- **Phản hồi & Gia cố:**
  - Khóa cứng ngưỡng `10 MB` đồng bộ trên **Frontend** (`e21da63`), **Backend** (`WasteScanController.MaxScanImageBytes = 10 * 1024 * 1024`, `[RequestSizeLimit(12 MB)]` -> `400 MSG-CLS-04`, commit `f96c0666`), và **FastAPI** (`MAX_IMAGE_SIZE_BYTES`).
  - Rà soát & vá bảo mật Auth/Trade/Gamification (`5153ffcd`), giữ nguyên **Eco-Ad Scan Unlock Gate** nhưng **bỏ cộng `+15 Điểm Xanh`** khi xem quảng cáo theo quyết định nghiệp vụ của nhóm (chỉ dùng để mở khóa thêm lượt quét, chống farm điểm thưởng ảo).

### Lượt 2 — Bổ sung Popup xác nhận chốt Biên nhận & Sửa Logo Header theo góp ý nhóm (`954b505`, `106ded9`)
- **Prompt (Phản hồi kiểm thử UX ngày `2026-12-06`):**
  > *"Ở mục #2, mình muốn tăng logo to hơn nhãn role (sửa lại commit 106ded9). Ở mục #4, cần popup xác nhận trước khi bấm chốt trên trang `/user/receipt`. Ngoài ra kiểm tra các chức năng ở giai đoạn review, feedback, complaint của cả user và recycler."*
- **Phản hồi & Xử lý:**
  - Sửa layout header cổng Staff/Admin (`6a39c59` / `106ded9`), nâng cấp component hiển thị sao đánh giá (`1–5★`) và gắn hộp thoại xác nhận trước hành động chốt biên nhận không thể đảo ngược trên `/user/receipt` (`954b505`).

### Lượt 3 — Chuẩn hóa triệt để `Citizen -> User` bắt đầu từ Database (`2026-12-07 – 12-08`)
- **Prompt (Nhóm EcoLink):**
  > *"Kiểm tra và lọc toàn hệ thống, có yếu tố nào trình bày citizen không ? ... Mình muốn loại bỏ toàn bộ Citizen trong hệ thống bắt đầu từ Database trước, chuẩn hoá toàn bộ thành user."*
- **Chiến lược thực hiện theo Phase an toàn (`40ded5c1` -> `ca1e7a9f` & `24c7e9a`):**
  1. **Phase 1 (Database & Domain Core):** Tạo EF Core Migration chuẩn hóa enum/dữ liệu vai trò từ `Citizen` -> `User` tại PostgreSQL (`40ded5c1`), cập nhật Entity/Service/Controller `[Authorize(Roles = "User")]` (`07e4cf10`).
  2. **Phase 2 (Tests, FE & Docs):** Cập nhật toàn bộ `Ecolink.UnitTests` và `EcoLink.ApiTests` (`1f729ce4`), chuẩn hóa demo login & routes bên Frontend (`c2e446c`, `24c7e9a`), và đồng bộ tài liệu SRS / Report 5.0 / User Guide (`1bf334ea`, `ca1e7a9f`).

### Lượt 4 — Lập Bộ Hồ sơ Quản trị AI & Diễn tập Bảo vệ (`2026-12-08`)
- **Prompt (Nhóm EcoLink):**
  > *"Mình vừa nhận được tài liệu báo cáo về việc sử dụng AI vậy bạn phân tích và giải thích ngắn về nội dung của tài liệu này ... Có ạ [tạo bộ tài liệu quản trị AI chuẩn hóa theo codebase EcoLink]."*
- **Kết quả:** Xây dựng trọn bộ `documents/ai report/ai-governance/` truy vết chính xác tới Git commits, mã nguồn `model_manager.py`, `AuthService.cs`, `PaymentService.cs`, `AuditLogImmutabilityInterceptor.cs` và bộ kiểm thử thực tế của EcoLink.

## 3. Kiểm chứng sau đợt thay đổi cuối cùng (`2026-12-08`)
- `dotnet build Ecolink.slnx`: **0 lỗi biên dịch**.
- `dotnet test Ecolink.UnitTests\Ecolink.UnitTests.csproj --no-build`: **`1,135 / 1,135 Passed`** (`0 Failed, 0 Skipped`).
- `ecolink-web`: `npm run build` (`tsc --noEmit` + Vite `2,214` modules), `npm run check`, `npm run check:routes` đều thoát mã `0`.
