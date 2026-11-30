# TÀI LIỆU LUỒNG CODE MODULE M-04: HỒ SƠ CƠ SỞ THU MUA, BẢNG GIÁ & LỊCH HOẠT ĐỘNG

**Mã Module:** `M-04` (`FE-05`: `R-01`, `R-02`; liên kết `WasteCategoryController` — `A-05`)  
**Vai trò tham gia (RBAC):** `Recycler / Collector` (`[Authorize(Roles = "Recycler,Collector")]` trên `RecyclerController`); `Public / Admin` (`[AllowAnonymous]` & `[Authorize(Roles = "Admin")]` trên `WasteCategoryController` dùng chung `IRecyclerManagementService`).

---

## 1. Bản đồ Thành phần Mã nguồn & Kiến trúc Class / Dependency Injection (Clean Architecture & DI Graph)

### 1.1. Bản đồ Thành phần theo 4 Tầng Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `RecyclerController`, `WasteCategoryController`, `CurrentUserService` | `Ecolink.WebApi/Controllers/RecyclerController.cs`, `Ecolink.WebApi/Controllers/WasteCategoryController.cs`, `Ecolink.WebApi/Services/CurrentUserService.cs` |
| **`Ecolink.Application`** | `IRecyclerManagementService`, `ICurrentUserService`, `IAuditLogService`, `IWasteRuleEngineService`, `RecyclerDtos`, `WasteScanDtos`, `RecyclerValidators`, `WasteCatalogValidators` | `Ecolink.Application/Interfaces/IRecyclerManagementService.cs`, `Ecolink.Application/Dtos/RecyclerDtos.cs`, `Ecolink.Application/Dtos/WasteScanDtos.cs`, `Ecolink.Application/Validators/RecyclerValidators.cs`, `Ecolink.Application/Validators/WasteCatalogValidators.cs` |
| **`Ecolink.Infrastructure`** | `RecyclerManagementService`, `AuditLogService`, `WasteRuleEngineService`, `RecyclerKybPhotoHelper`, `ApplicationDbContext`, `RecyclerProfileConfiguration`, `RecyclerPriceConfiguration` | `Ecolink.Infrastructure/Services/RecyclerManagementService.cs`, `Ecolink.Infrastructure/Services/AuditLogService.cs`, `Ecolink.Infrastructure/Services/WasteRuleEngineService.cs`, `Ecolink.Infrastructure/Services/RecyclerOnboardingService.cs`, `Ecolink.Infrastructure/Data/ApplicationDbContext.cs` |
| **`Ecolink.Domain`** | `RecyclerProfile`, `RecyclerPrice`, `WasteCategory`, `SortingRule`, `User`, `PriceStatus`, `VerificationStatus`, `RecyclerActiveStatus`, `RecyclerType`, `UserStatus` | `Ecolink.Domain/Entities/AuthEntities.cs`, `Ecolink.Domain/Entities/RecyclerPrice.cs`, `Ecolink.Domain/Entities/WasteEntities.cs`, `Ecolink.Domain/Enums/PriceStatus.cs`, `Ecolink.Domain/Enums/DomainEnums.cs` |

### 1.2. Sơ đồ Kiến trúc Dependency Injection (`flowchart LR`)

```mermaid
flowchart LR
    RC["RecyclerController<br/>(/api/v1/recycler)"] -->|inject| IRMS["IRecyclerManagementService"]
    RC -->|inject| ICUS["ICurrentUserService"]
    RC -->|inject| V1["IValidator&lt;UpdateRecyclerProfileRequest&gt;"]
    RC -->|inject| V2["IValidator&lt;CreateRecyclerPriceRequest&gt;"]
    RC -->|inject| V3["IValidator&lt;UpdateRecyclerPriceRequest&gt;"]
    RC -->|inject| V4["IValidator&lt;BulkSavePricesRequest&gt;"]
    RC -->|inject| V5["IValidator&lt;UpdateAvailabilityRequest&gt;"]
    RC -->|inject| V6["IValidator&lt;UpdateScheduleRequest&gt;"]

    WCC["WasteCategoryController<br/>(/api/v1/waste-categories)"] -->|inject| IRMS
    WCC -->|inject optional| V7["IValidator&lt;CreateWasteCategoryRequest&gt;"]
    WCC -->|inject optional| V8["IValidator&lt;UpdateWasteCategoryRequest&gt;"]
    WCC -->|inject optional| V9["IValidator&lt;ToggleWasteCategoryStatusRequest&gt;"]

    IRMS -.->|Scoped DI| RMS["RecyclerManagementService"]
    RMS -->|inject| DB["ApplicationDbContext<br/>(PostgreSQL + PostGIS)"]
    RMS -->|inject| LOG["ILogger&lt;RecyclerManagementService&gt;"]
    RMS -->|inject optional| AUD["IAuditLogService<br/>(AuditLogService)"]
    RMS -->|inject optional| WRE["IWasteRuleEngineService<br/>(WasteRuleEngineService)"]
    RMS -->|static call| RKH["RecyclerKybPhotoHelper<br/>(ParsePhotoUrls)"]

    AUD -.->|Scoped DI| AUDS["AuditLogService"]
    AUDS -->|inject| DB
    AUDS -->|inject| ICUS
```

### 1.3. Chi tiết Constructor Dependencies & Trách nhiệm Từng Thành phần

