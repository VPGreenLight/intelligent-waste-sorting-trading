# AI Transcript 01: Gỡ trang Login Full, Cookie/JWT Auth & Chính sách Danh mục Rác (2026-11-21)

- **Thành viên điều phối:** Nguyễn Hoàng Thắng & Nguyễn Đức Giang
- **Phạm vi:** Auth UX (`ecolink-web`), Cookie/JWT Security (`Ecolink.Backend`), Quản trị Danh mục rác (`MasterWasteCategory`) & tách bundle `React.lazy`
- **Cấp độ AIAS:** Level 3–4 (Collaboration, Critique & Implementation Support)

---

## 1. Bối cảnh phiên làm việc
Hệ thống ban đầu tồn tại song song màn hình đăng nhập/đăng ký toàn trang và popup nhỏ, đồng thời có vướng mắc về xử lý token/cookie và nghi vấn về quyền xóa/sửa danh mục rác trên trang Staff/Admin cũng như tải toàn bộ 56 route trong một chunk `index.js`.

## 2. Trích đoạn đối thoại & Phản biện trọng tâm

### Lượt 1 — Bảo toàn toàn vẹn dữ liệu thay vì xóa cứng Danh mục rác
- **Prompt (Nhóm EcoLink):**
  > *"Lí do tại sao không cho xoá danh mục rác thải ? Có được phép sửa nội dung của danh mục không ?"*
- **Phản hồi & Thiết kế chốt lại:**
  - Nếu cho phép `DELETE` cứng một `MasterWasteCategory`, toàn bộ lịch sử quét `AiScanHistory`, giá thu mua `RecyclerPricing`, chi tiết biên nhận `HandoverReceiptItem`, và bài gán nhãn `AiDatasetItem` sẽ bị mất khóa ngoại hoặc sai lệch báo cáo lịch sử.
  - **Giải pháp:** Chỉ cho phép cập nhật nội dung hướng dẫn/quy tắc (`WasteRuleEngine`) và chuyển trạng thái `IsActive` (Soft-Disable) để giữ nguyên tính toàn vẹn dữ liệu quá khứ; đồng thời khi Admin tạo danh mục mới, trang Policy hướng dẫn phân loại tự động đồng bộ danh sách danh mục đang `Active`.

### Lượt 2 — Loại bỏ trang Login toàn màn hình, chuẩn hóa Auth Popup & Cookie/JWT
- **Prompt (Nhóm EcoLink):**
  > *"Hiện tại trang Đăng nhập và đăng kí của hệ thống có 2 loại là trang full, và trang nhỏ. Mình cần xoá trang full để trang nhỏ làm phần đăng nhập/ đăng kí chính. Ngoài ra, xử lí token đăng nhập của FE đang hoạt động đúng với yêu cầu chưa?"*
- **Phản hồi & Kế hoạch (`compact_auth_ui_and_cookie_jwt_security_plan.md`):**
  - Hợp nhất luồng đăng nhập về Popup/Compact form thống nhất, tránh trùng lặp UI bảo trì.
  - Rà soát cơ chế truyền token: giữ **`HttpOnly` Cookie (`SameSite=Lax`)** cho `refreshToken` & `accessToken` kèm `Bearer` JWT & SignalR query fallback (`OnMessageReceived`) để vừa bảo vệ trước XSS, vừa không gãy kết nối WebSocket `negotiation-chat` / `notifications`.

### Lượt 3 — Tách 56 Route bằng `React.lazy` (Từ `1.117 MB` xuống `321 KB`)
- **Prompt (`ecolink-web/docs/2026-11-21.md`):**
  > *"hiện tại hình như chạy react là load luôn toàn bộ project"*
- **Phản hồi & Tối ưu:**
  - Phát hiện `src/App.tsx` import tĩnh cả `56` trang (`62` dòng import) tạo chunk `index.js` `1.117 MB` (gzip `301 KB`).
  - Tái cấu trúc qua `src/lazyPages.ts` (`React.lazy` + `preloadPages()`), bọc `<Suspense>` tại `AppRoutes`, `Layout`, `AuthLayout`, `admin/Shell` và sửa `check-routes.tsx` nạp trước `await preloadPages()` trước khi render SSR tĩnh.

## 3. Kiểm chứng sau phiên (Verification)
- `ecolink-web`: chunk chính giảm `1.117 KB -> 321 KB` (`94` chunks); `npm run typecheck`, `npm run check`, `npm run check:routes`, `npm run build` đều PASS.
- Chốt ranh giới quyền quản trị danh mục rác: không `DELETE` vật lý, chuẩn bị nền tảng đồng bộ `Terms & Policy`.
