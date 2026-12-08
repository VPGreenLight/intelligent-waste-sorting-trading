# AI Security & System Threat Model (STRIDE) — EcoLink (`SEP490_G141`)

Tài liệu phân tích mối đe dọa an toàn thông tin theo phương pháp luận **STRIDE** trên kiến trúc phân tán thực tế của EcoLink (`React/Vite FE -> ASP.NET Core .NET 10 Core Backend -> Python FastAPI YOLO26 Vision Service -> PostgreSQL 16 + Cloudflare R2 + External Providers`).

---

## 1. SƠ ĐỒ LUỒNG DỮ LIỆU & RANH GIỚI TIN CẬY (DFD & TRUST BOUNDARIES)

```mermaid
flowchart LR
    subgraph TB1["Trust Boundary 1: Untrusted Client & Public Edge"]
        U["User / Recycler / Staff / Admin Browser"]
    end

    subgraph TB2["Trust Boundary 2: Application & Business Core"]
        FE["ecolink-web (React + Vite SPA / Nginx)"]
        BE["Ecolink.WebApi (.NET 10, JWT + HttpOnly Cookie, RBAC + HasPermission)"]
    end

    subgraph TB3["Trust Boundary 3: Internal AI Compute & Data Stores"]
        AI["Ecolink.AiService (FastAPI v3.0.0, YOLO26 Two-Stage, Port 8000)"]
        DB[("PostgreSQL 16 + PostGIS\n(AuditLog & PaymentWebhookLog Immutability)")]
        R2[("Cloudflare R2 Storage\n(KYB Photos & AI Scan Images)")]
    end

    subgraph TB4["Trust Boundary 4: External Identity, Payment & SMTP"]
        G["Google OAuth 2.0"]
        VQR["VietQR / PayOS Webhook"]
        SMTP["Gmail SMTP (TLS)"]
    end

    U -->|"HTTPS / WSS (Multipart <=10MB, JSON, Cookie/Bearer)"| FE
    FE -->|"REST API + SignalR Hubs"| BE
    BE -->|"HTTP Internal (POST /api/v1/classify, /datasets/curate, /models/reload)"| AI
    BE -->|"EF Core Npgsql + AuditLogImmutabilityInterceptor"| DB
    BE -->|"S3 SDK Pre-signed/Server Upload"| R2
    BE <-->|"ID Token Validation"| G
    VQR -->|"Signed Callback (HMAC-SHA256 / Secret Header)"| BE
    BE -->|"MIME Notification"| SMTP
```

### Danh sách Ranh giới tin cậy (Trust Boundaries) trọng tâm
* **TB1 -> TB2 (`Client <-> WebApi`):** Mọi đầu vào từ người dùng (ảnh chụp quét rác, ảnh KYB/biên nhận, tin nhắn thương lượng, thông tin đăng nhập, tham số ID đơn hàng) đều không tin cậy (`Untrusted`).
* **TB2 -> TB3 (`WebApi <-> AiService / PostgreSQL / R2`):** Đầu ra xác suất từ `Ecolink.AiService` có thể chứa nhãn danh mục đang bị khóa (`Inactive`) hoặc độ tin cậy thấp (`OOD`); CSDL phải bảo vệ tính toàn vẹn lịch sử đối soát thanh toán và nhật ký quản trị (`AuditLog`).
* **TB4 -> TB2 (`Payment Webhook <-> WebApi`):** Callback từ cổng thanh toán đi từ Internet vào WebApi nên là mục tiêu hàng đầu của tấn công giả mạo chữ ký (Spoofing) và phát lại giao dịch (Replay Attack).

---

## 2. MA TRẬN ĐE DỌA STRIDE & BIỆN PHÁP KIỂM SOÁT TRÊN MÃ NGUỒN ECOLINK

