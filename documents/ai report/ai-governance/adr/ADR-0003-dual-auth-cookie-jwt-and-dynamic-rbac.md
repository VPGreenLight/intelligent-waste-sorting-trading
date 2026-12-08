# ADR-0003: Cơ chế Xác thực Kép (HttpOnly Cookie + Bearer JWT), Dynamic RBAC & Chuẩn hóa Vai trò `User`

- **Trạng thái:** Accepted (`2026-10-01` -> cập nhật chuẩn hóa `2026-12-08` trong `40ded5c1..24c7e9a`)
- **Người quyết định:** Nguyễn Hoàng Thắng & Nguyễn Đức Giang
- **Tài liệu liên quan:** [Threat Model (STRIDE)](../threat-model.md) · [`AuthService.cs`](../../../../src/Ecolink.Backend/Ecolink.Infrastructure/Services/AuthService.cs) · [`Program.cs`](../../../../src/Ecolink.Backend/Ecolink.WebApi/Program.cs)

## Bối cảnh (Context)
EcoLink phục vụ đồng thời nhiều đối tượng trên trình duyệt web SPA, mobile web (qua Cloudflare Quick Tunnel khi demo), SignalR real-time (`negotiation-chat`, `notifications`) và công cụ test tự động/Swagger (`xUnit ApiTests`). Cần giải pháp Auth vừa chống trộm token, vừa hoạt động mượt qua proxy/tunnel và kiểm soát phân quyền chi tiết cho nhân viên vận hành.

## Các phương án đã cân nhắc (Options Considered)

| Phương án | Mô tả | Ưu điểm | Nhược điểm / Lý do bác bỏ hoặc chọn |
| :--- | :--- | :--- | :--- |
| **Option A: Chỉ dùng Bearer JWT trong `localStorage`** | FE lưu Access & Refresh Token hoàn toàn ở JS `localStorage` và gửi header `Authorization`. | Cài đặt đơn giản cho SPA & Swagger. | Dễ lộ `RefreshToken` nếu dính XSS; không tương thích tốt với các luồng chỉ đọc cookie hoặc chống replay chặt trên trình duyệt. |
| **Option B: Chỉ dùng Session Cookie truyền thống** | Không xuất Bearer JWT; mọi client phụ thuộc 100% Cookie. | Bảo mật Cookie tốt. | Khó dùng trực tiếp với `EcoLink.ApiTests`, Swagger "Authorize", SignalR cross-origin qua tunnel và client mobile API thuần. |
| **Option C: Dual Transport (HttpOnly Refresh/Access Cookie + Bearer JWT Fallback) + Dynamic `[HasPermission]` *(Được chọn)*** | - Server cấp `HttpOnly` Cookie (`SameSite=Lax`) cho `refreshToken` & `accessToken` kèm `Bearer` JWT cho API/Swagger/SignalR query fallback (`OnMessageReceived`).<br>- Thực thi **Token Rotation & Replay Attack Detection** (thu hồi cả gia đình token nếu dùng lại token đã revoke) + khóa `15` phút sau `5` lần sai.<br>- Mở rộng `[Authorize(Roles = "User", "Recycler,Collector", "Staff,Admin")]` với Policy động `[HasPermission(StaffPermissions.*)]` & `AuthStateCacheInvalidator`.<br>- Chuẩn hóa thống nhất vai trò **`User`** (loại bỏ `Citizen` từ DB migration `40ded5c1` tới BE/FE/Docs). | - Đáp ứng song song cả Web SPA (HttpOnly + `syncSessionState` popup) lẫn Swagger/Integration Test.<br>- Phát hiện đánh cắp Refresh Token tức thì.<br>- Cấp/thu hồi quyền Staff theo thời gian thực không cần chờ token hết hạn. | Tăng độ phức tạp cấu hình CORS `AllowCredentials()` và đồng bộ hai luồng truyền token giữa BE (`AuthController`) và FE (`apiFetch`). |

## Quyết định & Đánh đổi chấp nhận (Decision & Trade-offs)
Chọn **Option C**. Toàn bộ mã nguồn được dọn dẹp thống nhất sang `User` ngày `2026-12-08` (xóa hoàn toàn sự nhập nhằng giữa nhãn giao diện "Người dân/User" và role kỹ thuật `Citizen`). Chấp nhận duy trì `CreateCookieOptions(httpOnly: true, SameSiteMode.Lax)` kèm `Bearer` header để giữ khả năng kiểm thử tự động `708` kịch bản `EcoLink.ApiTests` và demo tunnel ổn định.

## Kiểm chứng thực thi (Verification)
- Unit Test: `Ecolink.UnitTests/Module01_Auth/AuthServiceUnitTests.cs`, `AuthValidatorTests.cs`, `Module15_Governance/GovernanceModuleTests.cs` (`1,135/1,135 Passed` sau chuẩn hóa `1f729ce4`).
- Integration Tests: `EcoLink.ApiTests/AuthTests.cs`, `GovernanceTests.cs`.
- Frontend Verification: `ecolink-web` đạt `npm run build`, `npm run check`, `npm run check:routes` sau commit `24c7e9a`.
