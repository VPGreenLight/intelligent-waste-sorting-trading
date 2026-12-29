# Sổ tay Trình diễn 15 Phút Bảo vệ Đồ án EcoLink Trước Hội đồng

Tài liệu hướng dẫn điều hành buổi Demo trực tiếp (Live End-to-End Defense Runbook), đồng bộ 100% với bộ dữ liệu thực tế từ `DemoDataSeeder` (`--reset-and-seed-demo`) chuẩn **địa giới hành chính 2 cấp hậu sáp nhập tại Thành phố Hà Nội (Khu CNC Hòa Lạc & nội thành)**, mô hình AI **YOLO26 Two-Stage** mới nhất và các luồng giao diện đã kiểm chứng.

---

## 1. Lệnh Chuẩn bị & Reset Sạch Hệ thống (Trước Giờ Bảo vệ)

### 1.1. Dọn sạch & Seed lại toàn bộ CSDL `ecolink_db` (1 lệnh duy nhất)
> Thực hiện **trước khi khởi chạy WebAPI** (hoặc dừng WebAPI rồi chạy lại để giải phóng kết nối). Đảm bảo đã có `src/Ecolink.Backend/Ecolink.WebApi/appsettings.Development.json` (bị `.gitignore` loại trừ).

```powershell
Set-Location "c:\Projects\EcoLink\intelligent-waste-sorting-trading\src\Ecolink.Backend\Ecolink.WebApi"
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --no-build -- --reset-and-seed-demo
```

**Dấu hiệu thành công:** Console in ra `=== EcoLink Council Demo Seeder Report (Reset=True) ===` với:
- `WasteCategories=10`, `SortingRules=10`, `Policies=5`, `ServicePackages=3`
- `Users=28`, `RecyclerProfiles=15` (`12` Verified + `3` Pending KYB), `CollectionPartners=12`, `RecyclerPrices=49`
- `HandoverRequests=164`, `HandoverReceipts=159`, `TradeOrders=164`, `TransactionReviews=155`, `TransactionComplaints=3`
- `BlogPosts=6`, `EcoFacts=10`, `Gifts=6`, `GiftRedemptions=2`, `LeaderboardCycles=2`, `PointTransactions=15`
- `AiScanHistories=8` (`yolo26_detect`), `AiFeedbackLogs=4`, `AiDatasetItems=8`, `AiDatasetVersions=1` (`v2.0.0`)
- `ServiceOrders=5`, `UserSubscriptions=3`, `PaymentWebhookLogs=3`, `AccountModerationLogs=1`, `AuditLogs=4`, `Notifications=5`

### 1.2. Khởi chạy đồng bộ toàn bộ Dịch vụ
- **Chạy local (không mở tunnel):**
  ```powershell
  Set-Location "c:\Projects\EcoLink\intelligent-waste-sorting-trading"
  .\run_local_services.bat
  ```
- **Hoặc chạy kèm Cloudflare Tunnel để chia sẻ link:**
  ```powershell
  .\run_all_services.ps1
  ```

Cổng dịch vụ:
- **Frontend Web (Vite):** `https://localhost:5173` (hoặc `http://localhost:5173`)
- **Backend Core API + SignalR:** `http://localhost:5000` (`/swagger`, `/health`)
- **AI Vision Service (FastAPI + Unified YOLO26 Two-Stage):** `http://localhost:8000` (`/docs`, `/health`)

---

## 2. Bảng Tài khoản Quick-Login (Mặt dưới Form Đăng nhập `/login`)