| ID | Thành phần / Tài sản | Hạng mục STRIDE | Kịch bản tấn công / Rủi ro cụ thể | Biện pháp kiểm soát thực tế đã cài đặt trong mã nguồn | File mã nguồn & Kiểm thử tự động đối chứng |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **T1** | `AuthService.Login` & Đăng ký / Đổi mật khẩu | **S**poofing / Brute-force & Account Enumeration | Kẻ tấn công dò mật khẩu hàng loạt hoặc phân biệt email/username tồn tại thông qua nội dung thông báo lỗi khác nhau. | - Đếm `FailedLoginAttempts`: sai `>= 5` lần tự khóa `UserStatus.Locked` trong `15` phút (`LockoutUntil = DateTime.UtcNow.AddMinutes(15)`, `BR-AUTH-04`).<br>- Trả thông báo lỗi đồng nhất `"Tên đăng nhập, email hoặc mật khẩu không chính xác."` (`BR-AUTH-03`), chặn tài khoản `Suspended`/`Deactivated` (`BR-AUTH-05`), băm BCrypt. | [`AuthService.cs`](../../../src/Ecolink.Backend/Ecolink.Infrastructure/Services/AuthService.cs)<br>Unit: `AuthServiceUnitTests.cs`, `AuthValidatorTests.cs`<br>API: `EcoLink.ApiTests/AuthTests.cs` |
| **T2** | Phiên JWT (`AccessToken` & `RefreshToken`) | **S**poofing / **E**levation via Token Replay | Đánh cắp `RefreshToken` cũ (hoặc gửi lại token đã xoay vòng) để sinh Access Token mới trái phép; lộ token qua XSS. | - Lưu `RefreshToken` vào `HttpOnly` Cookie (`SameSite=Lax`, kèm `accessToken` HttpOnly cookie và SignalR query fallback cho WebSocket).<br>- Thực thi **Token Rotation & Replay Attack Detection**: nếu phát hiện `existingToken.IsRevoked == true`, lập tức thu hồi **toàn bộ RefreshToken còn hiệu lực** của `UserId` đó và báo `MSG-AUTH-10`. | [`AuthController.cs`](../../../src/Ecolink.Backend/Ecolink.WebApi/Controllers/AuthController.cs), [`AuthService.cs`](../../../src/Ecolink.Backend/Ecolink.Infrastructure/Services/AuthService.cs)<br>Unit: `AuthServiceUnitTests.cs`<br>API: `AuthTests.cs` |
| **T3** | Giao dịch bàn giao, Biên nhận & Phòng chat (`HandoverRequest`, `HandoverReceipt`, `NegotiationChat`) | **I**nformation Disclosure / **T**ampering (IDOR) | Người dùng hợp lệ thay đổi `orderId` / `requestId` / `roomId` trên URL/API để đọc trộm địa chỉ, tin nhắn hoặc chốt khống biên nhận của đơn hàng khác. | - Controller luôn lấy danh tính thực từ JWT Claim qua `ICurrentUserService.UserId` (không tin `userId` từ body).<br>- Service ép kiểm tra `SenderId == currentUserId` hoặc `RecyclerUserId == currentUserId` tại tầng truy vấn/nghiệp vụ trước khi trả DTO hoặc chốt biên nhận. | `HandoverController.cs`, `ReceiptController.cs`<br>Unit: `HandoverRequestUnitTests.cs`, `HandoverReceiptUnitTests.cs`, `NegotiationChatUnitTests.cs`<br>API: `HandoverTests.cs`, `ReceiptTests.cs`, `NegotiationChatTests.cs` |
| **T4** | Webhook Thanh toán Gói dịch vụ (`VietQR` / `PayOS`) | **S**poofing / **T**ampering / Double-Credit Replay | Kẻ tấn công gửi giả callback webhook xác nhận đã chuyển khoản hoặc bắn trùng callback nhiều lần để cộng dồn hạn gói VIP/PRO miễn phí. | - `VerifyWebhookSignature` xác thực qua header secret (`VietQr:WebhookSecret`), hoặc chữ ký `HMAC-SHA256` trên chuỗi chuẩn `"{parsedOrderCode}\|{receivedAmount:0}\|{reference}"`, hoặc `PayOS:ChecksumKey`.<br>- Băm `SHA-256` tạo `IdempotencyKey` chống xử lý trùng (`BR-PAY-02`). Webhook sai chữ ký vẫn lưu vết `ProcessingResult = "InvalidSignature"`, `SignatureValid = false`.<br>- Gói PRO bắt buộc qua `EvaluateProEligibilityAsync` (`KYB`, `WarningCount <= 5`, `>= 50` đánh giá, `>= 4.0★`). | [`PaymentService.cs`](../../../src/Ecolink.Backend/Ecolink.Infrastructure/Services/PaymentService.cs), [`ServicePackageHelpers.cs`](../../../src/Ecolink.Backend/Ecolink.Infrastructure/Services/ServicePackageHelpers.cs)<br>Unit: `ServicePackagePaymentTests.cs`, `ServicePackageHelpersTests.cs`<br>API: `ServicePackageTests.cs` |
| **T5** | Microservice AI (`Ecolink.AiService`) & Luồng quét rác (`WasteScanController`) | **D**enial of Service / **T**ampering (Model Abuse & Stale Category) | Upload ảnh hàng trăm MB làm sập RAM Python CPU server; lừa AI bằng ảnh ngoài miền (OOD) hoặc lợi dụng danh mục rác đã bị Admin khóa (`Inactive`) để tạo đơn thu mua sai quy định; làm nhiễm độc tập retrain (`Data Poisoning` / `Leakage`). | - Chặn cứng ảnh **`> 10 MB`** ở **3 lớp** (FE -> BE `[RequestSizeLimit(12 MB)]` & `MaxScanImageBytes` -> FastAPI `MAX_IMAGE_SIZE_BYTES`).<br>- Chống nhận diện bừa bằng ngưỡng **`0.60`** + `Full-Bleed OOD (>=0.88 & cls<0.03)` + `zero_det_factor = 0.55`.<br>- Chặn danh mục `Inactive` tại cả `rules.json` (AI) và `MasterWasteCategory` (BE).<br>- Chống nhiễm độc dữ liệu train bằng duyệt Staff `[REVIEW_AI]` & kiểm tra giao `image_sha256` 2 tầng (`BR-CLS-07`). | [`WasteScanController.cs`](../../../src/Ecolink.Backend/Ecolink.WebApi/Controllers/WasteScanController.cs), [`app.py`](../../../src/Ecolink.AiService/app.py), [`model_manager.py`](../../../src/Ecolink.AiService/model_manager.py)<br>Unit: `AiClassificationUnitTests.cs`, `AiFeedbackCurationTests.cs`<br>API: `WasteScanTests.cs`, `AiCurationTests.cs` |
| **T6** | Hệ thống quyền Staff / Admin (`StaffPermissions` & KYB) | **E**levation of Privilege | Nhân viên vận hành thông thường tự gọi API duyệt gói, xuất đối soát tài chính, hoặc can thiệp quyền quản trị của Admin; sử dụng token cũ sau khi bị hạ quyền. | - Tách role `[Authorize(Roles = "User")]`, `"Recycler,Collector"`, `"Staff,Admin"` kết hợp Policy động `[HasPermission(StaffPermissions.*)]` nạp qua `PermissionAuthorizationHandler`.<br>- Khi Admin cập nhật quyền hoặc khóa tài khoản, `AuthStateCacheInvalidator` đồng bộ vô hiệu hóa trạng thái ngay lập tức. | [`Program.cs`](../../../src/Ecolink.Backend/Ecolink.WebApi/Program.cs), `OnboardingController.cs`<br>Unit: `GovernanceModuleTests.cs`, `RecyclerOnboardingUnitTests.cs`<br>API: `GovernanceTests.cs`, `OnboardingTests.cs` |
| **T7** | Nhật ký quản trị (`AuditLog`) & Nhật ký Webhook (`PaymentWebhookLog`) | **R**epudiation (Chối bỏ trách nhiệm) | Nội gián (Insider) hoặc lỗi code sửa/xóa bản ghi `AuditLog` hoặc `PaymentWebhookLog` để che dấu hành vi thay đổi cấu hình giá, duyệt KYB sai, hay xóa vết giao dịch. | - Cài đặt `AuditLogImmutabilityInterceptor` kế thừa EF Core `SaveChangesInterceptor`: chặn và ném `InvalidOperationException` nếu phát hiện trạng thái `Modified`/`Deleted` trên `AuditLog` (`BR-ADM-05`) hoặc `Deleted`/sửa trường bất biến trên `PaymentWebhookLog`. | [`AuditLogImmutabilityInterceptor.cs`](../../../src/Ecolink.Backend/Ecolink.Infrastructure/Data/Interceptors/AuditLogImmutabilityInterceptor.cs)<br>Unit: `GovernanceModuleTests.cs`, `GovernancePureLogicTests.cs`<br>API: `GovernanceTests.cs` |
| **T8** | Xuất báo cáo CSV Admin & Nội dung Thông báo | **I**nformation Disclosure (Rò rỉ PII) | Email và số điện thoại cá nhân của User/Recycler bị lộ toàn văn khi Admin xuất danh sách đối soát/hoạt động hoặc lọt vào chuỗi tiêu đề thông báo đẩy. | - Áp dụng `PiiMaskingHelper.MaskEmail` và `PiiMaskingHelper.MaskPhone` (`BR-ADM-06`) trong `AdminAnalyticsService` và `AdminReconciliationService`.<br>- `NotificationService.MaskSensitivePii` tự động che SĐT/Email trong thông báo nhưng vẫn bảo toàn mã đơn hàng (kiểm chứng bởi `UTC028_MaskSensitivePii_RedactsPhoneAndEmailWhilePreservingOrderCode`). | `AdminAnalyticsService.cs`, `AdminReconciliationService.cs`, `NotificationService.cs`<br>Unit: `GovernanceModuleTests.cs` |

