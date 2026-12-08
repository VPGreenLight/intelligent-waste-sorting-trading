# AI Usage Policy & Audit Log — EcoLink (`SEP490_G141`)

> **Phiên bản:** `1.0` | **Chu kỳ áp dụng:** Học kỳ Fall 2026 (`07/09/2026 – 13/12/2026`, `14` tuần / `5` Milestones)  
> **Phạm vi:** Toàn bộ kho mã nguồn Backend/AI ([`intelligent-waste-sorting-trading`](../../../)) và Frontend ([`ecolink-web`](../../../../ecolink-web/))  
> **Bộ tài liệu liên quan:** [Quality Gates](./quality-gates.md) · [Threat Model (STRIDE)](./threat-model.md) · [Defense Checklist](./defense-checklist.md) · [Cơ sở Khoa học AI EcoLink](./CO_SO_KHOA_HOC_VA_KIEN_TRUC_AI_ECOLINK.md) · [ADRs](./adr/ADR-0001-unified-yolo26-two-stage-and-rule-engine.md)

---

## PHẦN 1: QUY ĐỊNH SỬ DỤNG AI (AI USAGE POLICY — AIAS)

EcoLink áp dụng thang đo minh bạch **5 cấp độ AI Assessment Scale (AIAS)** cho hai khía cạnh tách biệt nhưng liên kết chặt chẽ:
1. **AI hỗ trợ quy trình kỹ thuật phần mềm (Coding/Doc Copilot trong SDLC).**
2. **AI làm sản phẩm lõi chạy runtime (`Ecolink.AiService` — YOLO26 Two-Stage Engine + Active Learning M-13).**

| Cấp độ | Tên gọi | Phạm vi áp dụng tại EcoLink | Quy tắc kiểm chứng & trích dẫn bắt buộc |
| :---: | :--- | :--- | :--- |
| **Level 1** | *No AI* | - Thi vấn đáp bảo vệ đồ án, trả lời Q&A Hội đồng.<br>- Chấm bài kiểm thử thủ công & viết nhận xét độc lập.<br>- Quyết định ranh giới đạo đức dữ liệu, từ chối giả mạo metric (`25/11/2026` gỡ lỗi số liệu Report 1). | Tự thực hiện 100%, không dùng AI trợ giúp khi trả lời trực tiếp. |
| **Level 2** | *AI Planning & Architecture* | - Lên cấu trúc tài liệu `Report-1..7`, phân rã WBS `14` tuần.<br>- Thảo luận Trade-off kiến trúc trước khi chốt (`ADR-0001` đến `ADR-0004`): chọn YOLO26 Two-Stage vs Pure LLM, chọn Batch Retrain + Sticky Split vs Online Learning, chuẩn hóa `Citizen -> User`. | Mọi quyết định phải ghi rõ Phương án A/B/C và lý do bác bỏ tại [`adr/`](./adr/ADR-0001-unified-yolo26-two-stage-and-rule-engine.md). |
| **Level 3** | *AI Collaboration & Critique* | - Debug đa tầng (Vite HMR reload qua Cloudflare Tunnel, Popup Auth `syncSessionState`, Portal logout CSS `backdrop-blur-xl`, lỗi AI trả nhãn `Inactive`).<br>- Phản biện chéo lỗ hổng bảo mật (IDOR, `10 MB` limit, `AuditLogImmutabilityInterceptor`, HMAC VietQR). | Bắt buộc lưu lại prompt phản biện & bằng chứng thực thi trong [`ai-transcripts/`](./ai-transcripts/2026-11-21-auth-compact-ui-and-waste-policy.md) hoặc nhật ký ngày. |
| **Level 4** | *AI Code & Test Assistance* | - Hỗ trợ sinh boilerplate DTO/Validator C#, React page/component, trích xuất script export box [`export_stage1_boxes.py`](../../../scripts/export_stage1_boxes.py), mở rộng xUnit (`1,135` runs) & chuẩn hóa tài liệu kỹ thuật. | **Không merge code mù:** phải qua `dotnet test`, `npm run build` (`tsc --noEmit`), `npm run check`, `npm run check:routes` và review human trước commit. |
| **Level 5** | *Production AI Pipeline (EcoLink Core)* | - Dịch vụ thị giác máy tính **Unified YOLO26 Two-Stage** (`yolo26n_waste_detect.pt` + `yolo26s_waste_cls.pt`) kèm OOD `60%`, Rule Engine `MasterWasteCategory`, và vòng lặp M-13 (`Sticky Stratified Split 70/20/10`). | Không cho AI tự động đẩy trọng số lên production hay sửa nhãn thương mại; bắt buộc qua Staff `[REVIEW_AI]`/`[CURATE_DATASET]` và kiểm định chống rò rỉ `SHA-256`. |