| Lớp / Thành phần | Tham số Constructor (Exact DI Parameters) | Lifetime | Trách nhiệm cốt lõi |
| :--- | :--- | :--- | :--- |
| **`RecyclerController`** | `IRecyclerManagementService service`, `ICurrentUserService currentUser`, `IValidator<UpdateRecyclerProfileRequest> updateProfileValidator`, `IValidator<CreateRecyclerPriceRequest> createPriceValidator`, `IValidator<UpdateRecyclerPriceRequest> updatePriceValidator`, `IValidator<BulkSavePricesRequest> bulkSavePricesValidator`, `IValidator<UpdateAvailabilityRequest> availabilityValidator`, `IValidator<UpdateScheduleRequest> scheduleValidator` | Per-Request | Nhận HTTP request của Recycler, chạy FluentValidation qua helper nội bộ `ValidateAsync<T>`, trích xuất `RecyclerId` từ `_currentUser.UserId` và ủy quyền xử lý xuống `IRecyclerManagementService`. |
| **`WasteCategoryController`** | `IRecyclerManagementService service`, `IValidator<CreateWasteCategoryRequest>? createValidator = null`, `IValidator<UpdateWasteCategoryRequest>? updateValidator = null`, `IValidator<ToggleWasteCategoryStatusRequest>? statusValidator = null` | Per-Request | Cung cấp danh mục phế liệu chuẩn cho dropdown bảng giá của Recycler (`AllowAnonymous`) và CRUD quản trị danh mục cho `Admin` (`A-05`), gọi chung qua `IRecyclerManagementService`. |
| **`RecyclerManagementService`** | `ApplicationDbContext db`, `ILogger<RecyclerManagementService> logger`, `IAuditLogService? auditLogService = null`, `IWasteRuleEngineService? ruleEngine = null` | `Scoped` | Hiện thực toàn bộ nghiệp vụ quản lý hồ sơ cơ sở, bảng giá thu mua, trạng thái Online/Offline, lịch hoạt động theo tuần và quản trị danh mục rác chuẩn (`WasteCategory`). |
| **`AuditLogService`** | `ApplicationDbContext dbContext`, `ICurrentUserService currentUserService` | `Scoped` | Ghi nhận nhật ký kiểm toán bất biến vào `AuditLogs` khi Admin tạo/cập nhật/bật-tắt danh mục rác (`CREATE_WASTE_CATEGORY`, `UPDATE_WASTE_CATEGORY`, `TOGGLE_WASTE_CATEGORY_STATUS`). |
| **`UpdateRecyclerProfileRequestValidator`** & các Validator khác | Đăng ký tự động qua `services.AddValidatorsFromAssembly(...)` trong `Ecolink.Application.DependencyInjection` | `Scoped` / Transient (FluentValidation default `Scoped`) | Kiểm tra cấu trúc, phạm vi giá trị, kiểu số nguyên VND, độ dài chuỗi trước khi vào Service. |

---

## 2. Bảng Ánh xạ Toàn bộ API Endpoints ↔ Hàm Controller ↔ Hàm Service ↔ Kết quả Trả về

### 2.1. Endpoints của `RecyclerController` (`Route: api/v1/recycler`)

| HTTP & Route | Phân quyền (RBAC) | Hàm Controller (`RecyclerController`) | Interface (`IRecyclerManagementService`) & Service (`RecyclerManagementService`) | HTTP Status & Kết quả Trả về |
| :--- | :--- | :--- | :--- | :--- |
| `GET /api/v1/recycler/profile` | `[Authorize(Roles = "Recycler,Collector")]` | `Task<IActionResult> GetProfile(CancellationToken ct)` | `Task<RecyclerProfileDto> GetProfileAsync(Guid recyclerId, CancellationToken ct = default)` | `200 OK` → `ApiResponse<RecyclerProfileDto>` (`Message = null`, `MessageCode = null`) |
| `PUT /api/v1/recycler/profile` | `[Authorize(Roles = "Recycler,Collector")]` | `Task<IActionResult> UpdateProfile([FromBody] UpdateRecyclerProfileRequest request, CancellationToken ct)` | `Task<RecyclerProfileDto> UpdateProfileAsync(Guid recyclerId, UpdateRecyclerProfileRequest request, CancellationToken ct = default)` | `200 OK` → `ApiResponse<RecyclerProfileDto>` (`Message = "Cập nhật hồ sơ cơ sở thành công."`); `400` nếu lỗi validation (`MSG-GEN-01`) hoặc tọa độ `(0,0)` (`MSG-MTH-06`) |
| `GET /api/v1/recycler/prices` | `[Authorize(Roles = "Recycler,Collector")]` | `Task<IActionResult> GetPrices([FromQuery] string? keyword, [FromQuery] bool? isActive, CancellationToken ct)` | `Task<IReadOnlyList<RecyclerPriceDto>> GetPricesAsync(Guid recyclerId, string? keyword, bool? isActive, CancellationToken ct = default)` | `200 OK` → `ApiResponse<IReadOnlyList<RecyclerPriceDto>>` |
| `POST /api/v1/recycler/prices` | `[Authorize(Roles = "Recycler,Collector")]` | `Task<IActionResult> AddPrice([FromBody] CreateRecyclerPriceRequest request, CancellationToken ct)` | `Task<RecyclerPriceDto> AddPriceAsync(Guid recyclerId, CreateRecyclerPriceRequest request, CancellationToken ct = default)` | `201 Created` → `ApiResponse<RecyclerPriceDto>` (`Message = "Đã thêm loại phế liệu vào bảng giá."`) |
| `PUT /api/v1/recycler/prices/{priceId:guid}` | `[Authorize(Roles = "Recycler,Collector")]` | `Task<IActionResult> UpdatePrice(Guid priceId, [FromBody] UpdateRecyclerPriceRequest request, CancellationToken ct)` | `Task<RecyclerPriceDto> UpdatePriceAsync(Guid recyclerId, Guid priceId, UpdateRecyclerPriceRequest request, CancellationToken ct = default)` | `200 OK` → `ApiResponse<RecyclerPriceDto>` (`Message = "Cập nhật bảng giá thành công."`) |
| `PUT /api/v1/recycler/prices` | `[Authorize(Roles = "Recycler,Collector")]` | `Task<IActionResult> BulkSavePrices([FromBody] BulkSavePricesRequest request, CancellationToken ct)` | `Task<IReadOnlyList<RecyclerPriceDto>> BulkSavePricesAsync(Guid recyclerId, BulkSavePricesRequest request, CancellationToken ct = default)` | `200 OK` → `ApiResponse<IReadOnlyList<RecyclerPriceDto>>` (`Message = "Đã lưu và công bố bảng giá."`) |
| `GET /api/v1/recycler/availability` | `[Authorize(Roles = "Recycler,Collector")]` | `Task<IActionResult> GetAvailability(CancellationToken ct)` | `Task<AvailabilityDto> GetAvailabilityAsync(Guid recyclerId, CancellationToken ct = default)` | `200 OK` → `ApiResponse<AvailabilityDto>` |
| `PATCH /api/v1/recycler/availability` | `[Authorize(Roles = "Recycler,Collector")]` | `Task<IActionResult> UpdateAvailability([FromBody] UpdateAvailabilityRequest request, CancellationToken ct)` | `Task<AvailabilityDto> UpdateAvailabilityAsync(Guid recyclerId, UpdateAvailabilityRequest request, CancellationToken ct = default)` | `200 OK` → `ApiResponse<AvailabilityDto>` (`Message` theo trạng thái Online/Offline) |
| `PUT /api/v1/recycler/availability/schedule` | `[Authorize(Roles = "Recycler,Collector")]` | `Task<IActionResult> UpdateSchedule([FromBody] UpdateScheduleRequest request, CancellationToken ct)` | `Task<AvailabilityDto> UpdateScheduleAsync(Guid recyclerId, UpdateScheduleRequest request, CancellationToken ct = default)` | `200 OK` → `ApiResponse<AvailabilityDto>` (`Message = "Đã cập nhật lịch hoạt động."`) |

