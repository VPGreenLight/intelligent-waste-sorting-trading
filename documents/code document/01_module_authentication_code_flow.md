# TÀI LIỆU LUỒNG CODE MODULE M-01: XÁC THỰC & TÀI KHOẢN (AUTHENTICATION & ACCOUNT)

**Mã Module:** `M-01` (`FE-01..02`: `G-02..G-03`, `U-01`, `SU-01..03`)  
**Vai trò tham gia (RBAC):** `Public / AllowAnonymous` (`register`, `register-recycler`, `login`, `google-config`, `google`, `refresh-token`, `forgot-password`, `reset-password`, `logout`, `me`, `demo-users`, `vietqr-token`), `Authenticated [Authorize]` (`profile`, `change-password`).

---

## 1. Bản đồ Thành phần Mã nguồn & Kiến trúc Class / Dependency Injection

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `AuthController` | `Ecolink.WebApi/Controllers/AuthController.cs` |
| **`Ecolink.Application`** | `IAuthService`, `ITokenService`, `IEmailService`, `AuthDtos`, `AuthValidators` | `Ecolink.Application/Interfaces/IAuthService.cs`, `ITokenService.cs`, `IEmailService.cs`, `Dtos/AuthDtos.cs`, `Validators/AuthValidators.cs` |
| **`Ecolink.Infrastructure`** | `AuthService`, `JwtTokenService`, `GmailSmtpEmailService`, `ServicePackageHelpers`, `RecyclerKybPhotoHelper` | `Ecolink.Infrastructure/Services/AuthService.cs`, `JwtTokenService.cs`, `GmailSmtpEmailService.cs`, `ServicePackageHelpers.cs` |
| **`Ecolink.Domain`** | `User`, `UserEcoProfile`, `RecyclerProfile`, `StaffProfile`, `StaffPermissionAssignment`, `RefreshToken`, `PasswordResetToken`, `UserRole`, `UserStatus`, `StaffPermissions` | `Ecolink.Domain/Entities/User.cs`, `Entities/AuthEntities.cs`, `Enums/DomainEnums.cs`, `Constants/StaffPermissions.cs` |

### 1.1. Sơ đồ Class & Dependency Injection (`mermaid` `classDiagram`)

```mermaid
classDiagram
    class AuthController {
        -IAuthService _authService
        -IConfiguration _configuration
        -ILogger~AuthController~ _logger
        -IValidator~RegisterUserRequestDto~ _registerUserValidator
        -IValidator~RegisterRecyclerRequestDto~ _registerRecyclerValidator
        -IValidator~LoginRequestDto~ _loginValidator
        -IValidator~GoogleAuthRequestDto~ _googleAuthValidator
        -IValidator~ForgotPasswordRequestDto~ _forgotPasswordValidator
        -IValidator~ResetPasswordRequestDto~ _resetPasswordValidator
        -IValidator~UpdateUserProfileRequestDto~ _updateProfileValidator
        -IValidator~ChangePasswordRequestDto~ _changePasswordValidator
        +Register(...)
        +RegisterRecycler(...)
        +Login(...)
        +GetGooglePublicConfig()
        +GoogleLogin(...)
        +RefreshToken(...)
        +ForgotPassword(...)
        +ResetPassword(...)
        +UpdateProfile(...)
        +ChangePassword(...)
        +Logout(...)
        +GetCurrentUser(...)
        +GetDemoUsers(...)
        +GenerateVietQrToken()
    }

    class IAuthService {
        <<interface>>
    }

    class AuthService {
        -ApplicationDbContext _dbContext
        -ITokenService _tokenService
        -IEmailService _emailService
        -IConfiguration _configuration
        -ILogger~AuthService~ _logger
        -HttpClient GoogleHttpClient
    }

    class ITokenService {
        <<interface>>
    }

    class JwtTokenService {
        -IConfiguration _configuration
        +GenerateAccessToken(User)
        +GenerateRefreshToken()
        +HashToken(string)
        +GetPrincipalFromExpiredToken(string)
    }

    class IEmailService {
        <<interface>>
    }

    class GmailSmtpEmailService {
        -IConfiguration _configuration
        -ILogger~GmailSmtpEmailService~ _logger
        +SendPasswordResetEmailAsync(...)
        +SendEmailAsync(...)
    }

    class ServicePackageHelpers {
        <<static>>
        +AggregateEntitlements(activeSubs)
    }

    class RecyclerKybPhotoHelper {
        <<static>>
        +ParseRecyclerType(raw)
        +NormalizeFacilityPhotos(...)
    }

    AuthController --> IAuthService
    AuthService ..|> IAuthService
    AuthService --> ApplicationDbContext
    AuthService --> ITokenService
    AuthService --> IEmailService
    AuthService ..> ServicePackageHelpers : AggregateEntitlements
    AuthService ..> RecyclerKybPhotoHelper : NormalizeFacilityPhotos
    JwtTokenService ..|> ITokenService
    GmailSmtpEmailService ..|> IEmailService
```

### 1.2. Chi tiết Constructor Dependencies & Trách nhiệm

