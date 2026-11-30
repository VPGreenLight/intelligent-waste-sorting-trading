# TÀI LIỆU LUỒNG CODE MODULE M-14: QUẢN TRỊ NỘI DUNG & QUY TRÌNH DUYỆT BLOG (BLOG & CONTENT MANAGEMENT)

**Mã Module:** `M-14` (`FE-16`: `S-08`, `A-09`, `Public Blog`)  
**Vai trò tham gia (RBAC):**
- `Public / [AllowAnonymous]` (`PublicBlogController`): đọc danh sách bài đã duyệt & chi tiết theo `slug`.
- `Staff / Admin` có `[HasPermission(StaffPermissions.ManageBlog)]` (`MANAGE_BLOG`) (`StaffBlogController`): upload ảnh R2, soạn/sửa/nộp/thu hồi/xóa bài nháp của chính mình.
- `Admin Only` (`[Authorize(Roles = "Admin")]`) (`AdminBlogController`): xem hàng đợi `Pending_Approval`, xem chi tiết kiểm duyệt, phê duyệt xuất bản hoặc từ chối kèm góp ý.
- *Ghi chú định tuyến:* Mọi endpoint của cả 3 controller đều hỗ trợ song song đường dẫn chuẩn mới `/blogs` và alias cũ `/blog-posts`.

---

## 1. Bản đồ Thành phần Mã nguồn & Kiến trúc Class / Dependency Injection

### 1.1. Phân bổ tệp mã nguồn theo Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `PublicBlogController`, `StaffBlogController`, `AdminBlogController` | `Ecolink.WebApi/Controllers/PublicBlogController.cs`, `StaffBlogController.cs`, `AdminBlogController.cs` |
| **`Ecolink.Application`** | `IBlogPostService`, `IFileStorageService`, `IAuditLogService`, `INotificationRealtimeNotifier`, `ICurrentUserService` | `Ecolink.Application/Interfaces/IBlogPostService.cs`, `IGovernanceServices.cs` |
| **`Ecolink.Application` (DTOs & Validators)** | `BlogDtos` (`SaveBlogPostRequest`, `RejectBlogPostRequest`, `ReviewBlogPostRequest`, `BlogMediaUploadResponseDto`, `BlogPostSummaryDto`, `BlogPostDto`, `PublicBlogPostDto`, `BlogPagedResult<T>`), `SaveBlogPostRequestValidator`, `RejectBlogPostRequestValidator`, `ReviewBlogPostRequestValidator` | `Ecolink.Application/Dtos/BlogDtos.cs`, `Validators/BlogAndGamificationValidators.cs` |
| **`Ecolink.Infrastructure`** | `BlogPostService`, `CloudflareR2StorageService`, `AuditLogService`, `SignalRNotificationNotifier`, `BlogPostConfiguration` | `Ecolink.Infrastructure/Services/BlogPostService.cs`, `CloudflareR2StorageService.cs`, `AuditLogService.cs`, `Data/Configurations/BlogPostConfiguration.cs` |
| **`Ecolink.Domain`** | `BlogPost`, `BlogPostStatus`, `Notification`, `AuditLog`, `User`, `StaffPermissions.ManageBlog` | `Ecolink.Domain/Entities/BlogPost.cs`, `Domain/Enums/BlogPostStatus.cs`, `Constants/StaffPermissions.cs` |

### 1.2. Kiến trúc Dependency Injection & Quan hệ phụ thuộc Class

Đăng ký DI trong `Ecolink.Infrastructure.DependencyInjection.AddInfrastructureServices` & `Program.cs`:
- `AddScoped<IBlogPostService, BlogPostService>()`
- `AddHttpClient<IFileStorageService, CloudflareR2StorageService>()`
- `AddScoped<IAuditLogService, AuditLogService>()`
- `INotificationRealtimeNotifier` được đăng ký tại `Ecolink.WebApi` (`SignalRNotificationNotifier`) để đẩy trực tiếp qua SignalR `NotificationHub`.

