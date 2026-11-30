# TÀI LIỆU LUỒNG CODE MODULE M-02: ĐĂNG KÝ & THẨM ĐỊNH CƠ SỞ THU MUA (RECYCLER ONBOARDING & KYB)

**Mã Module:** `M-02` (`FE-04`: `U-17` / `U-05`, `S-04`)  
**Vai trò tham gia (RBAC):** `Public [AllowAnonymous]` (`upload-document`), `Authenticated [Authorize]` (`POST /`, `GET /me`), `Staff / Admin` có quyền `[HasPermission(StaffPermissions.VerifyRecycler)]` (`GET /`, `GET /{userId}`, `PUT /{userId}/verification`).

---

## 1. Bản đồ Thành phần Mã nguồn & Kiến trúc Class / Dependency Injection

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `RecyclerApplicationsController`, `HasPermissionAttribute` | `Ecolink.WebApi/Controllers/RecyclerApplicationsController.cs`, `Security/PermissionAuthorization.cs` |
| **`Ecolink.Application`** | `IRecyclerOnboardingService`, `IFileStorageService`, `RecyclerOnboardingDtos`, `ApplyRecyclerUpgradeValidator`, `VerifyRecyclerApplicationValidator`, `SystemNotificationDispatchedEvent` | `Ecolink.Application/Interfaces/IRecyclerOnboardingService.cs`, `Dtos/RecyclerOnboardingDtos.cs`, `Validators/RecyclerOnboardingValidators.cs`, `Events/SystemNotificationEvents.cs` |
| **`Ecolink.Infrastructure`** | `RecyclerOnboardingService`, `RecyclerKybPhotoHelper`, `CloudflareR2StorageService`, `GmailSmtpEmailService`, `InMemoryChannelEventBus` | `Ecolink.Infrastructure/Services/RecyclerOnboardingService.cs`, `CloudflareR2StorageService.cs`, `GmailSmtpEmailService.cs`, `Messaging/InMemoryChannelEventBus.cs` |
| **`Ecolink.Domain`** | `RecyclerProfile`, `User`, `RecyclerPrice`, `WasteCategory`, `VerificationStatus`, `RecyclerType`, `RecyclerActiveStatus`, `StaffPermissions.VerifyRecycler` | `Ecolink.Domain/Entities/AuthEntities.cs`, `User.cs`, `RecyclerPrice.cs`, `WasteEntities.cs`, `Enums/DomainEnums.cs`, `Constants/StaffPermissions.cs` |

### 1.1. Sơ đồ Class & Dependency Injection (`mermaid` `classDiagram`)

```mermaid
classDiagram
    class RecyclerApplicationsController {
        -IRecyclerOnboardingService _onboardingService
        -IFileStorageService _fileStorageService
        -IValidator~ApplyRecyclerUpgradeRequest~ _applyValidator
        -IValidator~VerifyRecyclerApplicationRequest~ _verifyValidator
        +UploadDocument(file, documentType, ct)
        +ApplyForUpgrade(request, ct)
        +GetMyApplication(ct)
        +GetApplications(filter, ct)
        +GetApplicationDetail(userId, ct)
        +VerifyApplication(userId, request, ct)
    }

    class IRecyclerOnboardingService {
        <<interface>>
    }

    class RecyclerOnboardingService {
        -ApplicationDbContext _dbContext
        -IEmailService _emailService
        -ILogger~RecyclerOnboardingService~ _logger
        -IEventBus? _eventBus
        +SubmitUpgradeApplicationAsync(userId, request, ct)
        +GetMyApplicationAsync(userId, ct)
        +GetApplicationsForStaffAsync(filter, ct)
        +GetApplicationByUserIdAsync(targetUserId, ct)
        +VerifyApplicationAsync(staffUserId, targetUserId, request, ct)
    }

    class IFileStorageService {
        <<interface>>
    }

    class CloudflareR2StorageService {
        -HttpClient _httpClient
        -string _accountId
        -string _accessKeyId
        -string _secretAccessKey
        -string _bucketName
        -string _publicUrl
        +UploadRecyclerDocumentAsync(fileStream, originalFileName, contentType, folderPrefix, ct)
    }

    class RecyclerKybPhotoHelper {
        <<static>>
        +ParseRecyclerType(raw)
        +NormalizeFacilityPhotos(photoUrls, fallbackSingleUrl)
        +ParsePhotoUrls(json, primaryUrl)
    }

    class IEmailService {
        <<interface>>
    }

    class IEventBus {
        <<interface>>
    }

    RecyclerApplicationsController --> IRecyclerOnboardingService
    RecyclerApplicationsController --> IFileStorageService
    RecyclerOnboardingService ..|> IRecyclerOnboardingService
    RecyclerOnboardingService --> ApplicationDbContext
    RecyclerOnboardingService --> IEmailService
    RecyclerOnboardingService --> IEventBus
    RecyclerOnboardingService ..> RecyclerKybPhotoHelper
    CloudflareR2StorageService ..|> IFileStorageService
```

