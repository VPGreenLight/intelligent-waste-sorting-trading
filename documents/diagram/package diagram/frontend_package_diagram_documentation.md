# TÀI LIỆU ĐẶC TẢ SƠ ĐỒ GÓI FRONTEND (`ecolink-web`)
## HỆ THỐNG PHÂN LOẠI RÁC THÔNG MINH & KẾT NỐI THU GOM PHẾ LIỆU ECOLINK

- **Dự án:** EcoLink – Intelligent Waste Sorting & Trading Platform (`SEP490-G141`)
- **Tệp sơ đồ Draw.io chuẩn hóa:** [ecolink_frontend_package_diagram.drawio](./ecolink_frontend_package_diagram.drawio)
- **Kiến trúc đích:** React 19 + TypeScript + Vite SPA kết nối Core Backend `.NET 10` (`Ecolink.WebApi`), SignalR Hubs và AI Vision Service (`FastAPI`)

---

## 1. GIỚI THIỆU & KIẾN TRÚC TỔNG QUAN TRONG SƠ ĐỒ

Sơ đồ [`ecolink_frontend_package_diagram.drawio`](./ecolink_frontend_package_diagram.drawio) tổ chức toàn bộ mã nguồn [`ecolink-web`](../../../../ecolink-web/) theo mô hình **4 tầng kiến trúc chuẩn (Layered Frontend Architecture)** kèm mô-đun lớp phủ bản đồ chủ quyền GIS:

```mermaid
flowchart TB
    subgraph Boundary["EcoLink Frontend Package (sys_boundary)"]
        L1["1. Presentation, Routing & Role Guard<br/>(App.tsx, RequireRole.tsx, Auth/Public/User/Portals)"]
        L2["2. UI & Design System<br/>(Business UI, AdminShell & Layout, Public Assets/CSS)"]
        L3["3. Logic, State & Scoped Logic<br/>(session/popupAuth, SignalR Hubs, virtualTree/hydration, hooks)"]
        L4["4. Service & Infrastructure<br/>(api.ts & 12 *Api.ts, Persistence, DTO Contracts, src/data)"]
        GIS["GIS Map Sovereignty Overlay<br/>(vietnamMapSovereignty.ts)"]
    end

    L1 -. "use / authorize" .-> L2
    L1 -. "reactive / use / scoped state" .-> L3
    L1 -. "request / fetch" .-> L4
    L2 -. "logic" .-> L3
    L2 -. "map overlay" .-> GIS
    L3 -. "api" .-> L4
```

---

## 2. BẢNG MÔ TẢ PACKAGE THEO MẪU BÁO CÁO (PACKAGE DESCRIPTIONS)

Bảng dưới đây đối chiếu 1–1 theo đúng tên các gói thư mục/tệp đang hiển thị trong [`ecolink_frontend_package_diagram.drawio`](./ecolink_frontend_package_diagram.drawio) theo thứ tự từ tầng **Presentation $\rightarrow$ UI $\rightarrow$ Logic $\rightarrow$ Service & Infrastructure**:

### *Package descriptions*