### 2.2. Endpoints Liên kết Danh mục Rác trên `WasteCategoryController` (`Route: api/v1/waste-categories`)

| HTTP & Route | Phân quyền (RBAC) | Hàm Controller (`WasteCategoryController`) | Hàm Service (`IRecyclerManagementService`) | HTTP Status & Kết quả Trả về |
| :--- | :--- | :--- | :--- | :--- |
| `GET /api/v1/waste-categories` | `[AllowAnonymous]` | `Task<IActionResult> GetAll([FromQuery] bool includeInactive = false, [FromQuery] bool includeNonRecyclable = false, CancellationToken ct = default)` | `GetWasteCategoriesAsync(ct)` hoặc `GetAllWasteCategoriesAsync(includeInactive, includeNonRecyclable, ct)` | `200 OK` → `ApiResponse<IReadOnlyList<WasteCategoryDto>>` (`MessageCode = "MSG-SRT-LIST-OK"`) |
| `POST /api/v1/waste-categories` | `[Authorize(Roles = "Admin")]` | `Task<IActionResult> CreateCategory([FromBody] CreateWasteCategoryRequest request, CancellationToken ct = default)` | `CreateWasteCategoryAsync(adminId, request, ct)` | `201 Created` → `ApiResponse<WasteCategoryDto>` (`MessageCode = "MSG-SRT-CREATED"`) |
| `PUT /api/v1/waste-categories/{categoryId:guid}` | `[Authorize(Roles = "Admin")]` | `Task<IActionResult> UpdateCategory(Guid categoryId, [FromBody] UpdateWasteCategoryRequest request, CancellationToken ct = default)` | `UpdateWasteCategoryAsync(adminId, categoryId, request, ct)` | `200 OK` → `ApiResponse<WasteCategoryDto>` (`MessageCode = "MSG-SRT-UPDATED"`) |
| `PATCH /api/v1/waste-categories/{categoryId:guid}/status` | `[Authorize(Roles = "Admin")]` | `Task<IActionResult> ToggleCategoryStatus(Guid categoryId, [FromBody] ToggleWasteCategoryStatusRequest request, CancellationToken ct = default)` | `ToggleWasteCategoryStatusAsync(adminId, categoryId, request, ct)` | `200 OK` → `ApiResponse<WasteCategoryDto>` (`MessageCode = "MSG-SRT-STATUS-UPDATED"`) |

---

## 3. Cấu trúc Dữ liệu: Request DTOs, FluentValidation, Domain Entities & Response DTOs

### 3.1. Request DTOs & Luật FluentValidation (`RecyclerDtos.cs`, `RecyclerValidators.cs`)

| Request DTO | Thuộc tính (Property & Type) | Luật FluentValidation (`RecyclerValidators.cs`) |
| :--- | :--- | :--- |
| **`UpdateRecyclerProfileRequest`** | `FacilityName` (`string`), `RepresentativeName` (`string?`), `BusinessAddress` (`string`), `Latitude` (`double`), `Longitude` (`double`), `ContactPhone` (`string`), `Description` (`string?`), `BusinessPhotoUrl` (`string?`), `OperatingHours` (`string?`) | `FacilityName`: `NotEmpty()`, `MaximumLength(150)`; `RepresentativeName`: `MaximumLength(100)` khi khác rỗng; `BusinessAddress`: `NotEmpty()`; `Latitude`: `InclusiveBetween(-90.0, 90.0)`; `Longitude`: `InclusiveBetween(-180.0, 180.0)`; `ContactPhone`: `NotEmpty()`, `MaximumLength(20)`; `OperatingHours`: `MaximumLength(100)` khi khác rỗng. |
| **`CreateRecyclerPriceRequest`** | `WasteCategoryId` (`Guid?`), `PricePerKg` (`decimal?`), `MinQuantityKg` (`decimal = 1.0m`), `CollectionConditions` (`string?`) | `WasteCategoryId`: `NotNull()`, `NotEqual(Guid.Empty)`; `PricePerKg`: `NotNull()`, `GreaterThan(0)`, `Must(p => p == decimal.Truncate(p))` (số nguyên VND); `MinQuantityKg`: `GreaterThan(0)`; `CollectionConditions`: `MaximumLength(200)` khi khác rỗng. |
| **`UpdateRecyclerPriceRequest`** | `PricePerKg` (`decimal?`), `MinQuantityKg` (`decimal?`), `CollectionConditions` (`string?`), `IsActive` (`bool?`) | `PricePerKg`: `GreaterThan(0)` & nguyên dương (khi `HasValue`); `MinQuantityKg`: `GreaterThan(0)` (khi `HasValue`); `CollectionConditions`: `MaximumLength(200)` khi khác rỗng. |
| **`BulkSavePricesRequest`** | `Items` (`List<BulkPriceItemRequest>`, trong đó mỗi item có `WasteCategoryId`, `IsActive = true`, `PricePerKg`, `MinQuantityKg = 1.0m`, `CollectionConditions`) | `Items`: `NotEmpty()`; `RuleForEach(x => x.Items)` kiểm tra `WasteCategoryId` (`NotNull`, `!= Guid.Empty`), `PricePerKg` (`NotNull`, `> 0`, số nguyên), `MinQuantityKg` (`> 0`), `CollectionConditions` (`<= 200` ký tự). |
| **`UpdateAvailabilityRequest`** | `IsOnline` (`bool?`), `BusyReason` (`string?`) | `IsOnline`: `NotNull()`; `BusyReason`: `MaximumLength(100)` khi khác rỗng. |
| **`UpdateScheduleRequest`** | `Days` (`List<ScheduleDayDto>`: `DayOfWeek` `int`, `IsClosed` `bool`, `OpenTime` `string?`, `CloseTime` `string?`) | `Days`: `CascadeMode.Stop`, `NotEmpty()`, `Count <= 7`; `RuleForEach(x => x.Days)`: `DayOfWeek` `InclusiveBetween(0, 6)`. |