| Lớp | Tham số Constructor (DI) | Trách nhiệm chính |
| :--- | :--- | :--- |
| **`AuthController`** | `IAuthService`, `IConfiguration`, `ILogger<AuthController>`, cùng **8 FluentValidation Validators** (`RegisterUserRequestDto`, `RegisterRecyclerRequestDto`, `LoginRequestDto`, `GoogleAuthRequestDto`, `ForgotPasswordRequestDto`, `ResetPasswordRequestDto`, `UpdateUserProfileRequestDto`, `ChangePasswordRequestDto`) | Kiểm tra đầu vào qua `ValidateRequestAsync`, trích xuất `ClaimTypes.NameIdentifier` / `"sub"` và IP client (`X-Forwarded-For`), gọi `IAuthService`, thiết lập/xóa HttpOnly Cookies (`refreshToken`, `accessToken`, `ecolink_session_active`) và bọc kết quả vào `ApiResponse<T>`. |
| **`AuthService`** (`Scoped`) | `ApplicationDbContext`, `ITokenService`, `IEmailService`, `IConfiguration`, `ILogger<AuthService>` (kèm `static readonly HttpClient GoogleHttpClient` timeout 10s) | Thực thi 10 nghiệp vụ xác thực, tạo tài khoản Citizen/Recycler, chống brute-force (`BR-AUTH-04`), Google OAuth 2.0 (ID Token + Access Token), Token Rotation & Replay Attack Detection (`BR-AUTH-05`), quên/đổi mật khẩu (`BR-AUTH-06`, `BR-AUTH-09`), nạp quyền lợi gói VIP & `StaffPermissions`, seed dữ liệu demo. |
| **`JwtTokenService`** (`Scoped`) | `IConfiguration` | Sinh JWT Access Token (`HMAC-SHA256`, TTL 30 phút mặc định), sinh Refresh Token ngẫu nhiên 64-byte URL-safe Base64, băm token bằng `SHA-256` hex chữ thường, giải mã Claims từ token cũ (`GetPrincipalFromExpiredToken`). |
| **`GmailSmtpEmailService`** (`Scoped`) | `IConfiguration`, `ILogger<GmailSmtpEmailService>` | Kết xuất email HTML + Plain Text (`multipart/alternative`), in `ResetToken` & `ResetUrl` ra Terminal log (`BR-NTF-06`), gửi qua `MailKit.Net.Smtp.SmtpClient` (`StartTls`, cổng `587`) và nuốt ngoại lệ mạng để không làm sập API (`BR-NTF-06`). |

---

## 2. Bảng Ánh xạ Toàn bộ API Endpoints ↔ Hàm Controller ↔ Hàm Service ↔ Kết quả Trả về

Prefix route của `AuthController`: `api/v1/auth` (`[ApiController]`).

| # | HTTP & Route | RBAC Attribute | Hàm `AuthController` (C# Signature) | Hàm `IAuthService` / `AuthService` (C# Signature) | HTTP Status, Kiểu Trả về & `MessageCode` |
| :-: | :--- | :--- | :--- | :--- | :--- |
| 1 | `POST /api/v1/auth/register` | Public | `Task<ActionResult<ApiResponse<AuthResponseDto>>> Register([FromBody] RegisterUserRequestDto request, CancellationToken ct)` | `Task<AuthResponseDto> RegisterUserAsync(RegisterUserRequestDto request, CancellationToken ct = default)` | `201 Created` `ApiResponse<AuthResponseDto>` (`"MSG-AUTH-08"`) / `400` (`"MSG-GEN-01"` / `"MSG-AUTH-01"`) |
| 2 | `POST /api/v1/auth/register-recycler` | Public | `Task<ActionResult<ApiResponse<AuthResponseDto>>> RegisterRecycler([FromBody] RegisterRecyclerRequestDto request, CancellationToken ct)` | `Task<AuthResponseDto> RegisterRecyclerAsync(RegisterRecyclerRequestDto request, CancellationToken ct = default)` | `201 Created` `ApiResponse<AuthResponseDto>` (`"MSG-MTH-03"`) / `400` (`"MSG-GEN-01"` / `"MSG-AUTH-01"`) |
| 3 | `POST /api/v1/auth/login` | Public | `Task<ActionResult<ApiResponse<AuthResponseDto>>> Login([FromBody] LoginRequestDto request, CancellationToken ct)` | `Task<AuthResponseDto> LoginAsync(LoginRequestDto request, string? clientIp, CancellationToken ct = default)` | `200 OK` `ApiResponse<AuthResponseDto>` (`"MSG-GEN-01"`) / `400` (`"MSG-AUTH-01"`, `"MSG-AUTH-03"`, `"MSG-AUTH-04"`) |
| 4 | `GET /api/v1/auth/google-config` | Public | `IActionResult GetGooglePublicConfig()` | Đọc trực tiếp `_configuration["GoogleAuth:ClientId"]` | `200 OK` `ApiResponse<object>` (`{ enabled, clientId }`, `"MSG-GEN-01"`) |
| 5 | `POST /api/v1/auth/google` | Public | `Task<ActionResult<ApiResponse<AuthResponseDto>>> GoogleLogin([FromBody] GoogleAuthRequestDto request, CancellationToken ct)` | `Task<AuthResponseDto> AuthenticateGoogleAsync(string idToken, CancellationToken ct = default)` | `200 OK` `ApiResponse<AuthResponseDto>` (`"MSG-AUTH-09"`) / `400` (`"MSG-AUTH-01"`, `"MSG-AUTH-04"`) |
| 6 | `POST /api/v1/auth/refresh-token` | Public | `Task<ActionResult<ApiResponse<AuthResponseDto>>> RefreshToken([FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RefreshTokenRequestDto? request = null, CancellationToken ct = default)` | `Task<AuthResponseDto> RefreshTokenAsync(string refreshToken, string? clientIp = null, CancellationToken ct = default)` | `200 OK` `ApiResponse<AuthResponseDto>` (`"MSG-GEN-01"`) / `401` (`"MSG-NTF-01"`) / `400` (`"MSG-AUTH-10"`, `"MSG-AUTH-04"`, `"MSG-NTF-01"`) |
| 7 | `POST /api/v1/auth/forgot-password` | Public | `Task<ActionResult<ApiResponse<object?>>> ForgotPassword([FromBody] ForgotPasswordRequestDto request, CancellationToken ct)` | `Task ForgotPasswordAsync(string email, string? clientIp = null, CancellationToken ct = default)` | `200 OK` `ApiResponse<object?>` (`null`, `"MSG-AUTH-05"`) |
| 8 | `POST /api/v1/auth/reset-password` | Public | `Task<ActionResult<ApiResponse<object?>>> ResetPassword([FromBody] ResetPasswordRequestDto request, CancellationToken ct)` | `Task ResetPasswordAsync(ResetPasswordRequestDto request, CancellationToken ct = default)` | `200 OK` `ApiResponse<object?>` (`null`, `"MSG-GEN-01"`) / `400` (`"MSG-AUTH-06"`, `"MSG-AUTH-01"`) |
| 9 | `PUT /api/v1/auth/profile` | `[Authorize]` | `Task<ActionResult<ApiResponse<UserInfoDto>>> UpdateProfile([FromBody] UpdateUserProfileRequestDto request, CancellationToken ct)` | `Task<UserInfoDto> UpdateProfileAsync(Guid userId, UpdateUserProfileRequestDto request, CancellationToken ct = default)` | `200 OK` `ApiResponse<UserInfoDto>` (`"MSG-GEN-01"`) / `401` (`"MSG-NTF-01"`) |
| 10 | `POST /api/v1/auth/change-password` | `[Authorize]` | `Task<ActionResult<ApiResponse<object?>>> ChangePassword([FromBody] ChangePasswordRequestDto request, CancellationToken ct)` | `Task ChangePasswordAsync(Guid userId, ChangePasswordRequestDto request, string? currentRefreshToken = null, CancellationToken ct = default)` | `200 OK` `ApiResponse<object?>` (`null`, `"MSG-GEN-01"`) / `400` (`"MSG-AUTH-01"`) / `401` (`"MSG-NTF-01"`) |
| 11 | `POST /api/v1/auth/logout` | Public | `Task<ActionResult<ApiResponse<object?>>> Logout([FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] LogoutRequestDto? request = null, CancellationToken ct = default)` | `Task LogoutAsync(string? refreshToken, Guid? userId = null, CancellationToken ct = default)` | `200 OK` `ApiResponse<object?>` (`null`, `"MSG-GEN-01"`) |
| 12 | `GET /api/v1/auth/me` | Public | `Task<IActionResult> GetCurrentUser([FromHeader(Name = "Authorization")] string? authorization = null, [FromQuery] string? token = null, CancellationToken ct = default)` | `Task<UserInfoDto?> GetUserByTokenAsync(string token, CancellationToken cancellationToken = default)` | `200 OK` `UserInfoDto` (trực tiếp, không bọc `ApiResponse`) / `401` |
| 13 | `GET /api/v1/auth/demo-users` | Public | `Task<IActionResult> GetDemoUsers(CancellationToken ct)` | `Task<IEnumerable<UserInfoDto>> GetAllDemoUsersAsync(CancellationToken cancellationToken = default)` | `200 OK` `{ message, accounts }` |
| 14 | `POST /api/v1/auth/vietqr-token` | Public | `IActionResult GenerateVietQrToken()` | Xử lý mock Basic Auth trực tiếp tại Controller | `200 OK` `{ access_token, token_type, expires_in, message }` / `401` |

