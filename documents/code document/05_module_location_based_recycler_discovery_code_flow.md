# TÀI LIỆU LUỒNG CODE MODULE M-05: TÌM KIẾM VỰA THEO VỊ TRÍ & GEOCODING PROXY

**Mã Module:** `M-05` (`FE-06`: `G-01`, `U-05`, `U-06`, `EI-08`)  
**Vai trò tham gia (RBAC):** `Public / AllowAnonymous` (`RecyclersDiscoveryController`, `GeocodingController`, và endpoint `GET /api/v1/trade/partners/nearby` trên `TradeController`).

---

## 1. Bản đồ Thành phần Mã nguồn & Kiến trúc Class / Dependency Injection (Clean Architecture & DI Graph)

### 1.1. Bản đồ Thành phần theo 4 Tầng Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `RecyclersDiscoveryController`, `GeocodingController`, `TradeController` (`GetNearbyPartners`) | `Ecolink.WebApi/Controllers/RecyclersDiscoveryController.cs`, `Ecolink.WebApi/Controllers/GeocodingController.cs`, `Ecolink.WebApi/Controllers/TradeController.cs` |
| **`Ecolink.Application`** | `IGeoMatchingService`, `IGeocodingProxyService`, `ISubscriptionEntitlementService`, `IWasteRuleEngineService`, `TradeAndGamificationDtos`, `GeocodingDtos`, `NearbyRecyclerFilterValidator` | `Ecolink.Application/Interfaces/ApplicationInterfaces.cs`, `Ecolink.Application/Interfaces/IGeocodingProxyService.cs`, `Ecolink.Application/Interfaces/IPaymentService.cs` (hoặc interface entitlement), `Ecolink.Application/Dtos/TradeAndGamificationDtos.cs`, `Ecolink.Application/Dtos/GeocodingDtos.cs`, `Ecolink.Application/Validators/RecyclerValidators.cs` |
| **`Ecolink.Infrastructure`** | `GeoMatchingService`, `GeocodingProxyService`, `SubscriptionEntitlementService`, `ServicePackageHelpers`, `WasteRuleEngineService`, `RecyclerKybPhotoHelper`, `ApplicationDbContext` | `Ecolink.Infrastructure/Services/GeoMatchingService.cs`, `Ecolink.Infrastructure/Services/GeocodingProxyService.cs`, `Ecolink.Infrastructure/Services/SubscriptionEntitlementService.cs`, `Ecolink.Infrastructure/Services/ServicePackageHelpers.cs`, `Ecolink.Infrastructure/Services/WasteRuleEngineService.cs` |
| **`Ecolink.Domain`** | `RecyclerProfile`, `RecyclerPrice`, `WasteCategory`, `User`, `UserSubscription`, `VerificationStatus`, `RecyclerActiveStatus`, `UserStatus`, `PriceStatus`, `SubscriptionStatus` | `Ecolink.Domain/Entities/AuthEntities.cs`, `Ecolink.Domain/Entities/RecyclerPrice.cs`, `Ecolink.Domain/Entities/WasteEntities.cs`, `Ecolink.Domain/Entities/ServicePackageEntities.cs`, `Ecolink.Domain/Enums/DomainEnums.cs`, `Ecolink.Domain/Enums/PriceStatus.cs` |

### 1.2. Sơ đồ Kiến trúc Dependency Injection (`flowchart LR`)

```mermaid
flowchart LR
    RDC["RecyclersDiscoveryController<br/>(/api/v1/recyclers)"] -->|inject| IGMS["IGeoMatchingService"]
    RDC -->|inject| VAL["IValidator&lt;NearbyRecyclerFilterRequest&gt;<br/>(NearbyRecyclerFilterValidator)"]

    TC["TradeController<br/>(GET /api/v1/trade/partners/nearby)"] -->|inject| IGMS

    GC["GeocodingController<br/>(/api/v1/geocoding)"] -->|inject| IGPS["IGeocodingProxyService"]

    IGMS -.->|Scoped DI| GMS["GeoMatchingService"]
    GMS -->|inject optional| DB["ApplicationDbContext<br/>(PostgreSQL + PostGIS)"]
    GMS -->|inject optional| WRE["IWasteRuleEngineService<br/>(WasteRuleEngineService)"]
    GMS -->|inject optional| SES["ISubscriptionEntitlementService<br/>(SubscriptionEntitlementService)"]
    GMS -->|inject| LOG1["ILogger&lt;GeoMatchingService&gt;"]
    GMS -->|static call| RKH["RecyclerKybPhotoHelper"]
    GMS -->|static call| SPH["ServicePackageHelpers"]

    SES -.->|Scoped DI| SESS["SubscriptionEntitlementService"]
    SESS -->|inject| DB
    SESS -->|inject| MC["IMemoryCache"]

    IGPS -.->|Typed HttpClient 8s timeout| GPS["GeocodingProxyService"]
    GPS -->|inject| HTTP["HttpClient"]
    GPS -->|inject| MC
    GPS -->|inject| CFG["IConfiguration<br/>(Geocoding:LocationIqApiKey)"]
    GPS -->|inject| LOG2["ILogger&lt;GeocodingProxyService&gt;"]
    GPS -->|HTTPS GET| EXT["LocationIQ / OSM Nominatim API"]
```