### 1.2. Chi tiết Constructor Dependencies & Trách nhiệm

| Lớp | Tham số Constructor (DI) | Trách nhiệm chính |
| :--- | :--- | :--- |
| **`RecyclerApplicationsController`** | `IRecyclerOnboardingService`, `IFileStorageService`, `IValidator<ApplyRecyclerUpgradeRequest>`, `IValidator<VerifyRecyclerApplicationRequest>` | Tiếp nhận multipart upload chứng từ KYB (`upload-document`), validate DTO đăng ký/thẩm định bằng FluentValidation, trích xuất `userId` từ JWT (`ClaimTypes.NameIdentifier` / `"sub"`), ủy quyền xử lý sang Service và bọc phản hồi `ApiResponse<T>`. |
| **`RecyclerOnboardingService`** (`Scoped`) | `ApplicationDbContext`, `IEmailService`, `ILogger<RecyclerOnboardingService>`, `IEventBus?` (optional) | Xử lý nộp/nộp lại hồ sơ nâng cấp Recycler (`BR-MTH-01`, `BR-MTH-02`), tạo tọa độ không gian PostGIS `Point(lng, lat) SRID=4326`, truy vấn hàng chờ Staff (kèm seed 3 hồ sơ mẫu chờ duyệt), thẩm định Approve/Reject, tự khởi tạo `RecyclerPrice` khi duyệt, gửi email và đẩy sự kiện `SystemNotificationDispatchedEvent`. |
| **`CloudflareR2StorageService`** (`Transient` qua `AddHttpClient`) | `HttpClient`, `IConfiguration`, `ILogger<CloudflareR2StorageService>` | Kiểm tra định dạng (`.jpg`, `.jpeg`, `.png`, `.webp`, `.pdf`) & kích thước (`<= 10 MB`), tạo `objectKey` theo `{folderPrefix}/{yyyy/MM}/{guid}{ext}`, ký request bằng **AWS Signature Version 4** gửi HTTP `PUT` lên Cloudflare R2 S3 endpoint (hoặc trả URL fallback khi thiếu key R2 ở môi trường dev). |

---

## 2. Bảng Ánh xạ Toàn bộ API Endpoints ↔ Hàm Controller ↔ Hàm Service ↔ Kết quả Trả về

Prefix route của `RecyclerApplicationsController`: `api/v1/recycler-applications` (`[ApiController]`).