### 3.2. Domain Entities & Bảng PostgreSQL trong `ApplicationDbContext`

| Entity (`Ecolink.Domain`) | `DbSet<T>` & Tên bảng PostgreSQL | Khóa chính, Khóa ngoại, Ràng buộc & Trường dữ liệu chính |
| :--- | :--- | :--- |
| **`RecyclerProfile`** | `RecyclerProfiles` → `recycler_profiles` | PK `UserId` (`user_id`, Shared PK 1-1 với `users`), `FacilityName` (`150`), `RepresentativeName` (`100`), `BusinessAddress`, `Latitude` (`numeric(10,7)`), `Longitude` (`numeric(11,7)`), `Location` (`NetTopologySuite.Geometries.Point`, cột `geom` kiểu `geometry(Point, 4326)`, index `GIST` `gix_recycler_profiles_geom`), `OperatingHours` (`100`), `ContactPhone` (`20`), `Description`, `LegalPermitUrl`, `BusinessPhotoUrl`, `RecyclerType` (`Facility \| Individual`), `BusinessPhotoUrlsJson`, `VerificationStatus` (`Pending \| Verified \| Rejected`), `ActiveStatus` (`Offline \| Online`), `RejectionReason`, `BusyReason` (`100`), `WeeklyScheduleJson` (`jsonb`), `AverageRating`, `TotalReviews`. Global Query Filter: `!IsDeleted`. |
| **`RecyclerPrice`** | `RecyclerPrices` → `recycler_price_list` | PK `Id` (`price_id`), FK `RecyclerId` (`recycler_id` → `recycler_profiles`), FK `WasteCategoryId` (`category_id` → `waste_categories`), `PricePerKg` (`numeric(12,2)`, check `> 0`), `MinQuantityKg` (`numeric(12,3)`, check `> 0`), `CollectionConditions` (`200`), `Status` (`PriceStatus`: `Active \| Inactive`), `EffectiveFrom`, `EffectiveTo`, `UpdatedAt`. Unique index `ux_recycler_price_list_recycler_category` trên `(recycler_id, category_id)`. |
| **`WasteCategory`** | `WasteCategories` → `waste_categories` | PK `Id`, `Code` (`plastic`, `paper`, `glass`, `metal`, `cardboard`, `battery`, `biological`, `clothes`, `shoes`, `trash`), `Name`, `Description`, `StandardBinColor`, `IconUrl`, `IsRecyclable` (`bool`), `Status` (`"Active" \| "Inactive"`). Navigation `SortingRule` (`1-1`). |
| **`SortingRule`** | `SortingRules` → `sorting_rules` | PK `Id`, FK `WasteCategoryId`, `Title`, `SortingInstruction`, `PreparationSteps`, `HandlingAction`, `Status` (`"DRAFT"` khi tạo mới danh mục từ `CreateWasteCategoryAsync`). |
| **`User`** | `Users` → `users` | Đọc `Status` (`UserStatus.Suspended` bị chặn bởi `EnsureNotSuspended`). |
| **`AuditLog`** | `AuditLogs` → `audit_logs` | Ghi log bất biến khi Admin thêm/sửa/đổi trạng thái `WasteCategory`. |

### 3.3. Response DTOs (`RecyclerDtos.cs`)

- **`RecyclerProfileDto`**: `RecyclerId` (`Guid`), `FacilityName`, `RepresentativeName`, `BusinessAddress`, `Latitude` (`double`), `Longitude` (`double`), `OperatingHours`, `ContactPhone`, `Description`, `LegalPermitUrl`, `BusinessPhotoUrl`, `RecyclerType`, `BusinessPhotoUrls` (`List<string>`), `VerificationStatus`, `ActiveStatus`, `RejectionReason`, `BusyReason`, `ActivePriceCount` (`int`).
- **`RecyclerPriceDto`**: `Id` (`Guid`), `WasteCategoryId` (`Guid`), `WasteCategoryCode`, `WasteCategoryName`, `PricePerKg` (`decimal`), `MinQuantityKg` (`decimal`), `CollectionConditions`, `IsActive` (`bool`), `EffectiveFrom`, `EffectiveTo`, `LastUpdatedAt`, `IsOutdated` (`bool` — `true` nếu `(DateTime.UtcNow - UpdatedAt).TotalDays > 30`).
- **`AvailabilityDto`**: `IsOnline` (`bool`), `ActiveStatus`, `VerificationStatus`, `BusyReason`, `OperatingHours`, `WeeklySchedule` (`List<ScheduleDayDto>`), `ActivePriceCount` (`int`).
- **`WasteCategoryDto`**: `Id`, `Code`, `Name`, `Description`, `StandardBinColor`, `IconUrl`, `IsRecyclable`, `Status`, `HasSortingRule`, `RuleStatus`, `CreatedAt`, `UpdatedAt`.

---

## 4. Sơ đồ Tuần tự Luồng Dữ liệu (`sequenceDiagram`)

