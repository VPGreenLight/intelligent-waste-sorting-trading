# TÀI LIỆU LUỒNG CODE MODULE M-05: TÌM KIẾM VỰA THEO VỊ TRÍ & GEOCODING PROXY

**Mã Module:** `M-05` (`FE-06`: `G-01`, `U-05`, `U-06`, `EI-08`)  
**Vai trò tham gia (RBAC):** `Public / AllowAnonymous` (`RecyclersDiscoveryController`, `GeocodingController`).

---

## 1. Bản đồ Thành phần Mã nguồn theo Clean Architecture

| Tầng | Thành phần | Đường dẫn tương đối (`src/Ecolink.Backend/`) |
| :--- | :--- | :--- |
| **`Ecolink.WebApi`** | `RecyclersDiscoveryController`, `GeocodingController` | `Ecolink.WebApi/Controllers/RecyclersDiscoveryController.cs`, `GeocodingController.cs` |
| **`Ecolink.Application`** | `IGeoMatchingService`, `IGeocodingProxyService`, `ISubscriptionEntitlementService`, `NearbyRecyclerFilterValidator`, `TradeAndGamificationDtos`, `GeocodingDtos` | `Ecolink.Application/Interfaces/ApplicationInterfaces.cs`, `IGeocodingProxyService.cs`, `Validators/RecyclerValidators.cs`, `Dtos/GeocodingDtos.cs` |
| **`Ecolink.Infrastructure`** | `GeoMatchingService`, `GeocodingProxyService`, `SubscriptionEntitlementService`, `ServicePackageHelpers`, `WasteRuleEngineService` | `Ecolink.Infrastructure/Services/GeoMatchingService.cs`, `GeocodingProxyService.cs`, `SubscriptionEntitlementService.cs`, `ServicePackageHelpers.cs` |
| **`Ecolink.Domain`** | `RecyclerProfile`, `RecyclerPrice`, `WasteCategory`, `UserSubscription` | `Ecolink.Domain/Entities/AuthEntities.cs`, `RecyclerPrice.cs`, `ServicePackageEntities.cs` |

---

## 2. Sơ đồ Luồng Tìm kiếm Vựa Lân cận & Xếp hạng theo Gói Dịch vụ

```mermaid
sequenceDiagram
    autonumber
    actor User
    participant Ctrl as RecyclersDiscoveryController
    participant Val as NearbyRecyclerFilterValidator
    participant Geo as GeoMatchingService
    participant Sub as SubscriptionEntitlementService / Helpers
    participant Rule as WasteRuleEngineService
    participant DB as PostgreSQL

    User->>Ctrl: GET /api/v1/recyclers/nearby?lat=...&lng=...&category=...&radiusKm=10
    Ctrl->>Val: Validate Lat/Lng (!= 0), RadiusKm (0.5..50), Category
    alt Sai tham số
        Ctrl-->>User: HTTP 400 ApiResponse (MSG-MTH-02)
    else Tham số hợp lệ
        Ctrl->>Geo: SearchNearbyRecyclersAsync(filter)
        Geo->>Geo: Tính Bounding Box (minLat..maxLat, minLng..maxLng, hệ số 110.574 / 111.320 * cosLat * 1.05)
        Geo->>DB: Truy vấn RecyclerProfiles (Verified, Online, User Active, Price Active) trong Bounding Box
        Geo->>Geo: Tính khoảng cách chính xác bằng Haversine (R = 6371.0 km) & lọc <= radiusKm
        Geo->>Sub: Đọc quyền lợi UserSubscriptions -> HasVerifiedBadge & IsFeatured (Pro > Premium > Basic)
        Geo->>Geo: Sắp xếp: IsFeatured DESC -> HasVerifiedBadge DESC -> DistanceKm ASC (hoặc price_desc/rating_desc)
        alt TotalFound == 0
            Geo->>Rule: GetSortingGuideAsync(category) -> gắn DiscoveryFallbackSuggestionDto
            Ctrl-->>User: HTTP 200 ApiResponse (TotalFound=0, MSG-MTH-01)
        else Có kết quả
            Ctrl-->>User: HTTP 200 ApiResponse<NearbyRecyclerSearchResponseDto> (MSG-GEN-01)
        end
    end
```

---

## 3. Chi tiết Luồng Code Từng Chức năng Cốt lõi