---

## 3. Cấu trúc Dữ liệu: Request DTOs, FluentValidation, Domain Entities & Response DTOs

### 3.1. Request DTOs & Luật `FluentValidation` (`AuthDtos.cs`, `AuthValidators.cs`)

| Request DTO | Các trường dữ liệu (`Property: Type`) | Quy tắc `FluentValidation` (`AuthValidators.cs`) |
| :--- | :--- | :--- |
| **`RegisterUserRequestDto`** | `Username: string`, `Email: string`, `Password: string`, `FullName: string`, `PhoneNumber: string?` | `Username`: `NotEmpty`, `Length(3, 50)`, `Matches(@"^[a-zA-Z0-9._-]+$")`.<br/>`Email`: `NotEmpty`, `EmailAddress()`.<br/>`Password`: `NotEmpty`, `MinimumLength(8)`, `MaximumLength(100)`.<br/>`FullName`: `NotEmpty`, `MaximumLength(100)`.<br/>`PhoneNumber`: `Matches(@"^(0\|\+84)[0-9]{9,10}$")` khi khác rỗng. |
| **`RegisterRecyclerRequestDto`** | Kế thừa các thông tin tài khoản (`Username`, `Email`, `Password`, `FullName`, `PhoneNumber`) + `FacilityName: string`, `RepresentativeName: string`, `BusinessAddress: string`, `Latitude: double`, `Longitude: double`, `OperatingHours: string?`, `ContactPhone: string?`, `Description: string?`, `LegalPermitUrl: string?`, `BusinessPhotoUrl: string?`, `RecyclerType: string = "Facility"`, `IdentityCardFrontUrl: string?`, `IdentityCardBackUrl: string?`, `BusinessPhotoUrls: List<string>?` | Ngoài rule tài khoản như trên: `FacilityName` (`NotEmpty`, `<=150`), `RepresentativeName` (`NotEmpty`, `<=100`), `BusinessAddress` (`NotEmpty`, `<=255`), `Latitude` (`[-90, 90]`), `Longitude` (`[-180, 180]`), `RecyclerType` (`Facility` hoặc `Individual`).<br/>Nếu `Individual`: `IdentityCardFrontUrl` & `IdentityCardBackUrl` bắt buộc `NotEmpty`.<br/>Nếu `Facility` và `BusinessPhotoUrls != null`: phải có đúng `Count == 5` URL khác rỗng. |
| **`LoginRequestDto`** | `UsernameOrEmail: string`, `Password: string` | `UsernameOrEmail`: `NotEmpty()`.<br/>`Password`: `NotEmpty()`. |
| **`GoogleAuthRequestDto`** | `IdToken: string` | `IdToken`: `NotEmpty()`. |
| **`RefreshTokenRequestDto`** | `RefreshToken: string?` | Không dùng Validator riêng; Controller fallback sang Cookie `refreshToken`. |
| **`ForgotPasswordRequestDto`** | `Email: string` | `Email`: `NotEmpty()`, `EmailAddress()`. |
| **`ResetPasswordRequestDto`** | `Email: string`, `Token: string`, `NewPassword: string`, `ConfirmPassword: string?` | `Email`: `NotEmpty`, `EmailAddress`. `Token`: `NotEmpty`. `NewPassword`: `NotEmpty`, `8..100` ký tự. `ConfirmPassword`: `Equal(NewPassword)` khi khác rỗng. |
| **`UpdateUserProfileRequestDto`** | `FullName: string`, `PhoneNumber: string?`, `AvatarUrl: string?` | `FullName`: `NotEmpty`, `Length(2, 100)`. `PhoneNumber`: regex VN `^(0\|\+84)[0-9]{9,10}$` khi khác rỗng. |
| **`ChangePasswordRequestDto`** | `CurrentPassword: string`, `NewPassword: string`, `ConfirmPassword: string?` | `CurrentPassword`: `NotEmpty`. `NewPassword`: `NotEmpty`, `8..100` ký tự, `NotEqual(CurrentPassword)`. `ConfirmPassword`: `Equal(NewPassword)` khi khác rỗng. |
| **`LogoutRequestDto`** | `RefreshToken: string?` | Không dùng Validator riêng; Controller fallback sang Cookie `refreshToken`. |

