# KỊCH BẢN THUYẾT TRÌNH 5 PHÚT (BẢO VỆ ĐỒ ÁN SEP490_G141 — ECOLINK)

**Quỹ thời gian toàn nhóm:** `15 phút`  
**Quỹ thời gian phần của bạn:** `~5 phút` (`300 giây`, tốc độ nói tự nhiên ~135–145 từ/phút $\approx$ `700 từ` lời thoại)  
**Phạm vi Slide phụ trách:**
1. **Project Overview & Project Management Plan:** Slides `4–8` (nếu kiêm mở đầu Overview) & Slides `9–16` (`~60 giây`)
2. **AI Classification & AI Retrain Workflow:** Slides `27–28` (`~75 giây`)
3. **System Overview & System Architecture:** Slides `31–32` (`~65 giây`)
4. **Software Testing (Scope, Xử lý Code Test, Template & Minh chứng):** Slides `53–60` (`~100 giây`)

---

## 1. BẢNG PHÂN BỔ THỜI GIAN TỔNG THỂ (PACING PLAN)

| Mốc giờ | Thời lượng | Slide | Nội dung cốt lõi cần truyền đạt | Mục tiêu ghi điểm Hội đồng |
| :---: | :---: | :---: | :--- | :--- |
| `0:00 – 1:00` | `60s` | `4–16` | Bài toán 4 GAPs, giải pháp 3 trụ cột, mô hình `Iterative & Incremental`, 5 Milestones 14 tuần, 6 lớp Quality & Risk `R01..R05`. | Thấy rõ tính thực tế và kỷ luật quản trị dự án. |
| `1:00 – 2:15` | `75s` | `27–28` | Pipeline AI **Unified YOLO26 Two-Stage**, ngưỡng an toàn `60%` + Rule Engine; vòng lặp **Human-in-the-Loop Retrain** chống rò rỉ dữ liệu `0%`. | Khẳng định AI không chỉ gọi API thô mà có chốt chặn chất lượng & quy trình tái huấn luyện khép kín. |
| `2:15 – 3:20` | `65s` | `31–32` | **System Overview** (`5` Actors, `.NET 10`, `PostGIS`, `EXT-01..07`) & **Clean Architecture + SignalR + Hosted Workers** cô lập lỗi ngoài. | Chứng minh kiến trúc tách lớp chuẩn, mở rộng tốt và chịu lỗi cao. |
| `3:20 – 5:00` | `100s` | `53–60` | **Test Pyramid (`619` TCs)**, kỹ thuật **`1,135` lượt chạy xUnit $\rightarrow$ `228` Representative TCs**, **Template IEEE 829 truy vết 2 chiều**, minh chứng bắt lỗi **Round 1 $\rightarrow$ Round 2 (`100%` Pass)**. | Thuyết phục tuyệt đối về độ phủ kiểm thử và tính trung thực số liệu. |

---

## 2. KỊCH BẢN LỜI NÓI CHI TIẾT TỪNG PHẦN (WORD-FOR-WORD SCRIPT)

> 💡 **Mẹo trình bày:** Các chữ **in đậm** là từ khóa cần nhấn giọng khi chuyển ý; phần *[trong ngoặc vuông]* là thao tác bấm chuyển slide hoặc chỉ tay lên sơ đồ.

---

### PHẦN 1: PROJECT OVERVIEW & PROJECT MANAGEMENT PLAN (`0:00 – 1:00` | `60 giây`)

#### *[Slide 4–8 — Project Overview (~20 giây)]*
> *"Kính thưa Hội đồng, nhóm chúng em xây dựng **EcoLink** — nền tảng phân loại rác thông minh và kết nối thu mua phế liệu tại nguồn. Qua khảo sát, người dân hiện vướng **4 khoảng trống (GAPs)**: không nhận diện được vật liệu rác, thiếu hướng dẫn sơ chế theo từng loại thùng, không kết nối được người thu gom minh bạch giá qua GPS, và thiếu động lực duy trì thói quen.*
>
> *EcoLink giải quyết trọn vẹn bằng **3 trụ cột khép kín**: **Upstream** dùng AI nhận diện & Rule Engine hướng dẫn 3 bước; **Downstream** tìm điểm thu mua qua PostGIS, thương lượng real-time và đối soát biên nhận có ảnh cân (thanh toán P2P trực tiếp ngoài hệ thống); và **Gamification** với Cây ảo & Điểm xanh để giữ chân người dùng."*