```mermaid
flowchart LR
    subgraph WebApi["Ecolink.WebApi (Controllers & SignalR)"]
        PBC["PublicBlogController"]
        SBC["StaffBlogController"]
        ABC["AdminBlogController"]
        SRN["SignalRNotificationNotifier"]
        HUB["NotificationHub"]
    end

    subgraph App["Ecolink.Application (Contracts & Validators)"]
        IBPS["IBlogPostService"]
        VAL["Blog Validators (3 classes)"]
    end

    subgraph Infra["Ecolink.Infrastructure (Services & DB)"]
        BPS["BlogPostService"]
        R2["CloudflareR2StorageService"]
        ALS["AuditLogService"]
        DB["ApplicationDbContext (PostgreSQL)"]
    end

    PBC --> IBPS
    SBC --> IBPS
    SBC --> R2
    SBC --> VAL
    ABC --> IBPS
    ABC --> VAL

    IBPS -.-> BPS
    BPS --> DB
    BPS --> ALS
    BPS --> SRN
    SRN --> HUB
```

### 1.3. Chi tiết Constructor Parameters từng lớp

| Lớp | Constructor Parameters | Trách nhiệm chính |
| :--- | :--- | :--- |
| **`PublicBlogController`** | `IBlogPostService service` | Trả danh sách bài đã duyệt (`Approved`) và chi tiết bài viết công khai theo `slug`. |
| **`StaffBlogController`** | `IBlogPostService service`, `ICurrentUserService currentUser`, `IFileStorageService fileStorage`, `IValidator<SaveBlogPostRequest> saveValidator` | Upload ảnh bìa/minh họa lên R2 (`blog-media`), quản lý bài viết cá nhân của Staff (`S-08`): tạo nháp, sửa, nộp duyệt, thu hồi, xóa nháp. |
| **`AdminBlogController`** | `IBlogPostService service`, `ICurrentUserService currentUser`, `IValidator<ReviewBlogPostRequest> reviewValidator`, `IValidator<RejectBlogPostRequest> rejectValidator` | Quản lý hàng đợi duyệt bài (`A-09`), xem chi tiết bài chờ duyệt, phê duyệt xuất bản hoặc từ chối kèm góp ý qua endpoint hợp nhất `PATCH .../review` hoặc các endpoint riêng `POST .../approve`, `POST .../reject`. |
| **`BlogPostService`** | `ApplicationDbContext db`, `ILogger<BlogPostService> logger`, `IAuditLogService? auditLog = null`, `INotificationRealtimeNotifier? realtimeNotifier = null` | Thực thi quy trình Maker-Checker 4 trạng thái, chuẩn hóa slug tiếng Việt không dấu & retry trùng slug, seed idempotent 6 bài viết mặc định, cập nhật nguyên tử bằng `ExecuteUpdateAsync`, ghi `AuditLog` (`BLOG_APPROVE`/`BLOG_REJECT`), lưu `Notification` và đẩy realtime SignalR. |

---

## 2. Bảng Ánh xạ Toàn bộ API Endpoints ↔ Controller ↔ Service ↔ Kết quả Trả về

