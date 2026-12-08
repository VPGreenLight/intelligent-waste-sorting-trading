# ADR-0004: Tách Thanh toán Thu mua Non-Custodial (Biên nhận + Khiếu nại 7 ngày) khỏi Thanh toán Gói Dịch vụ VietQR

- **Trạng thái:** Accepted (`2026-10-01` -> hoàn thiện quy tắc PRO & chốt biên nhận `2026-11-24`, `2026-12-06`)
- **Người quyết định:** Toàn nhóm EcoLink (`SEP490_G141`)
- **Tài liệu liên quan:** [Threat Model (STRIDE)](../threat-model.md) · [`PaymentService.cs`](../../../../src/Ecolink.Backend/Ecolink.Infrastructure/Services/PaymentService.cs) · [`ServicePackageHelpers.cs`](../../../../src/Ecolink.Backend/Ecolink.Infrastructure/Services/ServicePackageHelpers.cs)

## Bối cảnh (Context)
Trong nền tảng kết nối giao dịch thu gom rác tái chế tại Việt Nam:
1. Người dân giao ve chai tại nhà/điểm hẹn thường cân đo trực tiếp thực tế tại chỗ (trọng lượng và độ sạch có thể chênh lệch so với ước lượng ban đầu) và có thói quen nhận tiền mặt hoặc chuyển khoản trực tiếp từ cơ sở thu gom (*Recycler*).
2. Ngược lại, nền tảng EcoLink cần nguồn doanh thu bền vững thông qua **Gói dịch vụ (VIP / PRO Tích xanh / Eco-Ad)** đòi hỏi tự động hóa đối soát ngân hàng (`VietQR` / `PayOS`) và chống gian lận mua danh hiệu "Cơ sở Tích xanh".

## Các phương án đã cân nhắc (Options Considered)

| Phương án | Mô tả | Ưu điểm | Nhược điểm / Lý do bác bỏ hoặc chọn |
| :--- | :--- | :--- | :--- |
| **Option A: Sàn giữ tiền hộ (Full Custodial Escrow) cho mọi ký ve chai** | Bắt buộc người dân/recycler nạp tiền vào ví trung gian EcoLink cho mỗi đơn thu gom nhỏ lẻ. | Nền tảng kiểm soát 100% dòng tiền hàng hóa. | Vi phạm rào cản pháp lý ví điện tử/trung gian thanh toán; tạo ma sát lớn cho người dân bán vài kg giấy/chai nhựa và ve chai nhỏ lẻ; tăng rủi ro tranh chấp hoàn tiền tự động khi cân lệch tại chỗ. |
| **Option B: Tự do hóa hoàn toàn, không biên nhận & không điều kiện gói PRO** | Ai cũng có thể mua gói Tích xanh bằng tiền mặt/QR và tự thỏa thuận miệng khi giao nhận. | Code đơn giản, doanh thu ngắn hạn nhanh. | Dễ bị mua danh hiệu PRO để lừa đảo (tính uy tín bị vô hiệu hóa); không có bằng chứng trọng lượng/đơn giá khi phát sinh khiếu nại cân thiếu. |
| **Option C: Non-Custodial Trading Settlement + VietQR Service Gateway + Thẩm định PRO 4 tiêu chí *(Được chọn)*** | - **Giao dịch ve chai:** Hai bên thỏa thuận qua Chat đa đơn $\rightarrow$ Recycler lập **Biên nhận (`HandoverReceipt`)** ghi rõ kg thực tế & đơn giá $\rightarrow$ User xác nhận chốt trên UI kèm popup rà soát (`954b505`) $\rightarrow$ Mở quyền Đánh giá (`1–5★`) & **Khiếu nại song phương (`7` ngày)** để Staff phân xử (`TransactionComplaint`).<br>- **Gói Dịch vụ nền tảng:** Thanh toán qua `VietQR` / `PayOS` có **Webhook HMAC-SHA256 + SHA-256 `IdempotencyKey` (`PaymentService`)**. Riêng **PRO Tích xanh** bắt buộc đạt đủ 4 tiêu chí tại `EvaluateProEligibilityAsync`: (1) KYB Đạt, (2) `WarningCount <= 5`, (3) `>= 50` đánh giá thực & `>= 4.0★`, (4) Không đang còn gói PRO hiệu lực (`MSG-PAY-06`). | - Phù hợp thực tiễn thu mua phế liệu Việt Nam và tránh rủi ro pháp lý ví trung gian.<br>- Bảo vệ uy tín nhãn **PRO Tích xanh** bằng dữ liệu cộng đồng thực (`>= 50` reviews, `>= 4.0★`).<br>- Chống giả mạo/chạy trùng webhook thanh toán gói. | Phải xây dựng thêm UI xác nhận 2 chiều (`HandoverReceipt`), xử lý khiếu nại cho Staff và kiểm tra điều kiện PRO chặt ở cả Catalog lẫn lúc tạo đơn. |

## Quyết định & Đánh đổi chấp nhận (Decision & Trade-offs)
Chọn **Option C**. Tách rạch ròi giữa dòng tiền ngoài đời của giao dịch phế liệu (được bảo chứng bởi `HandoverReceipt` bất biến + thưởng Điểm Xanh/Nhiệm vụ khi hoàn tất) với dòng tiền trực tuyến nội bộ mua gói VIP/PRO của nền tảng (`VietQR`/`PayOS` + `PaymentWebhookLog` bất biến).

## Kiểm chứng thực thi (Verification)
- Unit Tests: `HandoverReceiptUnitTests.cs`, `ReviewComplaintTests.cs`, `ServicePackageHelpersTests.cs`, `ServicePackagePaymentTests.cs` (kiểm thử chặn `MSG-PAY-06` khi `< 50` đánh giá hoặc `< 4.0★` hoặc `WarningCount > 5`).
- Integration Tests: `EcoLink.ApiTests/ReceiptTests.cs`, `ReviewsAndComplaintsTests.cs`, `ServicePackageTests.cs`.
- Frontend Verification: Popup xác nhận chốt biên nhận (`/user/receipt`, commit `954b505`) & sao đánh giá (`6a39c59`).