| STT | Nhãn nút Quick-Login | Username | Mật khẩu | Vai trò | Tên hiển thị & Trạng thái Sẵn sàng Cho Demo |
|:---:|:---|:---|:---|:---|:---|
| 1 | **Người dân** | `user` | `user123` | `User` | **Nguyễn Hoàng Nam** — `250` Điểm xanh, Cây ảo **Lv 2**, Streak `3` ngày (**chưa điểm danh hôm nay**), `2` đơn active (`HND-202612-0001` `Pending`, `HND-202612-0002` `AwaitingConfirmation`) → còn slot tạo mới ở `U-06` |
| 2 | **Người dân VIP** | `user_vip` | `user123` | `User` | **Trần Minh Anh** — Top #1 BXH Hà Nội/Hòa Lạc, đã kích hoạt gói **PREMIUM** (tắt quảng cáo), Cây ảo **Lv 4** (`HarvestReady`), đơn `HND-202612-0003` (`Accepted`) |
| 3 | **Vựa EcoGreen** | `recycler` | `recycler123` | `Recycler` | **Trần Văn Cường - EcoGreen Hòa Lạc** (`21.0138, 105.5256`, `6` đánh giá `4.83★` gồm `HND-ECGR-0001..0003`). Dùng nhận đơn, lập biên nhận & chứng minh **bị khóa mua `PRO`** do chưa đủ `50` đánh giá (`BR-PAY-04`) |
| 4 | **Vựa đủ chuẩn PRO (52★)** | `recycler_pro` | `recycler123` | `Recycler` | **Lê Minh Hoàng - Tái chế Xanh Hòa Lạc Pro** (`21.0165, 105.5282`, **`52` đánh giá `4.81★`**, mã `HND-HLPRO-0001..0052`), **chưa kích hoạt `PRO`** → Dùng **demo mua & kích hoạt gói `PRO` (`1.000.000đ`) trực tiếp qua VietQR** |
| 5 | **Nhân viên (7 quyền)** | `staff` | `staff123` | `Staff` (`NV-001`) | **Lê Thu Hà** — Đủ `7` mã quyền RBAC (`REVIEW_AI`, `CURATE_DATASET`, `VERIFY_RECYCLER`, `HANDLE_COMPLAINT`, `MANAGE_ACCOUNTS`, `MANAGE_BLOG`, `MANAGE_INVENTORY`) |
| 6 | **Nhân viên (2 quyền)** | `staff_support` | `staff123` | `Staff` (`NV-002`) | **Phạm Quốc Bảo** — Chỉ có `2` quyền (`HANDLE_COMPLAINT`, `MANAGE_ACCOUNTS`) → Chứng minh RBAC động (`BR-ADM-02`): ẩn menu & trả **`403 Forbidden`** khi gọi màn hình không được cấp quyền |
| 7 | **Quản trị viên** | `admin` | `admin123` | `Admin` | **Nguyễn Quang Minh** — Toàn quyền hệ thống (`A-01..A-11`) |

**3 Hồ sơ Ứng viên KYB chờ Staff duyệt tại `/staff/applications` (`Mật khẩu: user123`, ảnh/giấy tờ thật trên Cloudflare R2):**
- `hoalacxanh.rec` — mã hồ sơ **`HS-2026-333333`** (*Vựa Phế Liệu Hòa Lạc Xanh*, Thạch Hòa, **Xã Hòa Lạc, Thành phố Hà Nội**)
- `minhkhai.rec` — mã hồ sơ **`HS-2026-111111`** (*Vựa Minh Khai Hòa Lạc*, Thạch Hòa, **Xã Hòa Lạc, Thành phố Hà Nội**)
- `anhtuan.thugom` — mã hồ sơ **`HS-2026-222222`** (*Anh Tuấn - Thu gom lưu động Phú Cát*, **Xã Phú Cát, Thành phố Hà Nội**, nhóm `Individual` miễn GPKD)

**8 tài khoản cư dân Hòa Lạc bổ sung (mật khẩu `user123`):** `minhanh.nguyen`, `quocbao.tran`, `thaonhi.le`, `giahuy.pham`, `khanhlinh.vu`, `ducmanh.hoang`, `haiyen.do`, `tiendung.bui` (đang có 1 cảnh cáo kiểm duyệt mẫu).

---

## 3. Kịch bản Trình diễn 15 Phút Từng Bước (`Phút 0` → `Phút 15`)

### Chặng 1 (Phút 0–3): `Guest` & `User` — Tin tức, Quét AI YOLO26 Two-Stage & Danh mục Rác Động
- **Màn hình:** `/blog` → `/guidance` → `/scanner`
- **Thao tác trực tiếp:**
  1. Mở `/blog`: Xem **`4` bài viết công khai** đã duyệt từ PostgreSQL (`BlogPosts` `Approved`).
  2. Đăng nhập nhanh **`user`** (*Nguyễn Hoàng Nam*) → Mở `/scanner` (`U-01`): Tải lên ảnh **chai nhựa PET / vỏ lon**, AI trả về kết quả phân loại bằng pipeline **`yolo26_detect` + `yolo26s_waste_cls.pt`** (bản retrain 12 lớp trên RTX 4070 8GB, **Top-1 Val `96.64%` / Top-5 `99.90%`**) + quy tắc sơ chế 4 bước + cảnh báo an toàn từ `WasteRuleEngine`.
  3. Nhấn nút **Báo sai AI** (`U-04`) nếu cần tạo thêm ticket gửi sang hàng đợi Staff (và minh họa vòng lặp **Active Learning**: Staff duyệt → xuất gói `.zip` ImageFolder `v2.1.0` → lọc 5 tầng `scripts/retrain_local/01_ingest_and_filter.py` → retrain kết hợp 70/20/10 bằng `run_retrain.py`).
  4. Thử tải 1 ảnh **ngoài phân phối (OOD)** để minh họa cờ `IsOutOfDistribution` và không ghép nhầm cơ sở thu mua cho nhóm `IsRecyclable = false` (`battery`, `biological`, `trash`).