| STT | HTTP & Route (kèm Alias `/blog-posts`) | RBAC / Attribute | Hàm Controller (`Ecolink.WebApi`) | Hàm Service (`IBlogPostService` / `BlogPostService`) | HTTP Status & `ApiResponse<T>` / `MessageCode` |
| :---: | :--- | :--- | :--- | :--- | :--- |
| - | `GET /api/v1/blogs` (`GET /api/v1/blog-posts`) | `[AllowAnonymous]` | `PublicBlogController.List(string? search, string? tag, int page, int pageSize, CancellationToken ct)` | `ListPublishedAsync(search, tag, page, pageSize, ct)` | `200 OK`: `ApiResponse<BlogPagedResult<BlogPostSummaryDto>>` |
| - | `GET /api/v1/blogs/{slug}` (`GET /api/v1/blog-posts/{slug}`) | `[AllowAnonymous]` | `PublicBlogController.GetBySlug(string slug, CancellationToken ct)` | `GetPublishedBySlugAsync(slug, ct)` | `200 OK`: `ApiResponse<PublicBlogPostDto>`; `404` (`MSG-NOT-FOUND`) |
| 142 | `POST /api/v1/staff/blogs/upload-media` (`.../blog-posts/upload-media`) | `[HasPermission("MANAGE_BLOG")]` | `StaffBlogController.UploadMedia(IFormFile? file, CancellationToken ct)` | `IFileStorageService.UploadRecyclerDocumentAsync(..., "blog-media", ct)` | `200 OK`: `ApiResponse<BlogMediaUploadResponseDto>` (`MSG-GEN-01`); `400` (`MSG-AUTH-02` / `MSG-NTF-03` / `MSG-CLS-01`) |
| - | `GET /api/v1/staff/blogs` (`.../blog-posts`) | `[HasPermission("MANAGE_BLOG")]` | `StaffBlogController.List(string? status, string? search, int page, int pageSize, CancellationToken ct)` | `ListMineAsync(StaffId, status, search, page, pageSize, ct)` | `200 OK`: `ApiResponse<BlogPagedResult<BlogPostSummaryDto>>` |
| - | `GET /api/v1/staff/blogs/{id:guid}` (`.../blog-posts/{id:guid}`) | `[HasPermission("MANAGE_BLOG")]` | `StaffBlogController.GetById(Guid id, CancellationToken ct)` | `GetMineAsync(StaffId, id, ct)` | `200 OK`: `ApiResponse<BlogPostDto>`; `404` |
| - | `POST /api/v1/staff/blogs` (`.../blog-posts`) | `[HasPermission("MANAGE_BLOG")]` | `StaffBlogController.Create([FromBody] SaveBlogPostRequest request, CancellationToken ct)` | `CreateAsync(StaffId, request, ct)` | `201 Created`: `ApiResponse<BlogPostDto>` (`MSG-ADM-06` nếu nộp duyệt; hoặc message `"Đã lưu bản nháp."`) |
| - | `PUT /api/v1/staff/blogs/{id:guid}` (`.../blog-posts/{id:guid}`) | `[HasPermission("MANAGE_BLOG")]` | `StaffBlogController.Update(Guid id, [FromBody] SaveBlogPostRequest request, CancellationToken ct)` | `UpdateAsync(StaffId, id, request, ct)` | `200 OK`: `ApiResponse<BlogPostDto>` (`MSG-ADM-06` hoặc `"Đã lưu bản nháp."`) |
| - | `POST /api/v1/staff/blogs/{id:guid}/submit` (`.../blog-posts/{id:guid}/submit`) | `[HasPermission("MANAGE_BLOG")]` | `StaffBlogController.Submit(Guid id, CancellationToken ct)` | `SubmitAsync(StaffId, id, ct)` | `200 OK`: `ApiResponse<BlogPostDto>` (`MSG-ADM-06`) |
| - | `POST /api/v1/staff/blogs/{id:guid}/recall` (`.../blog-posts/{id:guid}/recall`) | `[HasPermission("MANAGE_BLOG")]` | `StaffBlogController.Recall(Guid id, CancellationToken ct)` | `RecallAsync(StaffId, id, ct)` | `200 OK`: `ApiResponse<BlogPostDto>` |
| - | `DELETE /api/v1/staff/blogs/{id:guid}` (`.../blog-posts/{id:guid}`) | `[HasPermission("MANAGE_BLOG")]` | `StaffBlogController.Delete(Guid id, CancellationToken ct)` | `DeleteAsync(StaffId, id, ct)` | `200 OK`: `ApiResponse<object>` |
| 148 | `GET /api/v1/admin/blogs/pending` (`.../blog-posts/queue`) | `[Authorize(Roles = "Admin")]` | `AdminBlogController.Queue(string? search, string? sort, int page, int pageSize, CancellationToken ct)` | `ListQueueAsync(search, sort, page, pageSize, ct)` | `200 OK`: `ApiResponse<BlogPagedResult<BlogPostSummaryDto>>` |
| - | `GET /api/v1/admin/blogs/{id:guid}` (`.../blog-posts/{id:guid}`) | `[Authorize(Roles = "Admin")]` | `AdminBlogController.GetById(Guid id, CancellationToken ct)` | `GetForReviewAsync(id, ct)` | `200 OK`: `ApiResponse<BlogPostDto>`; `404` |
| 149 | `PATCH /api/v1/admin/blogs/{id:guid}/review` (`.../blog-posts/{id:guid}/review`) | `[Authorize(Roles = "Admin")]` | `AdminBlogController.Review(Guid id, [FromBody] ReviewBlogPostRequest request, CancellationToken ct)` | `ApproveAsync(AdminId, id, ct)` hoặc `RejectAsync(AdminId, id, feedback, ct)` | `200 OK`: `ApiResponse<BlogPostDto>` (`MSG-ADM-05` khi Approve) |
| - | `POST /api/v1/admin/blogs/{id:guid}/approve` (`.../blog-posts/{id:guid}/approve`) | `[Authorize(Roles = "Admin")]` | `AdminBlogController.Approve(Guid id, CancellationToken ct)` | `ApproveAsync(AdminId, id, ct)` | `200 OK`: `ApiResponse<BlogPostDto>` (`MSG-ADM-05`) |
| - | `POST /api/v1/admin/blogs/{id:guid}/reject` (`.../blog-posts/{id:guid}/reject`) | `[Authorize(Roles = "Admin")]` | `AdminBlogController.Reject(Guid id, [FromBody] RejectBlogPostRequest request, CancellationToken ct)` | `RejectAsync(AdminId, id, request.Feedback, ct)` | `200 OK`: `ApiResponse<BlogPostDto>` |