### Nguyên tắc bất di bất dịch (Mandatory Guardrails)
1. **Không commit mù mã nguồn sinh bởi AI:** Mọi thay đổi C#/.NET phải đạt build xanh; mọi thay đổi Frontend phải qua kiểm tra TypeScript + SSR smoke render (`check` & `check:routes`); mọi thay đổi AI pipeline phải đối chứng trên tập ảnh thật và checkpoint benchmark.
2. **Bảo vệ thông tin nhạy cảm (Secrets & PII Hygiene):** Tuyệt đối không đưa mật khẩu SMTP, App Password, chuỗi kết nối PostgreSQL/R2 hoặc Secret Key vào prompt lưu trữ, file log hay git commit (đã xử lý gỡ theo dõi `appsettings.Development.json` & `appsettings.Testing.json` ngày `30/11/2026`).
3. **Không lạm dụng AI để ngụy tạo minh chứng:** Mọi số liệu `mAP@0.5 = 90.78%`, `97.10% Val`, `96.17% Blind Test`, `1,135 / 1,135` Unit test, `708` Integration test phải truy xuất được từ file checkpoint `.pt`, kết quả `dotnet test` hoặc script đo đạc thật trên repo.
4. **Ranh giới nhãn AI & Luật nghiệp vụ:** AI Vision chỉ đưa ra nhãn gợi ý kèm độ tin cậy; **Core Backend `.NET 10` (`WasteScanController` + `MasterWasteCategory` + `IsRecyclable`)** giữ toàn quyền lọc bỏ nhãn `Inactive` và quyết định loại rác nào được giao dịch thương mại (`5` nhóm thương mại vs `5` nhóm phi thương mại chỉ hướng dẫn an toàn).

---

## PHẦN 2: NHẬT KÝ SỬ DỤNG AI (AI USAGE AUDIT LOG)

Dưới đây là các đầu việc tiêu biểu được truy vết từ lịch sử Git thực tế của hai kho mã nguồn (`intelligent-waste-sorting-trading` & `ecolink-web`), nhật ký làm việc kỹ thuật và phiên làm việc tương tác với trợ lý AI kỹ thuật (`session fc44fe48`), bảo đảm phản ánh đúng người thực hiện và kiểm chứng.