```mermaid
sequenceDiagram
    autonumber
    actor Recycler
    participant Ctrl as RecyclerController
    participant Val as FluentValidation
    participant Svc as RecyclerManagementService
    participant Helper as RecyclerKybPhotoHelper
    participant DB as ApplicationDbContext (PostgreSQL)

    Note over Recycler,DB: Luồng 1: Cập nhật Hồ sơ & Nộp duyệt lại (PUT /api/v1/recycler/profile)
    Recycler->>Ctrl: PUT /api/v1/recycler/profile (UpdateRecyclerProfileRequest)
    Ctrl->>Val: ValidateAsync(_updateProfileValidator, request)
    alt Lỗi validation
        Ctrl-->>Recycler: HTTP 400 ApiResponse Fail ("MSG-GEN-01", errors)
    else Hợp lệ
        Ctrl->>Svc: UpdateProfileAsync(RecyclerId, request, ct)
        Svc->>DB: RecyclerProfiles.Include(r => r.User).FirstOrDefaultAsync(r => r.UserId == recyclerId)
        Svc->>Svc: EnsureNotSuspended(profile) & kiểm tra (Lat == 0 && Lng == 0)
        Svc->>Svc: Gán thông tin + new Point(Longitude, Latitude) { SRID = 4326 }
        opt VerificationStatus == Rejected
            Svc->>Svc: VerificationStatus = Pending, RejectionReason = null, ActiveStatus = Offline
        end
        Svc->>DB: SaveChangesAsync(ct)
        Svc->>DB: CountActivePricesAsync(recyclerId)
        Svc->>Helper: ParsePhotoUrls(BusinessPhotoUrlsJson, BusinessPhotoUrl)
        Svc-->>Ctrl: RecyclerProfileDto
        Ctrl-->>Recycler: HTTP 200 ApiResponse<RecyclerProfileDto>.Ok(data)
    end

    Note over Recycler,DB: Luồng 2: Lưu hàng loạt Bảng giá & Chuyển trạng thái Online
    Recycler->>Ctrl: PUT /api/v1/recycler/prices (BulkSavePricesRequest)
    Ctrl->>Val: ValidateAsync(_bulkSavePricesValidator, request)
    Ctrl->>Svc: BulkSavePricesAsync(RecyclerId, request, ct)
    Svc->>Svc: LoadProfileAsync + EnsureVerifiedAndOperable(profile)
    Svc->>DB: Kiểm tra WasteCategories tồn tại & IsRecyclable & Status == "Active"
    Svc->>DB: Load RecyclerPrices hiện tại của recyclerId -> Upsert & làm mới UpdatedAt = UtcNow
    alt profile.ActiveStatus == Online && rows.All(p => p.Status != Active)
        Svc-->>Ctrl: Throw BusinessRuleException("BR-MTH-03", "MSG-MTH-06")
    else Hợp lệ
        Svc->>DB: SaveChangesAsync(ct)
        Svc-->>Ctrl: IReadOnlyList<RecyclerPriceDto>
        Ctrl-->>Recycler: HTTP 200 ApiResponse<IReadOnlyList<RecyclerPriceDto>>.Ok(...)
    end

    Recycler->>Ctrl: PATCH /api/v1/recycler/availability (IsOnline = true)
    Ctrl->>Svc: UpdateAvailabilityAsync(RecyclerId, request, ct)
    Svc->>Svc: EnsureVerifiedAndOperable + kiểm tra activeCount > 0 && hasLocation
    Svc->>DB: ActiveStatus = Online, BusyReason = null -> SaveChangesAsync(ct)
    Svc-->>Ctrl: AvailabilityDto
    Ctrl-->>Recycler: HTTP 200 ApiResponse<AvailabilityDto>.Ok(...)
```

---

## 5. Luồng Dữ liệu, Gọi Hàm & Trả Kết quả Chi tiết theo Từng Chức năng (Method-by-Method Walkthrough)

### 5.1. Xem Hồ sơ Cơ sở (`GET /api/v1/recycler/profile`)

1. **Đầu vào & Phân quyền**:
   - Không có body/query parameter. Controller yêu cầu JWT có Role `Recycler` hoặc `Collector`.
   - Property `RecyclerId` đọc `_currentUser.UserId` (claim `NameIdentifier`/`sub` từ `CurrentUserService`). Nếu null → ném `UnauthorizedAccessException`.
2. **Controller xử lý & gọi Service**:
   - `RecyclerController.GetProfile(ct)` gọi `_service.GetProfileAsync(RecyclerId, ct)` và bọc trong `Ok(ApiResponse<RecyclerProfileDto>.Ok(data))`.
3. **Xử lý bên trong Service & Helper**:
   - `LoadProfileAsync(recyclerId, ct)` thực hiện truy vấn `_db.RecyclerProfiles.Include(r => r.User).FirstOrDefaultAsync(r => r.UserId == recyclerId, ct)`. Nếu null → ném `NotFoundException("Không tìm thấy hồ sơ cơ sở thu gom của tài khoản này.")` (HTTP `404`).
   - `CountActivePricesAsync(recyclerId, ct)` đếm `_db.RecyclerPrices.CountAsync(p => p.RecyclerId == recyclerId && p.Status == PriceStatus.Active, ct)`.
   - `MapProfile(profile, activePriceCount)` chuyển đổi Entity sang `RecyclerProfileDto`, trong đó gọi `RecyclerKybPhotoHelper.ParsePhotoUrls(p.BusinessPhotoUrlsJson, p.BusinessPhotoUrl)` để trả danh sách ảnh chuẩn hóa `BusinessPhotoUrls`.
4. **Đầu ra & JSON mẫu**:
   - Trả `200 OK` với `ApiResponse<RecyclerProfileDto>`.

```json
{
  "success": true,
  "messageCode": null,
  "message": null,
  "data": {
    "recyclerId": "22222222-2222-2222-2222-222222222222",
    "facilityName": "Vựa phế liệu EcoGreen Hòa Lạc",
    "representativeName": "Trần Thu Gom",
    "businessAddress": "Số 18 Đại lộ Thăng Long, Thạch Thất, Hà Nội",
    "latitude": 21.0138,
    "longitude": 105.5256,
    "operatingHours": "07:30 - 18:30",
    "contactPhone": "0988776655",
    "description": "Chuyên thu mua nhựa sạch, bìa carton và vỏ lon nhôm.",
    "legalPermitUrl": "https://r2.ecolink.vn/recycler-kyb/permit.jpg",
    "businessPhotoUrl": "https://r2.ecolink.vn/recycler-kyb/front.jpg",
    "recyclerType": "Facility",
    "businessPhotoUrls": ["https://r2.ecolink.vn/recycler-kyb/front.jpg"],
    "verificationStatus": "Verified",
    "activeStatus": "Online",
    "rejectionReason": null,
    "busyReason": null,
    "activePriceCount": 4
  },
  "errors": null,
  "timestamp": "2026-11-30T10:00:00Z"
}
```

---

### 5.2. Cập nhật Hồ sơ Cơ sở & Khởi động lại Quy trình Duyệt khi từng bị Từ chối (`PUT /api/v1/recycler/profile`)

1. **Đầu vào & Validation**:
   - Body `UpdateRecyclerProfileRequest` được kiểm tra qua `ValidateAsync(_updateProfileValidator, request, ct)`. Nếu lỗi → Controller trả thẳng `400 BadRequest(ApiResponse<object>.Fail("Dữ liệu đầu vào không hợp lệ.", "MSG-GEN-01", errors))`.
