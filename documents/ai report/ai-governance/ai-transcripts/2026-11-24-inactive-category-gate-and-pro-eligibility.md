# AI Transcript 03: Vá lỗ hổng AI Danh mục Inactive, Điều kiện PRO 50 Reviews & Popup Auth Sync (2026-11-24)

- **Thành viên điều phối:** Nguyễn Hoàng Thắng & Nguyễn Đức Giang
- **Phạm vi:** Rule Engine Isolation (`WasteScanController.cs` + `app.py`), PRO Eligibility (`ServicePackageHelpers.cs`), Popup Session Sync (`ecolink-web`)
- **Cấp độ AIAS:** Level 3–4 (Security Critique & Root-Cause Bugfix)

---

## 1. Bối cảnh phiên làm việc
Trong quá trình kiểm thử UAT và System Test toàn diện, nhóm phát hiện 3 lỗ hổng logic có thể gây sai phạm nghiệp vụ nghiêm trọng nếu đưa ra bảo vệ hoặc vận hành thực tế:
1. Danh mục rác đã bị Admin tạm ngưng (`IsActive = false`) nhưng khi user quét ảnh, AI Service vẫn trả kết quả bình thường và khớp với quy tắc tái chế.
2. Tài khoản Recycler mới tạo hoặc chưa đủ độ uy tín vẫn kích hoạt được gói **PRO Tích xanh**.
3. Popup đăng nhập đối với các vai trò `recycler`, `staff`, `admin` đôi khi bị chuyển thành trang Login đầy đủ (`AuthLayout`), trong khi role `user` không bị.

## 2. Trích đoạn đối thoại & Phản biện trọng tâm

### Lượt 1 — Truy vết & Khóa chặt lỗ hổng "AI trả về Danh mục Inactive" (`18321f02`)
- **Prompt (Nhóm EcoLink):**
  > *"danh mục rác đang tạm ngưng vẫn so khớp được rule của tái chế khi AI quét. Đây là tính năng hay lỗ hổng ... quay lại về lỗ hổng bên phân loại danh mục rác của AI, hãy lập kế hoạch và triển khai sửa triệt để cả 3 phần trên"*
- **Phân tích & Sửa lỗi đa tầng:**
  - Khẳng định đây là **lỗ hổng nghiệp vụ (`BR-CLS-02`)**: nếu Admin tắt danh mục nhưng AI vẫn trả về nhãn đó và lưu vào `AiScanHistory`, người dùng vừa nhận hướng dẫn sai vừa phát sinh giao dịch trên loại rác đang cấm/tạm ngưng.
  - **Vá 2 lớp đồng bộ:**
    - Tại **FastAPI (`app.py`)**: `RuleUpdateRequest` nhận `is_active?: bool` đồng bộ từ Backend vào `rules.json`; `POST /api/v1/classify` kiểm tra cờ `is_active === false` để đánh cờ `is_ood = true`.
    - Tại **Backend `.NET` (`WasteScanController.cs`)**: Lọc từng mục trong `detectedObjects` theo bảng `MasterWasteCategory.IsActive`; nếu `topPrediction` bị tắt, hạ về `unknown`, tự động đôn vật thể `Active` có `confidence >= 0.60` hoặc trả OOD (`MSG-CLS-02`, `sortingGuide = null`) — và **chỉ gọi `RecordScanHistoryAsync` sau bước lọc này**.

### Lượt 2 — Siết điều kiện Gói PRO Tích xanh (`>= 50` đánh giá, `>= 4.0★`, `WarningCount <= 5`)
- **Prompt (Nhóm EcoLink):**
  > *"Đang có vấn đề validate tài khoản recycler lên pro, chưa có đánh giá nhưng vẫn được đăng kí là sao :? ... Mình muốn siết chặt ngay từ ban đầu luôn nhưng vẫn để gói hiển thị trên trang nhưng không thể đăng kí được vì không đủ điều kiện ... Để tối thiểu 50 lượt đánh giá kèm trên trung bình 4.0."*
- **Phản hồi & Giải pháp (`ServicePackageHelpers.cs` + `PaymentService.cs`):**
  - Không ẩn gói PRO khỏi bảng giá (để tạo động lực minh bạch cho cơ sở thu gom), nhưng khóa nút đăng ký và trả lỗi nghiệp vụ **`BR-PAY-03` / `MSG-PAY-06`** ngay ở cả API lẫn UI nếu thiếu bất kỳ tiêu chí nào trong 4 điều kiện: (1) KYB Approved, (2) `WarningCount <= 5`, (3) `TotalReviews >= 50` & `AverageRating >= 4.0`, (4) Không đang còn gói PRO còn hạn (chống gia hạn cộng dồn).

### Lượt 3 — Phân tích Race-Condition trong Browser Popup Login đa vai trò (`ecolink-web/docs/2026-11-24.md`)
- **Prompt (`ecolink-web/docs/2026-11-24.md`):**
  > *"tìm lí do vì sao trang popup của user không bị lỗi hiện ra cả trang login mà các role khác lại bị ... fix cho tôi"*
- **Phân tích nguyên nhân gốc & Sửa lỗi 5 file:**
  - Role `user` đăng nhập xong điều hướng về `/` (route công khai không bọc `<RequireRole>`), còn `recycler`/`staff`/`admin` chuyển tức thì về `/recycler`, `/staff`, `/admin` (bọc bởi `<RequireRole>`). Lúc đó RAM cache ở `src/lib/session.ts` tại cửa sổ cha chưa kịp đồng bộ theo sự kiện `storage`, khiến `RequireRole` thấy `session === null`, tự gọi `openAuthPopup("login")` và bị trình duyệt chặn do thiếu user gesture $\rightarrow$ kích hoạt `fallbackRedirect` sang toàn trang `/login?popup=1`.
  - **Sửa đồng bộ:** Đính kèm `session` ngay trong `postMessage({ type: "AUTH_SUCCESS", role, session })`, thêm `syncSessionState(overrideSession)` chạy **trước** `navigate(ROLE_HOME[role])` tại `GlobalAuthListener` trong `App.tsx`, và truyền `fallbackRedirect = false` cho lệnh tự động trong `RequireRole`.

## 3. Kiểm chứng thực thi
- Backend commit `18321f02` + `0de13a80`; kiểm thử `ServicePackageTests.cs` & `ServicePackagePaymentTests.cs` khẳng định case `0 đánh giá < 50` vẫn trả thẻ PRO trên catalog nhưng chặn thanh toán với mã `MSG-PAY-06`.
- Frontend vượt `npm run typecheck` và `npm run check` (`SSR smoke test`).