### 1.3. Chi tiết Constructor Dependencies & Trách nhiệm Từng Thành phần

| Lớp / Thành phần | Tham số Constructor (Exact DI Parameters) | Lifetime | Trách nhiệm cốt lõi |
| :--- | :--- | :--- | :--- |
| **`RecyclersDiscoveryController`** | `IGeoMatchingService geoMatchingService`, `IValidator<NearbyRecyclerFilterRequest> nearbyValidator` | Per-Request | Tiếp nhận yêu cầu tìm kiếm vựa lân cận (`/nearby`) và xem chi tiết công khai (`/{recyclerId:guid}`), validate tọa độ & bộ lọc, ánh xạ `TotalFound == 0` sang `MSG-MTH-01`. |
| **`GeocodingController`** | `IGeocodingProxyService geocodingService` | Per-Request | Điểm cuối proxy tìm kiếm tọa độ địa danh tại Việt Nam (`GET /api/v1/geocoding/search`), kiểm tra độ dài tối thiểu 2 ký tự trước khi gọi service. |
| **`GeoMatchingService`** | `ILogger<GeoMatchingService> logger`, `ApplicationDbContext? db = null`, `IWasteRuleEngineService? ruleEngine = null`, `ISubscriptionEntitlementService? entitlementService = null` | `Scoped` | Seed dữ liệu demo nếu DB chưa có, lọc 2 pha (Bounding Box SQL + Haversine Exact), ghép quyền lợi VIP (`HasVerifiedBadge`, `IsFeatured`), sắp xếp và trả gợi ý fallback khi không có kết quả. |
| **`GeocodingProxyService`** | `HttpClient httpClient`, `IMemoryCache cache`, `IConfiguration configuration`, `ILogger<GeocodingProxyService> logger` | Typed `HttpClient` (`Transient` handler + `Timeout = 8s`) | Chuẩn hóa truy vấn, cache kết quả trong `IMemoryCache` (12 giờ hoặc 20 phút), điều tiết tốc độ toàn cục qua `static SemaphoreSlim RateLimitLock` (`550 ms` / `1100 ms`), gọi LocationIQ hoặc OpenStreetMap Nominatim kèm `User-Agent`. |
| **`SubscriptionEntitlementService`** | `ApplicationDbContext dbContext`, `IMemoryCache cache` | `Scoped` | Truy vấn hàng loạt `UserSubscriptions` còn hiệu lực, cache 2 phút mỗi user (`sub_entitlements:{userId:N}`), tổng hợp tier (`Pro > Premium > Basic`) qua `ServicePackageHelpers.AggregateEntitlements`. |

---

## 2. Bảng Ánh xạ Toàn bộ API Endpoints ↔ Hàm Controller ↔ Hàm Service ↔ Kết quả Trả về