2. **Xử lý bên trong `RecyclerManagementService.UpdateProfileAsync`**:
   - Tải hồ sơ qua `LoadProfileAsync(recyclerId, ct)`.
   - Gọi `EnsureNotSuspended(profile)`: nếu `profile.User.Status == UserStatus.Suspended` → ném `BusinessRuleException("BR-AUTH-05", "MSG-AUTH-04", ...)`.
   - Kiểm tra tọa độ thực tế: nếu `request.Latitude == 0 && request.Longitude == 0` → ném `BusinessRuleException("BR-MTH-03", "MSG-MTH-06", ...)`.
   - Cập nhật các trường chuỗi đã chuẩn hóa (`Trim()` / `Normalize(...)`), gán `Latitude = (decimal)request.Latitude`, `Longitude = (decimal)request.Longitude`, và tạo lại cột không gian PostGIS `profile.Location = new Point(request.Longitude, request.Latitude) { SRID = 4326 }` (chú ý thứ tự `(X = Longitude, Y = Latitude)` chuẩn WGS 84).
   - **Quy tắc `BR-MTH-02`**: nếu `profile.VerificationStatus == VerificationStatus.Rejected`, tự động đưa `VerificationStatus = VerificationStatus.Pending`, xóa `RejectionReason = null`, và ép `ActiveStatus = RecyclerActiveStatus.Offline` để chờ Staff thẩm định lại ở Module `M-03`.
   - Gọi `_db.SaveChangesAsync(ct)` (`AuditableEntityInterceptor` tự động điền `UpdatedAt` và `UpdatedBy`), log và trả `MapProfile(...)`.
3. **Đầu ra**:
   - Controller trả `200 OK` với `ApiResponse<RecyclerProfileDto>.Ok(data, "Cập nhật hồ sơ cơ sở thành công.")`.

---

### 5.3. Truy vấn Bảng giá Thu mua (`GET /api/v1/recycler/prices`)

1. **Đầu vào**:
   - Query `[FromQuery] string? keyword`, `[FromQuery] bool? isActive`.
2. **Xử lý bên trong `RecyclerManagementService.GetPricesAsync`**:
   - Tạo truy vấn `_db.RecyclerPrices.AsNoTracking().Include(p => p.WasteCategory).Where(p => p.RecyclerId == recyclerId)`.
   - Nếu `isActive.HasValue`: lọc `p.Status == (isActive.Value ? PriceStatus.Active : PriceStatus.Inactive)`.
   - Nếu `!string.IsNullOrWhiteSpace(keyword)`: trên PostgreSQL (`_db.Database.IsRelational() == true`) dùng `EF.Functions.ILike(p.WasteCategory!.Name, pattern) || EF.Functions.ILike(p.WasteCategory!.Code, pattern)`; trên InMemory test fallback dùng `.ToLower().Contains(...)`.
   - Sắp xếp `.OrderBy(p => p.WasteCategory!.Name)` và ánh xạ qua `MapPrice(p)`:
     - `IsActive = p.Status == PriceStatus.Active`
     - `LastUpdatedAt = p.UpdatedAt`
     - `IsOutdated = (DateTime.UtcNow - lastUpdated).TotalDays > PriceStaleDays` (`PriceStaleDays = 30`).
3. **Đầu ra & JSON mẫu**:

```json
{
  "success": true,
  "messageCode": null,
  "message": null,
  "data": [
    {
      "id": "a1b2c3d4-0000-0000-0000-000000000001",
      "wasteCategoryId": "c1000000-0000-0000-0000-000000000001",
      "wasteCategoryCode": "plastic",
      "wasteCategoryName": "Nhựa tái chế (Plastic)",
      "pricePerKg": 7000,
      "minQuantityKg": 1.0,
      "collectionConditions": "Chai nhựa PET/HDPE đã tráng sạch, bẹp chai",
      "isActive": true,
      "effectiveFrom": "2026-11-01T00:00:00Z",
      "effectiveTo": null,
      "lastUpdatedAt": "2026-11-29T08:30:00Z",
      "isOutdated": false
    }
  ],
  "errors": null,
  "timestamp": "2026-11-30T10:05:00Z"
}
```

---

### 5.4. Thêm Mới, Cập nhật Đơn lẻ & Lưu Hàng loạt Bảng giá (`AddPriceAsync`, `UpdatePriceAsync`, `BulkSavePricesAsync`)

1. **Thêm một dòng giá (`POST /api/v1/recycler/prices` → `AddPriceAsync`)**:
   - Validate bằng `_createPriceValidator`.
   - `LoadProfileAsync` → `EnsureVerifiedAndOperable(profile)`:
     - Kiểm tra không bị `Suspended` (`BR-AUTH-05`, `MSG-AUTH-04`).
     - Nếu `Rejected` → ném `BusinessRuleException("BR-MTH-01", "MSG-MTH-05", ...)`.
     - Nếu chưa `Verified` (tức `Pending`) → ném `BusinessRuleException("BR-MTH-01", "MSG-MTH-03", ...)`.
   - `ValidatePriceValues(price, minQuantityKg, conditions)`: đảm bảo `price > 0` và `price == decimal.Truncate(price)` (nguyên dương VND/kg), `minQuantityKg > 0`, `conditions.Length <= 200` (`BR-MTH-03` / `MSG-GEN-01`).
   - Truy vấn `WasteCategory`: nếu không thấy → `NotFoundException`. Gọi `EnsurePurchasable(category)`:
     - Nếu `category.Status != "Active"` → `BusinessRuleException("BR-SRT-04", "MSG-SRT-04", ...)`.
     - Nếu `!category.IsRecyclable || category.Code == "trash"` → `BusinessRuleException("BR-MTH-03", "MSG-GEN-01", ...)`.
   - Kiểm tra trùng danh mục cho cơ sở (`_db.RecyclerPrices.AnyAsync(p => p.RecyclerId == recyclerId && p.WasteCategoryId == categoryId)`): nếu đã có → `BusinessRuleException("BR-MTH-03", "MSG-GEN-01", "Loại phế liệu này đã có trong bảng giá...")`.
   - Thêm mới `RecyclerPrice` (`Status = PriceStatus.Active`), lưu DB và trả `201 Created`.