| # | HTTP & Route | RBAC Attribute | Hàm `RecyclerApplicationsController` (C# Signature) | Hàm Interface & Service (C# Signature) | HTTP Status, Kiểu Trả về & `MessageCode` |
| :-: | :--- | :--- | :--- | :--- | :--- |
| 1 | `POST /api/v1/recycler-applications/upload-document` | `[AllowAnonymous]` | `Task<ActionResult<ApiResponse<RecyclerDocumentUploadResponseDto>>> UploadDocument(IFormFile? file, [FromForm] string? documentType = "permit", CancellationToken ct = default)` | `IFileStorageService.UploadRecyclerDocumentAsync(Stream fileStream, string originalFileName, string contentType, string folderPrefix = "recycler-kyb", CancellationToken ct = default)` (`CloudflareR2StorageService`) | `200 OK` `ApiResponse<RecyclerDocumentUploadResponseDto>` (`"MSG-GEN-01"`) / `400` (`"MSG-GEN-01"`) |
| 2 | `POST /api/v1/recycler-applications` | `[Authorize]` | `Task<ActionResult<ApiResponse<RecyclerApplicationDetailDto>>> ApplyForUpgrade([FromBody] ApplyRecyclerUpgradeRequest request, CancellationToken ct)` | `IRecyclerOnboardingService.SubmitUpgradeApplicationAsync(Guid userId, ApplyRecyclerUpgradeRequest request, CancellationToken ct = default)` | `201 Created` `ApiResponse<RecyclerApplicationDetailDto>` (`"MSG-MTH-03"`) / `400` (`"MSG-GEN-01"`, `"MSG-AUTH-04"`, `"MSG-MTH-04"`, `"MSG-MTH-03"`) / `404` |
| 3 | `GET /api/v1/recycler-applications/me` | `[Authorize]` | `Task<ActionResult<ApiResponse<RecyclerApplicationDetailDto>>> GetMyApplication(CancellationToken ct)` | `IRecyclerOnboardingService.GetMyApplicationAsync(Guid userId, CancellationToken ct = default)` | `200 OK` `ApiResponse<RecyclerApplicationDetailDto>` (`"MSG-GEN-01"`) / `404` (`"MSG-NOT-FOUND"`) |
| 4 | `GET /api/v1/recycler-applications` | `[Authorize(Roles = "Staff,Admin")]` + `[HasPermission(StaffPermissions.VerifyRecycler)]` | `Task<ActionResult<ApiResponse<PagedResult<RecyclerApplicationDetailDto>>>> GetApplications([FromQuery] RecyclerApplicationFilterRequest filter, CancellationToken ct)` | `IRecyclerOnboardingService.GetApplicationsForStaffAsync(RecyclerApplicationFilterRequest filter, CancellationToken ct = default)` | `200 OK` `ApiResponse<PagedResult<RecyclerApplicationDetailDto>>` / `403` (`"MSG-ADM-04"`) |
| 5 | `GET /api/v1/recycler-applications/{userId:guid}` | `[Authorize(Roles = "Staff,Admin")]` + `[HasPermission(StaffPermissions.VerifyRecycler)]` | `Task<ActionResult<ApiResponse<RecyclerApplicationDetailDto>>> GetApplicationDetail(Guid userId, CancellationToken ct)` | `IRecyclerOnboardingService.GetApplicationByUserIdAsync(Guid targetUserId, CancellationToken ct = default)` | `200 OK` `ApiResponse<RecyclerApplicationDetailDto>` / `403` / `404` (`"MSG-NOT-FOUND"`) |
| 6 | `PUT /api/v1/recycler-applications/{userId:guid}/verification` | `[Authorize(Roles = "Staff,Admin")]` + `[HasPermission(StaffPermissions.VerifyRecycler)]` | `Task<ActionResult<ApiResponse<RecyclerApplicationDetailDto>>> VerifyApplication(Guid userId, [FromBody] VerifyRecyclerApplicationRequest request, CancellationToken ct)` | `IRecyclerOnboardingService.VerifyApplicationAsync(Guid staffUserId, Guid targetUserId, VerifyRecyclerApplicationRequest request, CancellationToken ct = default)` | `200 OK` `ApiResponse<RecyclerApplicationDetailDto>` (`"MSG-MTH-04"` khi duyệt, `"MSG-MTH-05"` khi từ chối) / `400` / `403` / `404` |

---

## 3. Cấu trúc Dữ liệu: Request DTOs, FluentValidation, Domain Entities & Response DTOs

### 3.1. Request DTOs & Luật `FluentValidation` (`RecyclerOnboardingDtos.cs`, `RecyclerOnboardingValidators.cs`)

| Request DTO | Các trường dữ liệu (`Property: Type`) | Quy tắc `FluentValidation` |
| :--- | :--- | :--- |
| **`ApplyRecyclerUpgradeRequest`** | `FacilityName: string`, `RepresentativeName: string`, `BusinessAddress: string`, `Latitude: double`, `Longitude: double`, `ContactPhone: string`, `OperatingHours: string? = "08:00 - 18:00"`, `Description: string?`, `RecyclerType: string = "Facility"`, `LegalPermitUrl: string`, `BusinessPhotoUrl: string`, `IdentityCardFrontUrl: string?`, `IdentityCardBackUrl: string?`, `BusinessPhotoUrls: List<string>?` | `FacilityName` (`NotEmpty`, `<=150`), `RepresentativeName` (`NotEmpty`, `<=100`), `BusinessAddress` (`NotEmpty`, `<=255`).<br/>`Latitude`: `[-90, 90]` và `NotEqual(0)`. `Longitude`: `[-180, 180]` và `NotEqual(0)`.<br/>`ContactPhone`: `NotEmpty`, `Matches(@"^(0\|\+84)[0-9]{8,10}$")`.<br/>`RecyclerType`: `"Facility"` hoặc `"Individual"`.<br/>Nếu `Individual`: `IdentityCardFrontUrl` & `IdentityCardBackUrl` bắt buộc `NotEmpty`.<br/>Nếu `Facility`: `LegalPermitUrl` bắt buộc `NotEmpty`; nếu `BusinessPhotoUrls == null` thì `BusinessPhotoUrl` bắt buộc `NotEmpty`, còn nếu `BusinessPhotoUrls != null` thì phải đủ đúng `Count == 5` URL khác rỗng. |
| **`VerifyRecyclerApplicationRequest`** | `IsApproved: bool`, `RejectionReason: string?` | Khi `!IsApproved`: `RejectionReason` bắt buộc `NotEmpty` và `MinimumLength(10)` (`BR-MTH-02`). |
| **`RecyclerApplicationFilterRequest`** | `Status: string?`, `Keyword: string?`, `PageNumber: int = 1`, `PageSize: int = 10`, `SortBy: string = "createdAt"`, `SortOrder: string = "asc"` | Lọc `Status` (`Pending`/`Verified`/`Rejected`), từ khóa `Keyword`, `PageSize` giới hạn `1..100` trong Service, `SortOrder = "asc"` (FIFO mặc định). |