### 3.2. Domain Entities & Bảng `ApplicationDbContext` (`DbSet<T>`)

| `DbSet<T>` / Entity | Trường cốt lõi & Kiểu dữ liệu | Quan hệ & Ghi chú |
| :--- | :--- | :--- |
| **`Users` (`User : BaseAuditableEntity`)** | `Id: Guid`, `Username: string`, `Email: string`, `PasswordHash: string?`, `FullName: string`, `PhoneNumber: string?`, `AvatarUrl: string?`, `Role: UserRole` (`Citizen`/`User=1`, `Recycler=2`, `Staff=3`, `Admin=4`), `IsGoogleAuth: bool`, `Status: UserStatus` (`Active=1`, `Locked=2`, `Suspended=3`, `PendingVerification=4`, `Deactivated=5`), `FailedLoginAttempts: int`, `LockoutUntil: DateTime?`, `WarningCount: int`, `ModerationReason: string?`, `ModeratedAt: DateTime?`, `ModeratedBy: Guid?` | Quan hệ 1-1 với `UserEcoProfile`, `RecyclerProfile`, `StaffProfile`; 1-N với `RefreshToken`, `PasswordResetToken`. |
| **`UserEcoProfiles` (`UserEcoProfile : BaseEntity`)** | `UserId: Guid`, `CurrentGreenPoints: int`, `TotalLifetimePoints: int`, `TreeLevel: int`, `TreeExperience: int`, `TotalWasteScanned: int`, `TotalRecycledKg: decimal` | Khởi tạo đồng thời khi đăng ký Citizen mới (`TreeLevel = 1`). |
| **`RecyclerProfiles` (`RecyclerProfile : BaseAuditableEntity`)** | `UserId: Guid`, `FacilityName`, `RepresentativeName`, `BusinessAddress`, `Latitude: decimal`, `Longitude: decimal`, `Location: Point?` (PostGIS `SRID = 4326`), `RecyclerType: RecyclerType`, `LegalPermitUrl`, `BusinessPhotoUrl`, `BusinessPhotoUrlsJson`, `IdentityCardFrontUrl`, `IdentityCardBackUrl`, `VerificationStatus: VerificationStatus`, `ActiveStatus: RecyclerActiveStatus` | Dùng khi `RegisterRecyclerAsync` tạo hồ sơ ban đầu ở trạng thái `Pending` / `Offline`. |
| **`RefreshTokens` (`RefreshToken`)** | `Id: Guid`, `UserId: Guid`, `TokenHash: string` (SHA-256 hex), `ExpiresAt: DateTime`, `IsRevoked: bool`, `ReplacedByTokenHash: string?`, `CreatedAt: DateTime`, `CreatedByIp: string?` | Hỗ trợ Token Rotation & Replay Detection (`BR-AUTH-05`). |
| **`PasswordResetTokens` (`PasswordResetToken`)** | `Id: Guid`, `UserId: Guid`, `TokenHash: string` (SHA-256 hex), `ExpiresAt: DateTime` (15 phút), `UsedAt: DateTime?`, `CreatedAt: DateTime` | Hỗ trợ `BR-AUTH-06` & rate-limit 1 phút (`BR-AUTH-09`). |
| **`UserSubscriptions` (`UserSubscription`)** | `UserId`, `PackageCode`, `FeaturesSnapshot`, `StartsAt`, `ExpiresAt`, `Status` | Đọc `AsNoTracking` trong `PopulateUserEntitlementsAsync` để tính quyền lợi gói VIP. |
| **`StaffProfiles` (`StaffProfile`)** | `UserId`, `StaffCode`, `Status`, `Permissions: ICollection<StaffPermissionAssignment>` | Đọc `AsNoTracking` trong `PopulateUserEntitlementsAsync` khi `Role == Staff`. |

### 3.3. Response DTOs (`AuthDtos.cs`)

- **`AuthResponseDto`**: `Success: bool`, `AccessToken: string`, `RefreshToken: string`, `TokenType: string = "Bearer"`, `ExpiresAt: DateTime?`, `User: UserInfoDto?`, `Message: string`, `Token: string?` (alias get/set cho `AccessToken`).
- **`UserInfoDto`**: `Id: Guid`, `Username: string`, `Email: string`, `FullName: string`, `PhoneNumber: string?`, `AvatarUrl: string?`, `Role: string`, `Status: string`, `IsGoogleAuth: bool`, `CurrentGreenPoints: int`, `TreeLevel: int`, `TotalRecycledKg: decimal`, `CurrentTier: string = "Basic"`, `IsAdFree: bool`, `HasVerifiedBadge: bool`, `IsFeaturedMapMarker: bool`, `Permissions: List<string>`.

---

## 4. Sơ đồ Tuần tự Luồng Dữ liệu (`mermaid` `sequenceDiagram`)

