# AI Transcript 04: KYB 2 Nhóm (NĐ 39/2007), Phòng Chat Đa Đơn & Vệ sinh Nhật ký AI (2026-11-27 – 11-29)

- **Thành viên điều phối:** Nguyễn Hoàng Thắng & Nguyễn Đức Giang
- **Phạm vi:** Onboarding KYB (`147ac46b`, `79023ee`), Negotiation Chat (`a5e3b5d`), Mobile Routing (`cd1f192`), Git Hygiene (`docs/2026-11-29.md`)
- **Cấp độ AIAS:** Level 2–4 (Domain Legal Trade-off, Architecture Refactor & Repo Hygiene)

---

## 1. Bối cảnh phiên làm việc
Trong giai đoạn hoàn thiện quy trình giao dịch và chuẩn hóa kho mã nguồn trước đợt đóng gói Báo cáo 1–5:
1. Cần hỗ trợ cả hộ thu mua cá nhân/ve chai nhỏ lẻ không có giấy phép ĐKKD lẫn cơ sở thu mua cố định có đầy đủ 5 ảnh cơ sở.
2. Phòng chat thương lượng ban đầu ràng buộc 1-phòng / 1-đơn gây bất tiện khi giao dịch nhiều lần với cùng đối tác.
3. Rà soát kho GitHub phát hiện cấu hình cá nhân của công cụ trợ lý AI có thể vô tình lọt vào nhật ký commit.

## 2. Trích đoạn đối thoại & Phản biện trọng tâm

### Lượt 1 — Tái thiết kế Phòng Chat Thương lượng Đa đơn (`a5e3b5d`)
- **Prompt (Nhóm EcoLink):**
  > *"Hiện tại thiết kế phòng chat thương lượng đang chỉ tạo được 1 đơn mỗi lần giao dịch, không thể tạo được nhiều đơn. Nếu muốn thêm đơn mới thì phải tạo phòng mới. Mình thấy hướng thiết kế này chưa tối ưu, bạn thấy sao ?"*
- **Phản hồi & Quyết định chọn Phương án A:**
  - Phê bình mô hình cũ tạo phân mảnh lịch sử hội thoại giữa cùng một Người dân và một Cơ sở thu gom.
  - Chọn hướng gom nhóm theo cặp đối tác (`Partner Chat Room`), gắn ngữ cảnh đơn hàng đang chọn (`orderId` pill bar trên đầu phòng chat) để có thể tạo nhiều đơn thu gom liên tiếp ngay trong một mạch hội thoại mà vẫn bảo toàn ID đơn cho khâu lập biên nhận & kiểm tra IDOR.

### Lượt 2 — Điều hướng Thông báo Mobile `390×844` (`cd1f192`)
- **Prompt (`ecolink-web/docs/2026-11-29.md`):**
  > *"Notifications bấm vào không link qua chỗ thông báo , và Đặt lịch bàn giao và nhắn thương lượng đều ra phần chat (cái này ở mobile)"*
- **Phản hồi & Vá lỗi điều hướng:**
  - Chẩn đoán mục thông báo trong `Navbar`/`Shell` mới chỉ gọi `handleMarkOne()` chưa điều hướng theo `referenceType`; đồng thời bổ sung trang Thông báo riêng (`/notifications`) thay vì redirect về trang Profile.

### Lượt 3 — Minh bạch & Vệ sinh Dấu vết Công cụ AI trên Git (`ecolink-web/docs/2026-11-29.md`)
- **Prompt (Nhóm EcoLink):**
  > *"Khi push lên git sao có [tên công cụ trợ lý] ở trong code của tôi? ... Chọn phương án 'chỉ chặn từ giờ', không viết lại lịch sử git."*
- **Phản hồi & Nguyên tắc vận hành:**
  - Rà soát sạch mã nguồn: không có `Co-Authored-By` hay comment rác; nguồn phát sinh chỉ là việc trích dẫn nguyên văn tên công cụ/đường dẫn cá nhân vào log làm việc cũ.
  - Bác bỏ phương án *rewrite/force-push* để không phá vỡ lịch sử nhánh làm việc chung giữa các thành viên; bổ sung `.claude/` vào `.gitignore` và ban hành quy tắc **lược bỏ đường dẫn cá nhân/secrets khi trích xuất transcript**.

## 3. Kiểm chứng thực thi
- Backend & FE tích hợp suôn sẻ KYB 2 nhóm (`147ac46b`, `79023ee`), giữ giới hạn 5 ảnh cơ sở và định vị rõ các loại điểm thu mua trên bản đồ.
- Kiểm tra `git check-ignore -v .claude/settings.local.json` khớp quy tắc mới; hoàn tất vá bảo mật untracking `appsettings.Testing.json` (`1bfb6e36`) và `appsettings.Development.json` (`40e2e5d1`) ngày kế tiếp (`30/11`).