### 3.2. Domain Entities & Bảng `ApplicationDbContext` (`DbSet<T>`)

| `DbSet<T>` / Entity | Trường dữ liệu chính | Vai trò trong Module M-02 |
| :--- | :--- | :--- |
| **`RecyclerProfiles` (`RecyclerProfile : BaseAuditableEntity`)** | `UserId: Guid` (FK 1-1 tới `User`), `FacilityName`, `RepresentativeName`, `BusinessAddress`, `Latitude: decimal`, `Longitude: decimal`, `Location: Point?` (`SRID 4326`), `OperatingHours`, `ContactPhone`, `Description`, `LegalPermitUrl`, `BusinessPhotoUrl`, `RecyclerType: RecyclerType`, `IdentityCardFrontUrl`, `IdentityCardBackUrl`, `BusinessPhotoUrlsJson`, `VerificationStatus` (`Pending=1`, `Verified=2`, `Rejected=3`), `ActiveStatus` (`Offline=1`, `Online=2`), `RejectionReason` | Bảng lưu hồ sơ KYB và tọa độ GPS. Cho phép ghi đè cập nhật khi nộp lại từ `Rejected` (`BR-MTH-02`). |
| **`Users` (`User : BaseAuditableEntity`)** | `Id`, `Username`, `Email`, `FullName`, `Role: UserRole`, `Status: UserStatus` | Khi duyệt (`IsApproved = true`), nâng `Role = UserRole.Recycler` và nếu `Status == PendingVerification` chuyển sang `UserStatus.Active`. |
| **`RecyclerPrices` (`RecyclerPrice`)** | `Id`, `RecyclerId`, `WasteCategoryId`, `PricePerKg`, `MinQuantityKg`, `CollectionConditions`, `Status: PriceStatus` | Được `EnsureInitialPricesOnApprovalAsync` tự seed bảng giá khởi tạo khi hồ sơ được duyệt (`BR-MTH-03`). |
| **`WasteCategories` (`WasteCategory`)** | `Code`, `Name`, `StandardBinColor`, `IsRecyclable`, `Status` | Được kiểm tra/seed 5 nhóm tái chế cơ bản trong `EnsureInitialPricesOnApprovalAsync` trước khi tạo `RecyclerPrices`. |

### 3.3. Response DTOs (`RecyclerOnboardingDtos.cs`)

- **`RecyclerDocumentUploadResponseDto`**: `FileUrl: string`, `ObjectKey: string`, `ContentType: string`, `SizeBytes: long`, `UploadedAt: DateTime`.
- **`RecyclerApplicationDetailDto`**: `UserId: Guid`, `Username: string`, `Email: string`, `ApplicantFullName: string`, `CurrentRole: string`, `FacilityName: string`, `RepresentativeName: string?`, `BusinessAddress: string`, `Latitude: decimal`, `Longitude: decimal`, `OperatingHours: string`, `ContactPhone: string`, `Description: string?`, `LegalPermitUrl: string?`, `BusinessPhotoUrl: string?`, `RecyclerType: string`, `IdentityCardFrontUrl: string?`, `IdentityCardBackUrl: string?`, `BusinessPhotoUrls: List<string>`, `VerificationStatus: string`, `ActiveStatus: string`, `RejectionReason: string?`, `SubmittedAt: DateTime`, `ReviewedAt: DateTime?`, `ReviewedBy: string?`.
- **`PagedResult<T>`**: `Items: IReadOnlyList<T>`, `PageNumber: int`, `PageSize: int`, `TotalRecords: int`, `TotalPages: int`, `HasPreviousPage: bool`, `HasNextPage: bool`.

---

## 4. Sơ đồ Tuần tự Luồng Dữ liệu (`mermaid` `sequenceDiagram`)