```mermaid
sequenceDiagram
    autonumber
    actor User
    participant Ctrl as AuthController
    participant Val as FluentValidation
    participant Svc as AuthService
    participant DB as PostgreSQL (ApplicationDbContext)
    participant JWT as JwtTokenService
    participant Mail as GmailSmtpEmailService

    User->>Ctrl: POST /api/v1/auth/login (LoginRequestDto)
    Ctrl->>Val: _loginValidator.ValidateAsync(request, ct)
    Ctrl->>Svc: LoginAsync(request, GetClientIp(), ct)
    Svc->>DB: EnsureDemoUsersAsync(ct) + Users.Include(EcoProfile).FirstOrDefaultAsync(...)
    alt Không tồn tại hoặc Sai mật khẩu
        Svc->>DB: FailedLoginAttempts++ (Nếu >= 5 -> Status=Locked, LockoutUntil=+15m)
        Svc-->>Ctrl: throw BusinessRuleException("BR-AUTH-04"/"BR-AUTH-03", "MSG-AUTH-03"/"MSG-AUTH-01")
    else Hợp lệ
        Svc->>DB: Reset FailedLoginAttempts=0, LockoutUntil=null -> SaveChangesAsync
        Svc->>JWT: GenerateAccessToken(user) + GenerateRefreshToken()
        Svc->>DB: Add RefreshToken(TokenHash, ExpiresAt=+7d) -> SaveChangesAsync
        Svc->>DB: Query UserSubscriptions + StaffProfiles (PopulateUserEntitlementsAsync)
        Svc-->>Ctrl: AuthResponseDto
        Ctrl->>Ctrl: SetAuthCookies(result) (refreshToken, accessToken, ecolink_session_active)
        Ctrl-->>User: HTTP 200 ApiResponse<AuthResponseDto>.Ok(..., "MSG-GEN-01")
    end

    User->>Ctrl: POST /api/v1/auth/refresh-token (body hoặc Cookie)
    Ctrl->>Svc: RefreshTokenAsync(token, GetClientIp(), ct)
    Svc->>JWT: HashToken(refreshToken)
    Svc->>DB: RefreshTokens.Include(User).ThenInclude(EcoProfile).FirstOrDefaultAsync(TokenHash)
    alt existingToken.IsRevoked == true (Token Replay Attack)
        Svc->>DB: Thu hồi toàn bộ RefreshTokens chưa revoke của UserId -> SaveChangesAsync
        Svc-->>Ctrl: throw BusinessRuleException("BR-AUTH-05", "MSG-AUTH-10")
    else Hợp lệ
        Svc->>JWT: GenerateRefreshToken() + GenerateAccessToken(user)
        Svc->>DB: existingToken.IsRevoked=true, ReplacedByTokenHash=newHash + Add newRefreshToken -> SaveChangesAsync
        Svc-->>Ctrl: AuthResponseDto (LƯU Ý: RefreshTokenAsync không gọi PopulateUserEntitlementsAsync)
        Ctrl->>Ctrl: SetAuthCookies(result)
        Ctrl-->>User: HTTP 200 ApiResponse<AuthResponseDto>.Ok(...)
    end

    User->>Ctrl: POST /api/v1/auth/forgot-password
    Ctrl->>Svc: ForgotPasswordAsync(request.Email, GetClientIp(), ct)
    Svc->>DB: Kiểm tra PasswordResetTokens trong 1 phút gần nhất (BR-AUTH-09)
    Svc->>DB: Lưu PasswordResetToken(TokenHash, ExpiresAt=+15m)
    Svc->>Mail: SendPasswordResetEmailAsync(email, fullName, rawToken, ct)
    Mail->>Mail: Log ResetToken ra Terminal + SMTP StartTls:587 (BR-NTF-06)
    Ctrl-->>User: HTTP 200 ApiResponse<object?>.Ok(null, "MSG-AUTH-05")
```

---

## 5. Luồng Dữ liệu, Gọi Hàm & Trả Kết quả Chi tiết theo Từng Chức năng

### 5.1. Đăng ký Tài khoản Người dân (`POST /api/v1/auth/register`)
1. **Đầu vào & Validation:** `RegisterUserRequestDto` đi qua `ValidateRequestAsync(_registerUserValidator, request, ct)`. Nếu lỗi trả về `400 Bad Request` với `MessageCode = "MSG-GEN-01"` và danh sách `errors`.
2. **Controller xử lý:** Gọi `_authService.RegisterUserAsync(request, ct)`, sau đó gọi `SetAuthCookies(result)`.
3. **Service (`AuthService.RegisterUserAsync`):**
   - Gọi `EnsureDemoUsersAsync(ct)` đảm bảo tài khoản demo & danh mục chuẩn tồn tại.
   - Chuẩn hóa `normalizedEmail = request.Email.Trim().ToLowerInvariant()` và `normalizedUsername = request.Username.Trim().ToLowerInvariant()`.
   - Kiểm tra trùng lặp trên `_dbContext.Users` (`AnyAsync`): nếu trùng email hoặc username $\rightarrow$ ném `BusinessRuleException("BR-AUTH-01", "MSG-AUTH-01", ...)`.
   - Băm mật khẩu qua `BCrypt.Net.BCrypt.HashPassword(request.Password)`.
   - Khởi tạo `User` (`Role = UserRole.Citizen`, `Status = UserStatus.Active`, `IsGoogleAuth = false`) kèm `EcoProfile` (`TreeLevel = 1`, các chỉ số = `0`), gọi `SaveChangesAsync(ct)`.
   - Gọi helper `GenerateAuthResponseAsync(user, ct: ct)`: sinh Access Token (`_tokenService.GenerateAccessToken`), sinh cặp `(rawRefreshToken, refreshTokenHash)`, lưu bản ghi `RefreshToken` mới vào DB, ánh xạ `MapToUserInfoDto(user)` và gọi `PopulateUserEntitlementsAsync(userDto, ct)` (truy vấn `UserSubscriptions` đang hiệu lực qua `ServicePackageHelpers.AggregateEntitlements` và nạp `Permissions`).
4. **Đầu ra & JSON trả về (`201 Created`):**
```json
{
  "success": true,
  "messageCode": "MSG-AUTH-08",
  "message": "Tạo tài khoản thành công! Chào mừng bạn gia nhập cộng đồng EcoLink.",
  "data": {
    "success": true,
    "accessToken": "eyJhbGciOiJIUzI1NiIs...",
    "refreshToken": "kL9pQ2...",
    "tokenType": "Bearer",
    "expiresAt": "2026-12-01T01:00:00Z",
    "user": {
      "id": "b1c2d3e4-...",
      "username": "nguyenvana",
      "email": "nguyenvana@gmail.com",
      "fullName": "Nguyễn Văn A",
      "role": "Citizen",
      "status": "Active",
      "currentTier": "Basic",
      "isAdFree": false,
      "permissions": []
    }
  }
}
```