#### *[Slide 9–16 — Project Management Plan (~40 giây)]*
> *[Chuyển nhanh Slides 10–12]*  
> *"Về **Kế hoạch Dự án**, nhóm thực hiện trong **14 tuần** (`07/09 – 13/12/2026`) theo mô hình **Iterative & Incremental**, chia làm **5 Milestones** từ phân tích thiết kế MVP, tích hợp AI & nghiệp vụ lõi, đến hoàn thiện Gamification và kiểm thử bàn giao.*
>
> *[Chuyển Slides 13–15]*  
> *Chất lượng được kiểm soát qua **6 lớp**: chuẩn code ngay từ đầu, Peer Review bắt buộc trên GitHub PR, và đủ 4 tầng **Unit – Integration – System – UAT**; phối hợp **Daily Sync**, họp tuần và Review 2 tuần/lần cùng giảng viên hướng dẫn thầy Tạ Đình Tiến.  
> Với **5 rủi ro trọng yếu (`R01–R05`)**, nhóm chặn rủi ro AI nhận diện sai bằng ngưỡng tin cậy **`>= 60%`**, và tối ưu hiệu năng truy vấn GPS bằng chỉ mục không gian **PostGIS GiST** kết hợp **In-Memory Cache**."*

---

### PHẦN 2: WORKFLOW AI CLASSIFICATION & AI RETRAIN (`1:00 – 2:15` | `75 giây`)

#### *[Slide 27 — Luồng 5: AI Recyclable Waste Classification Flow (~35 giây)]*
> *"Đi sâu vào lõi AI tại **Slide 27**: khi người dùng chụp hoặc tải ảnh rác (`<= 10 MB`), Backend kiểm tra định dạng, lưu ảnh lên **Cloudflare R2** và gọi sang **FastAPI AI Microservice**.*
>
> *Thay vì phân loại trực tiếp dễ nhiễu nền, nhóm thiết kế pipeline **Unified YOLO26 Two-Stage**: Stage 1 (**`yolo26n_waste_detect`**, `640px`) định vị và cắt gọn vùng vật thể theo ngữ cảnh vuông (**Square Context Crop**); Stage 2 (**`yolo26s_waste_cls`**, `256px`) phân loại và chuẩn hóa `12` lớp đầu ra về **10 danh mục rác chuẩn của EcoLink** (`5` loại phế liệu thương mại và `5` loại rác không thu mua theo chính sách). Với độ trễ ấm trên CPU chỉ **`145–310 ms`**, nếu độ tin cậy **`< 60%`**, hệ thống gắn cờ **OOD / Không chắc chắn (`BR-CLS-03`)** yêu cầu người dùng xác nhận thủ công thay vì trả kết quả sai; ngược lại sẽ ánh xạ ngay sang **Rule Engine** để trả hướng dẫn sơ chế và giá tham khảo."*

#### *[Slide 28 — Luồng 7: Retrain AI Model Flow (~40 giây)]*
> *"Khi AI nhận diện chưa chuẩn, hệ thống khép kín bằng quy trình **Retrain AI theo cơ chế Human-in-the-Loop Active Learning** ở **Slide 28**:*
> 1. *Các ca người dùng báo sai (**`U-04`**) và các ca độ tin cậy thấp (`< 60%`) tự động vào hàng đợi kiểm duyệt.*
> 2. *Operations Staff thẩm định, loại bỏ ảnh mờ nhiễu và gán lại nhãn chuẩn + bounding box (**`S-01`, `S-02`**).*
> 3. *Hệ thống đóng gói tập dữ liệu phiên bản mới theo thuật toán **Sticky Stratified Split `70/20/10`**, kết hợp **SHA-256** (chặn trùng ảnh tuyệt đối) và **Perceptual dHash (`8x8`)** (gom cụm ảnh cùng vật thể đa góc chụp) để đảm bảo **0% rò rỉ dữ liệu (Zero Data Leakage)** giữa tập Train/Val/Test.*
> 4. *Khi đủ **`>= 200` mẫu mới** hoặc tỷ lệ báo sai vượt **`10%`**, nhóm **Batch Retrain offline** và chỉ nạp nóng qua endpoint `/api/v1/models/reload` không gián đoạn dịch vụ sau khi vượt qua **Acceptance Gate** (độ chính xác `>= baseline`, độ trễ `< 500 ms`)."*

---

### PHẦN 3: SYSTEM OVERVIEW & SYSTEM ARCHITECTURE (`2:15 – 3:20` | `65 giây`)