```mermaid
sequenceDiagram
    autonumber
    actor Citizen
    actor Staff
    participant Ctrl as RecyclerApplicationsController
    participant R2 as CloudflareR2StorageService
    participant Svc as RecyclerOnboardingService
    participant DB as PostgreSQL + PostGIS
    participant Mail as GmailSmtpEmailService
    participant Bus as InMemoryChannelEventBus

    Citizen->>Ctrl: POST /api/v1/recycler-applications/upload-document (file, documentType)
    Ctrl->>Ctrl: Kiểm tra file != null và đuôi ảnh cho facility-photo/cccd-front/cccd-back
    Ctrl->>R2: UploadRecyclerDocumentAsync(stream, fileName, contentType, folderPrefix, ct)
    R2->>R2: Kiểm tra ext (.jpg/.png/.webp/.pdf) & size <= 10MB, ký AWS SigV4 PUT
    R2-->>Ctrl: RecyclerDocumentUploadResponseDto (FileUrl, ObjectKey, SizeBytes)
    Ctrl-->>Citizen: HTTP 200 ApiResponse<RecyclerDocumentUploadResponseDto> ("MSG-GEN-01")

    Citizen->>Ctrl: POST /api/v1/recycler-applications (ApplyRecyclerUpgradeRequest)
    Ctrl->>Ctrl: _applyValidator.ValidateAsync(request) + GetCurrentUserId()
    Ctrl->>Svc: SubmitUpgradeApplicationAsync(userId, request, ct)
    Svc->>DB: Users.Include(RecyclerProfile).FirstOrDefaultAsync(userId)
    Svc->>Svc: Tạo Point(Longitude, Latitude) SRID=4326 + RecyclerKybPhotoHelper.NormalizeFacilityPhotos
    Svc->>DB: Insert hoặc Update RecyclerProfile (VerificationStatus=Pending) -> SaveChangesAsync
    Svc-->>Ctrl: RecyclerApplicationDetailDto
    Ctrl-->>Citizen: HTTP 201 ApiResponse<RecyclerApplicationDetailDto> ("MSG-MTH-03")

    Staff->>Ctrl: PUT /api/v1/recycler-applications/{userId}/verification (VerifyRecyclerApplicationRequest)
    Ctrl->>Ctrl: [HasPermission("VERIFY_RECYCLER")] + _verifyValidator.ValidateAsync(request)
    Ctrl->>Svc: VerifyApplicationAsync(staffUserId, userId, request, ct)
    Svc->>DB: RecyclerProfiles.Include(User).FirstOrDefaultAsync(r => r.UserId == targetUserId)
    alt IsApproved == true
        Svc->>DB: VerificationStatus=Verified, User.Role=Recycler, User.Status=Active, ActiveStatus=Online
        Svc->>DB: EnsureInitialPricesOnApprovalAsync(profile) -> SaveChangesAsync
        Svc->>Mail: SendVerificationNotificationEmailAsync (best-effort BR-NTF-06)
        Svc--)Bus: PublishAsync(SystemNotificationDispatchedEvent("KYB_VERIFICATION"))
        Ctrl-->>Staff: HTTP 200 ApiResponse<RecyclerApplicationDetailDto> ("MSG-MTH-04")
    else IsApproved == false
        Svc->>DB: VerificationStatus=Rejected, RejectionReason, ActiveStatus=Offline -> SaveChangesAsync
        Svc->>Mail: SendVerificationNotificationEmailAsync
        Svc--)Bus: PublishAsync(SystemNotificationDispatchedEvent("KYB_VERIFICATION"))
        Ctrl-->>Staff: HTTP 200 ApiResponse<RecyclerApplicationDetailDto> ("MSG-MTH-05")
    end
```

---

## 5. Luồng Dữ liệu, Gọi Hàm & Trả Kết quả Chi tiết theo Từng Chức năng

### 5.1. Tải Chứng từ & Ảnh Cơ sở KYB lên Cloudflare R2 (`POST /api/v1/recycler-applications/upload-document`)
1. **Đầu vào & Kiểm tra tại Controller:**
   - Endpoint `[AllowAnonymous]`, `[Consumes("multipart/form-data")]`, nhận `IFormFile? file` và `[FromForm] string? documentType = "permit"`.
   - Kiểm tra `file == null || file.Length == 0` $\rightarrow$ trả `400 Bad Request` (`"MSG-GEN-01"`).
   - Chuẩn hóa `normalizedType = (documentType ?? "permit").Trim().ToLowerInvariant()`. Nếu là `"facility-photo"`, `"cccd-front"` hoặc `"cccd-back"`, chỉ cho phép đuôi `.jpg`, `.jpeg`, `.png`, `.webp` (loại bỏ `.pdf`); nếu sai trả `400 Bad Request` (`"MSG-GEN-01"`).
   - Ánh xạ `folderPrefix`:
     - `"facility-photo"` $\rightarrow$ `"recycler-kyb/facility-photos"`
     - `"cccd-front"` / `"cccd-back"` $\rightarrow$ `"recycler-kyb/identity-cards"`
     - Mặc định (`"permit"` / khác) $\rightarrow$ `"recycler-kyb/legal-permits"`