### 5.2. Đăng ký Tài khoản Đối tác Thu mua (`POST /api/v1/auth/register-recycler`)
1. **Đầu vào & Validation:** `RegisterRecyclerRequestDto` được kiểm tra bởi `RegisterRecyclerRequestDtoValidator` (phân nhánh `Individual` bắt buộc CCCD 2 mặt; `Facility` kiểm tra đủ 5 ảnh `BusinessPhotoUrls` nếu có).
2. **Service (`AuthService.RegisterRecyclerAsync`):**
   - Kiểm tra trùng `Email` / `Username` (`BR-AUTH-01`, `MSG-AUTH-01`).
   - Tạo tọa độ không gian PostGIS `new Point(request.Longitude, request.Latitude) { SRID = 4326 }`.
   - Phân loại `RecyclerKybPhotoHelper.ParseRecyclerType(request.RecyclerType)` và chuẩn hóa mảng ảnh cơ sở qua `RecyclerKybPhotoHelper.NormalizeFacilityPhotos(...)`.
   - Tạo `User` với `Role = UserRole.Recycler`, `Status = UserStatus.PendingVerification` và `RecyclerProfile` (`VerificationStatus = VerificationStatus.Pending`, `ActiveStatus = RecyclerActiveStatus.Offline`).
   - Lưu DB và gọi `GenerateAuthResponseAsync(user, "MSG-MTH-03", ct)`.
3. **Đầu ra:** `201 Created`, `MessageCode = "MSG-MTH-03"`, kèm cookies xác thực.

### 5.3. Đăng nhập Truyền thống & Cơ chế Khóa Brute-force (`POST /api/v1/auth/login`)
1. **Controller:** Validate qua `_loginValidator`, lấy IP qua `GetClientIp()` (ưu tiên header `X-Forwarded-For`), gọi `_authService.LoginAsync(request, ip, ct)`, gọi `SetAuthCookies(result)`.
2. **Service (`AuthService.LoginAsync`):**
   - Tìm `User` theo `Username.ToLower() == loginIdentifier || Email.ToLower() == loginIdentifier` kèm `.Include(u => u.EcoProfile)`. Không thấy $\rightarrow$ `BusinessRuleException("BR-AUTH-03", "MSG-AUTH-01", ...)`.
   - Kiểm tra `BR-AUTH-05`: nếu `user.Status is UserStatus.Suspended or UserStatus.Deactivated` $\rightarrow$ ném `BusinessRuleException("BR-AUTH-05", "MSG-AUTH-04", ...)`.
   - Kiểm tra `BR-AUTH-04`: nếu `user.Status == UserStatus.Locked && user.LockoutUntil.HasValue`:
     - Nếu `LockoutUntil > DateTime.UtcNow` $\rightarrow$ ném `BusinessRuleException("BR-AUTH-04", "MSG-AUTH-03", ...)`.
     - Nếu đã hết hạn 15 phút $\rightarrow$ tự mở khóa (`Status = Active`, `FailedLoginAttempts = 0`, `LockoutUntil = null`).
   - Nếu `user.IsGoogleAuth && string.IsNullOrEmpty(user.PasswordHash)` $\rightarrow$ ném `BusinessRuleException("BR-AUTH-03", "MSG-AUTH-01", ...)`.
   - Xác thực `BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash)`:
     - Nếu sai: tăng `FailedLoginAttempts++`; đạt `>= 5` thì gán `Status = UserStatus.Locked`, `LockoutUntil = DateTime.UtcNow.AddMinutes(15)`, `SaveChangesAsync`, log warning và ném `BusinessRuleException("BR-AUTH-04", "MSG-AUTH-03", ...)`; dưới 5 lần thì `SaveChangesAsync` và ném `BusinessRuleException("BR-AUTH-03", "MSG-AUTH-01", ...)`.
   - Nếu đúng: reset `FailedLoginAttempts = 0`, `LockoutUntil = null`, `SaveChangesAsync`, gọi `GenerateAuthResponseAsync(user, clientIp: clientIp, ct: ct)`.
3. **Cookies tại `AuthController.SetAuthCookies`:**
   - Bỏ qua nếu request có header `X-EcoLink-No-Cookie: 1` hoặc `true`.
   - Ghi HttpOnly Cookie `"refreshToken"` (7 ngày, `SameSite = Lax`, `Secure = IsHttpsRequest`).
   - Nếu có header `X-EcoLink-Auth-Mode`, `Origin` hoặc sẵn cookie `accessToken`/`ecolink_session_active`: ghi thêm HttpOnly Cookie `"accessToken"` (30 phút) và non-HttpOnly Cookie `"ecolink_session_active" = "1"` (7 ngày).

### 5.4. Google OAuth 2.0 (`GET /api/v1/auth/google-config` & `POST /api/v1/auth/google`)
1. **`GetGooglePublicConfig`:** Đọc `GoogleAuth:ClientId`, kiểm tra không phải `"mock"` hoặc placeholder `{...}`, trả `{ enabled, clientId }`.
2. **`AuthenticateGoogleAsync(string idToken, ct)`:**
   - Nếu `idToken` bắt đầu bằng `"mock-"`: tạo payload giả lập để phục vụ test.
   - Nếu `idToken.Count(c => c == '.') == 2` (JWT ID Token): xác thực qua `GoogleJsonWebSignature.ValidateAsync(idToken, settings)` với `Audience = clientId`.
   - Ngược lại (OAuth 2.0 Access Token từ Account Chooser): gọi private helper `ValidateGoogleOAuthAccessTokenAsync` gửi HTTP GET tới `https://oauth2.googleapis.com/tokeninfo?access_token=...` (kiểm tra `aud`/`azp` khớp `expectedClientId`) và `https://www.googleapis.com/oauth2/v3/userinfo` (với Bearer token) để lấy `email`, `name`, `picture`, `email_verified`. Lỗi bất kỳ $\rightarrow$ ném `BusinessRuleException("BR-AUTH-07", "MSG-AUTH-01", ...)`.
   - Nếu email chưa có trong DB: tự động tạo `User` mới (`Username = emailPrefix + "_" + 4 ký tự Guid`, `IsGoogleAuth = true`, `Role = Citizen`, `Status = Active` nếu `EmailVerified`, kèm `UserEcoProfile`).
   - Nếu đã tồn tại: kiểm tra `user.Status == UserStatus.Suspended` $\rightarrow$ ném `BusinessRuleException("BR-AUTH-05", "MSG-AUTH-04", ...)`; cập nhật `IsGoogleAuth = true` và `AvatarUrl` nếu đang trống.
   - Lưu DB và gọi `GenerateAuthResponseAsync(user, "MSG-AUTH-09", ct: ct)`. Trả `200 OK` (`"MSG-AUTH-09"`).