#### *[Slide 31 — System Overview (~30 giây)]*
> *"Chuyển sang **Kiến trúc Tổng quan Hệ thống** ở **Slide 31**:*
> *Bên trái là **5 tác nhân chuẩn** (`Guest`, `User`, `Recycler`, `Operations Staff`, `Admin`) truy cập ứng dụng **React 19 + TypeScript SPA** qua `HTTPS/WSS`.  
> Ở trung tâm là **Application Server (.NET 10 Web API)** tổ chức theo **Clean Architecture**, tích hợp **SignalR Hubs** (chat & thông báo real-time) và **12 Background Jobs (`JOB-01..12`)**.  
> Bên phải là tầng lưu trữ **PostgreSQL 16 + PostGIS (`46` bảng UUID) & IMemoryCache** cùng **7 tích hợp chuẩn hóa (`EXT-01..EXT-07`)**: EcoVision AI nội bộ, Cloudflare R2, OpenStreetMap/Nominatim, Google OAuth 2.0, Gmail SMTP và VietQR."*

#### *[Slide 32 — System Architecture (~35 giây)]*
> *[Chuyển sang Slide 32, chỉ theo chiều từ trên xuống dưới]*  
> *"Cụ thể hóa thành kiến trúc phân tầng ở **Slide 32**:*
> - ***Client Tier*** giao tiếp qua **Typed Fetch Client** (hỗ trợ Dual Auth: JWT Bearer & HttpOnly Cookie) và **SignalR WebSocket**.
> - ***Application Tier (`.NET 10`)*** tách chặt **4 project độc lập**: `WebApi` (Controllers mỏng + Global Exception/RBAC Middleware + Hosted Workers), `Application` (Use Cases, Interfaces, FluentValidation), `Domain` (Entities, State Machines, Business Rules), và `Infrastructure` (EF Core 10, Npgsql PostGIS, S3 SigV4, HTTP clients).
> - *Toàn bộ tích hợp ngoài và gửi email đều đi qua **`InMemoryChannelEventBus`** bất đồng bộ để **cô lập lỗi** — ví dụ AI hoặc SMTP chậm tạm thời tuyệt đối không làm sập hay rollback giao dịch lõi của người dùng."*

---

### PHẦN 4: SOFTWARE TESTING — SCOPE, XỬ LÝ CODE TEST, TEMPLATE & MINH CHỨNG (`3:20 – 5:00` | `100 giây`)

#### *[Slide 54 — Scope of Testing (~20 giây)]*
> *"Cuối cùng là phần **Kiểm thử Phần mềm**. Tại **Slide 54**, nhóm áp dụng mô hình **Kim tự tháp Kiểm thử 4 tầng** phủ **100% (`14/14`) phân hệ nghiệp vụ lõi** với tổng **`619` kịch bản**:  
> - **Unit Test:** `228` ca đại diện trên `EF Core InMemory` + `NSubstitute`.  
> - **Integration Test:** `180` ca trên `EcoLink.ApiTests` chạy với **PostgreSQL + PostGIS thật** (`168` ca chức năng + `12` ca bảo mật xuyên module).  
> - **System & UAT:** `150` ca Functional E2E (`53` kịch bản), `47` ca Non-Functional, và `14` luồng UAT cộng `24` kiểm thử khám phá."*

#### *[Slide 55 & 56 — Xử lý Code Test & Minh chứng Unit Test (~45 giây)]*
> *[Chỉ vào ảnh code tại Slide 55]*  
> *"Về **cách xử lý code test** ở **Slide 55**: mỗi bài Unit Test dùng `TestDbContextFactory` khởi tạo một `InMemory DB` riêng biệt rồi hủy ngay sau khi chạy để đảm bảo **cô lập 100%, không phụ thuộc dữ liệu ngoài**.  
> Đặc biệt, với các quy tắc biên và Validator, nhóm dùng **`[Theory]` kết hợp `[InlineData]`** — như đoạn code `AuthValidatorTests` trên slide. Nhờ vậy, toàn bộ `20` file test trong `Ecolink.UnitTests` đạt tới **`1,135` lượt chạy tự động** (`459 [Fact]` + `676` bộ `[InlineData]`). Nhưng trên báo cáo đặc tả, nhóm không 'bơm số' theo dòng data mà áp dụng **Phân vùng tương đương (Equivalence Partitioning)** để cô đọng thành **`228` ca đại diện** trên `62` nhóm hàm (`3.68 TCs/hàm`, `4.22 TCs/UC`).*
>
> *[Chuyển sang Slide 56]*  
> *Về **chất lượng và minh chứng Unit Test** ở **Slide 56**: tỷ lệ ca **Abnormal (`33.33%` — 76 TCs) + Boundary (`19.74%` — 45 TCs) chiếm `53.07%`**, nhiều hơn ca Normal (`46.93%`). Kết quả này đã **bắt được `8` lỗi logic ở Round 1** (như lệch múi giờ UTC/ICT, ánh xạ 12 lớp AI về 10 danh mục, và điều kiện biên FluentValidation) trước khi đạt **`228/228 Passed (100%)` ở Round 2**."*