| HTTP & Route | Phân quyền (RBAC) | Hàm Controller | Interface & Implementation Method | HTTP Status & Kết quả Trả về |
| :--- | :--- | :--- | :--- | :--- |
| `GET /api/v1/recyclers/nearby` | `Public` (Không `[Authorize]`) | `RecyclersDiscoveryController.SearchNearby([FromQuery] NearbyRecyclerFilterRequest filter, CancellationToken ct)` | `IGeoMatchingService.SearchNearbyRecyclersAsync(NearbyRecyclerFilterRequest filter, CancellationToken cancellationToken = default)` → gọi `FindNearestPartnersAsync(...)` | `200 OK` → `ApiResponse<NearbyRecyclerSearchResponseDto>` (`MSG-GEN-01` nếu `TotalFound > 0`, `MSG-MTH-01` nếu `TotalFound == 0`); `400 BadRequest` (`MSG-MTH-02`) nếu lỗi validation |
| `GET /api/v1/recyclers/{recyclerId:guid}` | `Public` (Không `[Authorize]`) | `RecyclersDiscoveryController.GetRecyclerDetail(Guid recyclerId, [FromQuery] double? lat = null, [FromQuery] double? lng = null, CancellationToken ct = default)` | `IGeoMatchingService.GetRecyclerPublicDetailAsync(Guid recyclerId, double? userLat = null, double? userLng = null, CancellationToken cancellationToken = default)` | `200 OK` → `ApiResponse<CollectionPartnerDto>` (`MSG-GEN-01`); `404 NotFound` nếu không tìm thấy cơ sở |
| `GET /api/v1/geocoding/search` | `Public` (Không `[Authorize]`) | `GeocodingController.SearchPlaces([FromQuery] string? q, [FromQuery] int limit = 5, CancellationToken ct = default)` | `IGeocodingProxyService.SearchPlacesAsync(string query, int limit = 5, CancellationToken cancellationToken = default)` | `200 OK` → `ApiResponse<GeocodingSearchResponseDto>` (`MSG-GEN-01`); `400 BadRequest` (`MSG-GEN-01`) nếu `q` rỗng hoặc `< 2` ký tự |
| `GET /api/v1/trade/partners/nearby` | `Public` (Legacy/Trade alias) | `TradeController.GetNearbyPartners([FromQuery] double lat, [FromQuery] double lng, [FromQuery] string? category, [FromQuery] double radiusKm = 10.0, CancellationToken ct = default)` | `IGeoMatchingService.FindNearestPartnersAsync(double latitude, double longitude, string? categoryCode = null, double radiusKm = 10.0, CancellationToken cancellationToken = default)` | `200 OK` → `IEnumerable<CollectionPartnerDto>` (trả thẳng mảng JSON không bọc `ApiResponse`) |

---

## 3. Cấu trúc Dữ liệu: Request DTOs, FluentValidation, Domain Entities & Response DTOs

### 3.1. Request DTOs & Luật FluentValidation (`TradeAndGamificationDtos.cs`, `RecyclerValidators.cs`)

| Request DTO / Query | Thuộc tính (Property & Type) | Luật Kiểm tra (Validation Rules) |
| :--- | :--- | :--- |
| **`NearbyRecyclerFilterRequest`** (`[FromQuery]`) | `Lat` (`double`), `Lng` (`double`), `Category` (`string?`), `RadiusKm` (`double = 10.0`), `Keyword` (`string?`), `SortBy` (`string = "distance"`) | **`NearbyRecyclerFilterValidator`**: `Lat`: `InclusiveBetween(-90.0, 90.0)` & `NotEqual(0)` (`MSG-MTH-02`); `Lng`: `InclusiveBetween(-180.0, 180.0)` & `NotEqual(0)` (`MSG-MTH-02`); `RadiusKm`: `InclusiveBetween(0.5, 50.0)`; `Category`: rỗng hoặc thuộc `{ "plastic", "paper", "cardboard", "metal", "glass" }`. |
| **`SearchPlaces` Query** | `q` (`string?`), `limit` (`int = 5`) | Controller kiểm tra `string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2` → trả `400 BadRequest`. Trong `GeocodingProxyService`: chuẩn hóa gộp khoảng trắng, cắt tối đa `120` ký tự, `Math.Clamp(limit, 1, 8)`. |

### 3.2. Domain Entities & Bảng PostgreSQL Đọc/Truy vấn

| Entity (`Ecolink.Domain`) | `DbSet<T>` & Bảng PostgreSQL | Trường & Điều kiện Lọc chính |
| :--- | :--- | :--- |
| **`RecyclerProfile`** | `RecyclerProfiles` → `recycler_profiles` | `UserId` (PK), `FacilityName`, `RepresentativeName`, `BusinessAddress`, `Latitude`, `Longitude`, `Location` (`geometry(Point, 4326)`), `ContactPhone`, `OperatingHours`, `Description`, `BusinessPhotoUrl`, `BusinessPhotoUrlsJson`, `RecyclerType`, `AverageRating`, `TotalReviews`. Lọc: `VerificationStatus == Verified && ActiveStatus == Online` (trong detail thì không ép `Online`). |
| **`User`** | `Users` → `users` | Lọc `User != null && User.Status == UserStatus.Active`. |
| **`RecyclerPrice`** | `RecyclerPrices` → `recycler_price_list` | Include có điều kiện: `Status == PriceStatus.Active && WasteCategory != null && WasteCategory.Status == "Active"`. |
| **`WasteCategory`** | `WasteCategories` → `waste_categories` | Kiểm tra `IsRecyclable && Status == "Active"` trước khi tìm kiếm theo `categoryCode`. |
| **`UserSubscription`** | `UserSubscriptions` → `user_subscriptions` | Đọc các gói `Status == SubscriptionStatus.Active && StartsAt <= utcNow && ExpiresAt > utcNow` để xác định `HasVerifiedBlueBadge` và `IsFeaturedMapMarker`. |