### 5.5. Làm mới Token, Chống Tái sử dụng (Replay Detection) & Đăng xuất (`refresh-token`, `logout`)
1. **`POST /api/v1/auth/refresh-token`:**
   - Controller ưu tiên lấy token từ `request?.RefreshToken`, nếu rỗng lấy từ Cookie `"refreshToken"`. Thiếu cả hai $\rightarrow$ trả `401 Unauthorized` (`"MSG-NTF-01"`).
   - `AuthService.RefreshTokenAsync`: băm `tokenHash = _tokenService.HashToken(refreshToken)` và tìm bản ghi `RefreshToken` kèm `User` & `EcoProfile`.
   - Không tìm thấy $\rightarrow$ `BusinessRuleException("BR-AUTH-05", "MSG-NTF-01", ...)`.
   - **Replay Detection (`existingToken.IsRevoked == true`):** Truy vấn toàn bộ `RefreshTokens` chưa thu hồi của `existingToken.UserId`, đặt `IsRevoked = true`, lưu DB và ném `BusinessRuleException("BR-AUTH-05", "MSG-AUTH-10", ...)`.
   - Hết hạn (`ExpiresAt <= UtcNow`) $\rightarrow$ thu hồi token và ném `BusinessRuleException("BR-AUTH-05", "MSG-NTF-01", ...)`.
   - Tài khoản bị `Suspended` / `Deactivated` $\rightarrow$ thu hồi token và ném `BusinessRuleException("BR-AUTH-05", "MSG-AUTH-04", ...)`.
   - Hợp lệ: sinh cặp token mới, gán `existingToken.IsRevoked = true`, `existingToken.ReplacedByTokenHash = newTokenHash`, thêm `newRefreshToken`, `SaveChangesAsync`, sinh `newAccessToken` và trả về `AuthResponseDto`.
2. **`POST /api/v1/auth/logout`:**
   - `LogoutAsync`: nếu có `refreshToken`, băm SHA-256 và thu hồi bản ghi khớp; nếu không có `refreshToken` nhưng biết `userId`, tìm token mới nhất chưa thu hồi của user đó để `IsRevoked = true`.
   - Controller gọi `ClearAuthCookies()` xóa 3 cookies (`accessToken`, `refreshToken`, `ecolink_session_active`) và trả `200 OK` (`"MSG-GEN-01"`).

### 5.6. Quên Mật khẩu & Đặt lại Mật khẩu (`forgot-password`, `reset-password`)
1. **`POST /api/v1/auth/forgot-password` (`ForgotPasswordAsync`):**
   - Tìm `User` theo `Email`. Nếu không tồn tại: chỉ log và return sớm; Controller luôn trả `200 OK` (`"MSG-AUTH-05"`) để chống user enumeration (`BR-AUTH-06`).
   - **Rate-limit 1 phút (`BR-AUTH-09`):** Kiểm tra trong `PasswordResetTokens` có bản ghi nào `UserId == user.Id && CreatedAt >= DateTime.UtcNow.AddMinutes(-1)` không; nếu có thì log warning và return sớm.
   - Sinh `rawToken` (40 ký tự hex từ 2 `Guid`), băm `SHA-256` qua `_tokenService.HashToken(rawToken)`, lưu `PasswordResetToken` với `ExpiresAt = DateTime.UtcNow.AddMinutes(15)` (`BR-AUTH-06`).
   - Gọi `_emailService.SendPasswordResetEmailAsync(user.Email, user.FullName, rawToken, ct)`:
     - In khung log chứa `Email`, `ResetToken`, `ResetUrl` ra Terminal Backend.
     - Tạo nút bấm HTML nếu `FrontendBaseUrl` là HTTPS public (không phải `localhost`/`127.0.0.1`), hoặc hiển thị mã copy nếu chạy local để tránh bộ lọc spam.
     - Nếu cấu hình mật khẩu SMTP là mock/trống thì log warning và return an toàn; ngược lại gửi email `multipart/alternative` qua MailKit `SmtpClient` (`StartTls` cổng `587`), bọc `try-catch` theo `BR-NTF-06`.
2. **`POST /api/v1/auth/reset-password` (`ResetPasswordAsync`):**
   - Tìm `User` và `PasswordResetToken` khớp `UserId`, `TokenHash`, `UsedAt == null` và `ExpiresAt > DateTime.UtcNow`. Sai/hết hạn $\rightarrow$ `BusinessRuleException("BR-AUTH-06", "MSG-AUTH-06", ...)`.
   - Đánh dấu `tokenRecord.UsedAt = DateTime.UtcNow`, cập nhật `user.PasswordHash = BCrypt.HashPassword(...)`, reset `FailedLoginAttempts = 0`, mở khóa nếu `Status == Locked`, thu hồi toàn bộ `RefreshTokens` đang mở của `user.Id` và `SaveChangesAsync`.