2. **Cập nhật một dòng giá (`PUT /api/v1/recycler/prices/{priceId:guid}` → `UpdatePriceAsync`)**:
   - `LoadProfileAsync` + `EnsureVerifiedAndOperable`.
   - Tìm `RecyclerPrice` theo `p.Id == priceId && p.RecyclerId == recyclerId` (kèm `Include(p => p.WasteCategory)`). Không thấy → `NotFoundException`.
   - Cập nhật các trường có giá trị mới (`PricePerKg`, `MinQuantityKg`, `CollectionConditions`, `Status`), đặt `entity.UpdatedAt = DateTime.UtcNow`, gọi `ValidatePriceValues(...)`.
   - **Quy tắc bảo vệ trạng thái Online**: nếu `entity.Status != PriceStatus.Active && profile.ActiveStatus == RecyclerActiveStatus.Online`, đếm số dòng giá `Active` khác (`p.Id != priceId`). Nếu `otherActive == 0` → ném `ProfileIncomplete()` (`BusinessRuleException("BR-MTH-03", "MSG-MTH-06", ...)`), chặn việc tắt dòng giá cuối cùng khi đang Online.
   - Lưu DB và trả `200 OK`.
3. **Lưu hàng loạt bảng giá (`PUT /api/v1/recycler/prices` → `BulkSavePricesAsync`)**:
   - Validate bằng `_bulkSavePricesValidator`.
   - `LoadProfileAsync` + `EnsureVerifiedAndOperable`.
   - Kiểm tra không có `WasteCategoryId` trùng nhau trong `request.Items` (`BR-MTH-03` / `MSG-GEN-01`).
   - Tải dictionary toàn bộ `WasteCategories` khớp `categoryIds`; nếu thiếu bất kỳ ID nào → `NotFoundException`.
   - Tải toàn bộ `RecyclerPrices` hiện có của `recyclerId`.
   - Duyệt từng item trong `request.Items`: kiểm tra `EnsurePurchasable` & `ValidatePriceValues`. Nếu chưa có dòng giá và `item.IsActive == false` thì bỏ qua (`continue`); ngược lại tạo mới hoặc cập nhật `PricePerKg`, `MinQuantityKg`, `CollectionConditions`, `Status`, và **luôn làm mới `row.UpdatedAt = DateTime.UtcNow`** (reset mốc cảnh báo giá cũ 30 ngày ngay cả khi giữ nguyên giá).
   - **Kiểm tra hậu điều kiện Online**: nếu `profile.ActiveStatus == RecyclerActiveStatus.Online && rows.All(p => p.Status != PriceStatus.Active)` → ném `ProfileIncomplete()` (`BR-MTH-03`, `MSG-MTH-06`).
   - `SaveChangesAsync(ct)` và trả về toàn bộ danh sách `RecyclerPriceDto` đã sắp xếp theo tên loại phế liệu.

---

### 5.5. Bật/Tắt Trạng thái Hoạt động & Cập nhật Lịch tuần (`GetAvailabilityAsync`, `UpdateAvailabilityAsync`, `UpdateScheduleAsync`)

1. **Xem trạng thái hoạt động (`GET /api/v1/recycler/availability`)**:
   - Tải `RecyclerProfile` + đếm `ActivePriceCount`, deserialize `WeeklyScheduleJson` qua `ParseSchedule(...)` trả về `AvailabilityDto`.
2. **Bật/tắt Online/Offline (`PATCH /api/v1/recycler/availability` → `UpdateAvailabilityAsync`)**:
   - Validate bằng `_availabilityValidator`.
   - Nếu `request.IsOnline!.Value == true`:
     - Gọi `EnsureVerifiedAndOperable(profile)`.
     - Kiểm tra `hasLocation = profile.Location != null && !(profile.Latitude == 0 && profile.Longitude == 0)`.
     - Nếu `activeCount == 0 || !hasLocation` → ném `ProfileIncomplete()` (`BR-MTH-03`, `MSG-MTH-06`).
     - Đặt `profile.ActiveStatus = RecyclerActiveStatus.Online`, xóa `profile.BusyReason = null`.
   - Nếu `request.IsOnline!.Value == false` (`BR-MTH-06`):
     - Luôn cho phép (không cần kiểm tra số dòng giá hay vị trí; chỉ ẩn cơ sở khỏi kết quả tìm kiếm bản đồ `M-05`, các đơn bàn giao đang xử lý ở `M-06`/`M-07` không bị ảnh hưởng).
     - Đặt `profile.ActiveStatus = RecyclerActiveStatus.Offline`, `profile.BusyReason = Normalize(request.BusyReason)`.
   - Lưu DB và trả `AvailabilityDto`.
3. **Cập nhật lịch hoạt động tuần (`PUT /api/v1/recycler/availability/schedule` → `UpdateScheduleAsync`)**:
   - Validate bằng `_scheduleValidator`.
   - `LoadProfileAsync` + `EnsureVerifiedAndOperable`.
   - Kiểm tra không trùng `DayOfWeek` trong `request.Days` (`BR-MTH-03`, `MSG-GEN-01`).
   - Sắp xếp theo thứ tự Thứ Hai → Chủ Nhật bằng khóa `(d.DayOfWeek + 6) % 7`.
   - Với mỗi ngày không đóng cửa (`!d.IsClosed`): parse `OpenTime` và `CloseTime` theo định dạng nghiêm ngặt `"HH:mm"` (`CultureInfo.InvariantCulture`), bắt buộc `close > open`.
   - Serialize danh sách chuẩn hóa thành `profile.WeeklyScheduleJson` (`jsonb`).
   - Gọi `BuildOperatingHoursSummary(normalized)`: nhóm các ngày cùng khung giờ bằng `FormatDays(...)` (gộp ≥ 3 ngày liên tiếp thành dạng `T2-T6: 07:30 - 18:00`, hoặc `Đóng cửa cả tuần` nếu tất cả đều đóng), cắt tối đa `100` ký tự (`OperatingHoursMaxLength = 100`) kèm `...` để vừa cột `operating_hours VARCHAR(100)`.
   - Lưu DB và trả `AvailabilityDto`.

---

### 5.6. Danh mục Phế liệu Chuẩn (`WasteCategoryController` ↔ `RecyclerManagementService`)