### 3.3. Response DTOs (`TradeAndGamificationDtos.cs`, `GeocodingDtos.cs`)

- **`NearbyRecyclerSearchResponseDto`**: `TotalFound` (`int`), `SearchRadiusKm` (`double`), `FilteredCategory` (`string?`), `Items` (`IReadOnlyList<CollectionPartnerDto>`), `FallbackSuggestion` (`DiscoveryFallbackSuggestionDto?`).
- **`CollectionPartnerDto`**: `Id` (`Guid` — chính là `RecyclerProfile.UserId`), `FacilityName`, `RepresentativeName`, `Address`, `Latitude`, `Longitude`, `DistanceKm` (`double`, làm tròn 2 chữ số), `ContactPhone`, `OperatingHours`, `Description`, `BusinessPhotoUrl`, `RecyclerType`, `BusinessPhotoUrls` (`List<string>`), `HasVerifiedBadge` (`bool`), `IsFeatured` (`bool`), `AverageRating` (`decimal`), `TotalReviews` (`int`), `Materials` (`List<AcceptedMaterialDto>`).
- **`AcceptedMaterialDto`**: `CategoryCode`, `CategoryName`, `PricePerKg`, `MinimumQuantityKg`, `CollectionConditions`, `LastUpdatedAt`.
- **`DiscoveryFallbackSuggestionDto`**: `SuggestedExpandedRadiusKm` (`double`, mặc định `25.0`, khi tạo động bằng `Math.Min(50.0, Math.Round(filter.RadiusKm * 2.5, 1))`), `GuidanceMessage`, `PublicBinSortingGuide` (`WasteSortingGuideDto?`), `AllowCommunityPickupPost` (`bool`).
- **`GeocodingSearchResponseDto`**: `Query`, `Provider` (`"locationiq" | "nominatim" | "none"`), `Cached` (`bool`), `Attribution`, `Items` (`List<GeocodingSuggestionDto>` gồm `PlaceId`, `ShortLabel`, `DisplayName`, `Latitude`, `Longitude`, `CategoryType`).

---

## 4. Sơ đồ Tuần tự Luồng Dữ liệu (`sequenceDiagram`)

```mermaid
sequenceDiagram
    autonumber
    actor User
    participant RDC as RecyclersDiscoveryController
    participant Val as NearbyRecyclerFilterValidator
    participant GMS as GeoMatchingService
    participant DB as ApplicationDbContext (PostgreSQL)
    participant SES as SubscriptionEntitlementService
    participant WRE as WasteRuleEngineService
    participant GC as GeocodingController
    participant GPS as GeocodingProxyService
    participant MC as IMemoryCache
    participant EXT as Nominatim / LocationIQ

    Note over User,WRE: Luồng 1: Tìm kiếm vựa thu mua lân cận (GET /api/v1/recyclers/nearby)
    User->>RDC: GET /api/v1/recyclers/nearby?lat=21.01&lng=105.53&category=plastic&radiusKm=10
    RDC->>Val: ValidateAsync(filter, ct)
    alt Sai tọa độ / Lat=0 / Lng=0 / RadiusKm ngoài [0.5..50]
        RDC-->>User: HTTP 400 ApiResponse Fail ("MSG-MTH-02")
    else Hợp lệ
        RDC->>GMS: SearchNearbyRecyclersAsync(filter, ct)
        GMS->>GMS: FindNearestPartnersAsync(Lat, Lng, Category, RadiusKm)
        GMS->>DB: EnsureDemoRecyclerPricesSeededAsync (nếu chưa kiểm tra) & lấy activeCodeSet
        GMS->>GMS: Tính Bounding Box (110.574 km/deg, 111.320 * cosLat * 1.05)
        GMS->>DB: Query RecyclerProfiles (Verified, Online, User Active, Price Active) trong Box
        GMS->>GMS: Lọc chính xác bằng Haversine (R = 6371.0 km) <= safeRadiusKm
        GMS->>SES: GetBatchEntitlementsAsync(partnerIds, ct)
        SES->>MC: Kiểm tra cache sub_entitlements:{id} (TTL 2 phút) -> fallback DB UserSubscriptions
        SES-->>GMS: HasVerifiedBlueBadge & IsFeaturedMapMarker
        GMS->>GMS: Sắp xếp: IsFeatured DESC -> HasVerifiedBadge DESC -> DistanceKm ASC
        GMS->>GMS: Lọc thêm theo Keyword & SortBy (price_desc / rating_desc)
        alt TotalFound == 0
            GMS->>WRE: GetSortingGuideAsync(categoryCode, ct)
            GMS-->>RDC: NearbyRecyclerSearchResponseDto (FallbackSuggestion != null)
            RDC-->>User: HTTP 200 ApiResponse (MSG-MTH-01)
        else TotalFound > 0
            GMS-->>RDC: NearbyRecyclerSearchResponseDto
            RDC-->>User: HTTP 200 ApiResponse (MSG-GEN-01)
        end
    end

    Note over User,EXT: Luồng 2: Tra cứu địa danh qua Geocoding Proxy (GET /api/v1/geocoding/search)
    User->>GC: GET /api/v1/geocoding/search?q=Hòa Lạc&limit=5
    GC->>GPS: SearchPlacesAsync("Hòa Lạc", 5, ct)
    GPS->>MC: TryGetValue("ecolink:geocoding:v1:{provider}:5:hòa lạc")
    alt Cache Hit
        GPS-->>GC: GeocodingSearchResponseDto (Cached = true)
    else Cache Miss
        GPS->>GPS: RateLimitLock.WaitAsync() & Task.Delay (550ms LocationIQ / 1100ms Nominatim)
        GPS->>EXT: HttpClient.SendAsync(GET với User-Agent EcoLinkWastePlatform/1.0)
        EXT-->>GPS: JSON Array địa danh
        GPS->>MC: Cache kết quả (12h nếu có items, 20m nếu rỗng)
        GPS-->>GC: GeocodingSearchResponseDto (Cached = false)
    end
    GC-->>User: HTTP 200 ApiResponse<GeocodingSearchResponseDto>
```