### 5.7. Cập nhật Hồ sơ, Đổi Mật khẩu & Endpoint Hỗ trợ (`profile`, `change-password`, `me`, `demo-users`, `vietqr-token`)
1. **`PUT /api/v1/auth/profile` (`[Authorize]` $\rightarrow$ `UpdateProfileAsync`):** Lấy `userId` từ JWT (`GetCurrentUserId()`), validate `_updateProfileValidator`, cập nhật `FullName`, `PhoneNumber`, `AvatarUrl`, gọi `SaveChangesAsync` rồi nạp lại `UserInfoDto` kèm `PopulateUserEntitlementsAsync`.
2. **`POST /api/v1/auth/change-password` (`[Authorize]` $\rightarrow$ `ChangePasswordAsync`):** Kiểm tra `BCrypt.Verify(CurrentPassword, user.PasswordHash)` (sai $\rightarrow$ `BR-AUTH-03` / `MSG-AUTH-01`), kiểm tra mật khẩu mới khác mật khẩu cũ, băm mật khẩu mới, và thu hồi toàn bộ `RefreshTokens` của các thiết bị khác (`r.TokenHash != currentHash` với `currentRefreshToken` đọc từ Cookie `"refreshToken"`).
3. **`GET /api/v1/auth/me`:** Đọc token theo thứ tự ưu tiên: header parameter `Authorization` $\rightarrow$ `Request.Headers.Authorization` $\rightarrow$ query `?token=` $\rightarrow$ cookie `accessToken`. Gọi `GetUserByTokenAsync` (dùng `_tokenService.GetPrincipalFromExpiredToken`, tự kiểm tra `exp > DateTime.UtcNow`, rồi gọi `GetUserByIdAsync` nạp đầy đủ `EcoProfile`, `CurrentTier`, `Permissions`). Trả `200 OK` đối tượng `UserInfoDto` trực tiếp (hoặc `401`).
4. **`GET /api/v1/auth/demo-users`:** Gọi `EnsureDemoUsersAsync` và trả tối đa 10 tài khoản đầu trong DB.
5. **`POST /api/v1/auth/vietqr-token`:** Kiểm tra header `Authorization: Basic ...` và trả về token mock phục vụ tích hợp đối tác VietQR/TingoPay.

---

## 6. Giao tiếp Liên Module & Tổng hợp `BR-*` / `MSG-*`

### 6.1. Giao tiếp Liên Module (Inter-Module Communication)

| Hướng giao tiếp | Thành phần / Module liên kết | Cơ chế & Mục đích |
| :--- | :--- | :--- |
| **M-01 $\rightarrow$ M-12** | `UserSubscriptions`, `ServicePackageHelpers.AggregateEntitlements` | Khi đăng nhập, đăng ký, `/me` hoặc cập nhật profile, `AuthService.PopulateUserEntitlementsAsync` đọc trực tiếp bảng `UserSubscriptions` (`AsNoTracking`) để điền `CurrentTier` (`Basic`/`Premium`/`Pro`), `IsAdFree`, `HasVerifiedBadge`, `IsFeaturedMapMarker` vào `UserInfoDto`. |
| **M-01 $\rightarrow$ M-15** | `StaffProfiles`, `StaffPermissionAssignments`, `StaffPermissions` | `PopulateUserEntitlementsAsync` truy vấn quyền RBAC của `Staff` (hoặc cấp toàn bộ `StaffPermissions.AllCodes` cho `Admin`) để Frontend dựng menu vận hành. |
| **M-01 $\rightarrow$ M-02 / M-04 / M-10** | `UserEcoProfiles`, `RecyclerProfiles` | `RegisterUserAsync` và `AuthenticateGoogleAsync` khởi tạo sẵn `UserEcoProfile` cho Gamification (`M-10`); `RegisterRecyclerAsync` khởi tạo `RecyclerProfile` (`Pending`, `Offline`) chờ `M-02` thẩm định. |
| **M-15 $\rightarrow$ WebApi Security** | `AccountGovernanceService` $\leftrightarrow$ `AccountStatusGuardMiddleware` | Khi `M-15` khóa/vô hiệu hóa tài khoản hoặc đổi quyền Staff, `IAuthStateCacheInvalidator.InvalidateUserAuthState(userId)` xóa cache để middleware bảo mật chặn ngay các JWT còn hạn do `M-01` cấp. |

### 6.2. Tổng hợp Quy tắc Nghiệp vụ (`BR-*`) & Mã Thông điệp (`MSG-*`)

- **Business Rules:**
  - `BR-AUTH-01`: Kiểm tra tính duy nhất của `Email` và `Username` khi đăng ký.
  - `BR-AUTH-02`: Kích hoạt tài khoản Citizen ngay (`UserStatus.Active`) khi đăng ký thường hoặc Google email đã xác minh.
  - `BR-AUTH-03`: JWT Access Token 30 phút, Refresh Token 7 ngày; kiểm tra mật khẩu BCrypt và mật khẩu hiện tại khi đổi mật khẩu.
  - `BR-AUTH-04`: Khóa tài khoản tạm thời **15 phút** (`UserStatus.Locked`) khi đăng nhập sai mật khẩu **5 lần** liên tiếp; tự động mở khóa khi hết hạn hoặc đặt lại mật khẩu.
  - `BR-AUTH-05`: Chặn tài khoản `Suspended`/`Deactivated` và phát hiện **Refresh Token Replay Attack** (thu hồi toàn bộ chuỗi `RefreshTokens` của user nếu token đã bị revoke được dùng lại).
  - `BR-AUTH-06`: Token đặt lại mật khẩu hiệu lực **15 phút**, dùng 1 lần (`UsedAt`), phản hồi đồng nhất chống enumeration; đặt lại mật khẩu sẽ thu hồi mọi `RefreshTokens` đang hoạt động.
  - `BR-AUTH-07`: Xác thực Google OAuth 2.0 ID Token & Access Token (`tokeninfo` + `userinfo`).
  - `BR-AUTH-09`: Giới hạn tần suất gửi yêu cầu quên mật khẩu tối đa **1 lần / 1 phút** trên mỗi tài khoản.
  - `BR-MTH-01` / `BR-MTH-03`: Khởi tạo `RecyclerProfile` ở trạng thái `PendingVerification` / `Pending` khi đăng ký qua `/register-recycler`.
  - `BR-NTF-06`: Gửi email fault-tolerant qua Gmail SMTP (không ném lỗi ra ngoài) kèm log `ResetToken` ra Terminal.
- **Message Codes:** `MSG-AUTH-01`, `MSG-AUTH-03`, `MSG-AUTH-04`, `MSG-AUTH-05`, `MSG-AUTH-06`, `MSG-AUTH-08`, `MSG-AUTH-09`, `MSG-AUTH-10`, `MSG-MTH-03`, `MSG-NTF-01`, `MSG-GEN-01`.