1. **`GetWasteCategoriesAsync(ct)`** (công khai cho dropdown Recycler khi thêm giá): gọi `EnsureDefaultCategoriesSeededAsync(ct)` để đảm bảo 10 nhóm rác chuẩn (`5` tái chế + `5` phi tái chế/policy) luôn có sẵn, sau đó trả về các `WasteCategory` có `IsRecyclable == true && Code != "trash" && Status == "Active"`.
2. **`CreateWasteCategoryAsync` / `UpdateWasteCategoryAsync` / `ToggleWasteCategoryStatusAsync`** (Admin `A-05`):
   - Kiểm tra trùng `Code` (`ConflictException("BR-SRT-02", "MSG-SRT-02", ...)`).
   - Khi tạo mới danh mục, tự động sinh kèm bản ghi `SortingRule` mặc định ở trạng thái `"DRAFT"`.
   - Khi cập nhật hoặc bật/tắt `Status` (`"Active"` / `"Inactive"` — xóa mềm theo `BR-SRT-04` để bảo toàn FK của `RecyclerPrice` và `HandoverRequestItem`/`HandoverReceipt` lịch sử), gọi `_ruleEngine.InvalidateRuleCacheAsync(entity.Code, ct)` để làm mới cache Rule Engine và gọi `_auditLogService.LogAsync(...)` ghi vết kiểm toán.

---

## 6. Giao tiếp Liên Module (Inter-Module Communication) & Tổng hợp `BR-*` / `MSG-*`

### 6.1. Bảng Giao tiếp Liên Module

| Hướng | Module / Thành phần liên kết | Cơ chế giao tiếp | Dữ liệu / Bảng / Sự kiện trao đổi |
| :--- | :--- | :--- | :--- |
| **Upstream → M-04** | **`M-03` (Recycler Onboarding)** | Shared DB (`RecyclerProfiles`) | `M-03` tạo `RecyclerProfile` ban đầu (`VerificationStatus = Pending`) và Staff duyệt lên `Verified` (hoặc `Rejected` kèm `RejectionReason`), là điều kiện tiên quyết để `M-04` cấu hình giá và bật `Online`. |
| **M-04 → Downstream** | **`M-05` (Recycler Discovery)** | Shared DB (`RecyclerProfiles`, `RecyclerPrices`, `WasteCategories`) | `GeoMatchingService` truy vấn trực tiếp `RecyclerProfiles` (`Verified + Online + Location`) và `RecyclerPrices` (`Active`) do `M-04` duy trì. |
| **M-04 → Downstream** | **`M-06` & `M-07` (Handover & Receipt)** | Shared DB (`RecyclerProfiles`, `RecyclerPrices`, `WeeklyScheduleJson`) | `HandoverRequestService` kiểm tra `VerificationStatus == Verified && ActiveStatus == Online`, kiểm tra `MinQuantityKg` của `RecyclerPrice`, đối chiếu khung giờ đặt lịch với `WeeklyScheduleJson`, và khóa `AgreedPricePerKg` theo bảng giá. |
| **M-04 ↔ Cross-cutting** | **`M-15` (`AuditLogService`)** | Synchronous DI (`IAuditLogService?`) | Ghi nhật ký bất biến vào `audit_logs` cho các thao tác quản trị `WasteCategory` (`CREATE_WASTE_CATEGORY`, `UPDATE_WASTE_CATEGORY`, `TOGGLE_WASTE_CATEGORY_STATUS`). |
| **M-04 ↔ Cross-cutting** | **`M-02` (`WasteRuleEngineService`)** | Synchronous DI (`IWasteRuleEngineService?`) | Khi Admin sửa/tắt `WasteCategory`, `RecyclerManagementService` gọi `InvalidateRuleCacheAsync(entity.Code, ct)` để đồng bộ hướng dẫn phân loại AI. |
| **M-04 ↔ Cross-cutting** | **`M-03` (`RecyclerKybPhotoHelper`)** | Static internal helper call | Tái sử dụng `RecyclerKybPhotoHelper.ParsePhotoUrls` để chuẩn hóa danh sách ảnh cơ sở từ `BusinessPhotoUrlsJson`. |

### 6.2. Tổng hợp Quy tắc Nghiệp vụ (`BR-*`) & Mã Thông điệp (`MSG-*`)

| Mã Code | Loại | Ý nghĩa & Vị trí kiểm tra trong Code |
| :--- | :--- | :--- |
| **`BR-AUTH-05` / `MSG-AUTH-04`** | Rule / Msg | Tài khoản bị `Suspended` không được phép cập nhật hồ sơ, bảng giá hoặc bật hoạt động (`EnsureNotSuspended`). |
| **`BR-MTH-01` / `MSG-MTH-03`, `MSG-MTH-05`** | Rule / Msg | Chỉ Recycler có `VerificationStatus == Verified` mới được thao tác giá, lịch tuần, bật Online; `Pending` trả `MSG-MTH-03`, `Rejected` trả `MSG-MTH-05` (`EnsureVerifiedAndOperable`). |
| **`BR-MTH-02`** | Rule | Hồ sơ bị `Rejected` khi gọi `UpdateProfileAsync` được chuyển về `Pending`, xóa `RejectionReason` và đưa về `Offline` để Staff duyệt lại. |
| **`BR-MTH-03` / `MSG-MTH-06`** | Rule / Msg | Để bật `Online` hoặc duy trì trạng thái `Online`, cơ sở phải có tọa độ hợp lệ (`!= (0,0)` và `Location != null`) và ít nhất 1 `RecyclerPrice` `Active` (`ProfileIncomplete()`). Không cho tắt dòng giá `Active` cuối cùng khi đang `Online`. |
| **`BR-MTH-06`** | Rule | Chuyển sang `Offline` luôn được phép; chỉ ẩn khỏi bản đồ tìm kiếm, không làm gián đoạn đơn đang xử lý (`UpdateAvailabilityAsync`). |
| **`BR-MTH-07`** | Rule | Không xóa cứng bảng giá, dùng `PriceStatus.Inactive` để tạm ngưng thu mua; tính cờ `IsOutdated` nếu `UpdatedAt` quá `30` ngày (`PriceStaleDays = 30`). |
| **`BR-SRT-02` / `MSG-SRT-02`** | Rule / Msg | Chặn trùng mã danh mục rác `Code` khi Admin tạo mới (`CreateWasteCategoryAsync`). |
| **`BR-SRT-04` / `MSG-SRT-04`** | Rule / Msg | Vô hiệu hóa mềm danh mục (`Inactive`) thay vì xóa vật lý; chặn thêm/lưu bảng giá cho danh mục `Inactive` (`EnsurePurchasable`). |
| **`MSG-GEN-01`** | Msg | Lỗi validate đầu vào (`ValidateAsync`), giá trị giá/khối lượng không hợp lệ, trùng ngày trong lịch tuần, hoặc định dạng `HH:mm` sai. |