---

## 3. Cấu trúc Dữ liệu: Request DTOs, FluentValidation, Domain Entities & Response DTOs

### 3.1. Request DTOs & Luật FluentValidation

1. **`SaveBlogPostRequest`** (`SaveBlogPostRequestValidator`):
   - `string Title`: `NotEmpty()`, sau `Trim()` dài `10..150` ký tự.
   - `string? Summary`: `MaximumLength(500)`.
   - `string? Content`: `MaximumLength(200000)`.
   - `string? CoverImageUrl`: `MaximumLength(1000)`.
   - `List<string>? Tags`: tối đa `5` thẻ (`tags == null || tags.Count <= 5`); bên trong `BlogPostService.Normalize` kiểm tra thêm mỗi thẻ khớp Regex `^[\p{L}\p{N}][\p{L}\p{N} \-]{0,28}[\p{L}\p{N}]$` (2–30 ký tự).
   - `bool SubmitForApproval`: khi `true`, bắt buộc `CoverImageUrl` và `Content` không được rỗng.
2. **`RejectBlogPostRequest`** (`RejectBlogPostRequestValidator`):
   - `string Feedback`: bắt buộc `!string.IsNullOrWhiteSpace(f)`, `MaximumLength(2000)`.
3. **`ReviewBlogPostRequest`** (`ReviewBlogPostRequestValidator`):
   - `string? Action`, `bool? Approve`, `string? Feedback`
   - Rules: `(Approve.HasValue && Action trống)` hoặc `Action` thuộc `{"approve", "approved", "publish", "published", "reject", "rejected"}`; khi từ chối bắt buộc có `Feedback` (`NotEmpty`, `MaximumLength(2000)`).

### 3.2. Domain Entities & Bảng PostgreSQL trong `ApplicationDbContext`

| Entity & `DbSet<T>` | Bảng PostgreSQL | Thuộc tính chính & Ràng buộc DB |
| :--- | :--- | :--- |
| **`BlogPost`** (`BlogPosts`) | `blog_posts` | `Id` (`post_id`), `AuthorId` (`author_staff_id`, FK `Users`), `Title` (`varchar(250)`), `Slug` (`varchar(280)`, Unique `ux_blog_posts_slug`), `Summary`, `Content`, `CoverImageUrl`, `Tags` (chuỗi JSON, mặc định `"[]"`), `Status` (`BlogPostStatus` lưu DB dạng chuỗi: `Draft`, `Pending_Approval`, `Approved`, `Rejected`), `ApprovedByAdminId` (FK `Users`), `RejectionReason`, `SubmittedAt`, `ApprovedAt`, `PublishedAt`, `CreatedAt`, `UpdatedAt`. Indexes: `ux_blog_posts_slug`, `ix_blog_posts_status_published`, `ix_blog_posts_author_status`. |
| **`Notification`** (`Notifications`) | `notifications` | `Id` (`notification_id`), `UserId`, `Title`, `Message`, `NotificationType` (`"SYSTEM"`), `ReferenceType` (`"BlogPost"`), `ReferenceId` (`postId`), `IsRead`, `ReadAt`, `CreatedAt`. |
| **`AuditLog`** (`AuditLogs`) | `audit_logs` | Ghi nhận `BLOG_APPROVE` và `BLOG_REJECT` (`BR-ADM-05`). |

### 3.3. Response DTOs