2. **Xử lý trong `CloudflareR2StorageService.UploadRecyclerDocumentAsync`:**
   - Kiểm tra phần mở rộng nằm trong `{ ".jpg", ".jpeg", ".png", ".webp", ".pdf" }`, sao chép stream vào `MemoryStream`, kiểm tra `fileBytes.Length > 0` và `<= 10 * 1024 * 1024` (10 MB). Nếu vi phạm $\rightarrow$ ném `BusinessRuleException("BR-MTH-01", "MSG-GEN-01", ...)`.
   - Sinh `objectKey = $"{cleanPrefix}/{DateTime.UtcNow:yyyy/MM}/{Guid.NewGuid():N}{extension}"` và xác định `ContentType` (`ResolveContentType`).
   - **Chế độ Fallback dev:** Nếu thiếu `CloudflareR2:AccountId` / `AccessKeyId` / `SecretAccessKey`, hoặc chứa placeholder `{R2_` / `"local-dev"`, trả về URL fallback `https://pub-71848fa50a564bf9b27f3607254f44a0.r2.dev/{objectKey}` (hoặc `_publicUrl/{objectKey}`) mà không gọi HTTP ra ngoài.
   - **Ký AWS Signature Version 4:** Tính `payloadHash = SHA256(fileBytes)`, tạo `CanonicalRequest` cho `PUT /{bucket}/{objectKey}`, ký HMAC-SHA256 bằng khóa dẫn xuất `GetSignatureKey(secret, dateStamp, "auto", "s3")`, gắn header `Host`, `x-amz-content-sha256`, `x-amz-date`, `Authorization` và gọi `_httpClient.SendAsync(...)`. Nếu HTTP lỗi $\rightarrow$ ném `BusinessRuleException("BR-MTH-01", "MSG-SYS-500", ...)`.
3. **Đầu ra (`200 OK`):** Trả `ApiResponse<RecyclerDocumentUploadResponseDto>` (`FileUrl`, `ObjectKey`, `ContentType`, `SizeBytes`, `UploadedAt`) với `MessageCode = "MSG-GEN-01"`.

### 5.2. Gửi hoặc Nộp lại Hồ sơ Nâng cấp Cơ sở Thu mua (`POST /api/v1/recycler-applications`)
1. **Validation & Controller:** `ApplyForUpgrade` kiểm tra `ApplyRecyclerUpgradeValidator` (lỗi $\rightarrow$ `400`, `"MSG-GEN-01"`), lấy `userId` từ JWT qua `GetCurrentUserId()`, gọi `_onboardingService.SubmitUpgradeApplicationAsync(userId, request, ct)`.
2. **Xử lý trong `RecyclerOnboardingService.SubmitUpgradeApplicationAsync`:**
   - Truy vấn `_dbContext.Users.Include(u => u.RecyclerProfile).FirstOrDefaultAsync(u => u.Id == userId, ct)`. Không thấy $\rightarrow$ `NotFoundException`.
   - Kiểm tra trạng thái tài khoản: nếu `user.Status is UserStatus.Suspended or UserStatus.Locked` $\rightarrow$ `BusinessRuleException("BR-AUTH-05", "MSG-AUTH-04", ...)`.
   - Kiểm tra hồ sơ hiện có (`existingProfile`):
     - Đang `Verified` $\rightarrow$ `BusinessRuleException("BR-MTH-01", "MSG-MTH-04", ...)`.
     - Đang `Pending` $\rightarrow$ `BusinessRuleException("BR-MTH-01", "MSG-MTH-03", ...)`.
     - Đang `Rejected` $\rightarrow$ cho phép nộp lại (`BR-MTH-02`), cập nhật đè lên bản ghi `existingProfile` hiện có và xóa `RejectionReason = null`.
   - Khởi tạo tọa độ PostGIS `new Point(request.Longitude, request.Latitude) { SRID = 4326 }`.
   - Phân loại `RecyclerKybPhotoHelper.ParseRecyclerType(request.RecyclerType)`:
     - Nếu `Individual`: xóa `LegalPermitUrl = null`, `BusinessPhotoUrl = null`, `BusinessPhotoUrlsJson = null`, chỉ lưu `IdentityCardFrontUrl` & `IdentityCardBackUrl`.
     - Nếu `Facility`: gọi `RecyclerKybPhotoHelper.NormalizeFacilityPhotos(request.BusinessPhotoUrls, request.BusinessPhotoUrl)` để trích ảnh đại diện `primaryPhoto` (phần tử đầu) và chuỗi JSON mảng ảnh `BusinessPhotoUrlsJson`, lưu `LegalPermitUrl`.
   - Đặt `VerificationStatus = VerificationStatus.Pending`, `ActiveStatus = RecyclerActiveStatus.Offline`, gọi `SaveChangesAsync(ct)` và ánh xạ `MapToDetailDto(user, existingProfile)`.
3. **Đầu ra (`201 Created`):** `ApiResponse<RecyclerApplicationDetailDto>.Ok(result, message: "Hồ sơ cơ sở của bạn đang được xem xét...", messageCode: "MSG-MTH-03")`.