### Chặng 2 (Phút 3–6): `User` — Bản đồ PostGIS Hà Nội/Hòa Lạc, Chat Thương lượng SignalR & Đặt lịch Thu gom
- **Màn hình:** `/map` → `/chat?newHandover=1` *(lối tắt `/user/handover` tự chuyển hướng về đây)*
- **Thao tác trực tiếp:**
  1. Mở `/map` quanh **Khu CNC Hòa Lạc (`21.0124, 105.5253`)**: Chọn lọc vật liệu `plastic` / `metal` → Thấy **Vựa phế liệu EcoGreen Hòa Lạc**, **Cơ sở Tái chế Xanh Hòa Lạc Pro** và các vựa `recycler_hl1..4` sắp xếp chuẩn theo khoảng cách GPS (`PostGIS ST_DWithin` / Haversine), toàn bộ địa chỉ hiển thị **chuẩn 2 cấp** (`Xã Hòa Lạc`, `Xã Hạ Bằng`, `Xã Phú Cát`, `Thành phố Hà Nội`). Mở rộng bán kính `> 28km` sẽ thấy **Trạm Tái Chế Xanh Cầu Giấy** (`4.87★ / 54` đánh giá, mã `HND-CGHN-0001..0054`, huy hiệu **Đối tác Pro**), **Vựa Phế Liệu Sạch Đống Đa** (`Phường Đống Đa`, `4.71★ / 7`) và **Điểm Thu Mua Tái Chế Bách Khoa** (`Phường Bạch Mai`, `4.63★ / 8`).
  2. Vào `/chat?newHandover=1` (`U-06`): Kiểm tra 2 đơn active sẵn có (`HND-202612-0001` `Pending`, `HND-202612-0002` `AwaitingConfirmation`) và tạo **1 đơn thu gom mới** gửi tới *EcoGreen Hòa Lạc* (chứng minh **hạn mức tối đa 3 đơn active**, đồng thời **che SĐT trước khi duyệt** theo `BR-HND-08`).
  3. Tại `/chat` (`U-08`): Gửi tin nhắn & xem lịch sử thương lượng real-time với `EcoGreen` (`HND-202612-0001`).

### Chặng 3 (Phút 6–9): `Recycler` — Tiếp nhận Đơn, Cân Đo Lập Biên nhận, Phân quyền C2B & Nâng cấp Gói `PRO`
- **Màn hình:** `/recycler` → `/recycler/requests` → `/recycler/catalog` → `/recycler/packages` → `/map`
- **Thao tác trực tiếp:**
  1. Đổi sang tài khoản **`recycler`** (*Vựa EcoGreen*):
     - Mở `/recycler/requests` → Duyệt nhận đơn `HND-202612-0001` (`Pending` → `Accepted`, mở khóa SĐT người dân theo `BR-HND-08`).
     - Mở `/recycler/packages`: Chỉ ra **nút mua gói `PRO` bị khóa kèm lý do rõ ràng** do chưa đủ `50` đánh giá (`BR-PAY-04`).
     - Mở `/map` bấm vào cơ sở thu mua khác: Chứng minh **đã ẩn nút "Đặt lịch bàn giao" & "Nhắn thương lượng"** (chỉ tham khảo bảng giá & đánh giá thị trường — đúng mô hình B2C/C2B `User` ↔ `Recycler`, không tạo giao dịch giữa 2 `Recycler`).
  2. Đổi sang tài khoản **`recycler_pro`** (*Tái chế Xanh Hòa Lạc Pro* — có sẵn **`52` đánh giá `4.81★`**):
     - Mở `/recycler/packages` → Tất cả 4 tiêu chí `PRO` đều đạt Xanh → Bấm **Nâng cấp `PRO` (`1.000.000 đ`)** → Hiện QR VietQR động → Kích hoạt Huy hiệu **Tích xanh** & **Ưu tiên ghim nổi bật bản đồ**.
  3. Quay lại **`recycler`** → Mở `/recycler/receipt`: Cân thực tế cho đơn `Accepted` vừa nhận (tải ảnh đồng hồ cân, chuyển sang `AwaitingConfirmation`).