- **`BlogMediaUploadResponseDto`**: `Url`, `FileUrl`, `ObjectKey`, `ContentType`, `SizeBytes`.
- **`BlogPostSummaryDto`**: `Id`, `Title`, `Slug`, `Summary`, `CoverImageUrl`, `Tags` (`List<string>`), `Status` (`"Draft"` \| `"Pending_Approval"` \| `"Approved"`), `Author` (`BlogAuthorDto`: `Id`, `FullName`), `SubmittedAt`, `PublishedAt`, `CreatedAt`, `UpdatedAt`.
- **`BlogPostDto`** (kế thừa `BlogPostSummaryDto`): `Content`, `RejectionReason`, `ApprovedAt`, `CanEdit`, `CanSubmit`, `CanRecall`, `CanDelete`.
- **`PublicBlogPostDto`**: `Id`, `Title`, `Slug`, `Summary`, `Content`, `CoverImageUrl`, `Tags`, `AuthorName`, `PublishedAt`.
- **`BlogPagedResult<T>`**: `Items`, `Page`, `PageSize`, `TotalCount`.

---

## 4. Sơ đồ Trạng thái & Tuần tự Luồng Dữ liệu

### 4.1. Sơ đồ Chuyển trạng thái Maker-Checker (`BlogPostStatus`)

```mermaid
stateDiagram-v2
    [*] --> Draft: Staff CreateAsync / Save Draft
    Draft --> PendingApproval: Staff SubmitAsync / Create(SubmitForApproval=true)
    PendingApproval --> Draft: Staff RecallAsync (Thu hồi về nháp)
    PendingApproval --> Approved: Admin ApproveAsync / PATCH review(approve)
    PendingApproval --> Draft: Admin RejectAsync (Ghi RejectionReason & trả về Draft)
    Approved --> [*]: Công khai tại GET /api/v1/blogs/{slug}
```

### 4.2. Sơ đồ Tuần tự Luồng Dữ liệu (Sequence Diagram)

```mermaid
sequenceDiagram
    autonumber
    actor Staff as Staff (MANAGE_BLOG)
    actor Admin
    actor Public as Guest / Reader
    participant StaffCtrl as StaffBlogController
    participant AdminCtrl as AdminBlogController
    participant PubCtrl as PublicBlogController
    participant Svc as BlogPostService
    participant R2 as CloudflareR2StorageService
    participant Audit as AuditLogService
    participant RT as INotificationRealtimeNotifier
    participant DB as ApplicationDbContext

    Staff->>StaffCtrl: POST /api/v1/staff/blogs/upload-media (<= 5MB)
    StaffCtrl->>R2: UploadRecyclerDocumentAsync(..., "blog-media")
    R2-->>StaffCtrl: BlogMediaUploadResponseDto

    Staff->>StaffCtrl: POST /api/v1/staff/blogs (SaveBlogPostRequest)
    StaffCtrl->>Svc: CreateAsync(staffId, request)
    Svc->>Svc: Normalize() + Slugify() + UniqueSlugAsync()
    Svc->>DB: SaveWithSlugRetryAsync() -> Draft
    opt SubmitForApproval == true
        Svc->>Svc: SubmitCoreAsync -> Draft -> PendingApproval + NotifyAdminsAsync()
        Svc->>RT: PushNotificationAsync() tới các Admin Active
    end
    StaffCtrl-->>Staff: HTTP 201 BlogPostDto (MSG-ADM-06 nếu đã submit)

    Admin->>AdminCtrl: GET /api/v1/admin/blogs/pending
    AdminCtrl->>Svc: ListQueueAsync(search, sort, page, pageSize)
    AdminCtrl-->>Admin: HTTP 200 BlogPagedResult(BlogPostSummaryDto)

    Admin->>AdminCtrl: PATCH /api/v1/admin/blogs/{id}/review (Approve hoặc Reject)
    AdminCtrl->>Svc: ApproveAsync(adminId, id) hoặc RejectAsync(adminId, id, feedback)
    Svc->>DB: BeginTransactionAsync() + CAS ExecuteUpdateAsync(Status == PendingApproval)
    Svc->>DB: Add Notification(UserId = post.AuthorId, ReferenceType = "BlogPost")
    Svc->>Audit: LogAsync("BLOG_APPROVE" hoặc "BLOG_REJECT", "BlogPost", ...)
    Svc->>DB: CommitAsync()
    Svc->>RT: TryPushRealtimeNotificationAsync(notif) qua NotificationHub
    AdminCtrl-->>Admin: HTTP 200 BlogPostDto (MSG-ADM-05 nếu Approve)

    Public->>PubCtrl: GET /api/v1/blogs/{slug}
    PubCtrl->>Svc: GetPublishedBySlugAsync(slug)
    Svc->>DB: EnsureDefaultBlogPostsSeededAsync() + Query Approved & PublishedAt <= now
    PubCtrl-->>Public: HTTP 200 PublicBlogPostDto
```