### 5.3. Xem Trạng thái Hồ sơ Cá nhân & Hàng chờ Thẩm định của Staff (`GET /me`, `GET /`, `GET /{userId}`)
1. **`GET /api/v1/recycler-applications/me` (`GetMyApplicationAsync`):** Truy vấn `Users.Include(u => u.RecyclerProfile)`; nếu chưa từng nộp hồ sơ $\rightarrow$ ném `NotFoundException` (`404`). Trả `200 OK` (`"MSG-GEN-01"`).
2. **`GET /api/v1/recycler-applications` (`GetApplicationsForStaffAsync`):**
   - Bảo vệ bởi `[Authorize(Roles = "Staff,Admin")]` và `[HasPermission(StaffPermissions.VerifyRecycler)]`.
   - Gọi `EnsureSamplePendingApplicationsAsync(ct)` (dùng `SemaphoreSlim` + cờ static `_sampleApplicationsChecked`) để tự seed 3 hồ sơ mẫu (`Vựa Phế Liệu Hòa Lạc Xanh`, `Vựa Minh Khai Hòa Lạc`, `Anh Tuấn - Thu gom lưu động Quốc Oai`) nếu chưa tồn tại.
   - Truy vấn `RecyclerProfiles.Include(r => r.User).AsNoTracking()`, lọc theo `VerificationStatus` (`filter.Status`) và từ khóa `Keyword` (khớp `FacilityName`, `BusinessAddress`, `ContactPhone`, `User.Email`, `User.FullName`), sắp xếp `OrderBy(CreatedAt)` (FIFO mặc định) hoặc `OrderByDescending(CreatedAt)` nếu `SortOrder == "desc"`, phân trang `Skip/Take` với `pageSize` kẹp trong `[1, 100]`.
3. **`GET /api/v1/recycler-applications/{userId:guid}` (`GetApplicationByUserIdAsync`):** Truy vấn `RecyclerProfiles.Include(r => r.User).AsNoTracking().FirstOrDefaultAsync(r => r.UserId == targetUserId, ct)`. Không thấy $\rightarrow$ `NotFoundException`.

### 5.4. Phê duyệt hoặc Từ chối Hồ sơ KYB (`PUT /api/v1/recycler-applications/{userId:guid}/verification`)
1. **Validation & RBAC:** Bảo vệ bởi `VERIFY_RECYCLER`; kiểm tra `VerifyRecyclerApplicationValidator` (nếu `!IsApproved` thì `RejectionReason` tối thiểu 10 ký tự; lỗi trả `400` với `MessageCode = "MSG-MTH-05"`).
2. **Xử lý trong `RecyclerOnboardingService.VerifyApplicationAsync`:**
   - Truy vấn `RecyclerProfiles.Include(r => r.User).FirstOrDefaultAsync(r => r.UserId == targetUserId, ct)`. Không thấy $\rightarrow$ `NotFoundException`.
   - Kiểm tra trạng thái hiện tại bắt buộc là `VerificationStatus.Pending`; nếu khác $\rightarrow$ `BusinessRuleException("BR-MTH-01", "MSG-GEN-01", ...)`.
   - Kiểm tra lại `if (!request.IsApproved && string.IsNullOrWhiteSpace(request.RejectionReason))` $\rightarrow$ `BusinessRuleException("BR-MTH-02", "MSG-MTH-05", ...)`.
   - **Nhánh Phê duyệt (`request.IsApproved == true`):**
     - Gán `profile.VerificationStatus = VerificationStatus.Verified`, `RejectionReason = null`, bảo đảm `profile.Location` có `Point` `SRID = 4326`.
     - Nâng cấp tài khoản: `profile.User.Role = UserRole.Recycler`; nếu `User.Status == UserStatus.PendingVerification` chuyển thành `UserStatus.Active` (`BR-MTH-03`).
     - Gọi `EnsureInitialPricesOnApprovalAsync(profile, ct)`: nếu chưa có dòng giá nào trong `RecyclerPrices`, tự động đảm bảo 5 danh mục tái chế (`plastic`, `paper`, `glass`, `metal`, `cardboard`) tồn tại trong `WasteCategories`, phân tích từ khóa trong `profile.Description` (hoặc mặc định `plastic`, `paper`, `metal`) để tạo sẵn `RecyclerPrice` (`Status = PriceStatus.Active`) với giá tham chiếu.
     - Bật `profile.ActiveStatus = RecyclerActiveStatus.Online` để cơ sở hiển thị ngay trên bản đồ tìm kiếm.
   - **Nhánh Từ chối (`request.IsApproved == false`):**
     - Gán `profile.VerificationStatus = VerificationStatus.Rejected`, `profile.RejectionReason = request.RejectionReason!.Trim()`, `profile.ActiveStatus = RecyclerActiveStatus.Offline`.
   - Gọi `await _dbContext.SaveChangesAsync(ct)`.
   - **Side-effects (Email + EventBus):**
     - Gọi `SendVerificationNotificationEmailAsync` gửi email thông báo kết quả (bọc `try-catch` theo `BR-NTF-06`).
     - Gọi `_eventBus.PublishAsync(new SystemNotificationDispatchedEvent(targetUserId, ..., "KYB_VERIFICATION", "RecyclerProfile", profile.Id), ct)` để `EventBackgroundWorker` lưu `Notification` và đẩy SignalR tới người nộp hồ sơ.
