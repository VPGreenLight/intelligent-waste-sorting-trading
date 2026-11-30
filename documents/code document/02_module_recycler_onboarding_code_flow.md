# TÀI LIỆU LUỒNG CODE MODULE M-02: ĐĂNG KÝ & THẨM ĐỊNH CƠ SỞ THU MUA (RECYCLER ONBOARDING & KYB)

**Mã Module:** `M-02` (`FE-04`: `U-05`, `S-04`)  
**Vai trò tham gia (RBAC):** `Public` (`upload-document`), `Authenticated Citizen` (`POST /`, `GET /me`), `Staff / Admin` có quyền `VERIFY_RECYCLER` (`GET /`, `GET /{userId}`, `PUT /{userId}/verification`).

---

## 1. Bản đồ Thành phần Mã nguồn theo Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `RecyclerApplicationsController` | `Ecolink.WebApi/Controllers/RecyclerApplicationsController.cs` |
| **`Ecolink.Application`** | `IRecyclerOnboardingService`, `IFileStorageService`, `RecyclerOnboardingDtos`, `ApplyRecyclerUpgradeValidator`, `VerifyRecyclerApplicationValidator` | `Ecolink.Application/Interfaces/IRecyclerOnboardingService.cs`, `ApplicationInterfaces.cs`, `Dtos/RecyclerOnboardingDtos.cs`, `Validators/RecyclerOnboardingValidators.cs` |
| **`Ecolink.Infrastructure`** | `RecyclerOnboardingService`, `RecyclerKybPhotoHelper`, `CloudflareR2StorageService`, `GmailSmtpEmailService` | `Ecolink.Infrastructure/Services/RecyclerOnboardingService.cs`, `CloudflareR2StorageService.cs` |
| **`Ecolink.Domain`** | `RecyclerProfile`, `User`, `RecyclerPrice`, `VerificationStatus`, `StaffPermissions.VerifyRecycler` | `Ecolink.Domain/Entities/AuthEntities.cs`, `Ecolink.Domain/Constants/StaffPermissions.cs` |

---

## 2. Sơ đồ Luồng Nộp hồ sơ KYB & Thẩm định

```mermaid
sequenceDiagram
    autonumber
    actor Citizen
    actor Staff
    participant Ctrl as RecyclerApplicationsController
    participant R2 as CloudflareR2StorageService
    participant Svc as RecyclerOnboardingService
    participant DB as PostgreSQL + PostGIS
    participant Bus as IEventBus
    participant Mail as GmailSmtpEmailService

    Citizen->>Ctrl: POST /api/v1/recycler-applications/upload-document (Multipart <= 10MB)
    Ctrl->>R2: UploadRecyclerDocumentAsync (AWS SigV4 PUT -> R2)
    R2-->>Ctrl: RecyclerDocumentUploadResponseDto (Public URL)

    Citizen->>Ctrl: POST /api/v1/recycler-applications (ApplyRecyclerUpgradeRequest)
    Ctrl->>Svc: SubmitUpgradeApplicationAsync(userId, request)
    Svc->>DB: Lưu RecyclerProfile (VerificationStatus.Pending, Point(lng, lat) SRID=4326)
    Ctrl-->>Citizen: HTTP 201 (MSG-MTH-03)

    Staff->>Ctrl: PUT /api/v1/recycler-applications/{userId}/verification ([HasPermission("VERIFY_RECYCLER")])
    Ctrl->>Svc: VerifyApplicationAsync(staffId, userId, request)
    alt Approved (IsApproved = true)
        Svc->>DB: Nâng User.Role = Recycler, VerificationStatus = Verified, ActiveStatus = Online
        Svc->>DB: Seed bảng giá ban đầu (EnsureInitialPricesOnApprovalAsync)
        Svc--)Bus: Publish "KYB_VERIFICATION" (ReferenceType = "RecyclerProfile")
        Svc->>Mail: SendEmailAsync thông báo duyệt thành công
        Ctrl-->>Staff: HTTP 200 (MSG-MTH-04)
    else Rejected (IsApproved = false, RejectionReason >= 10 ký tự)
        Svc->>DB: VerificationStatus = Rejected + RejectionReason (cho phép nộp lại theo BR-MTH-02)
        Svc--)Bus: Publish "KYB_VERIFICATION"
        Svc->>Mail: SendEmailAsync thông báo từ chối
        Ctrl-->>Staff: HTTP 200 (MSG-MTH-05)
    end
```

---

## 3. Chi tiết Luồng Code Từng Chức năng Cốt lõi