---

## 5. Luồng Dữ liệu, Gọi Hàm & Trả Kết quả Chi tiết theo Từng Chức năng

### 5.1. Upload Ảnh bìa & Tạo/Cập nhật Bài viết (`UploadMedia`, `CreateAsync`, `UpdateAsync`)
1. **Upload Media (`StaffBlogController.UploadMedia`):**
   - Kiểm tra file khác rỗng (`MSG-AUTH-02`), dung lượng `<= 5 MB` (`MSG-NTF-03`), phần mở rộng thuộc `{.jpg, .jpeg, .png, .webp}` (`MSG-CLS-01`); vi phạm ném `BusinessRuleException("BR-ADM-08", ...)`.
   - Gọi `_fileStorage.UploadRecyclerDocumentAsync(..., "blog-media", ct)` và trả `BlogMediaUploadResponseDto`.
2. **Tạo & Sửa bài (`CreateAsync`, `UpdateAsync`):**
   - `StaffBlogController` validate `SaveBlogPostRequest` qua `SaveBlogPostRequestValidator`; nếu fail trả `400 BadRequest` (`MSG-AUTH-02`).
   - `BlogPostService.Normalize`:
     - Trim & kiểm tra `Title` dài 10..150 ký tự.
     - Kiểm tra `CoverImageUrl` (hỗ trợ `/assets/...` hoặc `http(s)://...` có đuôi `.jpg/.jpeg/.png/.webp`; sai định dạng ném `BusinessRuleException("BR-ADM-08", "MSG-CLS-01", ...)`).
     - Chuẩn hóa và lọc trùng không phân biệt hoa thường cho `Tags` (tối đa 5 thẻ, mỗi thẻ khớp `TagRegex`).
   - `Slugify(title)`: chuyển `'đ' -> 'd'`, tách dấu Unicode (`NormalizationForm.FormD`), thay ký tự không phải `[a-z0-9]` bằng `'-'`, cắt tối đa 200 ký tự. `UniqueSlugAsync` thử hậu tố `-2..-50`, nếu đụng `ux_blog_posts_slug` khi lưu đồng thời thì `SaveWithSlugRetryAsync` tự gắn hậu tố Guid 7 ký tự và thử lại tối đa 3 lần.
   - `UpdateAsync`: chỉ cho phép tác giả (`p.AuthorId == authorId`) sửa bài đang `Draft` (gọi `EnsureEditable(post.Status)`, chặn `PendingApproval` và `Approved`).
   - Nếu `request.SubmitForApproval == true`: gọi `EnsureSubmittable` kiểm tra đủ `CoverImageUrl` & `Content`, sau đó gọi `SubmitCoreAsync`.

### 5.2. Nộp duyệt, Thu hồi & Xóa nháp (`SubmitAsync`, `RecallAsync`, `DeleteAsync`)
1. **`SubmitCoreAsync`:**
   - Mở DB Transaction, dùng `ExecuteUpdateAsync` với điều kiện `p.Id == postId && p.AuthorId == authorId && p.Status == BlogPostStatus.Draft` (chống race-condition) để chuyển `Status = PendingApproval`, gán `SubmittedAt = now`, xóa `RejectionReason = null`.
   - Gọi `NotifyAdminsAsync`: tìm tất cả `User` có `Role == UserRole.Admin && Status == UserStatus.Active`, tạo `Notification` (`NotificationType = "SYSTEM"`, `ReferenceType = "BlogPost"`) và đẩy realtime qua `TryPushRealtimeNotificationAsync`.
   - Commit transaction, trả về `BlogPostDto` với `MessageCode = "MSG-ADM-06"`.
2. **`RecallAsync`:**
   - Mở Transaction, cập nhật có điều kiện `p.Status == BlogPostStatus.PendingApproval` quay về `Draft` (`SubmittedAt = null`), gửi thông báo `"Bài viết đã được thu hồi"` tới các Admin qua `NotifyAdminsAsync`.
