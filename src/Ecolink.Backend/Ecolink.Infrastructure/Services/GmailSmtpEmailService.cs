using System.Net;
using System.Text.RegularExpressions;
using Ecolink.Application.Interfaces;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MimeKit;
using MimeKit.Utils;

namespace Ecolink.Infrastructure.Services;

/// <summary>
/// Dịch vụ gửi email thông báo và mã xác thực qua giao thức SMTP của Google (Gmail)
/// </summary>
public partial class GmailSmtpEmailService : IEmailService
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<GmailSmtpEmailService> _logger;

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"[ \t]+\r?\n|\r?\n[ \t]+")]
    private static partial Regex LineWhitespaceRegex();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex MultiNewlineRegex();

    public GmailSmtpEmailService(IConfiguration configuration, ILogger<GmailSmtpEmailService> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    public async Task SendPasswordResetEmailAsync(string recipientEmail, string recipientName, string resetToken, CancellationToken ct = default)
    {
        var envName = _configuration["ASPNETCORE_ENVIRONMENT"] ?? "Production";
        var defaultBaseUrl = string.Equals(envName, "Development", StringComparison.OrdinalIgnoreCase)
            ? "http://localhost:5173"
            : "https://ecolink.vn";
        var frontendBaseUrl = (_configuration["MailSettings:FrontendBaseUrl"] ?? defaultBaseUrl).TrimEnd('/');
        var resetUrl = $"{frontendBaseUrl}/reset-password?token={Uri.EscapeDataString(resetToken)}&email={Uri.EscapeDataString(recipientEmail)}";

        // Luôn in rõ Mã xác nhận & Link đặt lại mật khẩu ra cửa sổ Terminal của Backend để hỗ trợ kiểm thử & demo
        _logger.LogInformation("================================================================================");
        _logger.LogInformation(
            "[Password Reset] Email: {Email} | Ma xac nhan (ResetToken): {ResetToken} | Link: {ResetUrl}",
            recipientEmail,
            resetToken,
            resetUrl);
        _logger.LogInformation("================================================================================");

        var encodedName = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(recipientName) ? recipientEmail : recipientName);
        var encodedToken = WebUtility.HtmlEncode(resetToken);
        var isPublicHttps = Uri.TryCreate(frontendBaseUrl, UriKind.Absolute, out var baseUri)
            && string.Equals(baseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(baseUri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(baseUri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase);

        // Chỉ render nút <a href="..."> cho domain HTTPS công khai; khi chạy localhost hiển thị mã copy trực tiếp để tránh bị bộ lọc Phishing của Gmail đánh dấu Spam
        var actionBlock = isPublicHttps
            ? $@"<div style='text-align: center; margin: 24px 0;'>
                    <a href='{WebUtility.HtmlEncode(resetUrl)}' style='background-color: #2e7d32; color: #ffffff; padding: 12px 24px; text-decoration: none; border-radius: 6px; font-weight: bold;'>Đặt Lại Mật Khẩu</a>
                </div>"
            : $@"<p style='color: #555; font-size: 13px;'>Vui lòng sao chép mã xác nhận bảo mật ở trên và dán vào biểu mẫu <strong>Đặt lại mật khẩu</strong> trên EcoLink.</p>";

        var htmlBody = $@"
            <div style='font-family: Arial, sans-serif; max-width: 600px; margin: auto; padding: 24px; border: 1px solid #e0e0e0; border-radius: 8px; color: #222;'>
                <h2 style='color: #2e7d32; text-align: center; margin-top: 0;'>EcoLink - Nền Tảng Thu Gom Rác Thông Minh</h2>
                <p>Xin chào <strong>{encodedName}</strong>,</p>
                <p>Chúng tôi nhận được yêu cầu đặt lại mật khẩu cho tài khoản liên kết với địa chỉ email này.</p>
                <div style='background-color: #f4f7f5; border: 1px dashed #2e7d32; border-radius: 6px; padding: 14px; text-align: center; margin: 20px 0;'>
                    <div style='font-size: 12px; color: #555; margin-bottom: 6px;'>Mã xác nhận bảo mật của bạn:</div>
                    <code style='font-size: 16px; font-weight: bold; color: #1b5e20; letter-spacing: 0.5px;'>{encodedToken}</code>
                </div>
                {actionBlock}
                <p style='color: #666; font-size: 13px;'>Mã này chỉ có hiệu lực trong <strong>15 phút</strong> và chỉ sử dụng được <strong>một lần duy nhất</strong> (BR-AUTH-06).</p>
                <p style='color: #888; font-size: 12px;'>Nếu bạn không yêu cầu đặt lại mật khẩu, vui lòng bỏ qua email này. Tài khoản của bạn vẫn an toàn.</p>
            </div>";

        await SendEmailAsync(recipientEmail, recipientName, "[EcoLink] Yêu cầu đặt lại mật khẩu tài khoản", htmlBody, ct);
    }

    public async Task SendEmailVerificationAsync(string recipientEmail, string recipientName, string verificationToken, CancellationToken ct = default)
    {
        var envName = _configuration["ASPNETCORE_ENVIRONMENT"] ?? "Production";
        var defaultBaseUrl = string.Equals(envName, "Development", StringComparison.OrdinalIgnoreCase)
            ? "http://localhost:5173"
            : "https://ecolink.vn";
        var frontendBaseUrl = (_configuration["MailSettings:FrontendBaseUrl"] ?? defaultBaseUrl).TrimEnd('/');
        var verifyUrl = $"{frontendBaseUrl}/verify-email?token={Uri.EscapeDataString(verificationToken)}&email={Uri.EscapeDataString(recipientEmail)}";

        _logger.LogInformation("================================================================================");
        _logger.LogInformation(
            "[Email Verification] Email: {Email} | Ma xac thuc (VerificationToken): {Token} | Link: {VerifyUrl}",
            recipientEmail,
            verificationToken,
            verifyUrl);
        _logger.LogInformation("================================================================================");

        var encodedName = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(recipientName) ? recipientEmail : recipientName);
        var encodedToken = WebUtility.HtmlEncode(verificationToken);
        var isPublicHttps = Uri.TryCreate(frontendBaseUrl, UriKind.Absolute, out var baseUri)
            && string.Equals(baseUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(baseUri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(baseUri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase);

        var actionBlock = isPublicHttps
            ? $@"<div style='text-align: center; margin: 24px 0;'>
                    <a href='{WebUtility.HtmlEncode(verifyUrl)}' style='background-color: #2e7d32; color: #ffffff; padding: 12px 24px; text-decoration: none; border-radius: 6px; font-weight: bold;'>Xác Thực Email Tài Khoản</a>
                </div>"
            : $@"<p style='color: #555; font-size: 13px;'>Vui lòng sao chép mã xác thực ở trên và dán vào trang <strong>Xác thực email</strong> trên EcoLink (hoặc mở liên kết: <code>{WebUtility.HtmlEncode(verifyUrl)}</code>).</p>";

        var htmlBody = $@"
            <div style='font-family: Arial, sans-serif; max-width: 600px; margin: auto; padding: 24px; border: 1px solid #e0e0e0; border-radius: 8px; color: #222;'>
                <h2 style='color: #2e7d32; text-align: center; margin-top: 0;'>EcoLink - Xác Thực Địa Chỉ Email</h2>
                <p>Xin chào <strong>{encodedName}</strong>,</p>
                <p>Cảm ơn bạn đã đăng ký tài khoản EcoLink. Vui lòng xác thực địa chỉ email để hoàn tất kích hoạt và đăng nhập hệ thống.</p>
                <div style='background-color: #f4f7f5; border: 1px dashed #2e7d32; border-radius: 6px; padding: 14px; text-align: center; margin: 20px 0;'>
                    <div style='font-size: 12px; color: #555; margin-bottom: 6px;'>Mã xác thực email của bạn:</div>
                    <code style='font-size: 16px; font-weight: bold; color: #1b5e20; letter-spacing: 0.5px;'>{encodedToken}</code>
                </div>
                {actionBlock}
                <p style='color: #666; font-size: 13px;'>Liên kết và mã này có hiệu lực trong <strong>24 giờ</strong> và chỉ sử dụng được <strong>một lần duy nhất</strong>.</p>
                <p style='color: #888; font-size: 12px;'>Nếu bạn không tạo tài khoản này, vui lòng bỏ qua email.</p>
            </div>";

        await SendEmailAsync(recipientEmail, recipientName, "[EcoLink] Xác thực địa chỉ email tài khoản", htmlBody, ct);
    }

    public async Task SendEmailAsync(string recipientEmail, string recipientName, string subject, string htmlBody, CancellationToken ct = default)
    {
        var host = _configuration["MailSettings:Host"] ?? _configuration["EmailSettings:SmtpServer"] ?? "smtp.gmail.com";
        var portStr = _configuration["MailSettings:Port"] ?? _configuration["EmailSettings:Port"] ?? "587";
        var port = int.TryParse(portStr, out var p) ? p : 587;
        var senderName = _configuration["MailSettings:SenderName"] ?? "EcoLink Support Team";
        var username = _configuration["MailSettings:Username"] ?? _configuration["EmailSettings:SenderEmail"] ?? string.Empty;
        var configuredSender = _configuration["MailSettings:SenderEmail"] ?? _configuration["EmailSettings:SenderEmail"] ?? "no-reply@ecolink.vn";
        var senderEmail = username.Contains('@') ? username.Trim() : configuredSender.Trim();
        var password = _configuration["MailSettings:Password"] ?? _configuration["EmailSettings:SenderPassword"] ?? string.Empty;

        // Nếu ở môi trường dev hoặc chưa cấu hình password thật, ghi log và hoàn tất an toàn
        if (string.IsNullOrWhiteSpace(password)
            || password.Contains("mock", StringComparison.OrdinalIgnoreCase)
            || password.Contains("xxxx", StringComparison.OrdinalIgnoreCase)
            || password.Contains("YOUR_NEW_GMAIL_APP_PASSWORD", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("[Dev Mock Email] Bỏ qua gửi email thực tế tới {Email}. Tiêu đề: {Subject}", recipientEmail, subject);
            return;
        }

        var message = new MimeMessage();
        var fromAddress = new MailboxAddress(senderName, senderEmail);
        message.From.Add(fromAddress);
        message.ReplyTo.Add(fromAddress);
        message.To.Add(new MailboxAddress(string.IsNullOrWhiteSpace(recipientName) ? recipientEmail : recipientName, recipientEmail));
        message.Subject = subject;
        message.Date = DateTimeOffset.UtcNow;

        var senderDomain = senderEmail.Contains('@') ? senderEmail.Split('@')[1] : "gmail.com";
        message.MessageId = MimeUtils.GenerateMessageId(senderDomain);

        // Gửi chuẩn multipart/alternative (có cả TextBody và HtmlBody) để tránh bị bộ lọc Spam trừ điểm MIME
        var bodyBuilder = new BodyBuilder
        {
            HtmlBody = htmlBody,
            TextBody = BuildPlainTextFallback(htmlBody)
        };
        message.Body = bodyBuilder.ToMessageBody();

        using var client = new SmtpClient();
        try
        {
            var cleanPassword = password.Replace(" ", "").Trim();
            await client.ConnectAsync(host, port, SecureSocketOptions.StartTls, ct);
            await client.AuthenticateAsync(username, cleanPassword, ct);
            await client.SendAsync(message, ct);
            await client.DisconnectAsync(true, ct);
            _logger.LogInformation("Gửi email thành công tới {Email}", recipientEmail);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lỗi khi gửi email SMTP tới {Email}", recipientEmail);
            // Tuân thủ BR-NTF-06: Không throw ra ngoài để tránh lộ thông tin nội bộ
        }
    }

    private static string BuildPlainTextFallback(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;
        var withBreaks = html
            .Replace("</p>", "\n\n", StringComparison.OrdinalIgnoreCase)
            .Replace("</div>", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("<br>", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("<br/>", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("<br />", "\n", StringComparison.OrdinalIgnoreCase);
        var stripped = HtmlTagRegex().Replace(withBreaks, " ");
        var decoded = WebUtility.HtmlDecode(stripped);
        var trimmedLines = LineWhitespaceRegex().Replace(decoded, "\n");
        return MultiNewlineRegex().Replace(trimmedLines, "\n\n").Trim();
    }
}