#### *[Slide 57–60 — Template & Minh chứng Integration / System Test (~35 giây)]*
> *[Chuyển Slide 57 → 58 → 59 → 60]*  
> *"Tại **Slide 57**, toàn bộ đặc tả tuân theo **Template chuẩn IEEE 829** với **truy vết 2 chiều**: mỗi `TC ID` đều ánh xạ ngược tới mã **Use Case**, mã **Business Rule (`76` `BR-*`)**, **System Message (`28` `MSG-*`)**, và tên **hàm C# thực thi** trong mã nguồn.*
>
> *Minh chứng quá trình kiểm thử thực chất thể hiện qua **Round 1 $\rightarrow$ Round 2**: Integration Test phát hiện **`9` lỗi API ở Round 1 (`171/180` — `95%`)** và đạt **`180/180 (100%)` ở Round 2** (*Slides 58–59*); System Test đạt **`150/150` ca Functional Pass (`100%`)** ở *Slide 60* và **`0` lỗi Critical tồn đọng** khi bàn giao.*
>
> *Phần trình bày của em xin kết thúc tại đây, cảm ơn Hội đồng đã lắng nghe!"*

---

## 3. CHẾ ĐỘ NÓI SIÊU TỐC (`3 PHÚT 30 GIÂY` — PHÒNG KHI BỊ HỤT GIỜ)

Nếu các bạn nói trước bị lố giờ và bạn chỉ còn khoảng **3.5 phút**, giữ nguyên cấu trúc nhưng rút gọn câu thoại như sau:
1. **Overview & Plan (`30s`):** *"EcoLink giải quyết 4 điểm nghẽn thu gom phế liệu bằng 3 trụ cột AI + PostGIS Matching + Gamification. Nhóm triển khai 14 tuần (`07/09–13/12/2026`) theo **Iterative & Incremental**, 5 Milestones, 6 lớp QA từ PR Review đến 4 tầng test và quản trị chặt 5 rủi ro `R01–R05`."*
2. **AI Classification & Retrain (`50s`):** *"Slide 27 dùng pipeline **Unified YOLO26 Two-Stage** (`yolo26n` crop + `yolo26s-cls` 10 danh mục, `145–310 ms`), chặn OOD `< 60%` và ánh xạ Rule Engine. Slide 28 khép kín **Human-in-the-Loop Retrain**: Staff gán nhãn ảnh lỗi $\rightarrow$ **Sticky Stratified Split `70/20/10`** + **SHA-256 & dHash** chống rò rỉ dữ liệu `0%` $\rightarrow$ Batch Retrain qua Acceptance Gate và hot-reload không gián đoạn."*
3. **Architecture (`40s`):** *"Slide 31 kết nối 5 tác nhân qua React 19 SPA tới **.NET 10 Clean Architecture**, PostgreSQL 16 + PostGIS (`46` bảng) và `EXT-01..07`. Slide 32 tách 4 tầng chuẩn `WebApi – Application – Domain – Infrastructure`, dùng SignalR real-time và `InMemoryChannelEventBus` để cô lập lỗi dịch vụ ngoài."*
4. **Testing (`90s`):** *"Slide 54: **Kim tự tháp `619` TCs** trên 14/14 module (`228 UT > 180 IT > 150 ST-FR > 14 UAT`). Slide 55: dùng `EF Core InMemory` cô lập và `[Theory]/[InlineData]` chạy **`1,135` lượt xUnit**, chắt lọc thành **`228` ca đại diện** (`3.68 TCs/hàm`). Slide 56: **`53.07%` là ca Abnormal + Boundary**, bắt `8` lỗi Round 1 $\rightarrow$ `100%` Pass Round 2. Slides 57–60: Template IEEE 829 truy vết 2 chiều `UC–BR–Code`, Integration Test tăng từ `95%` (bắt `9` lỗi R1) lên `100%` (`180/180`), System Test đạt `150/150 Functional Pass`."*