3. **`DeleteAsync`:**
   - Kiểm tra sở hữu và `EnsureEditable`, chỉ cho phép xóa bản ghi đang ở trạng thái `BlogPostStatus.Draft` (`ExecuteDeleteAsync` hoặc `Remove`).

### 5.3. Hàng đợi Admin, Phê duyệt & Từ chối (`ListQueueAsync`, `GetForReviewAsync`, `ApproveAsync`, `RejectAsync`)
1. **Hàng đợi (`ListQueueAsync`):**
   - Chạy `EnsureDefaultBlogPostsSeededAsync(ct)`, lọc `Status == BlogPostStatus.PendingApproval`, tìm kiếm theo `Title` hoặc `AuthorName` (`EF.Functions.ILike` trên PostgreSQL), sắp xếp mặc định `oldest` (`OrderBy(SubmittedAt)`) hoặc `newest`.
2. **Phê duyệt (`ApproveAsync`):**
   - Kiểm tra bài viết tồn tại; mở Transaction, cập nhật có điều kiện `p.Status == BlogPostStatus.PendingApproval` sang `Approved` (gán `ApprovedByAdminId`, `ApprovedAt`, `PublishedAt`, xóa `RejectionReason`). Nếu `affected == 0` $\rightarrow$ ném `StaleDecision()` (`BusinessRuleException("BR-ADM-08", "MSG-GEN-01", ...)`).
   - Thêm bản ghi `Notification` cho `post.AuthorId` (`Title = "Bài viết đã được duyệt"`).
   - Ghi `AuditLog` (`action: "BLOG_APPROVE"`, `entityType: "BlogPost"`, `oldValues: { status = "Pending_Approval" }`, `newValues: { status = "Approved", publishedAt = now }`).
   - Commit transaction, sau đó gọi `TryPushRealtimeNotificationAsync(notif, ct)` đẩy thông báo trực tiếp tới SignalR `NotificationHub`.
   - Trả `200 OK` (`MSG-ADM-05`).
3. **Từ chối (`RejectAsync`):**
   - Kiểm tra `feedback` khác rỗng (`BR-ADM-08`, `MSG-AUTH-02`).
   - Trong Transaction, cập nhật có điều kiện `PendingApproval` $\rightarrow$ **`BlogPostStatus.Draft`**, lưu `RejectionReason = feedback`, xóa `SubmittedAt = null` để Staff chỉnh sửa và nộp lại.
   - Tạo `Notification` cho `post.AuthorId` (`Title = "Bài viết cần chỉnh sửa"`), ghi `AuditLog` (`BLOG_REJECT`), commit và đẩy realtime qua SignalR.
4. **JSON mẫu trả về (`POST /api/v1/admin/blogs/{id}/approve`):**
```json
{
  "success": true,
  "messageCode": "MSG-ADM-05",
  "message": "Bài viết 'Hướng dẫn phân loại rác nhựa PET đúng chuẩn' đã được duyệt và xuất bản.",
  "data": {
    "id": "b1090000-0000-4000-8000-000000000001",
    "title": "Hướng dẫn phân loại rác nhựa PET đúng chuẩn",
    "slug": "huong-dan-phan-loai-rac-nhua-pet-dung-chuan",
    "status": "Approved",
    "tags": ["Nhựa tái chế", "Phân loại tại nguồn"],
    "author": {
      "id": "88888888-8888-8888-8888-888888888888",
      "fullName": "Lê Thu Hà"
    },
    "approvedAt": "2026-11-30T11:00:00Z",
    "publishedAt": "2026-11-30T11:00:00Z",
    "canEdit": false,
    "canSubmit": false,
    "canRecall": false,
    "canDelete": false
  },
  "timestamp": "2026-11-30T11:00:00Z"
}
```