3. **Đầu ra & JSON trả về (`200 OK`, `MessageCode = "MSG-MTH-04"` khi duyệt / `"MSG-MTH-05"` khi từ chối):**
```json
{
  "success": true,
  "messageCode": "MSG-MTH-04",
  "message": "Hồ sơ cơ sở của bạn đã được duyệt và hiện hiển thị với người dùng.",
  "data": {
    "userId": "99999999-3333-4444-8888-333333333333",
    "username": "applicant_hoalacxanh",
    "email": "hoalacxanh@thugom.vn",
    "applicantFullName": "Lê Văn Hòa",
    "currentRole": "Recycler",
    "facilityName": "Vựa Phế Liệu Hòa Lạc Xanh",
    "recyclerType": "Facility",
    "verificationStatus": "Verified",
    "activeStatus": "Online",
    "rejectionReason": null,
    "businessPhotoUrls": ["https://pub-.../3582058f.jpg"]
  }
}
```

---

## 6. Giao tiếp Liên Module & Tổng hợp `BR-*` / `MSG-*`

### 6.1. Giao tiếp Liên Module (Inter-Module Communication)

| Hướng giao tiếp | Thành phần / Module liên kết | Cơ chế & Mục đích |
| :--- | :--- | :--- |
| **M-02 $\rightarrow$ M-04 / M-05** | `RecyclerProfiles`, `RecyclerPrices`, `WasteCategories` | Khi `VerifyApplicationAsync` duyệt hồ sơ, dữ liệu `RecyclerProfile` (`VerificationStatus = Verified`, `ActiveStatus = Online`, `Location` PostGIS) và `RecyclerPrices` trở thành nguồn dữ liệu đầu vào để `M-04` (`RecyclerManagementService`) quản lý tiếp và `M-05` (`GeoMatchingService`) tìm kiếm theo bán kính `ST_DWithin`. |
| **M-02 $\rightarrow$ M-01** | `Users.Role`, `Users.Status`, `IEmailService` | Phê duyệt KYB nâng `User.Role` từ `Citizen` lên `Recycler`; đồng thời tái sử dụng `IEmailService` (`GmailSmtpEmailService`) và `RecyclerKybPhotoHelper` (chia sẻ nội bộ giữa `AuthService` và `RecyclerOnboardingService`). |
| **M-02 $\rightarrow$ Notification (`EventBus`)** | `IEventBus.PublishAsync(SystemNotificationDispatchedEvent)` | Phát thông báo `"KYB_VERIFICATION"` tới `EventBackgroundWorker` $\rightarrow$ `NotificationService` $\rightarrow$ `NotificationHub` (`/hubs/notifications`) cập nhật realtime cho người nộp hồ sơ. |
| **M-02 $\rightarrow$ Cloudflare R2** | `IFileStorageService` (`CloudflareR2StorageService`) | Ký AWS SigV4 lưu ảnh kho bãi, CCCD và giấy phép kinh doanh lên R2 Object Storage. Dịch vụ này cũng được dùng chung bởi `M-03`, `M-08`, `M-14`. |

### 6.2. Tổng hợp Quy tắc Nghiệp vụ (`BR-*`) & Mã Thông điệp (`MSG-*`)

- **Business Rules:** `BR-AUTH-05` (Chặn user bị khóa/đình chỉ nộp hồ sơ), `BR-MTH-01` (Kiểm tra tọa độ, chứng từ R2 <= 10MB, phân nhánh `Facility` vs `Individual`, chỉ thẩm định hồ sơ `Pending`), `BR-MTH-02` (Từ chối bắt buộc có `RejectionReason >= 10` ký tự và cho phép nộp lại trên hồ sơ `Rejected`), `BR-MTH-03` (Nâng Role `Recycler`, seed `RecyclerPrices` mặc định, bật `Online` khi duyệt), `BR-NTF-02` & `BR-NTF-06` (Gửi email & thông báo fault-tolerant).
- **Message Codes:** `MSG-GEN-01`, `MSG-AUTH-04`, `MSG-MTH-03`, `MSG-MTH-04`, `MSG-MTH-05`, `MSG-ADM-04`, `MSG-NOT-FOUND`, `MSG-SYS-500`.
