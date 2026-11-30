# TÀI LIỆU LUỒNG CODE MODULE M-14: QUẢN TRỊ NỘI DUNG & QUY TRÌNH DUYỆT BLOG (BLOG & CONTENT MANAGEMENT)

**Mã Module:** `M-14` (`FE-16`: `S-08`, `A-09`, `Public Blog`)  
**Vai trò tham gia (RBAC):** `Public / AllowAnonymous` (`PublicBlogController`), `Staff / Admin` có `[HasPermission(StaffPermissions.ManageBlog)]` (`StaffBlogController`), `Admin Only` (`AdminBlogController`). *(Lưu ý: hỗ trợ đồng thời bộ route mới `/blogs` và alias cũ `/blog-posts`)*

---

## 1. Bản đồ Thành phần Mã nguồn theo Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `PublicBlogController`, `StaffBlogController`, `AdminBlogController` | `Ecolink.WebApi/Controllers/PublicBlogController.cs`, `StaffBlogController.cs`, `AdminBlogController.cs` |
| **`Ecolink.Application`** | `IBlogPostService`, `BlogDtos`, Validators (`SaveBlogPostRequestValidator`, `RejectBlogPostRequestValidator`, `ReviewBlogPostRequestValidator`) | `Ecolink.Application/Interfaces/IBlogPostService.cs`, `Dtos/BlogDtos.cs`, `Validators/BlogAndGamificationValidators.cs` |
| **`Ecolink.Infrastructure`** | `BlogPostService`, `CloudflareR2StorageService`, `SignalRNotificationNotifier`, `AuditLogService` | `Ecolink.Infrastructure/Services/BlogPostService.cs` |
| **`Ecolink.Domain`** | `BlogPost`, `BlogPostStatus`, `Notification`, `StaffPermissions.ManageBlog` | `Ecolink.Domain/Entities/BlogPost.cs`, `Domain/Enums/BlogPostStatus.cs` |

---

## 2. Sơ đồ Luồng Biên tập, Gửi duyệt & Xuất bản Blog (Maker-Checker Workflow)

```mermaid
stateDiagram-v2
    [*] --> Draft: Staff Create / Save Draft
    Draft --> PendingApproval: Staff SubmitAsync (POST .../submit)
    PendingApproval --> Draft: Staff RecallAsync (POST .../recall)
    PendingApproval --> Approved: Admin ApproveAsync (POST .../approve hoặc PATCH .../review)
    PendingApproval --> Draft: Admin RejectAsync (Ghi RejectionReason & chuyển về Draft để sửa lại)
    Approved --> [*]: Công khai tại GET /api/v1/blogs/{slug}
```

```mermaid
sequenceDiagram
    autonumber
    actor Staff as Staff (MANAGE_BLOG)
    actor Admin
    actor Public as Public Reader
    participant StaffCtrl as StaffBlogController
    participant AdminCtrl as AdminBlogController
    participant PubCtrl as PublicBlogController
    participant Svc as BlogPostService
    participant R2 as CloudflareR2StorageService
    participant DB as PostgreSQL
    participant RT as INotificationRealtimeNotifier

    Staff->>StaffCtrl: POST /api/v1/staff/blogs/upload-media (<= 5MB, .jpg/.png/.webp)
    StaffCtrl->>R2: Upload vào thư mục "blog-media"
    R2-->>StaffCtrl: CoverImageUrl

    Staff->>StaffCtrl: POST /api/v1/staff/blogs (SaveBlogPostRequest) -> Draft
    Staff->>StaffCtrl: POST /api/v1/staff/blogs/{id}/submit
    StaffCtrl->>Svc: SubmitAsync -> Chuyển Draft -> PendingApproval, gán SubmittedAt (MSG-ADM-06)

    Admin->>AdminCtrl: POST /api/v1/admin/blogs/{id}/approve (hoặc PATCH .../review)
    AdminCtrl->>Svc: ApproveAsync -> Chuyển Approved, gán ApprovedByAdminId, ApprovedAt, PublishedAt
    Svc->>DB: Ghi AuditLog (BLOG_APPROVE) & Notification tới Staff tác giả
    Svc->>RT: PushNotificationAsync (SignalR NotificationHub trực tiếp)
    AdminCtrl-->>Admin: HTTP 200 (MSG-ADM-05)

    Public->>PubCtrl: GET /api/v1/blogs/{slug}
    PubCtrl->>Svc: GetPublishedBySlugAsync (chỉ trả bài BlogPostStatus.Approved)
```

---

## 3. Chi tiết Luồng Code Từng Chức năng Cốt lõi