### 5.4. Đọc Blog Công khai & Seed Dữ liệu Mẫu (`ListPublishedAsync`, `GetPublishedBySlugAsync`, `EnsureDefaultBlogPostsSeededAsync`)
1. **`EnsureDefaultBlogPostsSeededAsync`:** Khi chạy trên PostgreSQL lần đầu nếu bảng `blog_posts` trống, tự động dùng `SemaphoreSlim DefaultSeedLock` để seed idempotent 6 bài viết EcoLink chuẩn (4 `Approved`, 1 `PendingApproval`, 1 `Draft`) cùng tài khoản demo `staff` (`88888888-...`) và `admin` (`33333333-...`) nếu chưa tồn tại.
2. **`ListPublishedAsync`:** Chỉ lọc bài có `Status == BlogPostStatus.Approved && PublishedAt != null && PublishedAt <= DateTime.UtcNow`. Lọc `search` trên `Title`/`Summary` và lọc `tag` chính xác theo chuỗi JSON `"\"{tag}\""`.
3. **`GetPublishedBySlugAsync`:** Chuẩn hóa `slug = slug.Trim().ToLowerInvariant()`, chỉ trả `PublicBlogPostDto` khi đã `Approved` và đến thời điểm xuất bản; nếu không tìm thấy ném `NotFoundException`.

---

## 6. Giao tiếp Liên Module & Tổng hợp `BR-*` / `MSG-*`

### 6.1. Giao tiếp Liên Module (Inter-Module Communication)

| Hướng giao tiếp | Module đối tác | Cơ chế / Thành phần gọi | Mục đích & Dữ liệu trao đổi |
| :--- | :--- | :--- | :--- |
| **`M-14` $\rightarrow$ `M-15`** | Governance & Audit Trail | `IAuditLogService.LogAsync` trong `ApproveAsync` / `RejectAsync` | Ghi nhận nhật ký kiểm toán bất biến cho quyết định duyệt/từ chối (`BLOG_APPROVE`, `BLOG_REJECT`). |
| **`M-14` $\rightarrow$ Notification (`M-09`)** | Notification & SignalR | Ghi `ApplicationDbContext.Notifications` và gọi trực tiếp `INotificationRealtimeNotifier.PushNotificationAsync` (`SignalRNotificationNotifier` $\rightarrow$ `NotificationHub`) | Đẩy thông báo tức thì cho Admin khi Staff nộp/thu hồi bài và cho Staff tác giả khi Admin duyệt/từ chối bài viết. |
| **`M-14` $\rightarrow$ Auth (`M-01`)** | Người dùng & Phân quyền | Đọc `ApplicationDbContext.Users` (`FullName`, danh sách `Admin` `Active`), kiểm tra `[HasPermission("MANAGE_BLOG")]` | Lấy tên tác giả, gửi thông báo tới tất cả Admin active, khóa quyền biên tập cho Staff `MANAGE_BLOG`. |
| **`M-14` $\rightarrow$ Infra Storage** | Cloudflare R2 | `StaffBlogController.UploadMedia` gọi `IFileStorageService.UploadRecyclerDocumentAsync(..., "blog-media")` | Upload ảnh bìa và ảnh minh họa bài viết lên bucket R2. |

### 6.2. Tổng hợp Quy tắc Nghiệp vụ (`BR-*`) & Mã Thông điệp (`MSG-*`)

- **Business Rules (`BR-*`):**
  - `BR-ADM-02`: Phân quyền `MANAGE_BLOG` cho Staff (`StaffBlogController`) và `Admin Only` cho quyết định xuất bản (`AdminBlogController`).
  - `BR-ADM-05`: Ghi `AuditLog` bất biến `BLOG_APPROVE` và `BLOG_REJECT`.
  - `BR-ADM-08`: Quy trình Maker-Checker (`Draft` $\leftrightarrow$ `Pending_Approval` $\rightarrow$ `Approved`), từ chối trả bài về `Draft` kèm `RejectionReason` bắt buộc; Staff chỉ thao tác bài của chính mình; bài chưa `Approved` tuyệt đối không hiển thị công khai; upload ảnh tối đa 5 MB (`JPG`, `PNG`, `WEBP`); chống xung đột quyết định đồng thời (`StaleDecision`).
- **Message Codes (`MSG-*`):**
  - `MSG-ADM-05` (Admin phê duyệt & xuất bản bài viết thành công).
  - `MSG-ADM-06` (Staff nộp bài viết cho Admin xét duyệt thành công).
  - `MSG-AUTH-02` (Lỗi dữ liệu đầu vào / thiếu nội dung, ảnh bìa hoặc góp ý từ chối).
  - `MSG-CLS-01` (Định dạng ảnh upload không hợp lệ).
  - `MSG-NTF-03` (Dung lượng ảnh vượt quá 5 MB).
  - `MSG-GEN-01`, `MSG-NOT-FOUND`.
