# TÀI LIỆU LUỒNG CODE MODULE M-04: HỒ SƠ CƠ SỞ THU MUA, BẢNG GIÁ & LỊCH HOẠT ĐỘNG

**Mã Module:** `M-04` (`FE-05`: `R-01`, `R-02`)  
**Vai trò tham gia (RBAC):** `Recycler / Collector` (`[Authorize(Roles = "Recycler,Collector")]` trên `RecyclerController`)

---

## 1. Bản đồ Thành phần Mã nguồn theo Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `RecyclerController` | `Ecolink.WebApi/Controllers/RecyclerController.cs` |
| **`Ecolink.Application`** | `IRecyclerManagementService`, `RecyclerDtos`, `RecyclerValidators` | `Ecolink.Application/Interfaces/IRecyclerManagementService.cs`, `Dtos/RecyclerDtos.cs`, `Validators/RecyclerValidators.cs` |
| **`Ecolink.Infrastructure`** | `RecyclerManagementService`, `AuditLogService`, `WasteRuleEngineService` | `Ecolink.Infrastructure/Services/RecyclerManagementService.cs` |
| **`Ecolink.Domain`** | `RecyclerProfile`, `RecyclerPrice`, `WasteCategory`, `PriceStatus`, `VerificationStatus`, `ActiveStatus` | `Ecolink.Domain/Entities/AuthEntities.cs`, `RecyclerPrice.cs`, `Domain/Enums/PriceStatus.cs` |

---

## 2. Sơ đồ Luồng Cập nhật Hồ sơ, Bảng giá & Mở/Đóng Trạng thái Nhận đơn

```mermaid
flowchart TD
    Req["Request từ Recycler<br/>(/api/v1/recycler/*)"] --> Auth["[Authorize(Roles = Recycler,Collector)]"]
    Auth --> Branch{"Endpoint được gọi?"}

    Branch -->|PUT /profile| Prof["UpdateProfileAsync<br/>Cập nhật thông tin + PostGIS Point(lng,lat)"]
    Prof --> ProfCheck{"Từng bị Rejected?"}
    ProfCheck -->|Có| ResetPending["Đưa VerificationStatus = Pending (BR-MTH-02)"]
    ProfCheck -->|Không| SaveProf["Lưu RecyclerProfile"]

    Branch -->|POST/PUT /prices| Price["AddPrice / UpdatePrice / BulkSavePricesAsync"]
    Price --> PriceRule{"Đã Verified & Category Active + Recyclable?<br/>PricePerKg (VND > 0), MinQuantityKg > 0?"}
    PriceRule -->|Không| Err["Throw BusinessRuleException (BR-MTH-07/BR-SRT-04)"]
    PriceRule -->|Có| CheckLast{"Đang Online & tắt dòng giá active cuối cùng?"}
    CheckLast -->|Có| BlockLast["Chặn tắt dòng giá cuối cùng"]
    CheckLast -->|Không| SavePrice["Lưu RecyclerPrices"]

    Branch -->|PATCH /availability| Avail["UpdateAvailabilityAsync"]
    Avail --> AvailCheck{"Chuyển sang Online?"}
    AvailCheck -->|Có| OnlineCond{"Đã Verified + ActivePriceCount > 0<br/>+ Có Location?"}
    OnlineCond -->|Không| DenyOnline["Chặn mở Online (BR-MTH-06)"]
    OnlineCond -->|Có| SetOnline["Đặt ActiveStatus = Online"]
    AvailCheck -->|Offline| SetOffline["Đặt ActiveStatus = Offline (luôn cho phép)"]
```

---

## 3. Chi tiết Luồng Code Từng Chức năng Cốt lõi