### 3.1. Tìm kiếm Vựa Theo Bán kính (`RecyclersDiscoveryController.SearchNearby` $\rightarrow$ `GeoMatchingService.SearchNearbyRecyclersAsync`)
1. **Validate bộ lọc (`NearbyRecyclerFilterValidator`):**
   - Bắt buộc `Lat != 0` và `Lng != 0` (nếu không hợp lệ trả `400` với `MSG-MTH-02`).
   - `RadiusKm` nằm trong đoạn `[0.5, 50]` km.
   - `Category` hợp lệ trong nhóm tái chế hỗ trợ (`plastic`, `paper`, `cardboard`, `metal`, `glass`).
2. **Chiến lược lọc 2 pha (Bounding Box SQL + Haversine Exact):**
   - **Pha 1 (EF Core Bounding Box):** Tính khoảng giới hạn vĩ độ/kinh độ quanh vị trí người dùng (`110.574 km/deg` vĩ độ và `111.320 * cos(lat) km/deg` kinh độ kèm biên độ dự phòng `1.05`). Truy vấn các `RecyclerProfile` thỏa: `VerificationStatus == Verified`, `ActiveStatus == Online`, `User.Status == Active`, có `RecyclerPrice` đang hoạt động thuộc `WasteCategory` đang `Active`.
   - **Pha 2 (Exact Haversine Distance & VIP Boost):** Tính khoảng cách chính xác `CalculateDistanceKm` (bán kính Trái Đất `6371.0 km`), loại bỏ điểm vượt quá `RadiusKm`.
   - Nạp quyền lợi gói dịch vụ của từng vựa thông qua `ISubscriptionEntitlementService` (hoặc `UserSubscriptions` + `ServicePackageHelpers.AggregateEntitlements`) để gắn `HasVerifiedBadge` và `IsFeatured`.
   - **Thứ tự sắp xếp mặc định:** `IsFeatured DESC` $\rightarrow$ `HasVerifiedBadge DESC` $\rightarrow$ `DistanceKm ASC` (hỗ trợ tham số `price_desc`, `rating_desc`).
3. **Phương án dự phòng khi không tìm thấy vựa (`TotalFound == 0`):**
   - Gọi `IWasteRuleEngineService.GetSortingGuideAsync(category)` để đính kèm `DiscoveryFallbackSuggestionDto` (hướng dẫn cách phân loại bỏ thùng chuẩn hoặc mở rộng bán kính) và trả về mã `MSG-MTH-01`.
   - Nếu CSDL trống hoặc lỗi kết nối, có dữ liệu fallback `_mockPartners`.

### 3.2. Xem chi tiết Vựa Công khai (`GetRecyclerDetail`)
- `GET /api/v1/recyclers/{recyclerId:guid}?lat=&lng=` gọi `GeoMatchingService.GetRecyclerPublicDetailAsync` trả về hồ sơ công khai, bảng giá đang hoạt động, điểm đánh giá trung bình, danh hiệu VIP và khoảng cách thực tế (nếu truyền `lat/lng`).

### 3.3. Backend Geocoding Proxy (`GeocodingController.SearchPlaces` $\rightarrow$ `GeocodingProxyService.SearchPlacesAsync`)
1. `GET /api/v1/geocoding/search?q=&limit=5`: Từ chối `400 Bad Request` nếu chuỗi tìm kiếm `< 2` ký tự.
2. `GeocodingProxyService` gửi request tới **LocationIQ** (nếu có cấu hình `Geocoding:LocationIqApiKey`) hoặc **OpenStreetMap Nominatim** (`countrycodes=vn`, `accept-language=vi`, header `User-Agent: EcoLinkWastePlatform/1.0`).
3. **Rate-Limit & Cache:**
   - Điều tiết tần suất bằng `SemaphoreSlim` (`550 ms` với LocationIQ, `1100 ms` với Nominatim) để không vượt ngưỡng API miễn phí.
   - Lưu kết quả vào `IMemoryCache` (**12 giờ** cho kết quả có dữ liệu, **20 phút** cho kết quả rỗng).

---

## 4. Tổng hợp Quy tắc Nghiệp vụ & Mã Thông điệp (`BR-*`, `MSG-*`)

- **Business Rules:** `BR-MTH-04` (Chỉ hiển thị vựa đã Verified + Online + Active User), `BR-MTH-05` (Lọc đúng danh mục có giá thu mua & tính khoảng cách chính xác), `BR-PAY-04` (Ưu tiên thứ hạng hiển thị gói Pro/Premium qua `ServicePackageHelpers`), `BR-SRT-04`.
- **Message Codes:** `MSG-MTH-01` (Không tìm thấy vựa trong bán kính), `MSG-MTH-02` (Tọa độ/tham số tìm kiếm không hợp lệ), `MSG-GEN-01`.
