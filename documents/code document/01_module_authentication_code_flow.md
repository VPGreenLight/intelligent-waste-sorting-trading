# TÀI LIỆU LUỒNG CODE MODULE M-01: XÁC THỰC & TÀI KHOẢN (AUTHENTICATION & ACCOUNT)

**Mã Module:** `M-01` (`FE-01..02`: `G-02..G-03`, `U-01`, `SU-01..03`)  
**Vai trò tham gia (RBAC):** `Public / AllowAnonymous` (`register`, `register-recycler`, `login`, `google`, `refresh-token`, `forgot-password`, `reset-password`, `logout`, `me`, `google-config`, `demo-users`, `vietqr-token`), `Authenticated` (`profile`, `change-password`).

---

## 1. Bản đồ Thành phần Mã nguồn theo Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `AuthController` | `Ecolink.WebApi/Controllers/AuthController.cs` |
| **`Ecolink.Application`** | `IAuthService`, `ITokenService`, `IEmailService`, `AuthDtos`, `AuthValidators` | `Ecolink.Application/Interfaces/IAuthService.cs`, `ITokenService.cs`, `IEmailService.cs`, `Dtos/AuthDtos.cs`, `Validators/AuthValidators.cs` |
| **`Ecolink.Infrastructure`** | `AuthService`, `JwtTokenService`, `GmailSmtpEmailService`, `ServicePackageHelpers` | `Ecolink.Infrastructure/Services/AuthService.cs`, `JwtTokenService.cs`, `GmailSmtpEmailService.cs` |
| **`Ecolink.Domain`** | `User`, `UserEcoProfile`, `RecyclerProfile`, `StaffProfile`, `RefreshToken`, `PasswordResetToken` | `Ecolink.Domain/Entities/User.cs`, `Ecolink.Domain/Entities/AuthEntities.cs` |

---

## 2. Sơ đồ Luồng Đăng nhập, Cấp Token & Quên Mật khẩu

```mermaid
sequenceDiagram
    autonumber
    actor User
    participant Ctrl as AuthController
    participant Svc as AuthService
    participant JWT as JwtTokenService
    participant Mail as GmailSmtpEmailService
    participant DB as PostgreSQL

    User->>Ctrl: POST /api/v1/auth/login (LoginRequestDto)
    Ctrl->>Svc: LoginAsync(request)
    Svc->>DB: Tìm User theo Email/Username + kiểm tra AccountStatus
    alt Sai mật khẩu
        Svc->>DB: Tăng FailedLoginAttempts (đạt 5 lần -> Locked 15 phút, BR-AUTH-04)
        Ctrl-->>User: HTTP 400/403 (MSG-AUTH-03 / MSG-AUTH-04)
    else Đúng mật khẩu (BCrypt.Verify)
        Svc->>DB: Đọc UserSubscriptions + ServicePackageHelpers.AggregateEntitlements
        Svc->>JWT: GenerateAccessToken(user) (30 phút) & GenerateRefreshToken() (7 ngày)
        Svc->>DB: Lưu HashToken(refreshToken) vào RefreshTokens
        Ctrl->>Ctrl: Ghi HttpOnly Cookies (refreshToken, accessToken) & ecolink_session_active="1"
        Ctrl-->>User: HTTP 200 ApiResponse<AuthResponseDto> (kèm IsAdFree, CurrentTier, Permissions)
    end

    User->>Ctrl: POST /api/v1/auth/forgot-password
    Ctrl->>Svc: ForgotPasswordAsync(email)
    Svc->>DB: Kiểm tra rate-limit 1 phút/lần (BR-AUTH-09), lưu PasswordResetToken (TTL 15 phút)
    Svc->>Mail: SendPasswordResetEmailAsync (multipart/alternative + log ResetToken ra Terminal)
    Ctrl-->>User: HTTP 200 (MSG-AUTH-05)
```

---

## 3. Chi tiết Luồng Code Từng Chức năng Cốt lõi

### 3.1. Đăng ký Tài khoản Người dân & Cơ sở Thu mua
- **Người dân (`POST /api/v1/auth/register` $\rightarrow$ `AuthService.RegisterUserAsync`):**
  1. Kiểm tra tính duy nhất của `Email`, `PhoneNumber`, `Username` trong `Users`.
  2. Băm mật khẩu bằng `BCrypt.Net.BCrypt.HashPassword`.
  3. Tạo `User` với `Role = UserRole.User`, `Status = UserStatus.Active` và khởi tạo đồng thời `UserEcoProfile` (`TreeLevel = 1`, `TotalPoints = 0`, `WalletBalance = 0`).
  4. Cấp cặp Access Token & Refresh Token và trả về `201 Created` (`MSG-AUTH-08`).
- **Cơ sở Thu mua (`POST /api/v1/auth/register-recycler` $\rightarrow$ `AuthService.RegisterRecyclerAsync`):**
  1. Validate qua `RegisterRecyclerRequestDtoValidator` (phân nhánh theo `RecyclerType`: `Individual` yêu cầu ảnh CCCD 2 mặt `IdentityCardFrontUrl` / `IdentityCardBackUrl`; `Facility` yêu cầu `LegalPermitUrl` và 5 `BusinessPhotoUrls`).
  2. Tạo `User` (`UserRole.Recycler`, `UserStatus.PendingVerification`) và `RecyclerProfile` (`VerificationStatus.Pending`, `ActiveStatus.Offline`, `Location = new Point(lng, lat) { SRID = 4326 }`). Trả về `201 Created` (`MSG-MTH-03`).