### 3.1. Quản lý Hồ sơ Cơ sở (`GetProfileAsync` & `UpdateProfileAsync`)
- **Endpoints:** `GET /api/v1/recycler/profile`, `PUT /api/v1/recycler/profile`.
- **Luồng thực thi:**
  1. Validate qua `UpdateRecyclerProfileRequestValidator`.
  2. Tải `RecyclerProfile` gắn với `CurrentUserService.UserId`.
  3. Cập nhật tên cơ sở, địa chỉ, số điện thoại liên hệ, mô tả, ảnh cơ sở và tạo lại tọa độ không gian PostGIS `new Point(lng, lat) { SRID = 4326 }`.
  4. Nếu hồ sơ từng bị từ chối (`VerificationStatus == VerificationStatus.Rejected`), cập nhật hồ sơ sẽ đưa về `VerificationStatus.Pending` để Staff xét duyệt lại (`BR-MTH-02`).

### 3.2. Cấu hình Bảng giá Thu mua (`AddPriceAsync`, `UpdatePriceAsync`, `BulkSavePricesAsync`)
- **Endpoints:**
  - `GET /api/v1/recycler/prices?keyword=&isActive=` (dùng `EF.Functions.ILike` tìm kiếm trên DB quan hệ, đánh dấu cờ `IsOutdated = true` nếu `UpdatedAt` quá `30 ngày` — `PriceStaleDays`).
  - `POST /api/v1/recycler/prices` (`201 Created`).
  - `PUT /api/v1/recycler/prices/{priceId:guid}`.
  - `PUT /api/v1/recycler/prices` (`BulkSavePricesRequest` lưu hàng loạt).
- **Quy tắc kiểm tra trong `RecyclerManagementService`:**
  - Cơ sở phải ở trạng thái `VerificationStatus.Verified` và tài khoản không bị `Suspended`.
  - Danh mục rác (`WasteCategory`) phải đang `Active` và có `IsRecyclable == true` (`BR-SRT-04`).
  - `PricePerKg` phải là số nguyên VND dương (`> 0`), `MinQuantityKg > 0` (`BR-MTH-07`).
  - **Bảo vệ trạng thái Online:** Không cho phép vô hiệu hóa (Inactive) dòng giá `Active` cuối cùng trong khi cơ sở vẫn đang bật `ActiveStatus == Online`.

### 3.3. Bật/Tắt Nhận đơn & Lịch Hoạt động (`GetAvailabilityAsync`, `UpdateAvailabilityAsync`, `UpdateScheduleAsync`)
- **`PATCH /api/v1/recycler/availability` (`UpdateAvailabilityAsync`):**
  - Chuyển sang **`Offline`**: luôn cho phép (`BR-MTH-06`).
  - Chuyển sang **`Online`**: Bắt buộc thỏa 3 điều kiện: `VerificationStatus == Verified`, có ít nhất 1 dòng giá đang hoạt động (`ActivePriceCount > 0`), và đã thiết lập tọa độ bản đồ hợp lệ (`Location != null`).
- **`PUT /api/v1/recycler/availability/schedule` (`UpdateScheduleAsync`):**
  - Validate qua `UpdateScheduleRequestValidator` (7 ngày trong tuần `ScheduleDayDto`).
  - Serialize danh sách lịch làm việc thành `WeeklyScheduleJson` và tự động tóm tắt chuỗi hiển thị ngắn `OperatingHours` (tối đa 100 ký tự).

---

## 4. Tổng hợp Quy tắc Nghiệp vụ & Mã Thông điệp (`BR-*`, `MSG-*`)

- **Business Rules:** `BR-AUTH-05`, `BR-MTH-01`, `BR-MTH-02` (Nộp lại khi từng Rejected), `BR-MTH-03`, `BR-MTH-06` (Điều kiện bật Online), `BR-MTH-07` (Cấu hình bảng giá & cảnh báo giá cũ >30 ngày), `BR-SRT-02`, `BR-SRT-04`.
- **Message Codes:** `MSG-AUTH-04`, `MSG-MTH-03`, `MSG-MTH-05`, `MSG-MTH-06`, `MSG-SRT-02`, `MSG-SRT-04`, `MSG-GEN-01`.