### 3.1. Biên tập, Upload Ảnh bìa & Trình duyệt của Staff (`StaffBlogController` $\rightarrow$ `BlogPostService`)
1. **Upload media (`POST /api/v1/staff/blogs/upload-media`):**
   - Kiểm tra quyền `MANAGE_BLOG`, giới hạn **5 MB**, định dạng `JPG`, `PNG`, `WEBP`, lưu lên thư mục `"blog-media"` của Cloudflare R2.
2. **Tạo, Sửa & Chuẩn hóa Slug (`CreateAsync`, `UpdateAsync`):**
   - Tự động chuyển `Title` thành `Slug` không dấu, duy nhất trong `BlogPosts`.
   - Lưu danh sách thẻ `Tags` dưới dạng chuỗi JSON; giữ trạng thái `Draft` hoặc chuyển thẳng sang `PendingApproval` nếu gửi kèm cờ submit (trả `MSG-ADM-06`).
3. **Nộp duyệt, Thu hồi & Xóa nháp (`SubmitAsync`, `RecallAsync`, `DeleteAsync`):**
   - `SubmitAsync`: Đưa bài `Draft` $\rightarrow$ `PendingApproval`, lưu `SubmittedAt` (`MSG-ADM-06`).
   - `RecallAsync`: Cho phép tác giả rút bài đang `PendingApproval` về lại `Draft` để chỉnh sửa.
   - `DeleteAsync`: Xóa bài nháp của tác giả.

### 3.2. Kiểm duyệt & Xuất bản của Admin (`AdminBlogController` $\rightarrow$ `BlogPostService`)
- **Hàng chờ duyệt (`GET /api/v1/admin/blogs/pending` & alias `/queue`):** Trả danh sách bài `PendingApproval` kèm tìm kiếm và sắp xếp.
- **Phê duyệt (`POST .../approve` hoặc `PATCH .../review` $\rightarrow$ `ApproveAsync`):**
  - Chuyển sang `BlogPostStatus.Approved`, gán `ApprovedByAdminId`, `ApprovedAt`, `PublishedAt`.
  - Ghi `AuditLog` hành động **`BLOG_APPROVE`**.
  - Khởi tạo bản ghi `Notification` (`NotificationType = "SYSTEM"`, `ReferenceType = "BlogPost"`) cho tác giả và đẩy trực tiếp qua `INotificationRealtimeNotifier.PushNotificationAsync` (đảm bảo thông báo tức thì tới SignalR `NotificationHub`). Trả `MSG-ADM-05`.
- **Từ chối (`POST .../reject` hoặc `PATCH .../review` $\rightarrow$ `RejectAsync`):**
  - Validate `RejectionReason` qua `RejectBlogPostRequestValidator`.
  - Chuyển bài viết từ `PendingApproval` **quay về `BlogPostStatus.Draft`** kèm lưu `RejectionReason` để Staff có thể chỉnh sửa và nộp lại.
  - Ghi `AuditLog` (`BLOG_REJECT`) và gửi `Notification` trực tiếp qua `INotificationRealtimeNotifier`.

### 3.3. Đọc Bài viết Công khai (`PublicBlogController` $\rightarrow$ `BlogPostService`)
- `GET /api/v1/blogs` (`ListPublishedAsync`): Chỉ lọc bài `BlogPostStatus.Approved`, hỗ trợ tìm kiếm theo `search`, `tag`, phân trang (`pageSize = 12`). Trên CSDL quan hệ, tự động seed idempotent 6 bài viết EcoLink mặc định nếu bảng `BlogPosts` đang trống.
- `GET /api/v1/blogs/{slug}` (`GetPublishedBySlugAsync`): Trả về `PublicBlogPostDto` nếu bài viết tồn tại và đã `Approved`.

---

## 4. Tổng hợp Quy tắc Nghiệp vụ & Mã Thông điệp (`BR-*`, `MSG-*`)

- **Business Rules:** `BR-ADM-02` (Quyền `MANAGE_BLOG` & `Admin Only` cho duyệt xuất bản), `BR-ADM-05` (Ghi `AuditLog` `BLOG_APPROVE` / `BLOG_REJECT`), `BR-ADM-08` (Quy trình Maker-Checker 4 trạng thái `Draft` $\leftrightarrow$ `PendingApproval` $\rightarrow$ `Approved`, từ chối hoàn về `Draft` kèm lý do).
- **Message Codes:** `MSG-ADM-05` (Xuất bản bài viết thành công), `MSG-ADM-06` (Lưu/Gửi duyệt thành công), `MSG-AUTH-02`, `MSG-CLS-01`, `MSG-NTF-03`, `MSG-GEN-01`.
