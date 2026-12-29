using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using Ecolink.Application.Dtos;
using Ecolink.Application.Interfaces;
using Ecolink.Domain.Constants;
using Ecolink.Domain.Entities;
using Ecolink.Domain.Enums;
using Ecolink.Domain.Exceptions;
using Ecolink.Infrastructure.Data;
using Google.Apis.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NetTopologySuite.Geometries;

namespace Ecolink.Infrastructure.Services;

/// <summary>
/// Hiện thực hóa toàn bộ 7 nghiệp vụ xác thực &amp; tài khoản phân hệ Auth (Module 1).
/// Kết nối trực tiếp PostgreSQL 16 + PostGIS 3.4 qua ApplicationDbContext.
/// </summary>
public class AuthService : IAuthService
{
    private static readonly HttpClient GoogleHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private readonly ApplicationDbContext _dbContext;
    private readonly ITokenService _tokenService;
    private readonly IEmailService _emailService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<AuthService> _logger;
    private readonly IAuthStateCacheInvalidator? _authCacheInvalidator;

    public AuthService(
        ApplicationDbContext dbContext,
        ITokenService tokenService,
        IEmailService emailService,
        IConfiguration configuration,
        ILogger<AuthService> logger,
        IAuthStateCacheInvalidator? authCacheInvalidator = null)
    {
        _dbContext = dbContext;
        _tokenService = tokenService;
        _emailService = emailService;
        _configuration = configuration;
        _logger = logger;
        _authCacheInvalidator = authCacheInvalidator;
    }

    /// <summary>
    /// 1. Đăng ký tài khoản Người dân (User)
    /// </summary>
    public async Task<AuthResponseDto> RegisterUserAsync(RegisterUserRequestDto request, CancellationToken ct = default)
    {
        if (IsDemoModeEnabled()) await EnsureDemoUsersAsync(ct);

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var normalizedUsername = request.Username.Trim().ToLowerInvariant();

        // BR-AUTH-01: Kiểm tra Email và Username duy nhất
        if (await _dbContext.Users.AnyAsync(u => u.Email.ToLower() == normalizedEmail, ct))
        {
            throw new BusinessRuleException("BR-AUTH-01", "MSG-AUTH-01", "Email này đã được sử dụng. Vui lòng chọn email khác.");
        }

        if (await _dbContext.Users.AnyAsync(u => u.Username.ToLower() == normalizedUsername, ct))
        {
            throw new BusinessRuleException("BR-AUTH-01", "MSG-AUTH-01", "Tên đăng nhập này đã tồn tại. Vui lòng chọn tên khác.");
        }

        var passwordHash = BCrypt.Net.BCrypt.HashPassword(request.Password);

        var user = new User
        {
            Id = Guid.NewGuid(),
            Username = request.Username.Trim(),
            Email = normalizedEmail,
            PasswordHash = passwordHash,
            FullName = request.FullName.Trim(),
            PhoneNumber = request.PhoneNumber?.Trim(),
            Role = UserRole.User,
            Status = UserStatus.Active, // BR-AUTH-02: Chờ xác thực email trước khi đăng nhập
            IsGoogleAuth = false,
            IsEmailVerified = false,
            EcoProfile = new UserEcoProfile
            {
                CurrentGreenPoints = 0,
                TotalLifetimePoints = 0,
                TreeLevel = 1,
                TreeExperience = 0,
                TotalRecycledKg = 0m,
                TotalWasteScanned = 0
            }
        };

        _dbContext.Users.Add(user);
        await _dbContext.SaveChangesAsync(ct);

        await IssueAndSendEmailVerificationAsync(user, ct);

        _logger.LogInformation("Người dùng (User) mới đăng ký thành công (chờ xác thực email): {Username} ({Email})", user.Username, user.Email);

        var userDto = MapToUserInfoDto(user);
        return new AuthResponseDto
        {
            Success = true,
            AccessToken = string.Empty,
            RefreshToken = string.Empty,
            User = userDto,
            Message = "Tạo tài khoản thành công! Vui lòng kiểm tra email để xác thực tài khoản trước khi đăng nhập."
        };
    }

    /// <summary>
    /// 2. Đăng ký tài khoản Đối tác thu gom (Recycler) kèm tọa độ GPS PostGIS
    /// </summary>
    public async Task<AuthResponseDto> RegisterRecyclerAsync(RegisterRecyclerRequestDto request, CancellationToken ct = default)
    {
        if (IsDemoModeEnabled()) await EnsureDemoUsersAsync(ct);

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var normalizedUsername = request.Username.Trim().ToLowerInvariant();

        // BR-AUTH-01: Kiểm tra tính duy nhất
        if (await _dbContext.Users.AnyAsync(u => u.Email.ToLower() == normalizedEmail, ct))
        {
            throw new BusinessRuleException("BR-AUTH-01", "MSG-AUTH-01", "Email này đã được sử dụng.");
        }

        if (await _dbContext.Users.AnyAsync(u => u.Username.ToLower() == normalizedUsername, ct))
        {
            throw new BusinessRuleException("BR-AUTH-01", "MSG-AUTH-01", "Tên đăng nhập này đã tồn tại.");
        }

        var point = new Point(request.Longitude, request.Latitude) { SRID = 4326 };
        var passwordHash = BCrypt.Net.BCrypt.HashPassword(request.Password);

        var user = new User
        {
            Id = Guid.NewGuid(),
            Username = request.Username.Trim(),
            Email = normalizedEmail,
            PasswordHash = passwordHash,
            FullName = request.FullName.Trim(),
            PhoneNumber = request.PhoneNumber?.Trim(),
            Role = UserRole.Recycler,
            Status = UserStatus.PendingVerification, // Chờ duyệt hồ sơ theo BR-MTH-01
            IsGoogleAuth = false,
            IsEmailVerified = false
        };

        var recyclerType = RecyclerKybPhotoHelper.ParseRecyclerType(request.RecyclerType);
        var isIndividual = recyclerType == RecyclerType.Individual;
        var (primaryPhoto, photosJson) = isIndividual
            ? (null, null)
            : RecyclerKybPhotoHelper.NormalizeFacilityPhotos(request.BusinessPhotoUrls, request.BusinessPhotoUrl);

        var recyclerProfile = new RecyclerProfile
        {
            UserId = user.Id,
            User = user,
            RecyclerType = recyclerType,
            FacilityName = request.FacilityName.Trim(),
            RepresentativeName = request.RepresentativeName.Trim(),
            BusinessAddress = request.BusinessAddress.Trim(),
            Latitude = (decimal)request.Latitude,
            Longitude = (decimal)request.Longitude,
            Location = point,
            OperatingHours = request.OperatingHours ?? "08:00 - 18:00",
            ContactPhone = request.ContactPhone ?? request.PhoneNumber ?? string.Empty,
            Description = request.Description,
            LegalPermitUrl = isIndividual || string.IsNullOrWhiteSpace(request.LegalPermitUrl) ? null : request.LegalPermitUrl.Trim(),
            BusinessPhotoUrl = primaryPhoto,
            BusinessPhotoUrlsJson = photosJson,
            IdentityCardFrontUrl = isIndividual && !string.IsNullOrWhiteSpace(request.IdentityCardFrontUrl) ? request.IdentityCardFrontUrl.Trim() : null,
            IdentityCardBackUrl = isIndividual && !string.IsNullOrWhiteSpace(request.IdentityCardBackUrl) ? request.IdentityCardBackUrl.Trim() : null,
            VerificationStatus = VerificationStatus.Pending,
            ActiveStatus = RecyclerActiveStatus.Offline
        };

        _dbContext.Users.Add(user);
        _dbContext.RecyclerProfiles.Add(recyclerProfile);
        await _dbContext.SaveChangesAsync(ct);

        await IssueAndSendEmailVerificationAsync(user, ct);

        _logger.LogInformation("Đối tác Recycler mới đăng ký hồ sơ (chờ xác thực email & duyệt KYB): {Facility} (User: {Username})", recyclerProfile.FacilityName, user.Username);

        return new AuthResponseDto
        {
            Success = true,
            AccessToken = string.Empty,
            RefreshToken = string.Empty,
            User = MapToUserInfoDto(user),
            Message = "Đăng ký hồ sơ thành công! Vui lòng xác thực email để theo dõi tiến trình duyệt hồ sơ."
        };
    }