---

## 3. CÁC RỦI RO TỒN ĐỌNG & KẾ HOẠCH GIẢM THIỂU SAU ĐỒ ÁN

1. **Public Tunnel / CORS Policy (`AllowAll` + Cloudflare Quick Tunnel):** Hiện tại `Program.cs` sử dụng `.SetIsOriginAllowed(_ => true)` để linh hoạt cho demo qua Cloudflare Tunnel / ngrok nhiều subdomain động. Khi triển khai production chính thức tại tên miền cố định, cần khóa `WithOrigins("https://ecolink.ap.vn", ...)` rõ ràng.
2. **Internal AI Service Auth (`Ecolink.AiService`):** Hiện giao tiếp giữa Core Backend (`.NET`) và FastAPI (`localhost:8000`) chạy trên mạng nội bộ/localhost; endpoint `POST /api/v1/models/reload` và `/api/v1/datasets/curate` nên bổ sung Internal Shared Secret / API Key Header ở môi trường multi-node để tránh truy cập nội bộ trái phép ngoài WebApi.
3. **Standalone Python Pytest Suite:** Bổ sung `pytest` + `FastAPI TestClient` cho `model_manager.py` (kiểm thử hồi quy Full-Bleed OOD `0.88`, `zero_det_factor = 0.55`, `>10 MB` payload) độc lập với `.NET` CI.