| Ngày | Thành viên phụ trách (Git/Log) | Đầu việc / Hạng mục | AIAS Level | Tóm tắt Prompt & Quá trình phản biện | Bằng chứng kiểm chứng & Minh chứng nguồn (Git / Docs) |
| :--- | :--- | :--- | :---: | :--- | :--- |
| `2026-09-16` – `2026-10-09` | **Nguyễn Hoàng Thắng** (`VPGreenLight`) | Khởi tạo monorepo `.NET + FastAPI`, tích hợp **Two-Stage Waste Scan** & benchmark MobileNetV3 / EfficientNet-B0 | Level 2–4 | Prompt định hình tách microservice FastAPI khỏi `.NET` để chạy inference PyTorch/Ultralytics độc lập; phản biện độ trễ multi-model CPU | Commits [`cb1eb856`](../../../), [`af56e5cd`](../../../), [`bd6e5b5b`](../../../), [`4c8a4c91`](../../../); đối chứng [`evaluate_models.py`](../../../evaluate_models.py) |
| `2026-09-28` – `2026-10-06` | **Nguyễn Đức Giang** (`DucGiang-dev`) | Dựng toàn bộ giao diện **46 Use Cases / 6 nhóm vai trò** (`User`, `Recycler`, `Collector`, `Staff`, `Admin`, `Guest`), tối ưu viewport Scanner 1 màn hình | Level 3–4 | Prompt thiết kế layout Scanner và phân chia portal theo vai trò; tách khu vực `Staff/Admin` khỏi `Layout` công khai | FE commits `1b4984f`, `54056fa`, `d3c04b9`, `3b01f50`; log `ecolink-web/docs/2026-09-28.md` |
| `2026-10-31` | **ogenta** | Xây dựng `RecyclerProfile`, bảng giá thu mua (`pricing`) & lịch sẵn sàng thu gom (`availability`) | Level 3–4 | `[Thành viên bổ sung tóm tắt prompt riêng nếu có]` | BE commit `8a0c529a`; kiểm tra tích hợp bởi trưởng nhóm |
| `2026-11-02` | **Nguyễn Đức Giang** (`DucGiang-dev`) | Thay Browser Popup Logout bằng **`ConfirmLogoutDialog`** chuẩn WAI-ARIA, phát hiện & sửa lỗi CSS `backdrop-blur-xl` trên Header | Level 3 | *"Confirmation Dialog đăng xuất của user đang bị lỗi không ở giữa màn hình"* -> Chẩn đoán `backdrop-filter` tạo containing block cho `position: fixed`, chuyển sang React `createPortal` | `ecolink-web/docs/2026-11-02.md`; `npm run typecheck`, SSR `61/61 pass`, `npm run build` |
| `2026-11-21` | **Nguyễn Đức Giang** & **Nguyễn Hoàng Thắng** | Truy nguyên lỗi trang tự reload qua Cloudflare Tunnel (`server.hmr: false`) & tách code-splitting `56` routes bằng `React.lazy` | Level 3 | *"kiểm tra xem tại sao deploy thi thoảng lại có react reload"* + *"chạy react là load luôn toàn bộ project"* -> Giảm chunk chính `1.117 KB -> 321 KB` (`94` chunks) | `ecolink-web/docs/2026-11-21.md`; `ecolink-web/vite.config.ts`, `src/lazyPages.ts`; xem [Transcript 2026-11-21](./ai-transcripts/2026-11-21-auth-compact-ui-and-waste-policy.md) |
| `2026-11-22` – `2026-11-23` | **Nguyễn Hoàng Thắng** (`VPGreenLight`) | Nâng cấp từ YOLOv8 sang **Unified YOLO26 Two-Stage (`yolo26n_waste_detect` + `yolo26s_cls`)**, thiết kế thuật toán **Center-Weighted ROI**, Full-Bleed OOD & Guards | Level 3–5 | Yêu cầu xử lý ảnh rác nền phức tạp (chụp bàn phím/vở kẻ/chai PET ngược sáng) và mở rộng 6 -> 12 -> 10 lớp EcoLink trên Kaggle GPU T4 | [`model_manager.py`](../../../src/Ecolink.AiService/model_manager.py), [Báo cáo tổng kết huấn luyện](../B%C3%A1o%20c%C3%A1o%20t%E1%BB%95ng%20k%E1%BA%BFt%20qu%C3%A1%20tr%C3%ACnh%20hu%E1%BA%A5n%20luy%E1%BB%87n.md); [Transcript 2026-11-22](./ai-transcripts/2026-11-22-yolo26-two-stage-and-fe-reload-fix.md) |
| `2026-11-24` | **Nguyễn Hoàng Thắng** & **Nguyễn Đức Giang** | Sửa lỗ hổng AI trả danh mục **`Inactive`**; siết điều kiện **PRO Tích xanh (`>= 50` đánh giá, `>= 4.0★`)**; đồng bộ `syncSessionState` popup auth đa vai trò | Level 3–4 | Phản biện phát hiện category `IsActive = false` vẫn trả nhãn AI và lưu sai lịch sử (`BR-CLS-02`); phân tích race-condition `postMessage` vs `RequireRole` | BE commit `18321f02`, `0de13a80`; FE `docs/2026-11-24.md`; [Transcript 2026-11-24](./ai-transcripts/2026-11-24-inactive-category-gate-and-pro-eligibility.md) |
| `2026-11-27` – `2026-11-29` | **Nguyễn Hoàng Thắng** & **Nguyễn Đức Giang** | Hỗ trợ KYB 2 nhóm (Cá nhân nhỏ lẻ vs Cơ sở `5/5` ảnh theo NĐ 39/2007), gỡ vòng mờ 500m bản đồ, gộp phòng chat đa đơn & định tuyến thông báo di động | Level 3–4 | Prompt phản biện bất cập thiết kế phòng chat 1-đơn/phòng & điều hướng chuông thông báo trên mobile `390×844`; chuẩn hóa `.gitignore` ẩn cấu hình công cụ AI | BE `147ac46b`; FE `79023ee`, `a5e3b5d`, `cd1f192`, `docs/2026-11-29.md`; [Transcript 2026-11-27](./ai-transcripts/2026-11-27-kyb-two-tier-virtual-tree-and-map-500m.md) |
| `2026-11-30` – `2026-12-01` | **Nguyễn Hoàng Thắng** (`VPGreenLight`) | Siết **giới hạn ảnh 10 MB** đồng bộ 3 tầng (FE/BE/AI), gỡ file secrets `appsettings.Testing.json`, thêm **Eco-Ad Scan Unlock Gate**, vá lỗi audit bảo mật toàn hệ thống | Level 3–4 | Prompt kiểm tra toàn bộ lỗ hổng chức năng + quyết định bỏ `+15 Điểm Xanh` khỏi Eco-Ad để chống farm điểm (chỉ mở lượt quét) | BE `40e2e5d1`, `1bfb6e36`, `bccb292e`, `f96c0666`, `5153ffcd`; FE `05b051d`, `e21da63`, `80e7aa7` |
| `2026-12-03` – `2026-12-04` | **Nguyễn Hoàng Thắng** (`VPGreenLight`) | Tái cấu trúc Unit Test thành 14 module (**`1,135` xUnit runs**), nâng cấp `Report-5.2` (**`708` IT cases**) & `Report-5.3` (**`9` E2E luồng**), tạo script [`export_stage1_boxes.py`](../../../scripts/export_stage1_boxes.py) & Hồ sơ minh chứng AI | Level 3–4 | Prompt phân rã System Test tách khỏi Integration Test theo phản hồi review, và truy xuất metadata `.pt`/`.pth` nhị phân trực tiếp cho minh chứng Hội đồng | BE `7ca23af4`, `fca35e23`, `90b49757`, `f4398d2c`; [Hồ sơ Minh chứng AI](../ai_models_dataset_backend_and_retraining_evidence.md) |
| `2026-12-06` – `2026-12-08` | **Nguyễn Hoàng Thắng** & **Nguyễn Đức Giang** | Sửa kích thước logo Header (`106ded9`), thêm popup xác nhận chốt `/user/receipt` (`954b505`), **Chuẩn hóa toàn hệ thống `Citizen -> User` từ DB migration tới FE/Test/Docs**, xây dựng bộ **AI Governance Defense Kit** | Level 2–4 | Prompt thực hiện migration đổi tên `Citizen` -> `User` xuyên suốt DB/EF/API/Unit+ApiTests/FE/SRS và đồng bộ tài liệu quản trị AI | BE `40ded5c1`..`ca1e7a9f`; FE `106ded9`, `954b505`, `c2e446c`, `24c7e9a`; `1,135/1,135` xUnit Pass; [Transcript 2026-12-08](./ai-transcripts/2026-12-08-citizen-to-user-and-ai-governance-sync.md) |
| Toàn kỳ (Module Nội dung & QA) | **Nguyễn Thành Luân**, **Nguyễn Việt Hoàng** | Tham gia thiết kế baseline Multi-Model giai đoạn đầu (`Report-3 v1.5–1.8`), hoàn thiện Module Nội dung/Gamification & chạy nghiệm thu tài liệu QA/System Test (`Report-5.3`) | Level 2–4 | `[Thành viên tự bổ sung tóm tắt prompt & xác nhận log cá nhân trước khi nộp bản cuối]` | Ghi nhận tại [`Report 3 AI Feature Design Document.md`](../../report/Report%203%20AI%20Feature%20Design%20Document.md) (changelog) & `Report-5.3` |