---

## 5. Luồng Dữ liệu, Gọi Hàm & Trả Kết quả Chi tiết theo Từng Chức năng (Method-by-Method Walkthrough)

### 5.1. Tìm kiếm Vựa Thu mua theo Bán kính (`GET /api/v1/recyclers/nearby` → `SearchNearbyRecyclersAsync`)

1. **Đầu vào & Validation**:
   - `RecyclersDiscoveryController.SearchNearby([FromQuery] NearbyRecyclerFilterRequest filter, ct)` chạy `_nearbyValidator.ValidateAsync(filter, ct)`.
   - Nếu `!validationResult.IsValid` (ví dụ `Lat == 0`, `Lng == 0`, `RadiusKm < 0.5 || > 50`, hoặc `Category` không thuộc 5 nhóm hỗ trợ) → trả `400 BadRequest` với `MessageCode = "MSG-MTH-02"` và danh sách lỗi.
2. **Xử lý bên trong `GeoMatchingService.FindNearestPartnersAsync`**:
   - Chuẩn hóa `normalizedCategory = categoryCode.Trim().ToLowerInvariant()`, giới hạn `safeRadiusKm = Math.Clamp(radiusKm, 0.5, 50.0)`.
   - Nếu `_db != null`:
     - Gọi `EnsureDemoRecyclerPricesSeededAsync(ct)` (dùng `static SemaphoreSlim SeedLock` + cờ `_demoSeedChecked`) để tự động khởi tạo 6 danh mục chuẩn và 11 cơ sở mẫu khu vực Hòa Lạc / Hà Nội / TP.HCM nếu DB chưa có dữ liệu demo.
     - Lấy danh sách `Code` của `WasteCategories` đang `IsRecyclable && Status == "Active"`. Nếu `hasAnyCategories && normalizedCategory != null && !activeCodeSet.Contains(normalizedCategory)` → trả ngay danh sách rỗng (chặn tìm danh mục đã tắt `BR-SRT-04`).
     - **Pha 1 — Bounding Box SQL**:
       - Tính độ lệch tọa độ theo vĩ độ hiện tại:
         - `cosLat = Math.Max(0.1, Math.Cos(DegreesToRadians(latitude)))`
         - `latDeltaDeg = safeRadiusKm / 110.574`
         - `lngDeltaDeg = safeRadiusKm / (111.320 * cosLat)`
         - Mở rộng biên độ an toàn `* 1.05` để tính `minLat`, `maxLat`, `minLng`, `maxLng`.
       - Thực thi LINQ trên `_db.RecyclerProfiles.AsNoTracking()` kết hợp `Include(r => r.User)` và filtered `Include(r => r.Prices.Where(p => p.Status == PriceStatus.Active && p.WasteCategory != null && p.WasteCategory.Status == "Active")).ThenInclude(p => p.WasteCategory)`.
       - Điều kiện `Where`: `VerificationStatus == Verified`, `ActiveStatus == Online`, `User.Status == Active`, nằm trong `[minLat..maxLat]` & `[minLng..maxLng]`, và có ít nhất 1 `RecyclerPrice` Active (nếu có `normalizedCategory` thì phải khớp `WasteCategory.Code.ToLower() == normalizedCategory`).
     - **Pha 2 — Haversine Exact & VIP Enrichment**:
       - Tính khoảng cách thực tế theo công thức Haversine (`EarthRadiusKm = 6371.0`), lọc `distance <= safeRadiusKm`, làm tròn `Math.Round(distance, 2)` và map sang `CollectionPartnerDto` qua `MapProfileToPartnerDto`.
       - Nếu `results.Count > 0`: gọi `EnrichPartnerEntitlementsAsync(results, ct)` → ưu tiên gọi `ISubscriptionEntitlementService.GetBatchEntitlementsAsync(...)` (hoặc truy vấn trực tiếp `UserSubscriptions` nếu `_entitlementService == null`) để gán `HasVerifiedBadge = ent.HasVerifiedBlueBadge` và `IsFeatured = ent.IsFeaturedMapMarker` (`BR-PAY-04`).
       - Sắp xếp mặc định: `OrderByDescending(p => p.IsFeatured).ThenByDescending(p => p.HasVerifiedBadge).ThenBy(p => p.DistanceKm)`.
     - **Fallback In-Memory/No-DB**: Nếu `_db == null` hoặc lỗi truy vấn DB (catch Exception) hoặc bảng `RecyclerProfiles` hoàn toàn trống, duyệt `_mockPartners` tính Haversine để đảm bảo hệ thống vẫn phản hồi khi chạy chế độ demo không có DB.