### 3.1. Upload Tài liệu & Ảnh KYB (`CloudflareR2StorageService`)
1. `POST /api/v1/recycler-applications/upload-document` (`[AllowAnonymous]`, `[Consumes("multipart/form-data")]`) tiếp nhận `documentType` (`permit`, `facility-photo`, `cccd-front`, `cccd-back`).
2. Các loại ảnh (`facility-photo`, `cccd-front`, `cccd-back`) bị giới hạn đuôi `.jpg`, `.jpeg`, `.png`, `.webp`; tài liệu `permit` cho phép thêm `.pdf`, kích thước tối đa **10 MB**.
3. `CloudflareR2StorageService.UploadRecyclerDocumentAsync` ký request bằng thuật toán **AWS Signature v4** gửi HTTP `PUT` lên Cloudflare R2 (`https://{accountId}.r2.cloudflarestorage.com/{bucketName}/{objectKey}`). Trong môi trường `local-dev` không có cấu hình R2, trả về mock R2 URL an toàn.

### 3.2. Nộp hồ sơ nâng cấp Cơ sở Thu mua (`ApplyForUpgrade` $\rightarrow$ `SubmitUpgradeApplicationAsync`)
1. **Validation (`ApplyRecyclerUpgradeValidator`):**
   - Kiểm tra tọa độ `Latitude != 0`, `Longitude != 0`, số điện thoại chuẩn Việt Nam.
   - Phân nhánh theo loại hình (`RecyclerType`):
     - **`Facility` (Doanh nghiệp/Vựa lớn):** Bắt buộc có `LegalPermitUrl` và danh sách 5 ảnh cơ sở (`BusinessPhotoUrls` hoặc `BusinessPhotoUrl`).
     - **`Individual` (Cá nhân/Điểm gom nhỏ):** Bắt buộc có ảnh CCCD mặt trước (`IdentityCardFrontUrl`) và mặt sau (`IdentityCardBackUrl`).
2. **Lưu trữ & Khởi tạo Không gian (`RecyclerOnboardingService`):**
   - Nếu người dân từng bị từ chối (`VerificationStatus.Rejected`), cho phép nộp lại cập nhật trên chính `RecyclerProfile` đó (`BR-MTH-02`).
   - Ánh xạ ảnh thông qua `RecyclerKybPhotoHelper`, tạo tọa độ địa lý PostGIS `new Point(lng, lat) { SRID = 4326 }`.
   - Trả về `201 Created` (`MSG-MTH-03`).

### 3.3. Danh sách, Chi tiết & Phê duyệt Hồ sơ (`VerifyApplicationAsync`)
- **Truy vấn hàng chờ (`GetApplicationsForStaffAsync`):** Lọc theo trạng thái/từ khóa, trả về `PagedResult<RecyclerApplicationDetailDto>` (tự seed 3 hồ sơ mẫu chờ duyệt một lần qua `EnsureSamplePendingApplicationsAsync` nếu dữ liệu trống).
- **Xử lý Phê duyệt / Từ chối (`PUT /api/v1/recycler-applications/{userId:guid}/verification`):**
  - Bảo vệ bằng `[Authorize(Roles = "Staff,Admin")]` và `[HasPermission(StaffPermissions.VerifyRecycler)]`.
  - **Phê duyệt (`IsApproved == true`):** Đặt `VerificationStatus = Verified`, `ActiveStatus = Online`, nâng `User.Role = UserRole.Recycler`, `User.Status = UserStatus.Active`, khởi tạo sẵn một số mức giá mặc định qua `EnsureInitialPricesOnApprovalAsync`. Trả mã `MSG-MTH-04`.
  - **Từ chối (`IsApproved == false`):** Bắt buộc có `RejectionReason` tối thiểu 10 ký tự (`VerifyRecyclerApplicationValidator` - `BR-MTH-02`), cập nhật `VerificationStatus = Rejected`. Trả mã `MSG-MTH-05`.
  - **Tác dụng phụ:** Đẩy thông báo `SystemNotificationDispatchedEvent` (`NotificationType = "KYB_VERIFICATION"`, `ReferenceType = "RecyclerProfile"`) qua `IEventBus` và gửi email kết quả best-effort (`BR-NTF-06`).

---

## 4. Tổng hợp Quy tắc Nghiệp vụ & Mã Thông điệp (`BR-*`, `MSG-*`)

- **Business Rules:** `BR-AUTH-05`, `BR-MTH-01` (Thông tin/tọa độ & định dạng tài liệu KYB), `BR-MTH-02` (Lý do từ chối & cho phép nộp lại), `BR-MTH-03` (Nâng Role Recycler khi duyệt), `BR-NTF-02`, `BR-NTF-06` (Fault-tolerant email).
- **Message Codes:** `MSG-AUTH-04`, `MSG-MTH-03`, `MSG-MTH-04`, `MSG-MTH-05`, `MSG-GEN-01`, `MSG-SYS-500`.