---

## PHẦN 3: THỐNG KÊ TỔNG KẾT CUỐI KỲ (AUDIT METRICS)

Số liệu dưới đây phản ánh đúng trạng thái ghi nhận trên kho mã nguồn tại thời điểm chốt tài liệu (`2026-12-08`):

* **Tổng số Commit được ghi nhận trên Git:**
  * Kho Backend & AI ([`intelligent-waste-sorting-trading`](../../../)): **`119+` commits** (từ `2026-09-16` đến `2026-12-08`).
  * Kho Frontend ([`ecolink-web`](../../../../ecolink-web/)): **`96+` commits** (từ `2026-09-19` đến `2026-12-08`) kèm **`28` nhật ký kỹ thuật hàng ngày** (`ecolink-web/docs/2026-09-28.md` đến `2026-12-06.md`).
* **Tổng số lượt kiểm thử tự động & chất lượng xác minh sau refactor cuối (`2026-12-08`):**
  * **Unit Tests (`Ecolink.UnitTests`):** **`1,135 / 1,135 Passed`** (`0 Failed, 0 Skipped`, chạy thực tế bằng `dotnet test --no-build` sau khi hoàn tất chuẩn hóa `Citizen -> User`).
  * **Integration API Tests (`EcoLink.ApiTests`):** **`518` phương thức kiểm thử (`708` Kịch bản thực thi theo `Report-5.2 v2.0`)** — biên dịch sạch `0` lỗi sau refactor `1f729ce4` *(lưu ý trung thực: lần chạy HTTP live toàn bộ `708/708 Passed` được ghi nhận tại `Report-5.2 v2.0` ngày `04/12/2026`; cần khởi động PostgreSQL + WebAPI khi chạy lại E2E live)*.
  * **System Tests (`Report-5.3 v2.0`):** **`9` Business Flows / `30` Scenarios / `105` Test Cases (`105/105 Passed` vòng 2)**.
  * **Frontend Verification (`ecolink-web`):** `npm run build` (`tsc --noEmit` + Vite `2,214` modules), `npm run check`, `npm run check:routes` đều thoát mã `0` (`exit code 0`) sau commit `24c7e9a`.