    /// <summary>
    /// 3. Đăng nhập hệ thống (kèm kiểm tra Brute-force lockout sau 5 lần sai - BR-AUTH-04)
    /// </summary>
    public Task<AuthResponseDto> LoginAsync(LoginRequestDto request, CancellationToken ct = default) =>
        LoginAsync(request, null, ct);

    public async Task<AuthResponseDto> LoginAsync(LoginRequestDto request, string? clientIp, CancellationToken ct = default)
    {
        if (IsDemoModeEnabled()) await EnsureDemoUsersAsync(ct);

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();

        var user = await _dbContext.Users
            .Include(u => u.EcoProfile)
            .FirstOrDefaultAsync(u => u.Email.ToLower() == normalizedEmail, ct);

        if (user == null)
        {
            throw new BusinessRuleException("BR-AUTH-03", "MSG-AUTH-01", "Email hoặc mật khẩu không chính xác.");
        }

        // BR-AUTH-05: Chặn tài khoản đang bị đình chỉ hoạt động (Suspended) hoặc đã vô hiệu hóa mềm (Deactivated)
        if (user.Status is UserStatus.Suspended or UserStatus.Deactivated)
        {
            throw new BusinessRuleException("BR-AUTH-05", "MSG-AUTH-04",
                "Tài khoản của bạn đã bị tạm đình chỉ hoặc ngừng kích hoạt do vi phạm quy chuẩn nền tảng. Vui lòng liên hệ bộ phận hỗ trợ.");
        }

        // BR-AUTH-04: Kiểm tra trạng thái khóa tạm thời (Lockout)
        if (user.Status == UserStatus.Locked && user.LockoutUntil.HasValue)
        {
            if (user.LockoutUntil.Value > DateTime.UtcNow)
            {
                var remainingMinutes = Math.Ceiling((user.LockoutUntil.Value - DateTime.UtcNow).TotalMinutes);
                throw new BusinessRuleException("BR-AUTH-04", "MSG-AUTH-03",
                    $"Tài khoản tạm thời bị khóa do nhập sai mật khẩu quá 5 lần. Vui lòng thử lại sau {remainingMinutes} phút.");
            }

            // Hết thời gian khóa, tự động mở lại
            user.Status = UserStatus.Active;
            user.FailedLoginAttempts = 0;
            user.LockoutUntil = null;
        }

        if (user.IsGoogleAuth && string.IsNullOrEmpty(user.PasswordHash))
        {
            throw new BusinessRuleException("BR-AUTH-03", "MSG-AUTH-01",
                "Tài khoản này được liên kết qua Google và chưa thiết lập mật khẩu riêng. Vui lòng chọn 'Tiếp tục với Google' hoặc đặt mật khẩu mới qua 'Quên mật khẩu'.");
        }

        // Kiểm tra mật khẩu (hỗ trợ BCrypt hoặc đăng nhập mật khẩu trống nếu là tài khoản Google)
        bool isPasswordValid = false;
        if (!string.IsNullOrEmpty(user.PasswordHash))
        {
            isPasswordValid = BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash);
        }

        if (!isPasswordValid)
        {
            user.FailedLoginAttempts++;
            if (user.FailedLoginAttempts >= 5)
            {
                user.Status = UserStatus.Locked;
                user.LockoutUntil = DateTime.UtcNow.AddMinutes(15);
                await _dbContext.SaveChangesAsync(ct);

                _logger.LogWarning("Tài khoản {Username} bị khóa 15 phút do nhập sai 5 lần từ IP {IP}", user.Username, clientIp);
                throw new BusinessRuleException("BR-AUTH-04", "MSG-AUTH-03",
                    "Tài khoản tạm thời bị khóa 15 phút do nhập sai mật khẩu 5 lần liên tiếp.");
            }

            await _dbContext.SaveChangesAsync(ct);
            throw new BusinessRuleException("BR-AUTH-03", "MSG-AUTH-01", "Email hoặc mật khẩu không chính xác.");
        }

        // BR-AUTH-10: Chặn đăng nhập nếu email chưa được xác thực
        if (!user.IsEmailVerified)
        {
            throw new BusinessRuleException("BR-AUTH-10", "MSG-AUTH-VERIFY-REQUIRED",
                "Email của bạn chưa được xác thực. Vui lòng kiểm tra hộp thư hoặc yêu cầu gửi lại liên kết xác thực.");
        }

        // Đăng nhập thành công -> Reset số lần sai
        user.FailedLoginAttempts = 0;
        user.LockoutUntil = null;
        await _dbContext.SaveChangesAsync(ct);

        _logger.LogInformation("Người dùng {Username} đăng nhập thành công từ IP {IP}", user.Username, clientIp);