### 3.2. Đăng nhập truyền thống, Google OAuth 2.0 & Quản lý Cookie
- **Đăng nhập thường (`POST /api/v1/auth/login` $\rightarrow$ `LoginAsync`):**
  - Kiểm tra `User.Status` (`Suspended`, `Deactivated`, hoặc `Locked` khi `LockoutUntil > UtcNow`).
  - Xác thực `BCrypt.Verify`; nếu sai quá **5 lần** tự động khóa tạm thời **15 phút** (`BR-AUTH-04`).
  - Tổng hợp quyền lợi gói VIP hiện hành từ `UserSubscriptions` qua `ServicePackageHelpers.AggregateEntitlements` (điền `IsAdFree`, `CurrentTier` vào `UserInfoDto`) và nạp danh sách `StaffPermissions` đã chuẩn hóa.
- **Google OAuth 2.0 (`POST /api/v1/auth/google` $\rightarrow$ `AuthenticateGoogleAsync`):**
  - Hỗ trợ xác thực Google ID Token qua `GoogleJsonWebSignature.ValidateAsync`, hoặc Access Token qua `oauth2.googleapis.com/tokeninfo` & `googleapis.com/oauth2/v3/userinfo` (có fallback tiền tố `mock-` khi test nội bộ).
  - Nếu email chưa tồn tại thì tự động tạo tài khoản Citizen mới (`IsGoogleAuth = true`), trả `MSG-AUTH-09`.
- **Cookie HttpOnly trong `AuthController`:** Tự động set cookie `refreshToken` (HttpOnly, 7 ngày) và `accessToken` (HttpOnly) + `ecolink_session_active = "1"` (non-HttpOnly) trừ khi client gửi header `X-EcoLink-No-Cookie: 1/true`.

### 3.3. Refresh Token Rotation, Replay Detection & Logout
- **`POST /api/v1/auth/refresh-token` (`RefreshTokenAsync`):**
  - Đọc token từ Body hoặc Cookie `refreshToken`, băm qua `JwtTokenService.HashToken` (SHA-256 hex) và đối chiếu trong `RefreshTokens`.
  - **Token Reuse Detection (`BR-AUTH-05`, `MSG-AUTH-10`):** Nếu phát hiện `RefreshToken` đã bị thu hồi trước đó được sử dụng lại, hệ thống thu hồi toàn bộ chuỗi `RefreshTokens` đang hoạt động của `User` đó.
  - Nếu hợp lệ: đánh dấu token cũ đã dùng (`RevokedAt`), sinh cặp Access Token (`30 phút`) + Refresh Token (`7 ngày`) mới (`BR-AUTH-03`).
- **`POST /api/v1/auth/logout` (`LogoutAsync`):** Thu hồi `RefreshToken` hiện tại và xóa các cookie `accessToken`, `refreshToken`, `ecolink_session_active`.

### 3.4. Khôi phục Mật khẩu (`ForgotPasswordAsync` & `ResetPasswordAsync`) & Hồ sơ cá nhân
1. **Quên mật khẩu (`POST /api/v1/auth/forgot-password`):**
   - Kiểm tra rate limit **1 phút/lần** trên mỗi user ở bảng `PasswordResetTokens` (`BR-AUTH-09`).
   - Sinh token đặt lại mật khẩu có hiệu lực **15 phút** (`BR-AUTH-06`).
   - Gọi `GmailSmtpEmailService.SendPasswordResetEmailAsync`: gửi email qua MailKit `SmtpClient` (`StartTls` cổng `587`), định dạng `multipart/alternative` (HTML + Plain Text), gắn `ReplyTo`, `Date`, `MessageId`; đồng thời **luôn log `ResetToken` và `ResetUrl`** ra Terminal Backend để thuận tiện test/debug khi SMTP cấu hình mock hoặc lỗi (`BR-NTF-06`). Trả `MSG-AUTH-05`.
2. **Đặt lại mật khẩu (`POST /api/v1/auth/reset-password`):** Kiểm tra token chưa hết hạn/chưa dùng, cập nhật mật khẩu mới băm BCrypt và thu hồi toàn bộ `RefreshTokens` đang mở.
3. **Cập nhật hồ sơ & Đổi mật khẩu (`PUT /api/v1/auth/profile`, `POST /api/v1/auth/change-password`):** Yêu cầu `[Authorize]`, cập nhật thông tin cá nhân hoặc kiểm tra mật khẩu cũ trước khi đổi mật khẩu mới.

---

## 4. Tổng hợp Quy tắc Nghiệp vụ & Mã Thông điệp (`BR-*`, `MSG-*`)

- **Business Rules:** `BR-AUTH-01`, `BR-AUTH-02`, `BR-AUTH-03` (JWT 30m / Refresh 7d), `BR-AUTH-04` (Khóa 15p sau 5 lần sai), `BR-AUTH-05` (Phát hiện tái sử dụng RefreshToken & chặn tài khoản khóa), `BR-AUTH-06` (Token reset 15 phút), `BR-AUTH-07`, `BR-AUTH-09` (Rate-limit forgot-password 1 phút), `BR-MTH-01`, `BR-MTH-03`, `BR-NTF-06`.
- **Message Codes:** `MSG-AUTH-01`, `MSG-AUTH-03`, `MSG-AUTH-04`, `MSG-AUTH-05`, `MSG-AUTH-06`, `MSG-AUTH-08`, `MSG-AUTH-09`, `MSG-AUTH-10`, `MSG-MTH-03`, `MSG-NTF-01`, `MSG-GEN-01`.