3. **Xử lý bổ sung trong `SearchNearbyRecyclersAsync`**:
   - Nếu `filter.Keyword` khác rỗng → lọc tiếp theo `FacilityName` hoặc `Address` (case-insensitive).
   - Xử lý `filter.SortBy`:
     - `"price_desc"` (khi có `filter.Category`): sắp xếp theo `PricePerKg` của danh mục đó giảm dần, sau đó `DistanceKm` tăng dần.
     - `"rating_desc"`: sắp xếp theo `AverageRating` giảm dần → `TotalReviews` giảm dần → `DistanceKm` tăng dần.
   - Nếu `partners.Count == 0`: gọi `_ruleEngine.GetSortingGuideAsync(categoryCode, ct)` (mặc định `"plastic"` nếu không truyền category) và dựng `DiscoveryFallbackSuggestionDto` với `SuggestedExpandedRadiusKm = Math.Min(50.0, Math.Round(filter.RadiusKm * 2.5, 1))`, `PublicBinSortingGuide`, và `AllowCommunityPickupPost`.
4. **Đầu ra & JSON mẫu**:

```json
{
  "success": true,
  "messageCode": "MSG-GEN-01",
  "message": "Tìm thấy 1 cơ sở thu mua trong bán kính 10 km.",
  "data": {
    "totalFound": 1,
    "searchRadiusKm": 10.0,
    "filteredCategory": "plastic",
    "items": [
      {
        "id": "22222222-2222-2222-2222-222222222222",
        "facilityName": "Vựa phế liệu EcoGreen Hòa Lạc",
        "representativeName": "Trần Thu Gom",
        "address": "Số 18 Đại lộ Thăng Long, Khu CNC Hòa Lạc, Thạch Thất, Hà Nội",
        "latitude": 21.0138,
        "longitude": 105.5256,
        "distanceKm": 0.92,
        "contactPhone": "0988776655",
        "operatingHours": "07:30 - 18:30",
        "description": "Chuyên thu mua nhựa sạch, bìa carton...",
        "businessPhotoUrl": null,
        "recyclerType": "Facility",
        "businessPhotoUrls": [],
        "hasVerifiedBadge": true,
        "isFeatured": true,
        "averageRating": 4.8,
        "totalReviews": 56,
        "materials": [
          {
            "categoryCode": "plastic",
            "categoryName": "Nhựa tái chế (Plastic)",
            "pricePerKg": 7000,
            "minimumQuantityKg": 1.0,
            "collectionConditions": "Chai nhựa PET/HDPE đã tráng sạch, bẹp chai",
            "lastUpdatedAt": "2026-11-29T08:00:00Z"
          }
        ]
      }
    ],
    "fallbackSuggestion": null
  },
  "errors": null,
  "timestamp": "2026-11-30T10:15:00Z"
}
```

---

### 5.2. Xem Chi tiết Cơ sở Công khai (`GET /api/v1/recyclers/{recyclerId:guid}` → `GetRecyclerPublicDetailAsync`)