### Chặng 4 (Phút 9–11): `User` — Xác nhận Biên nhận Cộng Điểm, Chăm Cây Ảo, Eco Facts, Đổi Quà & Đánh giá
- **Màn hình:** `/user/receipt` → `/user/transactions` → `/user/gamification` → `/rewards` → `/ecofacts` → `/leaderboard`
- **Thao tác trực tiếp:**
  1. Đăng nhập lại **`user`** → Mở `/user/receipt` cho đơn **`HND-202612-0002`** (**`RCP-202612-0002`**, `6.5 kg` kim loại): Bấm **Xác nhận Biên nhận** (`U-09`) → Điểm xanh tự động cộng nguyên tử vào ví (`UserPointWallet` & `UserEcoProfile`).
  2. Đánh giá **`5★`** ngay cho đơn vừa hoàn tất (`U-10` — `BR-RVW-01`), và giới thiệu phiếu khiếu nại mẫu **`CMP-202612-0001`**.
  3. Mở `/user/gamification` (thẻ **Cây ảo WebP** + bộ lọc động **Cấp 1..4**), `/rewards` & `/ecofacts`:
     - Bấm **Điểm danh hàng ngày** (`Streak` chuyển `3` → **`4` ngày**, nhận thưởng ICT); tưới nước / bón phân cho **Cây ảo Lv 2** (`3` túi phân có sẵn) → Mở khóa thẻ kiến thức tại `/ecofacts` (`10` facts cấp `1..4`).
     - Xem lịch sử đổi quà thực tế (**`RDM-202612-0001`**, **`RDM-202612-0002`** — voucher **`ECOHL-GIFT10-8899`**).
     - Mở `/leaderboard`: Xem Top 10 BXH Hà Nội / Hòa Lạc sạch sẽ (`Trần Minh Anh` Top #1, khu vực chuẩn 2 cấp `Phường Cầu Giấy`, `Xã Hòa Lạc`, `Xã Hạ Bằng`, `Phường Đống Đa`, `Phường Bạch Mai`).

### Chặng 5 (Phút 11–13): `Staff` — Duyệt KYB, Gán nhãn AI, Trọng tài Khiếu nại & Kiểm chứng RBAC `403`
- **Màn hình:** `/staff/applications` → `/staff/ai-review` → `/staff/dataset` → `/staff/complaints`
- **Thao tác trực tiếp:**
  1. Đăng nhập **`staff`** (*Lê Thu Hà* — `NV-001`, đủ `7` quyền):
     - `/staff/applications` (`S-04`): Xem **`3` hồ sơ KYB đang chờ** với mã phân biệt rõ (`HS-2026-333333`, `HS-2026-111111`, `HS-2026-222222`), ảnh thật từ R2 — minh họa mô hình **KYB 2 phân nhóm theo Điều 3 Nghị định 39/2007/NĐ-CP** (`Facility`: GPKD + đủ `5/5` ảnh kho bãi; `Individual`: miễn GPKD, CCCD 2 mặt nội bộ) → Phê duyệt 1 hồ sơ.
     - `/staff/ai-review` (`S-01`) & `/staff/dataset` (`S-02`/`S-03`): Duyệt **`2` phản hồi AI `Pending`** (`yolo26_detect`), gán nhãn từ **`3` ảnh `Unlabeled`**, đóng gói phiên bản Dataset **Sticky Stratified Split 70/20/10** và xuất gói `.zip` (`ImageFolder` / `YOLO`).
     - `/staff/complaints` (`S-05`): Mở Hồ sơ Trọng tài 360° cho khiếu nại **`CMP-202612-0001`** (`Open`, sai lệch cân `14kg` vs `11.5kg`).
  2. Đăng nhập **`staff_support`** (*Phạm Quốc Bảo* — `NV-002`, chỉ `2` quyền):
     - Vào được `/staff/complaints` (`200 OK`), nhưng **menu duyệt KYB / AI bị ẩn** và truy cập thẳng `/staff/applications` hoặc API bị **chặn `403 Forbidden`** (`BR-ADM-02`).

### Chặng 6 (Phút 13–15): `Admin` — Phân quyền, Duyệt Blog, Đối soát VietQR, Báo cáo & Audit Log
- **Màn hình:** `/admin/permissions` → `/admin/blog` → `/admin/reconciliation` → `/admin` & `/admin/reports`
- **Thao tác trực tiếp:**
  1. Đăng nhập **`admin`** (*Nguyễn Quang Minh*):
     - `/admin/permissions` (`A-04`): Xem ma trận quyền của `NV-001` (`7` quyền) & `NV-002` (`2` quyền); bật/tắt thử 1 quyền để minh họa hiệu lực tức thời không cần đăng nhập lại (`AuthStateCacheInvalidator`).
     - `/admin/blog` (`A-09`): Duyệt bài viết đang ở trạng thái **`Pending_Approval`** để xuất bản lên `/blog`.
     - `/admin/reconciliation` (`A-11`): Xử lý giao dịch bất thường **`ECOLINK-PRO-20261218-04`** (*Underpaid*: chuyển `500.000đ` / `1.000.000đ`) và webhook mồ côi **`WH-202612-0003`** (`ECOLINK-PREM-20261218-99`, cổng **`PAYOS`**).
     - `/admin` & `/admin/reports` (`A-01`, `A-02`): Xem KPI toàn hệ thống, tải **báo cáo CSV đã che mờ PII** (`BR-ADM-06`) và kiểm tra nhật ký bất biến **`AuditLog`** vừa phát sinh (`BR-ADM-05`).

---

## 4. Checklist Quy tắc Nghiệp vụ & Kỹ thuật Trọng tâm Trước Hội đồng

- [x] **Dữ liệu Thực tế & Địa giới 2 Cấp:** Không còn nhãn `DEMO`/`SEED`/`MOCK`, link chết `mock-r2.ecolink.vn` hay đơn vị cũ `Quận`/`Huyện`; toàn bộ chuẩn hóa theo **Thành phố Hà Nội** (`Xã Hòa Lạc`, `Xã Hạ Bằng`, `Xã Phú Cát`, `Phường Cầu Giấy`, `Phường Đống Đa`, `Phường Bạch Mai`).
- [x] **`BR-SRT-04` (Soft Deactivate & Zero Match for Non-Recyclable):** Vật phẩm `battery` / `trash` / `biological` trả về hướng dẫn an toàn, không ghép đơn thu mua thương mại.
- [x] **Phân tách Mô hình `User` ↔ `Recycler` (1–1 Composition & C2B/B2C):** `recycler_profiles` mở rộng 1–1 từ `users`; Recycler không tạo đơn hay chat với Recycler khác (đã chặn cả ở Backend API `403` lẫn giao diện `/map`).
- [x] **`BR-HND-08` (Privacy Before Acceptance):** Ẩn SĐT người dân cho tới khi Recycler bấm Chấp nhận đơn (`Accepted`).
- [x] **`BR-HND-07` & `BR-GAM-03` (Immutable Receipt & Atomic Wallet/Inventory):** Biên nhận sau khi User xác nhận được khóa vĩnh viễn và cộng điểm nguyên tử; đổi quà trừ kho không thể âm.
- [x] **`BR-PAY-04` (PRO Eligibility Gate):** Tự động khóa nút mua `PRO` khi `< 50` đánh giá (`recycler`) và mở khóa đầy đủ khi đạt chuẩn (`recycler_pro`: `52` lượt, `4.81★`).
- [x] **`BR-CLS-07` (Sticky Stratified Split 70/20/10 & Local Retrain Pipeline):** Phiên bản Dataset đóng băng split theo `ImageSha256`; kết hợp pipeline retrain local trên **RTX 4070 8GB** (`scripts/retrain_local/`) — lọc 5 tầng, gộp `r2_*` vào bộ gốc 12 lớp (`yolo26s_waste_cls.pt`, Top-1 val `96.64%`).
- [x] **`BR-MTH-01` (2-Tier KYB Onboarding per NĐ 39/2007/NĐ-CP):** Phân tách `Facility` (GPKD + đủ `5/5` ảnh kho bãi) và `Individual` (miễn GPKD, CCCD 2 mặt nội bộ, gắn nhãn *"Thu mua lưu động"*).
- [x] **`BR-ADM-02`, `BR-ADM-05`, `BR-ADM-06` (Dynamic Fine-Grained RBAC, Append-Only Audit Log & PII Masking):** Đã kiểm chứng tự động (`1.134 / 1.134` Unit Tests Backend Passed, `0` Warning, `0` Error; 4-layer gate Frontend `typecheck`, `check`, `check:routes`, `build` Passed).