| No | Package | Description |
| :---: | :--- | :--- |
| 01 | **Presentation, Routing & Role Guard** | Top-level presentation container organizing global routing, lazy route loading, role guards, and all page modules across public and authenticated portals. |
| 02 | **App.tsx & RequireRole.tsx** *(Global Router & RBAC Guard)* | Defines React Router paths, lazy-loaded Suspense routes, global popup authentication listeners, and role-based access enforcement (`User`, `Recycler`, `Staff`, `Admin`). |
| 03 | **src/pages/ (Auth)** *(Login, Register, ResetPassword, Google OAuth)* | Contains authentication views handling credential sign-in, new User registration, Google OAuth sign-in, password recovery, and logout confirmation flows. |
| 04 | **src/pages/ & pages/{user,account}** *(Public, Scanner, Map, Handover, Payout)* | Houses public portal screens (`Home`, `Scanner`, `MapPage`, `Guidance`, `Waste`, `Blog`, `Rewards`, `Leaderboard`, `EcoFactsPage`, `Terms`) plus User & shared account pages (`Receipt`, `Payout`, `Transactions`, `Gamification`, `Profile`, `Password`, `Notifications`, `Chat`). |
| 05 | **src/pages/{recycler,staff,admin}** *(Role Portals & Admin Governance)* | Provides role-specific operational portals for Recyclers (`requests`, `catalog`, `facility`, `receipt`, `reviews`, `packages`), Staff (`ai-review`, `dataset`, `applications`, `complaints`, `accounts`, `blog`, `ecofacts`, `gifts`), and Admin (`reports`, `staff`, `permissions`, `categories`, `policy`, `gamification`, `fees`, `reconciliation`). |
| 06 | **UI & Design System** | Architectural layer grouping domain business widgets, shared portal shells, admin UI primitives, static media assets, and design styles. |
| 07 | **src/components/ (Business UI)** *(LeafletMap, VietQR, SponsoredEcoAd, CheckIn)* | Implements reusable domain UI components including interactive Leaflet maps, VietQR payment modals, sponsored Eco-Ad gates, daily check-in widgets, review stars, and Virtual Tree controls. |
| 08 | **src/components/admin/ & Layout.tsx** *(AdminShell, PlatformPoliciesTab, ui.tsx)* | Supplies shared page layouts (`Layout.tsx`, `Navbar`, `MobileNav`, `Footer`, `Portal.tsx`, `AuthLayout.tsx`), the internal `AdminShell` workspace frame (`Shell.tsx`), policy tabs, and admin data/UI primitives. |
| 09 | **public/ & src/index.css** *(Static Media, Icons & CSS Styles)* | Stores static images, brand icons, public assets, TailwindCSS styling configuration, and global CSS rules for consistent rendering. |
| 10 | **Logic, State & Scoped Logic** | Client-side state and coordination layer managing authentication state synchronization, SignalR real-time clients, feature-scoped state, and custom React hooks. |
| 11 | **src/lib/session.ts & popupAuth.ts** *(Global Auth & Entitlements)* | Synchronizes reactive authentication snapshots, user entitlements (`IsAdFree`, quotas), cross-window `postMessage` auth events, and popup login helpers. |
| 12 | **src/lib/chatApi.ts & notificationsApi.ts** *(SignalR Realtime Client)* | Manages real-time WebSocket connections to Backend SignalR hubs (`/hubs/negotiation-chat` and `/hubs/notifications`) with automatic reconnect handling and live message/alert APIs. |
| 13 | **src/lib/virtualTree.ts & hydration.ts** *(Scoped & SSR Smoke State)* | Encapsulates local Virtual Tree care/growth state helpers (`virtualTree.ts`) and SSR smoke-test hydration state guards (`hydration.ts`). |
| 14 | **src/hooks/** *(useDebouncedValue.ts)* | Provides shared custom React hooks such as input debouncing utilities to optimize search and filter API requests. |
| 15 | **Service & Infrastructure** | Core frontend infrastructure layer encapsulating typed HTTP communication, token persistence helpers, API DTO contracts, fallback datasets, and environment typings. |
| 16 | **src/lib/api.ts & 12 Domain \*Api.ts** *(Typed Fetcher, Auto-Refresh & Endpoints)* | Provides the centralized HTTP client (`api.ts`) with automatic cookie/Bearer refresh rotation alongside 12 typed REST domain clients (`authApi`, `wasteScanApi`, `aiCurationApi`, `recyclerDiscoveryApi`, `recyclerWorkflowApi`, `reviewComplaintApi`, `servicePackageApi`, `gamificationApi`, `blogApi`, `policyApi`, `governanceApi`, `geocodingApi`). |
| 17 | **src/lib/session.ts (Persistence)** *(AccessToken, Cookie & LocalStorage)* | Manages persistent browser session flags (`ecolink_session_active`), cookie credential behavior, and safe local storage synchronization across tabs. |
| 18 | **src/lib/\*Api.ts (DTO Contracts)** *(Request/Response Types & ApiError)* | Defines TypeScript DTO interfaces, request/response contracts, domain status enums, and structured `ApiError` error normalization aligned with the `.NET 10` API. |
| 19 | **src/data/ & vite-env.d.ts** *(Offline Data, rewards.ts & Env)* | Supplies static fallback datasets (`waste.ts`, `rewards.ts`, `checkin.ts`, `nav.ts`, `portal.ts`, `ops.ts`), display formatters, and Vite client environment type declarations. |
| 20 | **src/lib/vietnamMapSovereignty.ts** *(GIS Map Sovereignty Overlay)* | Renders verified national geographic overlays and Hoang Sa / Truong Sa archipelago markers on top of interactive Leaflet map instances. |

---

## 3. BẢNG ĐỐI CHIẾU PHỤ THUỘC GIỮA CÁC GÓI TRÊN SƠ ĐỒ (`ecolink_frontend_package_diagram.drawio`)

| Mũi tên phụ thuộc (`Dependency`) | Từ Package (`Source`) | Tới Package (`Target`) | Ý nghĩa kiến trúc |
| :--- | :--- | :--- | :--- |
| `redirect` | `App.tsx & RequireRole.tsx` | `src/pages/ (Auth)` | Điều hướng người dùng chưa xác thực hoặc hết phiên sang màn hình đăng nhập/đặt lại mật khẩu. |
| `authorize` | `App.tsx & RequireRole.tsx` | `src/pages/ & pages/{user,account}`, `src/pages/{recycler,staff,admin}` | Kiểm tra quyền vai trò (`User`, `Recycler`, `Staff`, `Admin`) trước khi render route được bảo vệ. |
| `use` | `src/pages/ (Auth)`, `pages/{user,account}`, `pages/{recycler,staff,admin}` | `UI & Design System` | Toàn bộ màn hình dùng chung khung `Layout`/`AdminShell`, widget nghiệp vụ và design system. |
| `reactive` | `src/pages/ & pages/{user,account}` | `src/lib/session.ts & popupAuth.ts` | Lắng nghe trạng thái phiên đăng nhập và quyền lợi gói dịch vụ theo thời gian thực (`useSession`). |
| `use` | `src/pages/{recycler,staff,admin}` | `src/lib/chatApi.ts & notificationsApi.ts` | Giao tiếp phòng chat đa đơn (`Recycler`) và nhận thông báo tức thời qua SignalR. |
| `scoped state` | `pages/{user,account}`, `pages/{recycler,staff,admin}` | `src/lib/virtualTree.ts & hydration.ts` | Đọc trạng thái cục bộ của Cây Xanh Ảo và cơ chế hydration an toàn khi check SSR. |
| `logic` | `UI & Design System` | `src/hooks/` | Các component UI (Search bar, Filter) tái sử dụng hook `useDebouncedValue`. |
| `base` / `icons / styles` | `src/components/ (Business UI)` | `admin/ & Layout.tsx` $\rightarrow$ `public/ & index.css` | Component nghiệp vụ kế thừa khung/UI chuẩn và tài nguyên CSS/Media tĩnh. |
| `map overlay` | `UI & Design System` | `src/lib/vietnamMapSovereignty.ts` | `LeafletRecyclerMap` & `LocationPinPickerMap` gắn lớp phủ bản đồ chủ quyền Việt Nam. |
| `request` / `fetch` / `api` | `Auth`, `Public/User`, `SignalR Client` | `src/lib/api.ts & 12 Domain *Api.ts` | Tất cả lời gọi HTTP tới Backend `.NET 10` đi qua client chuẩn có auto-refresh session. |
| `persist` / `validate` / `fallback / env` | `src/lib/api.ts & 12 Domain *Api.ts` | `session.ts (Persistence)`, `*Api.ts (DTO)`, `src/data/ & vite-env.d.ts` | Lưu vết phiên, chuẩn hóa kiểm kiểu DTO & lỗi API, và nạp cấu hình/fallback nội bộ. |

---

## 4. HƯỚNG DẪN MỞ VÀ XUẤT SƠ ĐỒ TỪ FILE `.drawio`

1. Mở trực tiếp tệp [`ecolink_frontend_package_diagram.drawio`](./ecolink_frontend_package_diagram.drawio) trên [app.diagrams.net](https://app.diagrams.net/) hoặc ứng dụng Draw.io Desktop (**File $\rightarrow$ Open from $\rightarrow$ Device**).
2. Khi xuất hình đưa vào báo cáo **Report-4 (Software Design Specification)**, chọn **File $\rightarrow$ Export as $\rightarrow$ PNG** (tỷ lệ `200%` hoặc `300%`, nền trắng `#FFFFFF`) để đảm bảo chữ trong từng folder `src/...` hiển thị sắc nét.
