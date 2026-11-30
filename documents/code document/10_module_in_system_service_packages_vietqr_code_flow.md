# TÀI LIỆU LUỒNG CODE MODULE M-12: GÓI DỊCH VỤ, THANH TOÁN VIETQR (PAYOS) & ĐỐI SOÁT DÒNG TIỀN

**Mã Module:** `M-12` (`FE-14`: `U-12`, `R-07`, `A-10`, `A-11`)  
**Vai trò tham gia (RBAC):** `Authenticated` (`GET /service-packages`, `GET /subscriptions/me`, `GET /service-payments/orders*`), `Citizen/Recycler/Admin` (`POST create`, `POST cancel`), `Public / Gateway Webhook` (`POST webhook`, `POST simulate-transfer`), `Admin Only` (`Admin` CRUD gói & `AdminReconciliationController`).

---

## 1. Bản đồ Thành phần Mã nguồn theo Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `ServicePackagesController`, `ServicePaymentController`, `AdminReconciliationController` | `Ecolink.WebApi/Controllers/ServicePackagesController.cs`, `ServicePaymentController.cs`, `AdminReconciliationController.cs` |
| **`Ecolink.Application`** | `IServicePackageService`, `IPaymentService`, `IPayOsService`, `ISubscriptionEntitlementService`, `IAdminReconciliationService`, `PaymentDtos`, `PayOsDtos`, `ServicePackageValidators` | `Ecolink.Application/Interfaces/IServicePackageServices.cs`, `IPaymentService.cs`, `IPayOsService.cs`, `Dtos/PaymentDtos.cs`, `Dtos/PayOsDtos.cs` |
| **`Ecolink.Infrastructure`** | `ServicePackageService`, `PaymentService`, `PayOsService`, `SubscriptionEntitlementService`, `AdminReconciliationService`, `ServicePackageHelpers`, `AuditLogImmutabilityInterceptor` | `Ecolink.Infrastructure/Services/ServicePackageService.cs`, `PaymentService.cs`, `PayOsService.cs`, `SubscriptionEntitlementService.cs`, `AdminReconciliationService.cs`, `ServicePackageHelpers.cs` |
| **`Ecolink.Domain`** | `CanonicalServicePackages`, `ServicePackage`, `ServiceOrder`, `UserSubscription`, `PaymentWebhookLog` | `Ecolink.Domain/Entities/ServicePackageEntities.cs` |

---

## 2. Sơ đồ Luồng Mua Gói Dịch vụ VietQR & Xử lý Webhook Idempotent

```mermaid
sequenceDiagram
    autonumber
    actor Buyer as Citizen / Recycler
    participant SPC as ServicePaymentController
    participant PaySvc as PaymentService
    participant PayOS as PayOsService (PayOS SDK / VietQR)
    participant Helpers as ServicePackageHelpers
    participant Ent as SubscriptionEntitlementService
    participant DB as PostgreSQL
    participant Bus as IEventBus

    Buyer->>SPC: POST /api/v1/service-payments/create (CreatePayInRequest)
    SPC->>PaySvc: CreatePayInOrderAsync(userId, role, req)
    PaySvc->>Helpers: EnsureCanonicalPackagesExistAsync & EvaluateProEligibilityAsync (nếu gói PRO)
    PaySvc->>DB: Hủy đơn Pending cũ cùng user+gói, tạo ServiceOrder ECO... (TTL 15 phút)
    PaySvc->>PayOS: CreatePaymentLinkAsync -> Sinh QR VietQR / PayOS URL
    SPC-->>Buyer: HTTP 200 ApiResponse<PayInOrderDto> (MSG-PAY-01)

    PayOS->>SPC: POST /api/v1/service-payments/webhook (VietQrWebhookPayload)
    SPC->>PaySvc: ProcessWebhookAsync(payload, headerSecret)
    PaySvc->>DB: Lưu PaymentWebhookLog (bất biến theo BR-ADM-05) & kiểm tra SHA-256 IdempotencyKey
    PaySvc->>PaySvc: Kiểm tra chữ ký HMAC + đối chiếu mã đơn ECO... & số tiền
    alt Khớp số tiền & chưa thanh toán (Matched)
        PaySvc->>Helpers: ActivateSubscriptionForOrderAsync (tạo/cộng dồn UserSubscription)
        PaySvc->>Ent: InvalidateUserEntitlements(userId) (xóa cache 2 phút)
        PaySvc--)Bus: Publish "PAYMENT_SUCCESS"
        SPC-->>PayOS: HTTP 200 WebhookResponseDto (MSG-PAY-02)
    else Sai chữ ký / Thiếu tiền / Lệch mã / Trễ hạn
        PaySvc->>DB: Ghi trạng thái bất thường vào ServiceOrder & PaymentWebhookLog để Admin đối soát A-11
    end
```

---

## 3. Chi tiết Luồng Code Từng Chức năng Cốt lõi