1. **Đầu vào**: Route `recyclerId` (`Guid`), Query tùy chọn `lat` (`double?`), `lng` (`double?`).
2. **Xử lý bên trong `GeoMatchingService.GetRecyclerPublicDetailAsync`**:
   - Truy vấn `RecyclerProfiles.AsNoTracking()` kèm `User` và `Prices` (`Status == PriceStatus.Active`), điều kiện `r.UserId == recyclerId && r.VerificationStatus == VerificationStatus.Verified && r.User != null && r.User.Status == UserStatus.Active` (cho phép xem hồ sơ chi tiết dù cơ sở tạm thời `Offline`, miễn đã `Verified` và User đang `Active`).
   - Nếu có `userLat` và `userLng` hợp lệ (`!= 0`), tính `DistanceKm` qua Haversine và làm tròn 2 chữ số.
   - Gọi `EnrichPartnerEntitlementsAsync([detailDto], ct)` để gắn huy hiệu `HasVerifiedBadge` & `IsFeatured`.
   - Nếu không tìm thấy trong DB, tìm trong `_mockPartners`; không thấy nữa → ném `NotFoundException("Không tìm thấy cơ sở thu mua.")` (HTTP `404`).
3. **Đầu ra**: `200 OK` → `ApiResponse<CollectionPartnerDto>` (`MessageCode = "MSG-GEN-01"`).

---

### 5.3. Backend Geocoding Proxy (`GET /api/v1/geocoding/search` → `GeocodingProxyService.SearchPlacesAsync`)

1. **Đầu vào & Guard tại Controller**:
   - `GeocodingController.SearchPlaces(string? q, int limit = 5, ct)`: nếu `q` rỗng hoặc `< 2` ký tự → trả ngay `400 BadRequest` (`MSG-GEN-01`).
2. **Xử lý bên trong `GeocodingProxyService.SearchPlacesAsync`**:
   - **Chuẩn hóa & Khóa cache**: `NormalizeQuery(query)` gom nhiều khoảng trắng thành 1 và cắt tối đa `120` ký tự; `clampedLimit = Math.Clamp(limit, 1, 8)`.
   - Kiểm tra cấu hình `_configuration["Geocoding:LocationIqApiKey"]`: nếu có key chọn provider `"locationiq"`, ngược lại dùng `"nominatim"`.
   - Kiểm tra `IMemoryCache` với key `ecolink:geocoding:v1:{providerName}:{clampedLimit}:{normalizedQuery.ToLowerInvariant()}`. Nếu có → trả về ngay với `Cached = true`.
   - **Double-checked Lock & Rate Limiting**:
     - Chiếm `RateLimitLock.WaitAsync(ct)` (`static SemaphoreSlim(1, 1)`).
     - Kiểm tra lại `_cache.TryGetValue` lần 2 để tránh duplicate upstream call khi nhiều request đồng thời.
     - Tính khoảng thời gian đã trôi qua từ `_lastUpstreamRequestAt`: nếu `< minIntervalMs` (`550 ms` với LocationIQ, `1100 ms` với Nominatim) → `await Task.Delay(waitMs, ct)`.
   - **Gọi Upstream API**:
     - Gắn header `User-Agent: EcoLinkWastePlatform/1.0 (FPT-University-Capstone-Project)`, `Accept: application/json`, `Accept-Language: vi,en;q=0.8`.
     - Giới hạn phạm vi Việt Nam (`countrycodes=vn&accept-language=vi&addressdetails=1`).
     - Thực hiện `_httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)` (timeout 8 giây cấu hình trong `DependencyInjection.cs`).
     - Nếu upstream lỗi HTTP hoặc exception mạng → log warning và trả danh sách rỗng an toàn (không làm sập API).
   - **Parse & Cache**:
     - `ParseSuggestions(doc.RootElement)` kiểm tra tọa độ hợp lệ, tạo `ShortLabel` qua `BuildShortLabel` (bỏ mã bưu chính 5–6 số và `"Việt Nam"`, lấy tối đa 3 thành phần đầu).
     - Lưu `_cache.Set(cacheKey, items, ttl)` với `TTL = 12 giờ` nếu `items.Count > 0`, hoặc `20 phút` nếu rỗng.
3. **Đầu ra & JSON mẫu**:

```json
{
  "success": true,
  "messageCode": "MSG-GEN-01",
  "message": "Tìm thấy 1 khu vực phù hợp.",
  "data": {
    "query": "Hòa Lạc",
    "provider": "nominatim",
    "cached": false,
    "attribution": "© OpenStreetMap contributors",
    "items": [
      {
        "placeId": "315948271",
        "shortLabel": "Hòa Lạc, Thạch Thất, Hà Nội",
        "displayName": "Hòa Lạc, Huyện Thạch Thất, Thành phố Hà Nội, Việt Nam",
        "latitude": 21.012456,
        "longitude": 105.52789,
        "categoryType": "administrative"
      }
    ]
  },
  "errors": null,
  "timestamp": "2026-11-30T10:20:00Z"
}
```