        return await GenerateAuthResponseAsync(user, clientIp: clientIp, ct: ct);
    }

    /// <summary>
    /// 4. Đăng nhập / Đăng ký nhanh bằng Google OAuth (BR-AUTH-02, BR-AUTH-07)
    /// </summary>
    public async Task<AuthResponseDto> AuthenticateGoogleAsync(string idToken, CancellationToken ct = default)
    {
        if (IsDemoModeEnabled()) await EnsureDemoUsersAsync(ct);

        GoogleJsonWebSignature.Payload payload;
        try
        {
            if (idToken.StartsWith("mock-", StringComparison.OrdinalIgnoreCase))
            {
                var email = idToken.Contains("@") ? idToken.Replace("mock-", "") : "googleuser@gmail.com";
                payload = new GoogleJsonWebSignature.Payload
                {
                    Email = email,
                    Name = "Người dùng Google EcoLink",
                    EmailVerified = true,
                    Picture = "https://lh3.googleusercontent.com/a/default-avatar"
                };
            }
            else
            {
                var clientId = _configuration["GoogleAuth:ClientId"];
                var hasRealClientId = !string.IsNullOrWhiteSpace(clientId)
                                      && !clientId.Contains("mock", StringComparison.OrdinalIgnoreCase)
                                      && !clientId.StartsWith('{');

                // Hỗ trợ cả 2 chuẩn từ Google Identity Services:
                // (1) JWT ID Token (3 đoạn phân tách bởi dấu chấm)
                // (2) OAuth 2.0 Access Token (trả về từ cửa sổ Google Account Chooser - prompt: select_account)
                if (idToken.Count(c => c == '.') == 2)
                {
                    var settings = new GoogleJsonWebSignature.ValidationSettings
                    {
                        Audience = hasRealClientId ? new[] { clientId! } : null
                    };
                    payload = await GoogleJsonWebSignature.ValidateAsync(idToken, settings);
                }
                else
                {
                    payload = await ValidateGoogleOAuthAccessTokenAsync(idToken, hasRealClientId ? clientId : null, ct);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Xác thực Google ID Token thất bại");
            throw new BusinessRuleException("BR-AUTH-07", "MSG-AUTH-01", "Token Google không hợp lệ hoặc đã hết hạn.");
        }

        var normalizedEmail = payload.Email.Trim().ToLowerInvariant();
        var user = await _dbContext.Users
            .Include(u => u.EcoProfile)
            .FirstOrDefaultAsync(u => u.Email.ToLower() == normalizedEmail, ct);

        if (user == null)
        {
            var username = normalizedEmail.Split('@')[0] + "_" + Guid.NewGuid().ToString("N")[..4];
            user = new User
            {
                Id = Guid.NewGuid(),
                Username = username,
                Email = normalizedEmail,
                FullName = payload.Name ?? "Người dùng Google",
                AvatarUrl = payload.Picture,
                IsGoogleAuth = true,
                IsEmailVerified = payload.EmailVerified,
                EmailVerifiedAt = payload.EmailVerified ? DateTime.UtcNow : null,
                Role = UserRole.User,
                Status = payload.EmailVerified ? UserStatus.Active : UserStatus.PendingVerification,
                EcoProfile = new UserEcoProfile
                {
                    CurrentGreenPoints = 0,
                    TotalLifetimePoints = 0,
                    TreeLevel = 1,
                    TreeExperience = 0,
                    TotalRecycledKg = 0m,
                    TotalWasteScanned = 0
                }
            };
            _dbContext.Users.Add(user);
        }
        else
        {
            if (user.Status is UserStatus.Suspended or UserStatus.Deactivated)
            {
                throw new BusinessRuleException("BR-AUTH-05", "MSG-AUTH-04",
                    "Tài khoản của bạn đã bị tạm đình chỉ hoặc ngừng kích hoạt do vi phạm quy chuẩn nền tảng.");
            }

            if (user.Status == UserStatus.Locked && user.LockoutUntil.HasValue)
            {
                if (user.LockoutUntil.Value > DateTime.UtcNow)
                {
                    var remainingMinutes = Math.Ceiling((user.LockoutUntil.Value - DateTime.UtcNow).TotalMinutes);
                    throw new BusinessRuleException("BR-AUTH-04", "MSG-AUTH-03",
                        $"Tài khoản tạm thời bị khóa do nhập sai mật khẩu quá 5 lần. Vui lòng thử lại sau {remainingMinutes} phút.");
                }

                user.Status = UserStatus.Active;
                user.FailedLoginAttempts = 0;
                user.LockoutUntil = null;
            }

            user.IsGoogleAuth = true;
            if (payload.EmailVerified && !user.IsEmailVerified)
            {
                user.IsEmailVerified = true;
                user.EmailVerifiedAt = DateTime.UtcNow;
            }
            if (!string.IsNullOrEmpty(payload.Picture) && string.IsNullOrEmpty(user.AvatarUrl))
            {
                user.AvatarUrl = payload.Picture;
            }
        }

        await _dbContext.SaveChangesAsync(ct);
        return await GenerateAuthResponseAsync(user, "MSG-AUTH-09", ct: ct);
    }

    /// <summary>
    /// 5. Làm mới Access Token (Token Rotation &amp; Replay Attack Detection)
    /// </summary>
    public async Task<AuthResponseDto> RefreshTokenAsync(string refreshToken, string? clientIp = null, CancellationToken ct = default)
    {
        var tokenHash = _tokenService.HashToken(refreshToken);

        var existingToken = await _dbContext.RefreshTokens
            .Include(r => r.User)
            .ThenInclude(u => u.EcoProfile)
            .FirstOrDefaultAsync(r => r.TokenHash == tokenHash, ct);

        if (existingToken == null)
        {
            throw new BusinessRuleException("BR-AUTH-05", "MSG-NTF-01", "Phiên làm việc không tồn tại hoặc đã hết hạn. Vui lòng đăng nhập lại.");
        }

        if (existingToken.IsRevoked)
        {
            _logger.LogWarning("Phát hiện Token Replay Attack! Thu hồi toàn bộ RefreshToken của UserId {UserId}", existingToken.UserId);
            var allUserTokens = await _dbContext.RefreshTokens
                .Where(r => r.UserId == existingToken.UserId && !r.IsRevoked)
                .ToListAsync(ct);

            foreach (var t in allUserTokens)
            {
                t.IsRevoked = true;
            }

            await _dbContext.SaveChangesAsync(ct);
            throw new BusinessRuleException("BR-AUTH-05", "MSG-AUTH-10", "Phát hiện phiên làm việc bất thường (tái sử dụng token đã hủy). Vui lòng đăng nhập lại.");
        }

        if (existingToken.ExpiresAt <= DateTime.UtcNow)
        {
            existingToken.IsRevoked = true;
            await _dbContext.SaveChangesAsync(ct);
            throw new BusinessRuleException("BR-AUTH-05", "MSG-NTF-01", "Phiên làm việc đã hết hạn. Vui lòng đăng nhập lại.");
        }

        if (existingToken.User.Status is UserStatus.Suspended or UserStatus.Deactivated)
        {
            existingToken.IsRevoked = true;
            await _dbContext.SaveChangesAsync(ct);
            throw new BusinessRuleException("BR-AUTH-05", "MSG-AUTH-04", "Tài khoản của bạn đã bị đình chỉ hoặc vô hiệu hóa. Phiên làm việc đã bị thu hồi.");
        }

        var (newRawToken, newTokenHash) = _tokenService.GenerateRefreshToken();
        existingToken.IsRevoked = true;
        existingToken.ReplacedByTokenHash = newTokenHash;

        var newRefreshToken = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = existingToken.UserId,
            TokenHash = newTokenHash,
            ExpiresAt = _tokenService.GetRefreshTokenExpiration(),
            IsRevoked = false,
            CreatedByIp = clientIp,
            CreatedAt = DateTime.UtcNow
        };

        _dbContext.RefreshTokens.Add(newRefreshToken);
        await _dbContext.SaveChangesAsync(ct);

        var newAccessToken = _tokenService.GenerateAccessToken(existingToken.User);
        var userDto = MapToUserInfoDto(existingToken.User);
        await PopulateUserEntitlementsAsync(userDto, ct);

        return new AuthResponseDto
        {
            Success = true,
            AccessToken = newAccessToken,
            RefreshToken = newRawToken,
            TokenType = "Bearer",
            ExpiresAt = _tokenService.GetAccessTokenExpiration(),
            User = userDto,
            Message = "Làm mới phiên làm việc thành công."
        };
    }

    /// <summary>
    /// 6. Yêu cầu gửi email đặt lại mật khẩu (Rate limit 1 mail / 1 phút theo BR-AUTH-09)
    /// </summary>
    public async Task ForgotPasswordAsync(string email, string? clientIp = null, CancellationToken ct = default)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == normalizedEmail, ct);

        if (user == null)
        {
            _logger.LogInformation("Yêu cầu quên mật khẩu cho email không tồn tại: {Email}", normalizedEmail);
            return;
        }

        var recentToken = await _dbContext.PasswordResetTokens
            .Where(t => t.UserId == user.Id && t.CreatedAt >= DateTime.UtcNow.AddMinutes(-1))
            .OrderByDescending(t => t.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (recentToken != null)
        {
            _logger.LogWarning("Email {Email} bị rate limit yêu cầu quên mật khẩu trong 1 phút", normalizedEmail);
            return;
        }

        var rawToken = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")[..8];
        var tokenHash = _tokenService.HashToken(rawToken);

        var resetTokenRecord = new PasswordResetToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = tokenHash,
            ExpiresAt = DateTime.UtcNow.AddMinutes(15),
            CreatedAt = DateTime.UtcNow
        };

        _dbContext.PasswordResetTokens.Add(resetTokenRecord);
        await _dbContext.SaveChangesAsync(ct);

        await _emailService.SendPasswordResetEmailAsync(user.Email, user.FullName, rawToken, ct);
    }

    /// <summary>
    /// 7. Đặt lại mật khẩu mới bằng Token bảo mật (BR-AUTH-06)
    /// </summary>
    public async Task ResetPasswordAsync(ResetPasswordRequestDto request, CancellationToken ct = default)
    {
        if (request.NewPassword.Length < 6)
        {
            throw new BusinessRuleException("BR-AUTH-06", "MSG-AUTH-01", "Mật khẩu mới tối thiểu phải có 6 ký tự.");
        }

        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == normalizedEmail, ct);

        if (user == null)
        {
            throw new BusinessRuleException("BR-AUTH-06", "MSG-AUTH-06", "Liên kết hoặc mã xác nhận không hợp lệ hoặc đã hết hạn.");
        }

        var tokenHash = _tokenService.HashToken(request.Token.Trim());

        var tokenRecord = await _dbContext.PasswordResetTokens
            .Where(t => t.UserId == user.Id && t.TokenHash == tokenHash && t.UsedAt == null)
            .FirstOrDefaultAsync(ct);

        if (tokenRecord == null || tokenRecord.ExpiresAt <= DateTime.UtcNow)
        {
            throw new BusinessRuleException("BR-AUTH-06", "MSG-AUTH-06", "Liên kết hoặc mã xác nhận không hợp lệ hoặc đã hết hạn.");
        }

        tokenRecord.UsedAt = DateTime.UtcNow;
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        user.FailedLoginAttempts = 0;
        user.LockoutUntil = null;
        if (user.Status == UserStatus.Locked)
        {
            user.Status = UserStatus.Active;
        }

        var activeTokens = await _dbContext.RefreshTokens
            .Where(r => r.UserId == user.Id && !r.IsRevoked)
            .ToListAsync(ct);

        foreach (var t in activeTokens)
        {
            t.IsRevoked = true;
        }

        await _dbContext.SaveChangesAsync(ct);
        _authCacheInvalidator?.InvalidateUserAuthState(user.Id);
        _logger.LogInformation("Người dùng {Username} ({Email}) đã đặt lại mật khẩu mới thành công", user.Username, user.Email);
    }

    /// <summary>
    /// 7b. Xác thực địa chỉ email tài khoản bằng token ngẫu nhiên (hiệu lực 24 giờ, dùng 1 lần)
    /// </summary>
    public async Task VerifyEmailAsync(VerifyEmailRequestDto request, CancellationToken ct = default)
    {
        var normalizedEmail = request.Email.Trim().ToLowerInvariant();
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == normalizedEmail, ct);

        if (user == null)
        {
            throw new BusinessRuleException("BR-AUTH-10", "MSG-AUTH-VERIFY-INVALID", "Liên kết hoặc mã xác thực email không hợp lệ hoặc đã hết hạn.");
        }

        if (user.IsEmailVerified)
        {
            return;
        }

        var tokenHash = _tokenService.HashToken(request.Token.Trim());
        var tokenRecord = await _dbContext.EmailVerificationTokens
            .Where(t => t.UserId == user.Id && t.TokenHash == tokenHash && t.UsedAt == null)
            .FirstOrDefaultAsync(ct);

        if (tokenRecord == null || tokenRecord.ExpiresAt <= DateTime.UtcNow)
        {
            throw new BusinessRuleException("BR-AUTH-10", "MSG-AUTH-VERIFY-INVALID", "Liên kết hoặc mã xác thực email không hợp lệ hoặc đã hết hạn.");
        }

        var now = DateTime.UtcNow;
        tokenRecord.UsedAt = now;
        user.IsEmailVerified = true;
        user.EmailVerifiedAt = now;

        // Vô hiệu hóa các token cũ khác chưa sử dụng của cùng user
        var otherUnused = await _dbContext.EmailVerificationTokens
            .Where(t => t.UserId == user.Id && t.Id != tokenRecord.Id && t.UsedAt == null)
            .ToListAsync(ct);
        foreach (var t in otherUnused)
        {
            t.UsedAt = now;
        }

        await _dbContext.SaveChangesAsync(ct);
        _authCacheInvalidator?.InvalidateUserAuthState(user.Id);
        _logger.LogInformation("Người dùng {Username} ({Email}) đã xác thực email thành công.", user.Username, user.Email);
    }

    /// <summary>
    /// 7c. Gửi lại email xác thực tài khoản (Rate limit 1 mail / phút)
    /// </summary>
    public async Task ResendVerificationEmailAsync(string email, CancellationToken ct = default)
    {
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == normalizedEmail, ct);

        if (user == null || user.IsEmailVerified)
        {
            return;
        }

        var recentToken = await _dbContext.EmailVerificationTokens
            .Where(t => t.UserId == user.Id && t.CreatedAt >= DateTime.UtcNow.AddMinutes(-1))
            .OrderByDescending(t => t.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (recentToken != null)
        {
            _logger.LogWarning("Email {Email} bị rate limit gửi lại xác thực email trong 1 phút.", normalizedEmail);
            return;
        }

        // Vô hiệu hóa các token cũ chưa dùng
        var oldTokens = await _dbContext.EmailVerificationTokens
            .Where(t => t.UserId == user.Id && t.UsedAt == null)
            .ToListAsync(ct);
        var now = DateTime.UtcNow;
        foreach (var t in oldTokens)
        {
            t.UsedAt = now;
        }

        await _dbContext.SaveChangesAsync(ct);
        await IssueAndSendEmailVerificationAsync(user, ct);
    }

    private async Task IssueAndSendEmailVerificationAsync(User user, CancellationToken ct)
    {
        var rawToken = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")[..8];
        var tokenHash = _tokenService.HashToken(rawToken);

        _dbContext.EmailVerificationTokens.Add(new EmailVerificationToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = tokenHash,
            ExpiresAt = DateTime.UtcNow.AddHours(24),
            CreatedAt = DateTime.UtcNow
        });

        await _dbContext.SaveChangesAsync(ct);
        await _emailService.SendEmailVerificationAsync(user.Email, user.FullName, rawToken, ct);
    }

    /// <summary>
    /// 8. Cập nhật thông tin hồ sơ cá nhân của người dùng đang đăng nhập (SU-01)
    /// </summary>
    public async Task<UserInfoDto> UpdateProfileAsync(Guid userId, UpdateUserProfileRequestDto request, CancellationToken ct = default)
    {
        var user = await _dbContext.Users
            .Include(u => u.EcoProfile)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user == null)
        {
            throw new BusinessRuleException("BR-AUTH-05", "MSG-NTF-01", "Không tìm thấy tài khoản người dùng.");
        }

        user.FullName = request.FullName.Trim();
        if (request.PhoneNumber != null)
        {
            var normalizedPhone = request.PhoneNumber.Trim();
            user.PhoneNumber = string.IsNullOrEmpty(normalizedPhone) ? null : normalizedPhone;
        }

        if (!string.IsNullOrWhiteSpace(request.AvatarUrl))
        {
            user.AvatarUrl = request.AvatarUrl.Trim();
        }

        await _dbContext.SaveChangesAsync(ct);
        _logger.LogInformation("Người dùng {Username} ({UserId}) đã cập nhật hồ sơ cá nhân", user.Username, user.Id);

        var userDto = MapToUserInfoDto(user);
        await PopulateUserEntitlementsAsync(userDto, ct);
        return userDto;
    }

    /// <summary>
    /// 9. Đổi mật khẩu tài khoản đang đăng nhập và thu hồi các phiên thiết bị khác (SU-02)
    /// </summary>
    public async Task ChangePasswordAsync(Guid userId, ChangePasswordRequestDto request, string? currentRefreshToken = null, CancellationToken ct = default)
    {
        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user == null)
        {
            throw new BusinessRuleException("BR-AUTH-05", "MSG-NTF-01", "Không tìm thấy tài khoản người dùng.");
        }

        if (string.IsNullOrEmpty(user.PasswordHash) || !BCrypt.Net.BCrypt.Verify(request.CurrentPassword, user.PasswordHash))
        {
            throw new BusinessRuleException("BR-AUTH-03", "MSG-AUTH-01", "Mật khẩu hiện tại không chính xác.");
        }

        if (request.NewPassword.Length < 6)
        {
            throw new BusinessRuleException("BR-AUTH-06", "MSG-AUTH-01", "Mật khẩu mới tối thiểu phải có 6 ký tự.");
        }

        if (request.NewPassword == request.CurrentPassword)
        {
            throw new BusinessRuleException("BR-AUTH-06", "MSG-AUTH-01", "Mật khẩu mới phải khác mật khẩu hiện tại.");
        }

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        user.FailedLoginAttempts = 0;
        user.LockoutUntil = null;

        var currentHash = !string.IsNullOrWhiteSpace(currentRefreshToken)
            ? _tokenService.HashToken(currentRefreshToken)
            : null;

        var otherActiveTokens = await _dbContext.RefreshTokens
            .Where(r => r.UserId == user.Id && !r.IsRevoked && (currentHash == null || r.TokenHash != currentHash))
            .ToListAsync(ct);

        foreach (var token in otherActiveTokens)
        {
            token.IsRevoked = true;
        }

        await _dbContext.SaveChangesAsync(ct);
        _logger.LogInformation("Người dùng {Username} đã đổi mật khẩu và thu hồi {Count} phiên thiết bị khác", user.Username, otherActiveTokens.Count);
    }

    /// <summary>
    /// 10. Đăng xuất và thu hồi Refresh Token hiện tại
    /// </summary>
    public async Task LogoutAsync(string? refreshToken, Guid? userId = null, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(refreshToken))
        {
            var tokenHash = _tokenService.HashToken(refreshToken.Trim());
            var record = await _dbContext.RefreshTokens
                .FirstOrDefaultAsync(r => r.TokenHash == tokenHash && !r.IsRevoked, ct);

            if (record != null)
            {
                record.IsRevoked = true;
                await _dbContext.SaveChangesAsync(ct);
                return;
            }
        }

        if (userId.HasValue)
        {
            var latestToken = await _dbContext.RefreshTokens
                .Where(r => r.UserId == userId.Value && !r.IsRevoked)
                .OrderByDescending(r => r.CreatedAt)
                .FirstOrDefaultAsync(ct);

            if (latestToken != null)
            {
                latestToken.IsRevoked = true;
                await _dbContext.SaveChangesAsync(ct);
            }
        }
    }

    // ================= HELPER & BACKWARD COMPATIBILITY METHODS =================

    public Task<AuthResponseDto> RegisterAsync(RegisterRequestDto request, CancellationToken cancellationToken = default)
    {
        return RegisterUserAsync(request, cancellationToken);
    }

    public async Task<UserInfoDto?> GetUserByIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        if (IsDemoModeEnabled()) await EnsureDemoUsersAsync(cancellationToken);
        var user = await _dbContext.Users
            .Include(u => u.EcoProfile)
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user == null) return null;

        var userDto = MapToUserInfoDto(user);
        await PopulateUserEntitlementsAsync(userDto, cancellationToken);
        return userDto;
    }

    public async Task<UserInfoDto?> GetUserByTokenAsync(string token, CancellationToken cancellationToken = default)
    {
        if (IsDemoModeEnabled()) await EnsureDemoUsersAsync(cancellationToken);

        string cleanToken = token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? token[7..].Trim()
            : token.Trim();

        try
        {
            var principal = _tokenService.GetPrincipalFromExpiredToken(cleanToken);
            var expClaim = principal?.FindFirst("exp")?.Value;
            if (long.TryParse(expClaim, out var expUnix))
            {
                var expiresAtUtc = DateTimeOffset.FromUnixTimeSeconds(expUnix).UtcDateTime;
                if (expiresAtUtc <= DateTime.UtcNow)
                {
                    return null;
                }
            }

            var userIdStr = principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value
                            ?? principal?.FindFirst("sub")?.Value;

            if (Guid.TryParse(userIdStr, out var userId))
            {
                var userDto = await GetUserByIdAsync(userId, cancellationToken);
                if (userDto != null && (string.Equals(userDto.Status, UserStatus.Suspended.ToString(), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(userDto.Status, UserStatus.Deactivated.ToString(), StringComparison.OrdinalIgnoreCase)))
                {
                    throw new ForbiddenAccessException(
                        "Tài khoản của bạn đã bị tạm đình chỉ hoặc ngừng kích hoạt.",
                        "BR-AUTH-05",
                        "MSG-AUTH-04");
                }
                return userDto;
            }
        }
        catch (ForbiddenAccessException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không thể giải mã Claims từ Token");
        }

        return null;
    }

    public async Task<IEnumerable<UserInfoDto>> GetAllDemoUsersAsync(CancellationToken cancellationToken = default)
    {
        if (IsDemoModeEnabled()) await EnsureDemoUsersAsync(cancellationToken);
        var users = await _dbContext.Users
            .Include(u => u.EcoProfile)
            .Take(10)
            .ToListAsync(cancellationToken);

        return users.Select(MapToUserInfoDto);
    }

    private async Task<AuthResponseDto> GenerateAuthResponseAsync(
        User user,
        string messageCode = "MSG-GEN-01",
        CancellationToken ct = default,
        string? clientIp = null)
    {
        var accessToken = _tokenService.GenerateAccessToken(user);
        var (rawRefreshToken, refreshTokenHash) = _tokenService.GenerateRefreshToken();

        var refreshTokenRecord = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = refreshTokenHash,
            ExpiresAt = _tokenService.GetRefreshTokenExpiration(),
            IsRevoked = false,
            CreatedByIp = clientIp,
            CreatedAt = DateTime.UtcNow
        };

        _dbContext.RefreshTokens.Add(refreshTokenRecord);
        await _dbContext.SaveChangesAsync(ct);

        var userDto = MapToUserInfoDto(user);
        await PopulateUserEntitlementsAsync(userDto, ct);

        return new AuthResponseDto
        {
            Success = true,
            AccessToken = accessToken,
            RefreshToken = rawRefreshToken,
            TokenType = "Bearer",
            ExpiresAt = _tokenService.GetAccessTokenExpiration(),
            User = userDto,
            Message = messageCode == "MSG-MTH-03"
                ? "Hồ sơ cơ sở của bạn đang được xem xét và sẽ xuất hiện sau khi duyệt."
                : "Thao tác xác thực thành công."
        };
    }

    private async Task PopulateUserEntitlementsAsync(UserInfoDto dto, CancellationToken ct)
    {
        var utcNow = DateTime.UtcNow;
        var activeSubs = await _dbContext.UserSubscriptions
            .AsNoTracking()
            .Where(s => s.UserId == dto.Id
                        && s.Status == SubscriptionStatus.Active
                        && s.StartsAt <= utcNow
                        && s.ExpiresAt > utcNow)
            .ToListAsync(ct);

        var summary = ServicePackageHelpers.AggregateEntitlements(activeSubs);
        dto.CurrentTier = summary.CurrentTier;
        dto.IsAdFree = summary.IsAdFree;
        dto.HasVerifiedBadge = summary.HasVerifiedBlueBadge;
        dto.IsFeaturedMapMarker = summary.IsFeaturedMapMarker;

        if (string.Equals(dto.Role, UserRole.Admin.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            dto.Permissions = StaffPermissions.AllCodes.ToList();
            return;
        }

        if (string.Equals(dto.Role, UserRole.Staff.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            var staffSnapshot = await _dbContext.StaffProfiles
                .AsNoTracking()
                .Where(s => s.UserId == dto.Id)
                .Select(s => new
                {
                    s.Status,
                    Permissions = s.Permissions.Select(p => p.PermissionCode).ToList()
                })
                .FirstOrDefaultAsync(ct);

            if (staffSnapshot != null &&
                string.Equals(staffSnapshot.Status, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            {
                dto.Permissions = staffSnapshot.Permissions
                    .Select(StaffPermissions.Normalize)
                    .Where(StaffPermissions.IsValid)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                return;
            }
        }

        dto.Permissions = new List<string>();
    }

    private static UserInfoDto MapToUserInfoDto(User user)
    {
        return new UserInfoDto
        {
            Id = user.Id,
            Username = user.Username,
            Email = user.Email,
            FullName = user.FullName,
            PhoneNumber = user.PhoneNumber,
            AvatarUrl = user.AvatarUrl,
            Role = user.Role.ToString(),
            Status = user.Status.ToString(),
            IsGoogleAuth = user.IsGoogleAuth,
            IsEmailVerified = user.IsEmailVerified,
            CurrentGreenPoints = user.EcoProfile?.CurrentGreenPoints ?? 0,
            TreeLevel = user.EcoProfile?.TreeLevel ?? 1,
            TotalRecycledKg = user.EcoProfile?.TotalRecycledKg ?? 0m
        };
    }

    /// <summary>
    /// Xác thực OAuth 2.0 Access Token trả về từ cửa sổ Google Account Chooser (prompt: select_account)
    /// trực tiếp với máy chủ Google OAuth2 (tokeninfo + userinfo).
    /// </summary>
    private static async Task<GoogleJsonWebSignature.Payload> ValidateGoogleOAuthAccessTokenAsync(
        string accessToken,
        string? expectedClientId,
        CancellationToken ct)
    {
        var tokenInfoUrl = $"https://oauth2.googleapis.com/tokeninfo?access_token={Uri.EscapeDataString(accessToken)}";
        using var tokenInfoRes = await GoogleHttpClient.GetAsync(tokenInfoUrl, ct);
        if (!tokenInfoRes.IsSuccessStatusCode)
        {
            throw new InvalidOperationException("Google OAuth2 Access Token không hợp lệ hoặc đã hết hạn.");
        }

        await using var tokenInfoStream = await tokenInfoRes.Content.ReadAsStreamAsync(ct);
        using var tokenInfoDoc = await JsonDocument.ParseAsync(tokenInfoStream, cancellationToken: ct);
        var tokenRoot = tokenInfoDoc.RootElement;

        if (!string.IsNullOrWhiteSpace(expectedClientId))
        {
            var aud = tokenRoot.TryGetProperty("aud", out var audProp) ? audProp.GetString() : null;
            var azp = tokenRoot.TryGetProperty("azp", out var azpProp) ? azpProp.GetString() : null;
            if (!string.Equals(aud, expectedClientId, StringComparison.Ordinal) &&
                !string.Equals(azp, expectedClientId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Google OAuth2 Token không thuộc Client ID của EcoLink.");
            }
        }

        using var userReq = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/oauth2/v3/userinfo");
        userReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var userRes = await GoogleHttpClient.SendAsync(userReq, ct);
        if (!userRes.IsSuccessStatusCode)
        {
            throw new InvalidOperationException("Không thể truy xuất hồ sơ tài khoản từ Google UserInfo.");
        }

        await using var userStream = await userRes.Content.ReadAsStreamAsync(ct);
        using var userDoc = await JsonDocument.ParseAsync(userStream, cancellationToken: ct);
        var root = userDoc.RootElement;

        var email = root.TryGetProperty("email", out var emailProp) ? emailProp.GetString() : null;
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new InvalidOperationException("Tài khoản Google không cung cấp địa chỉ email hợp lệ.");
        }

        var name = root.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
        var picture = root.TryGetProperty("picture", out var picProp) ? picProp.GetString() : null;
        var emailVerified = !root.TryGetProperty("email_verified", out var verProp) ||
                            (verProp.ValueKind == JsonValueKind.True) ||
                            (verProp.ValueKind == JsonValueKind.String &&
                             string.Equals(verProp.GetString(), "true", StringComparison.OrdinalIgnoreCase));

        return new GoogleJsonWebSignature.Payload
        {
            Email = email,
            Name = name ?? email.Split('@')[0],
            Picture = picture,
            EmailVerified = emailVerified
        };
    }

    private bool IsDemoModeEnabled()
    {
        if (bool.TryParse(_configuration["DemoMode:Enabled"], out var explicitFlag))
        {
            return explicitFlag;
        }

        var envName = _configuration["ASPNETCORE_ENVIRONMENT"]
                      ?? _configuration["DOTNET_ENVIRONMENT"]
                      ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");

        return !string.Equals(envName, "Production", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(envName, "Staging", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Đảm bảo luôn có các tài khoản Demo cho cả 4 vai trò (user, recycler, staff, admin),
    /// Danh mục phế liệu chuẩn và Bảng giá mẫu (BR-MTH-03) sẵn sàng trong PostgreSQL.
    /// </summary>
    internal async Task EnsureDemoUsersAsync(CancellationToken ct, bool includeExtendedAccounts = false)
    {
        var demoUserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var demoRecyclerId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var demoAdminId = Guid.Parse("33333333-3333-3333-3333-333333333333");
        var demoStaffId = Guid.Parse("88888888-8888-8888-8888-888888888888");

        var existingDemoUser = await _dbContext.Users.IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.Id == demoUserId || u.Username == "user", ct);
        var hasUser = existingDemoUser != null;
        var existingDemoRecycler = await _dbContext.Users.IgnoreQueryFilters()
            .FirstOrDefaultAsync(u => u.Id == demoRecyclerId || u.Username == "recycler" || u.Username == "collector", ct);
        var hasRecycler = existingDemoRecycler != null;
        var hasAdmin = await _dbContext.Users.IgnoreQueryFilters()
            .AnyAsync(u => u.Id == demoAdminId || u.Username == "admin", ct);
        var hasStaff = await _dbContext.Users.IgnoreQueryFilters()
            .AnyAsync(u => u.Id == demoStaffId || u.Username == "staff", ct);

        if (existingDemoUser != null && existingDemoUser.Id == demoUserId)
        {
            var needsUserNormalization =
                !string.Equals(existingDemoUser.Username, "user", StringComparison.Ordinal) ||
                !string.Equals(existingDemoUser.Email, "user@ecolink.vn", StringComparison.OrdinalIgnoreCase) ||
                existingDemoUser.Role != UserRole.User;
            if (needsUserNormalization)
            {
                var userConflict = await _dbContext.Users.IgnoreQueryFilters()
                    .AnyAsync(u => u.Id != existingDemoUser.Id && (u.Username == "user" || u.Email == "user@ecolink.vn"), ct);
                if (!userConflict)
                {
                    existingDemoUser.Username = "user";
                    existingDemoUser.Email = "user@ecolink.vn";
                    existingDemoUser.PasswordHash = BCrypt.Net.BCrypt.HashPassword("user123");
                    existingDemoUser.Role = UserRole.User;
                    await _dbContext.SaveChangesAsync(ct);
                }
            }
        }

        if (existingDemoRecycler != null)
        {
            if (existingDemoRecycler.Id == demoRecyclerId &&
                !string.Equals(existingDemoRecycler.Username, "recycler", StringComparison.OrdinalIgnoreCase))
            {
                var conflict = await _dbContext.Users.IgnoreQueryFilters()
                    .AnyAsync(u => u.Id != existingDemoRecycler.Id && (u.Username == "recycler" || u.Email == "recycler@ecolink.vn"), ct);
                if (!conflict)
                {
                    existingDemoRecycler.Username = "recycler";
                    existingDemoRecycler.Email = "recycler@ecolink.vn";
                    existingDemoRecycler.PasswordHash = BCrypt.Net.BCrypt.HashPassword("recycler123");
                    await _dbContext.SaveChangesAsync(ct);
                }
            }

            var existingProfile = await _dbContext.RecyclerProfiles
                .FirstOrDefaultAsync(r => r.UserId == existingDemoRecycler.Id, ct);
            if (existingProfile != null && existingProfile.BusinessAddress.Contains("Bình Thạnh", StringComparison.OrdinalIgnoreCase))
            {
                existingProfile.FacilityName = "Vựa phế liệu EcoGreen Hòa Lạc";
                existingProfile.BusinessAddress = "Số 18 Đại lộ Thăng Long, Khu CNC Hòa Lạc, Xã Hòa Lạc, Thành phố Hà Nội";
                existingProfile.Latitude = 21.0138m;
                existingProfile.Longitude = 105.5256m;
                existingProfile.Location = new Point(105.5256, 21.0138) { SRID = 4326 };
                await _dbContext.SaveChangesAsync(ct);
            }
        }

        if (!hasUser || !hasRecycler || !hasAdmin || !hasStaff)
        {
            if (!hasUser)
            {
                _dbContext.Users.Add(new User
                {
                    Id = demoUserId,
                    Username = "user",
                    Email = "user@ecolink.vn",
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("user123"),
                    FullName = "Nguyễn Hoàng Nam",
                    PhoneNumber = "0963218452",
                    Role = UserRole.User,
                    Status = UserStatus.Active,
                    IsEmailVerified = true,
                    EmailVerifiedAt = DateTime.UtcNow,
                    EcoProfile = new UserEcoProfile
                    {
                        CurrentGreenPoints = 250,
                        TotalLifetimePoints = 400,
                        TreeLevel = 2,
                        TreeExperience = 45,
                        TotalRecycledKg = 12.5m,
                        TotalWasteScanned = 18
                    }
                });
            }

            if (!hasRecycler)
            {
                _dbContext.Users.Add(new User
                {
                    Id = demoRecyclerId,
                    Username = "recycler",
                    Email = "recycler@ecolink.vn",
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("recycler123"),
                    FullName = "Trần Văn Cường - EcoGreen Hòa Lạc",
                    PhoneNumber = "0982417639",
                    Role = UserRole.Recycler,
                    Status = UserStatus.Active,
                    IsEmailVerified = true,
                    EmailVerifiedAt = DateTime.UtcNow,
                    RecyclerProfile = new RecyclerProfile
                    {
                        UserId = demoRecyclerId,
                        FacilityName = "Vựa phế liệu EcoGreen Hòa Lạc",
                        RepresentativeName = "Trần Văn Cường",
                        BusinessAddress = "Số 18 Đại lộ Thăng Long, Khu CNC Hòa Lạc, Xã Hòa Lạc, Thành phố Hà Nội",
                        Latitude = 21.0138m,
                        Longitude = 105.5256m,
                        Location = new Point(105.5256, 21.0138) { SRID = 4326 },
                        OperatingHours = "07:30 - 18:30",
                        ContactPhone = "0982417639",
                        BusinessPhotoUrl = "https://pub-71848fa50a564bf9b27f3607254f44a0.r2.dev/recycler-kyb/facility-photos/2026/11/3582058f36c34a8986665cd28a4082ca.jpg",
                        BusinessPhotoUrlsJson = "[\"https://pub-71848fa50a564bf9b27f3607254f44a0.r2.dev/recycler-kyb/facility-photos/2026/11/3582058f36c34a8986665cd28a4082ca.jpg\",\"https://pub-71848fa50a564bf9b27f3607254f44a0.r2.dev/recycler-kyb/facility-photos/2026/11/a3207a23f4064b5ab4330d3267e9ac26.jpg\",\"https://pub-71848fa50a564bf9b27f3607254f44a0.r2.dev/recycler-kyb/facility-photos/2026/11/c8f90489777c4f238043d55eb87ecab8.jpg\",\"https://pub-71848fa50a564bf9b27f3607254f44a0.r2.dev/recycler-kyb/facility-photos/2026/11/4a1593d2f098403490a42b5dd5175680.jpg\",\"https://pub-71848fa50a564bf9b27f3607254f44a0.r2.dev/recycler-kyb/facility-photos/2026/11/cf72dfdc71ff4f2b90873b78898cd6fd.jpg\"]",
                        VerificationStatus = VerificationStatus.Verified,
                        ActiveStatus = RecyclerActiveStatus.Online
                    }
                });
            }

            if (!hasStaff)
            {
                _dbContext.Users.Add(new User
                {
                    Id = demoStaffId,
                    Username = "staff",
                    Email = "staff@ecolink.vn",
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("staff123"),
                    FullName = "Lê Thu Hà",
                    PhoneNumber = "0914826351",
                    Role = UserRole.Staff,
                    Status = UserStatus.Active,
                    IsEmailVerified = true,
                    EmailVerifiedAt = DateTime.UtcNow
                });
            }

            if (!hasAdmin)
            {
                _dbContext.Users.Add(new User
                {
                    Id = demoAdminId,
                    Username = "admin",
                    Email = "admin@ecolink.vn",
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("admin123"),
                    FullName = "Nguyễn Quang Minh",
                    PhoneNumber = "0912648930",
                    Role = UserRole.Admin,
                    Status = UserStatus.Active,
                    IsEmailVerified = true,
                    EmailVerifiedAt = DateTime.UtcNow
                });
            }

            await _dbContext.SaveChangesAsync(ct);
            _logger.LogInformation("Đảm bảo đầy đủ tài khoản Demo (user, recycler, staff, admin) trong hệ thống.");
        }

        // Đảm bảo tài khoản demoStaff luôn có StaffProfile (NV-001) và bộ quyền chuẩn phục vụ vận hành (A-03, A-04)
        if (await _dbContext.Users.AnyAsync(u => u.Id == demoStaffId, ct) &&
            !await _dbContext.StaffProfiles.AnyAsync(s => s.UserId == demoStaffId, ct))
        {
            var staffProfile = new StaffProfile
            {
                UserId = demoStaffId,
                StaffCode = "NV-001",
                Department = "Vận hành tổng hợp",
                Position = "Trưởng ca vận hành",
                Status = "ACTIVE",
                Permissions = StaffPermissions.AllCodes.Select(code => new StaffPermissionAssignment
                {
                    Id = Guid.NewGuid(),
                    StaffId = demoStaffId,
                    PermissionCode = code,
                    GrantedBy = demoAdminId,
                    GrantedAt = DateTime.UtcNow
                }).ToList()
            };
            _dbContext.StaffProfiles.Add(staffProfile);
            await _dbContext.SaveChangesAsync(ct);
        }

        // Seed 6 danh mục rác chuẩn (waste_categories) nếu chưa có
        var defaultCategories = new (string Code, string Name, string BinColor, bool IsRecyclable)[]
        {
            ("plastic", "Nhựa tái chế (Plastic)", "Cam", true),
            ("paper", "Giấy báo & Tài liệu (Paper)", "Xanh Dương", true),
            ("glass", "Thủy tinh (Glass)", "Trắng", true),
            ("metal", "Kim loại & Vỏ lon (Metal)", "Xám Kim Loại", true),
            ("cardboard", "Bìa Carton (Cardboard)", "Nâu Vàng", true),
            ("trash", "Rác thải thông thường / Không thể tái chế", "Đen", false)
        };

        var existingCodes = await _dbContext.WasteCategories.Select(c => c.Code).ToListAsync(ct);
        var missingCategories = defaultCategories.Where(d => !existingCodes.Contains(d.Code)).ToList();
        if (missingCategories.Count > 0)
        {
            foreach (var (code, name, binColor, isRecyclable) in missingCategories)
            {
                _dbContext.WasteCategories.Add(new WasteCategory
                {
                    Code = code,
                    Name = name,
                    StandardBinColor = binColor,
                    IsRecyclable = isRecyclable,
                    Status = "Active"
                });
            }
            await _dbContext.SaveChangesAsync(ct);
        }

        // Đảm bảo tài khoản demoRecycler (đang Online) luôn có bảng giá niêm yết hợp lệ theo BR-MTH-03
        var hasRecyclerPrices = await _dbContext.RecyclerPrices.AnyAsync(p => p.RecyclerId == demoRecyclerId, ct);
        if (!hasRecyclerPrices && await _dbContext.RecyclerProfiles.AnyAsync(r => r.UserId == demoRecyclerId, ct))
        {
            var categoriesByCode = await _dbContext.WasteCategories
                .Where(c => c.IsRecyclable)
                .ToDictionaryAsync(c => c.Code, ct);

            var demoPrices = new (string Code, decimal PricePerKg, decimal MinKg, string Conditions)[]
            {
                ("plastic", 7000m, 1.0m, "Chai nhựa PET/HDPE đã tráng sạch, bẹp chai"),
                ("paper", 4500m, 2.0m, "Giấy báo, tài liệu khô ráo, không dính dầu mỡ"),
                ("metal", 25000m, 0.5m, "Vỏ lon nhôm, sắt vụn đã dốc sạch nước"),
                ("cardboard", 3800m, 3.0m, "Thùng carton gập phẳng, khô ráo")
            };

            foreach (var (code, price, minKg, cond) in demoPrices)
            {
                if (categoriesByCode.TryGetValue(code, out var cat))
                {
                    _dbContext.RecyclerPrices.Add(new RecyclerPrice
                    {
                        RecyclerId = demoRecyclerId,
                        WasteCategoryId = cat.Id,
                        PricePerKg = price,
                        MinQuantityKg = minKg,
                        CollectionConditions = cond,
                        Status = PriceStatus.Active
                    });
                }
            }

            await _dbContext.SaveChangesAsync(ct);
            _logger.LogInformation("Đã khởi tạo bảng giá mẫu (recycler_price_list) cho Vựa phế liệu EcoGreen Hòa Lạc (BR-MTH-03).");
        }

        // Bổ sung 3 tài khoản Demo mở rộng trên DB thật (user_vip, recycler_pro, staff_support) nếu chưa có
        if (_dbContext.Database.IsRelational() || includeExtendedAccounts)
        {
            var userVipId = Guid.Parse("11111112-1111-1111-1111-111111111112");
            var recyclerProId = Guid.Parse("22222223-2222-2222-2222-222222222223");
            var staffSupportId = Guid.Parse("88888889-8888-8888-8888-888888888889");
            var addedRelational = false;

            var existingDemoUserVip = await _dbContext.Users.IgnoreQueryFilters()
                .FirstOrDefaultAsync(u => u.Id == userVipId || u.Username == "user_vip", ct);
            if (existingDemoUserVip == null)
            {
                _dbContext.Users.Add(new User
                {
                    Id = userVipId,
                    Username = "user_vip",
                    Email = "user_vip@ecolink.vn",
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("user123"),
                    FullName = "Trần Minh Anh",
                    PhoneNumber = "0974582190",
                    Role = UserRole.User,
                    Status = UserStatus.Active,
                    IsEmailVerified = true,
                    EmailVerifiedAt = DateTime.UtcNow,
                    EcoProfile = new UserEcoProfile
                    {
                        CurrentGreenPoints = 680,
                        TotalLifetimePoints = 980,
                        TreeLevel = 3,
                        TreeExperience = 85,
                        TotalRecycledKg = 48.0m,
                        TotalWasteScanned = 36
                    }
                });
                addedRelational = true;
            }
            else if (existingDemoUserVip.Id == userVipId &&
                     (!string.Equals(existingDemoUserVip.Username, "user_vip", StringComparison.Ordinal) ||
                      !string.Equals(existingDemoUserVip.Email, "user_vip@ecolink.vn", StringComparison.OrdinalIgnoreCase) ||
                      existingDemoUserVip.Role != UserRole.User))
            {
                var vipConflict = await _dbContext.Users.IgnoreQueryFilters()
                    .AnyAsync(u => u.Id != existingDemoUserVip.Id && (u.Username == "user_vip" || u.Email == "user_vip@ecolink.vn"), ct);
                if (!vipConflict)
                {
                    existingDemoUserVip.Username = "user_vip";
                    existingDemoUserVip.Email = "user_vip@ecolink.vn";
                    existingDemoUserVip.PasswordHash = BCrypt.Net.BCrypt.HashPassword("user123");
                    existingDemoUserVip.Role = UserRole.User;
                    addedRelational = true;
                }
            }

            if (!await _dbContext.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == recyclerProId || u.Username == "recycler_pro", ct))
            {
                _dbContext.Users.Add(new User
                {
                    Id = recyclerProId,
                    Username = "recycler_pro",
                    Email = "recycler_pro@ecolink.vn",
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("recycler123"),
                    FullName = "Lê Minh Hoàng - Tái chế Xanh Hòa Lạc Pro",
                    PhoneNumber = "0976841295",
                    Role = UserRole.Recycler,
                    Status = UserStatus.Active,
                    IsEmailVerified = true,
                    EmailVerifiedAt = DateTime.UtcNow,
                    RecyclerProfile = new RecyclerProfile
                    {
                        UserId = recyclerProId,
                        FacilityName = "Cơ sở Tái chế Xanh Hòa Lạc Pro",
                        RepresentativeName = "Lê Minh Hoàng",
                        BusinessAddress = "Lô E2, Đường Bắc Nam, Khu CNC Hòa Lạc, Xã Hòa Lạc, Thành phố Hà Nội",
                        Latitude = 21.0165m,
                        Longitude = 105.5282m,
                        Location = new Point(105.5282, 21.0165) { SRID = 4326 },
                        OperatingHours = "07:00 - 19:30",
                        ContactPhone = "0976841295",
                        Description = "Trung tâm thu mua chuẩn mực khu CNC Hòa Lạc, cân điện tử và hỗ trợ xe tải nhỏ.",
                        BusinessPhotoUrl = "https://pub-71848fa50a564bf9b27f3607254f44a0.r2.dev/recycler-kyb/facility-photos/2026/11/3582058f36c34a8986665cd28a4082ca.jpg",
                        BusinessPhotoUrlsJson = "[\"https://pub-71848fa50a564bf9b27f3607254f44a0.r2.dev/recycler-kyb/facility-photos/2026/11/3582058f36c34a8986665cd28a4082ca.jpg\",\"https://pub-71848fa50a564bf9b27f3607254f44a0.r2.dev/recycler-kyb/facility-photos/2026/11/a3207a23f4064b5ab4330d3267e9ac26.jpg\",\"https://pub-71848fa50a564bf9b27f3607254f44a0.r2.dev/recycler-kyb/facility-photos/2026/11/c8f90489777c4f238043d55eb87ecab8.jpg\",\"https://pub-71848fa50a564bf9b27f3607254f44a0.r2.dev/recycler-kyb/facility-photos/2026/11/4a1593d2f098403490a42b5dd5175680.jpg\",\"https://pub-71848fa50a564bf9b27f3607254f44a0.r2.dev/recycler-kyb/facility-photos/2026/11/cf72dfdc71ff4f2b90873b78898cd6fd.jpg\"]",
                        VerificationStatus = VerificationStatus.Verified,
                        ActiveStatus = RecyclerActiveStatus.Online
                    }
                });
                addedRelational = true;
            }

            if (!await _dbContext.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == staffSupportId || u.Username == "staff_support", ct))
            {
                _dbContext.Users.Add(new User
                {
                    Id = staffSupportId,
                    Username = "staff_support",
                    Email = "staff_support@ecolink.vn",
                    PasswordHash = BCrypt.Net.BCrypt.HashPassword("staff123"),
                    FullName = "Phạm Quốc Bảo",
                    PhoneNumber = "0908374192",
                    Role = UserRole.Staff,
                    Status = UserStatus.Active,
                    IsEmailVerified = true,
                    EmailVerifiedAt = DateTime.UtcNow,
                    StaffProfile = new StaffProfile
                    {
                        UserId = staffSupportId,
                        StaffCode = "NV-002",
                        Department = "Chăm sóc khách hàng & Khiếu nại",
                        Position = "Chuyên viên hỗ trợ",
                        Status = "ACTIVE",
                        Permissions = new List<StaffPermissionAssignment>
                        {
                            new()
                            {
                                Id = Guid.NewGuid(),
                                StaffId = staffSupportId,
                                PermissionCode = StaffPermissions.HandleComplaint,
                                GrantedBy = demoAdminId,
                                GrantedAt = DateTime.UtcNow
                            },
                            new()
                            {
                                Id = Guid.NewGuid(),
                                StaffId = staffSupportId,
                                PermissionCode = StaffPermissions.ManageAccounts,
                                GrantedBy = demoAdminId,
                                GrantedAt = DateTime.UtcNow
                            }
                        }
                    }
                });
                addedRelational = true;
            }

            if (addedRelational)
            {
                await _dbContext.SaveChangesAsync(ct);
            }
        }
    }
}
