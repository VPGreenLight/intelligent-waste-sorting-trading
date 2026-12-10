# Bộ Hồ sơ Quản trị AI & Minh chứng Bảo vệ Kỹ thuật — EcoLink (`SEP490_G141`)

Thư mục này tổng hợp đầy đủ bộ tài liệu **AI Governance, Architecture Decisions, Quality Gates, Threat Model và Sanitized AI Transcripts**, được chuẩn hóa 100% từ mã nguồn, lịch sử Git, nhật ký kỹ thuật và kết quả kiểm thử thực tế của hệ thống **EcoLink**.

---

## Mục lục Tài liệu

| Hạng mục | Tài liệu | Mục đích chính khi nộp & bảo vệ Hội đồng |
| :--- | :--- | :--- |
| **0. Bản tổng hợp Excel (All-in-One)** | [`EcoLink_AI_Governance_SEP490_G141.xlsx`](./EcoLink_AI_Governance_SEP490_G141.xlsx) | Bảng tính tổng hợp `9` sheets (`Overview`, `AIAS Policy`, `Usage Log`, `Quality Gates`, `STRIDE`, `AI Math & Q&A`, `4 ADRs`, `5 Transcripts`, `Defense Checklist`) sẵn sàng nộp & trình chiếu. |
| **1. Nhật ký & Chính sách AI** | [`ai-log.md`](./ai-log.md) | Quy định sử dụng AI theo thang **AIAS 5 cấp độ**, bảng truy vết Git commits FE/BE/AI (`09/2026–12/2026`), thống kê cuối kỳ và cam kết chữ ký nhóm. |
| **2. Chốt chặn Chất lượng** | [`quality-gates.md`](./quality-gates.md) | Kiểm soát chất lượng theo 2 hướng: quy trình SDLC (`.NET`, React/Vite, `1,135` Unit / `708` IT / `105` E2E) và runtime AI (`YOLO26 Two-Stage`, OOD `60%`, `Inactive` Rule Engine, `Sticky Split 70/20/10`). |
| **3. Mô hình Mối đe dọa** | [`threat-model.md`](./threat-model.md) | Sơ đồ DFD với 4 Trust Boundaries + Ma trận **STRIDE (`T1–T8`)** ánh xạ tới mã nguồn bảo mật và test suites thực tế. |
| **4. Cơ sở Khoa học AI** | [`CO_SO_KHOA_HOC_VA_KIEN_TRUC_AI_ECOLINK.md`](./CO_SO_KHOA_HOC_VA_KIEN_TRUC_AI_ECOLINK.md) | Chứng minh toán học cho ngưỡng OOD `0.60`, `zero_det_factor = 0.55`, hàm chấm điểm tâm `compute_center_weighted_score`, Noisy-OR, Full-Bleed `0.88`, `SHA-256` + `dHash (8×8)`, kèm Q&A phản biện. |
| **5. Checklist Sẵn sàng Bảo vệ** | [`defense-checklist.md`](./defense-checklist.md) | Danh mục rà soát trước khi nộp báo cáo và bộ câu hỏi diễn tập vấn đáp **No-AI** cho cả nhóm. |
| **6. Quyết định Kiến trúc (`adr/`)** | - [`ADR-0001`](./adr/ADR-0001-unified-yolo26-two-stage-and-rule-engine.md): Unified YOLO26 Two-Stage + Rule Engine<br>- [`ADR-0002`](./adr/ADR-0002-batch-retraining-sticky-split-and-hot-reload.md): Batch Retraining, Sticky Split & Hot-Reload<br>- [`ADR-0003`](./adr/ADR-0003-dual-auth-cookie-jwt-and-dynamic-rbac.md): HttpOnly Cookie + Bearer JWT, Dynamic RBAC & `User`<br>- [`ADR-0004`](./adr/ADR-0004-non-custodial-vietqr-escrow-and-bilateral-dispute.md): Non-Custodial Settlement, VietQR & PRO Gate | Giải thích tường minh lý do chọn/bác bỏ Phương án A/B/C và đánh đổi chấp nhận ở từng trụ cột thiết kế. |
| **7. Transcripts (`ai-transcripts/`)** | - [`2026-11-21`](./ai-transcripts/2026-11-21-auth-compact-ui-and-waste-policy.md): Auth Popup, Cookie/JWT, Waste Policy & `React.lazy`<br>- [`2026-11-22`](./ai-transcripts/2026-11-22-yolo26-two-stage-and-fe-reload-fix.md): Nâng cấp YOLO26 Two-Stage & Sửa HMR Reload<br>- [`2026-11-24`](./ai-transcripts/2026-11-24-inactive-category-gate-and-pro-eligibility.md): Lỗ hổng `Inactive`, PRO `50` reviews & Popup Sync<br>- [`2026-11-27`](./ai-transcripts/2026-11-27-kyb-two-tier-virtual-tree-and-map-500m.md): KYB 2 nhóm, Chat Đa đơn & Git Hygiene<br>- [`2026-12-08`](./ai-transcripts/2026-12-08-citizen-to-user-and-ai-governance-sync.md): `10 MB` limit, Receipt Popup, Chuẩn hóa `Citizen -> User` & Bộ Quản trị AI | Bằng chứng phản biện kỹ thuật và kiểm thử độc lập sau tương tác AI (đã lược bỏ mọi thông tin nhạy cảm). |

---

## Tài liệu Nghiên cứu & Minh chứng Kỹ thuật Liên quan (Cùng thư mục `documents/ai report/`)
- [Đặc tả Luồng Xử Lý AI & Retrain (`ai_workflow_and_retraining_specification.md`)](../ai_workflow_and_retraining_specification.md)
- [Hồ sơ Minh chứng Models, Dataset, Backend & Retrain (`ai_models_dataset_backend_and_retraining_evidence.md`)](../ai_models_dataset_backend_and_retraining_evidence.md)
- [Báo cáo Tổng kết Quá trình Huấn luyện (`Báo cáo tổng kết quá trình huấn luyện.md`)](../B%C3%A1o%20c%C3%A1o%20t%E1%BB%95ng%20k%E1%BA%BFt%20qu%C3%A1%20tr%C3%ACnh%20hu%E1%BA%A5n%20luy%E1%BB%87n.md)