### 3.1. Danh mục Gói dịch vụ & Điều kiện Gói PRO (`ServicePackageService` & `ServicePackageHelpers`)
- **3 gói chuẩn hệ thống (`CanonicalServicePackages`):** `BASIC`, `PREMIUM`, `PRO` (được tự động đảm bảo tồn tại qua `EnsureCanonicalPackagesExistAsync`).
- **Tổng hợp Quyền lợi (`ServicePackageHelpers.AggregateEntitlements`):** Đọc toàn bộ `UserSubscriptions` đang hiệu lực (`IsCurrentlyActive(utcNow)`), lấy hạng cao nhất (`Pro > Premium > Basic`) và tổng hợp quyền lợi: `IsAdFree`, `HasVerifiedBadge`, `IsFeatured` (cho Geo-Matching `M-05`), `PointMultiplier`.
- **Kiểm tra điều kiện mua gói PRO (`EvaluateProEligibilityAsync`):** Kiểm tra đủ 4 tiêu chí: đã xác minh KYB & hoàn tất hồ sơ, `WarningCount <= 5`, `TotalReviews >= 50 && AverageRating >= 4.0`, và chưa có gói Pro đang hoạt động.
- **Bảo vệ danh mục (`ServicePackageService`):** Chặn đổi giá/vai trò gói `BASIC`, cấm đổi `Code` nếu gói đã có đơn hàng, cấm tắt gói mặc định `IsDefaultFree` (`BASIC`), mọi thay đổi ghi `AuditLog`.

### 3.2. Khởi tạo Thanh toán & Webhook VietQR (`PaymentService` & `PayOsService`)
1. **Tạo đơn thanh toán (`POST /api/v1/service-payments/create` $\rightarrow$ `CreatePayInOrderAsync`):**
   - Hủy các đơn `Pending` cũ của cùng user + cùng gói, thiết lập hạn thanh toán **15 phút** (`TTL 15m`), sinh mã đơn `ECO...`.
   - Gọi `PayOsService.CreatePaymentLinkAsync` (tích hợp PayOS SDK v2.1.0, có fallback tạo mã VietQR động) và trả về `PayInOrderDto` (`MSG-PAY-01`).
2. **Xử lý Webhook bất đồng bộ (`POST /api/v1/service-payments/webhook` $\rightarrow$ `ProcessWebhookAsync`):**
   - Kiểm tra chữ ký Webhook / Secret Header; ghi lại toàn bộ `RawPayload` vào bảng `PaymentWebhookLogs` (các trường bằng chứng ngân hàng gốc được `AuditLogImmutabilityInterceptor` khóa bất biến theo `BR-ADM-05`).
   - Sinh `IdempotencyKey` bằng `SHA-256` để chống xử lý trùng lặp (`DuplicateIgnored`, `BR-PAY-02`).
   - Phân loại kết quả đối chiếu tự động: `InvalidSignature`, `UnmatchedReference`, `DuplicateIgnored`, `LateTransfer`, `Underpaid`, `Overpaid`, `Matched`.
   - Khi `Matched`: gọi `ServicePackageHelpers.ActivateSubscriptionForOrderAsync` (cộng dồn thời hạn nếu gia hạn gói thường, hoặc kích hoạt ngay tại `utcNow` cho gói PRO), gọi `SubscriptionEntitlementService.InvalidateUserEntitlements(userId)` xóa cache `IMemoryCache` (`sub_entitlements:{userId:N}`, TTL 2 phút), và bắn `SystemNotificationDispatchedEvent` (`"PAYMENT_SUCCESS"`).
3. **Simulate Transfer (`POST /api/v1/service-payments/simulate-transfer/{orderCode}`):** Chỉ hoạt động ở môi trường Dev/Test (`VietQr:EnableSimulator=true`), bị khóa hoàn toàn trên Production.

### 3.3. Đối soát Dòng tiền & Xử lý Sai lệch (`AdminReconciliationController` $\rightarrow$ `AdminReconciliationService`)
- `GET /api/v1/admin/reconciliations/ledger`: Hiển thị sổ cái thanh toán & các ca bất thường (`LateTransfer`, `Underpaid`, `Overpaid`, `UnmatchedReference`).
- `PATCH /api/v1/admin/reconciliations/orders/{orderCode}/resolve`: Admin xử lý cả đơn `ECO...` lẫn webhook mồ côi `WH-...` theo các action: `ApproveAndActivate`, `ManualMatchOrder`, `MarkRefunded`, `MarkExcessRefunded`, `CloseAnomaly`. Ghi `AuditLog` (`RESOLVE_PAYMENT_ANOMALY`) và gửi thông báo `"PAYMENT_RECONCILIATION"` (`MSG-PAY-08`).
- `GET /api/v1/admin/reconciliations/export`: Xuất báo cáo CSV/XLSX có che PII (`PiiMaskingHelper`), ghi `EXPORT_RECONCILIATION` (`X-EcoLink-Message-Code: MSG-ADM-02`).

---

## 4. Tổng hợp Quy tắc Nghiệp vụ & Mã Thông điệp (`BR-*`, `MSG-*`)

- **Business Rules:** `BR-PAY-01` (Tạo mã đơn & TTL 15 phút), `BR-PAY-02` (Webhook Idempotency SHA-256), `BR-PAY-03` (Xử lý sai lệch thiếu/thừa/trễ hạn), `BR-PAY-04` (Cộng dồn & kích hoạt quyền lợi gói), `BR-PAY-05` (Điều kiện gói PRO & khóa sửa gói BASIC), `BR-PAY-06` (PayOS Pay-in / Pay-out), `BR-ADM-05` (Bất biến `PaymentWebhookLog` & `AuditLog`), `BR-ADM-06`.
- **Message Codes:** `MSG-PAY-01..08`, `MSG-ADM-02`, `MSG-ADM-04`, `MSG-GEN-01`, `MSG-UNAUTHORIZED`.