* **Số lượng minh chứng AI trích xuất & phản biện trọng tâm:** `5` Architecture Decision Records (`ADR-0001..0004`), `5` Sanitized Engineering Transcripts đại diện từ tổng số hơn `242` lượt trao đổi kỹ thuật BE/AI và `28` log FE.
* **Tỷ lệ chấp nhận sản phẩm AI qua kiểm chứng độc lập:** **100% mã nguồn trước khi vào nhánh chính đều qua build/test gate**; sự cố số liệu giả ở bản nháp `Report-1` do AI/soạn thảo sớm gây ra đã bị phát hiện và gỡ bỏ hoàn toàn trong đợt rà soát ngày `25/11/2026` ([`Review tài liệu SEP490_G141_FA26.md`](../../report/Review%20t%C3%A0i%20li%E1%BB%87u%20SEP490_G141_FA26.md)).

---

## PHẦN 4: CAM KẾT VÀ CHỮ KÝ XÁC NHẬN NHÓM (`SEP490_G141`)

Chúng tôi cam kết mọi thông tin về việc sử dụng công cụ AI hỗ trợ lập trình và thiết kế hệ thống AI thị giác trong đồ án EcoLink là trung thực. Toàn bộ nhóm chịu trách nhiệm giải trình, bảo vệ và vận hành từng dòng mã nguồn, công thức tính toán và quy tắc nghiệp vụ không cần phụ thuộc công cụ AI tại buổi bảo vệ trước Hội đồng.

| STT | Họ và tên | Vai trò chính (Theo Git & Tài liệu nhóm) | Trạng thái rà soát cá nhân | Chữ ký xác nhận |
| :---: | :--- | :--- | :--- | :--- |
| 1 | **Nguyễn Hoàng Thắng** (`VPGreenLight`) | Trưởng nhóm, Kiến trúc BE `.NET 10` + AI `YOLO26` + Hạ tầng/Test | Đã đối soát Git, Code & Unit Tests | `[Ký xác nhận]` |
| 2 | **Nguyễn Đức Giang** (`DucGiang-dev`) | Frontend Lead (`ecolink-web`), UI/UX & Nhật ký kỹ thuật FE | Đã đối soát FE Commits & `docs/*.md` | `[Ký xác nhận]` |
| 3 | **Thành viên `ogenta`** | Phát triển BE Module Recycler Profile, Pricing & Gamification | `[Thành viên điền họ tên & đối soát]` | `[Ký xác nhận]` |
| 4 | **Nguyễn Thành Luân** | Đồng tác giả AI Benchmark & Kiểm thử Hệ thống / Nội dung | `[Thành viên đối soát log cá nhân]` | `[Ký xác nhận]` |
| 5 | **Nguyễn Việt Hoàng** *(nếu tham gia giai đoạn đầu)* | Đóng góp thiết kế phân hệ AI v1.5 (theo Changelog `Report-3`) | `[Cập nhật danh sách TV chính thức]` | `[Ký xác nhận]` |