---

## 4. CÂU TRẢ LỜI PHẢN BIỆN NHANH (Q&A CHEAT-SHEET)

| Câu hỏi thường gặp của Hội đồng | Câu trả lời chốt điểm (`15–20 giây`) |
| :--- | :--- |
| **1. Tại sao Unit Test chỉ có `228` TCs cho dự án `54` UC & `218` API? Có ít không?** | Hoàn toàn đủ vì `228` TCs là **Representative TCs** (đại diện phân vùng tương đương) trên `62` nhóm hàm cốt lõi = **`3.68 TCs/nhóm hàm`** (vượt chuẩn tối thiểu `3.0` của ISTQB) và **`4.22 TCs/UC`**. Thực tế dưới code `Ecolink.UnitTests` chạy **`1,135` lượt xUnit** (`459 [Fact] + 676 [InlineData]`), và **`53.07%`** số ca tập trung vào **Abnormal + Boundary**. |
| **2. Tại sao phải dùng YOLO26 Two-Stage mà không dùng 1 model Detect hoặc Classify thẳng?** | Ảnh người dân chụp thường có nền tạp phức tạp (bàn, nền gạch, tay cầm). Stage 1 (`yolo26n_waste_detect` `640px`) giúp **định vị và Crop vùng rác** loại nhiễu nền, sau đó Stage 2 (`yolo26s_waste_cls` `256px`) mới phân loại chuyên sâu $\rightarrow$ giúp tăng độ chính xác (Val đạt **`97.10%`**, Blind Test **`96.17%`**) mà độ trễ CPU vẫn chỉ **`145–310 ms`**. |
| **3. Làm sao đảm bảo Retrain AI không bị rò rỉ dữ liệu (Data Leakage) hoặc suy giảm chất lượng?** | Nhóm chặn ở 2 lớp: (1) Tập dữ liệu chạy **SHA-256** loại trùng tuyệt đối + **Perceptual dHash (`8x8`)** gom cụm ảnh đa góc trước khi chạy **Sticky Stratified Split `70/20/10`** (một ảnh/vật thể đã nằm ở Test thì vĩnh viễn không lọt vào Train); (2) Không auto-retrain mất kiểm soát trên production mà Batch Retrain và chỉ hot-reload khi qua **Acceptance Gate** (accuracy `>= baseline`, không lớp nào tụt `> 3%`). |
| **4. Tại sao Slide Risk `R02` lại nhắc TFLite/TensorFlow.js backup hoặc `IMemoryCache`?** | Backend tích hợp bộ chuyển đổi abstraction `IEventBus` & `IMemoryCache` sẵn sàng nâng cấp lên Redis (Redis-Ready) khi scale đa node; với AI, nếu AI Microservice quá tải/mất kết nối (`> 15s`), hệ thống **fail gracefully** (`MSG-CLS-05`) cho phép người dùng chọn thủ công từ Waste Catalog (`Rule Engine`) mà không sập luồng giao dịch. |

---

## 5. LƯU Ý NHỎ NÊN SỬA NGAY TRÊN FILE PPTX TRƯỚC KHI LÊN BỤC (NẾU KỊP)

Trong lúc rà soát PDF slide, có **3 lỗi đánh máy nhỏ** Hội đồng rất dễ soi nếu chiếu lên màn hình — bạn nhắc nhóm sửa trong `2 phút`:
1. **Slide 13 (`Quality Management`, mục `03 Unit Testing`):** Đang ghi *"Implement **Vitest** for backend services/controllers"* $\rightarrow$ Đổi chữ **Vitest** thành **xUnit & FluentAssertions** (vì Backend dùng `.NET 10 / xUnit`, không dùng Vitest).
2. **Slide 16 (`Tools & Infrastructure`, dòng `Database`):** Đang ghi *"**MinIO** Object Storage"* và *"**Redis** Cache"* $\rightarrow$ Cập nhật thành **Cloudflare R2 Object Storage** và **IMemoryCache (Redis-Ready)** cho khớp 100% với Slide 31, Slide 32 và Report 3/4.
3. **Slide 60 (`4. System Test`):** Ô cuối cùng cột **`Number of test case`** đang bị gõ nhầm là **`4`** (trong khi `Passed = 150`, `Failed = 0`, `Pending = 0`) $\rightarrow$ Sửa lại thành **`150`**.