---

## 6. Giao tiếp Liên Module (Inter-Module Communication) & Tổng hợp `BR-*` / `MSG-*`

### 6.1. Bảng Giao tiếp Liên Module

| Hướng | Module / Thành phần liên kết | Cơ chế giao tiếp | Dữ liệu / Chức năng trao đổi |
| :--- | :--- | :--- | :--- |
| **M-04 → M-05** | **Recycler Profile & Pricing** | Shared DB (`RecyclerProfiles`, `RecyclerPrices`, `WasteCategories`) | `GeoMatchingService` chỉ hiển thị vựa có `VerificationStatus == Verified`, `ActiveStatus == Online`, `User.Status == Active` và bảng giá `Active`. |
| **M-12 → M-05** | **Service Packages (`SubscriptionEntitlementService`)** | Synchronous DI (`ISubscriptionEntitlementService`) + `IMemoryCache` | Nạp cờ `HasVerifiedBlueBadge` & `IsFeaturedMapMarker` cho từng vựa để ưu tiên xếp hạng trên bản đồ (`IsFeatured DESC` → `HasVerifiedBadge DESC` → `DistanceKm ASC`). |
| **M-02 → M-05** | **AI Waste Sorting (`WasteRuleEngineService`)** | Synchronous DI (`IWasteRuleEngineService`) | Khi không tìm thấy vựa trong bán kính (`TotalFound == 0`), gọi `GetSortingGuideAsync(categoryCode, ct)` để gắn hướng dẫn phân loại bỏ thùng công cộng vào `FallbackSuggestion`. |
| **M-11 → M-05** | **Reviews & Ratings (`ReviewService`)** | Shared DB (`RecyclerProfiles.AverageRating`, `TotalReviews`) | `ReviewService` cập nhật sẵn `AverageRating` và `TotalReviews` (O(1)) trên `RecyclerProfile` để `GeoMatchingService` đọc và hỗ trợ `sortBy=rating_desc`. |
| **M-05 → M-06 / M-09** | **Handover / Trade (`HandoverRequestController`, `TradeController`)** | Output DTO (`CollectionPartnerDto.Id` & `Materials`) | Frontend lấy `Id` (`RecyclerProfile.UserId`) và `CategoryCode` từ kết quả tìm kiếm bản đồ để truyền vào `POST /api/v1/handover-requests` hoặc `POST /api/v1/trade/orders`. |

### 6.2. Tổng hợp Quy tắc Nghiệp vụ (`BR-*`) & Mã Thông điệp (`MSG-*`)

| Mã Code | Loại | Ý nghĩa & Vị trí kiểm tra trong Code |
| :--- | :--- | :--- |
| **`BR-MTH-01` / `BR-MTH-04`** | Rule | Chỉ hiển thị cơ sở đã `Verified`, đang `Online`, tài khoản `Active` và có ít nhất 1 dòng giá `Active` khớp danh mục. |
| **`BR-MTH-05`** | Rule | Lọc theo tọa độ Bounding Box + Haversine trong bán kính `0.5..50 km`; dùng Backend Geocoding Proxy tuân thủ policy Nominatim/LocationIQ. |
| **`BR-MTH-06` / `BR-MTH-07`** | Rule | Vựa `Offline` hoặc dòng giá `Inactive` tự động bị loại khỏi kết quả tìm kiếm bản đồ `FindNearestPartnersAsync`. |
| **`BR-PAY-04`** | Rule | Ưu tiên thứ hạng hiển thị gói Pro (Tích xanh + Ghim nổi bật) thông qua `SubscriptionEntitlementService` & `ServicePackageHelpers`. |
| **`BR-SRT-04`** | Rule | Danh mục rác `Inactive` bị loại khỏi điều kiện tìm kiếm và không trả về trong `AcceptedMaterialDto`. |
| **`MSG-MTH-01`** | Msg | Trả về `200 OK` kèm `MessageCode = "MSG-MTH-01"` và `FallbackSuggestion` khi `TotalFound == 0`. |
| **`MSG-MTH-02`** | Msg | Trả về `400 BadRequest` khi thiếu tọa độ GPS (`Lat == 0` hoặc `Lng == 0`) hoặc tham số tìm kiếm ngoài miền hợp lệ (`NearbyRecyclerFilterValidator`). |
| **`MSG-GEN-01`** | Msg | Mã thành công chuẩn khi tìm thấy cơ sở/chi tiết vựa hoặc kết quả geocoding; đồng thời dùng khi query `q < 2` ký tự ở `GeocodingController`. |
