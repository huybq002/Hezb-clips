# Kế hoạch các bản 1.1 – 1.3 (Hezb Clips Community)

Chín tính năng được yêu cầu, sắp xếp thành ba cột mốc. Mọi việc làm ở repo **Hezb-clips** (Community), sau đó merge sang **Hezb-clips-plus**.

## Nguyên tắc chung

- **Mỗi tính năng:** (1) logic trong `Core` có unit test, (2) giao diện trong `App`, (3) script chạy thật để kiểm tra (như `rectest.ps1`, `ocrtest-pick.ps1`), (4) commit riêng, build 0 cảnh báo.
- **Tuần tự, không song song** các tính năng cùng chạm `AppController.cs`, `SettingsView.cs`, `RecordControlBar.cs`.
- **Mọi chuỗi giao diện mới** viết trong `T("...")` ngay từ đầu (xem mục 9) để không phải sửa lại.
- **Cuối mỗi cột mốc:** nâng số phiên bản (csproj và `.iss`), build installer, cài thử im lặng, phát hành bản mới trên GitHub, kiểm tra luồng tự cập nhật từ bản trước.
- Mọi thứ chạy **local**. Tính năng nào cần mạng đều tắt mặc định hoặc hỏi người dùng.

## Hiện trạng đã có (tận dụng được)

| Có sẵn | Dùng cho |
|---|---|
| `Core/Tools/UpdateChecker.cs` (feed JSON `{version,url,notes,sha256}`, tải và kiểm SHA-256) và kiểm tra khi khởi động trong `AppController` | Tự cập nhật |
| `WgcInterop.ItemForWindow(hwnd)`, `WgcCaptureSource.CaptureWindow`, `WindowFinder` | Quay một cửa sổ |
| `RegionSelector` (màn hình đóng băng, nhãn kích thước khi kéo) | Thước đo |
| `OcrData` (tải tessdata có SHA-256), `OcrEngines`, `OcrTextCleaner` | OCR nhiều ngôn ngữ |
| `FrameDropMonitor`, kế hoạch chia đoạn `SegmentPlan` | Phát hiện máy yếu |
| SkiaSharp (`SKDocument.CreatePdf` có trong thư viện đang dùng) | Xuất PDF, không cần thêm thư viện |
| `TrayHost.SetRecording` (hiện chỉ đổi chữ menu) | Biểu tượng khay khi quay |
| ~480 chuỗi tiếng Việt trong 23 file (SettingsView 132, ImageEditorWindow 90, AppController 50, RecordControlBar 40, AdvancedPage 40, ...) | Đa ngôn ngữ |

---

## Cột mốc A – bản 1.1.0 (nền tảng và các việc nhỏ, rủi ro thấp)

### A0. Đa ngôn ngữ (làm trước tiên, vì mọi chuỗi mới đều dùng nó)
- **Cách làm:** lớp `Loc` với hàm `T("chuỗi tiếng Việt gốc")`: tra trong từ điển ngôn ngữ đang chọn, không có thì trả lại chính chuỗi gốc. Tiếng Việt là ngôn ngữ gốc nên không phải tạo khoá; bản tiếng Anh nằm trong `Assets/lang/en.json` (`{"Chụp vùng": "Capture region", ...}`). Chuỗi có tham số dùng `T("Đã copy {0} ký tự", n)`.
- **Cài đặt:** Giao diện > Ngôn ngữ: Tự động (theo Windows) / Tiếng Việt / English. Đổi có hiệu lực sau khi mở lại cửa sổ.
- **Di chuyển:** bọc 480 chuỗi hiện có trong `T(...)` (thao tác cơ học, giao cho agent), dịch sang tiếng Anh.
- **Kiểm tra:** unit test quét mã nguồn, mọi `T("...")` phải có mục trong `en.json`; test định dạng tham số; kiểm tra bằng mắt các cửa sổ tiếng Anh vì chữ dài hơn có thể tràn nút (SettingsView, thanh quay, popup).
- **Ngoài phạm vi:** installer, README, bài viết website (làm riêng bản tiếng Anh).
- **Thời gian:** 3–4 ngày. **Rủi ro:** chữ tiếng Anh tràn bố cục.

### A1. Tự cập nhật
- **Nguồn:** GitHub Releases của `huybq002/Hezb-clips` (`/releases/latest`), không cần máy chủ riêng. Thêm bộ đọc định dạng GitHub (`tag_name` → phiên bản, tệp `HezbClips-Setup-*.exe`, mã SHA-256 lấy từ trường `digest` của tệp hoặc tệp `.sha256` đi kèm) bên cạnh định dạng feed JSON hiện có. Mặc định `UpdateFeedUrl` trỏ về GitHub (nâng `SchemaVersion` để nâng cấp cài đặt cũ).
- **Luồng:** kiểm tra khi mở app, tối đa một lần mỗi 24 giờ (lưu `LastUpdateCheck`) → hiện thông báo trong app hoặc ở khay "Có bản 1.1.0" kèm ghi chú → người dùng bấm **Cập nhật** (hoặc **Bỏ qua bản này** / **Nhắc sau**) → tải có thanh tiến trình → kiểm tra SHA-256 (bắt buộc; thiếu mã thì từ chối) → app thoát rồi chạy installer `/SILENT /NORESTART /CLOSEAPPLICATIONS` → mở lại app.
- **Lưu ý đã biết:** installer im lặng bị `AppMutex` chặn nếu app còn chạy, nên app phải thoát trước khi chạy installer (dùng tiến trình trung gian chờ vài giây).
- **Riêng tư và an toàn:** chỉ gọi tới GitHub, không gửi dữ liệu người dùng; có công tắc "Tự kiểm tra cập nhật" trong Cài đặt > Nâng cao; chỉ chấp nhận `https`. Hạn chế: mã SHA-256 lấy từ cùng nguồn nên không chống được việc nguồn bị xâm phạm; ký số installer sau này sẽ giải quyết.
- **Kiểm tra:** unit test so sánh phiên bản, đọc JSON GitHub mẫu, sai mã SHA-256, bỏ qua phiên bản, giới hạn 24 giờ (dùng `HttpMessageHandler` giả). Chạy thật: biến môi trường giả lập phiên bản thấp hơn để chạy trọn luồng tải và cập nhật đến bản 1.0.0 hiện có, rồi gỡ sạch.
- **Thời gian:** 2 ngày. **Rủi ro:** thấp.

### A2. Nhắc "đang ghi" khi quay
- **Biểu tượng khay:** tạo lúc chạy từ biểu tượng gốc, thêm chấm đỏ khi quay, cam khi tạm dừng; tooltip cập nhật mỗi giây: "Đang quay 00:12:34" (tạm dừng: "Tạm dừng 00:12:34"). Menu khay đã có mục "Dừng quay".
- **Tuỳ chọn:** cảnh báo bằng thông báo khay khi đã quay quá 10 phút (tắt/bật trong Cài đặt).
- **Kiểm tra:** unit test định dạng thời gian; chạy thật kiểm tra tay cầm biểu tượng đổi khi quay, tạm dừng và khi dừng.
- **Thời gian:** 0,5–1 ngày. **Rủi ro:** thấp (rò rỉ tay cầm GDI nếu tạo biểu tượng mỗi giây; chỉ tạo hai biểu tượng và dùng lại).

### A3. Hẹn giờ tự dừng và tạm dừng khi máy rảnh
- **Cài đặt trên thanh quay và trong Cài đặt:** "Tự dừng sau" (Tắt, 1, 5, 10, 30, 60 phút); "Tạm dừng khi không thao tác" (Tắt, 5, 10, 30 giây).
- **Phát hiện rảnh:** `GetLastInputInfo` (chuột, phím). Mặc định kèm điều kiện **màn hình cũng không đổi** (so sánh băm khung hình thu nhỏ) để không tạm dừng khi người dùng đang xem video hay chờ tiến trình chạy. Tiếp tục ngay khi có thao tác. Phần tạm dừng được cắt khỏi video và âm thanh như tạm dừng thủ công hiện có.
- **Cảnh báo:** toast "Sẽ tự dừng sau 10 giây" trước khi dừng.
- **Cấu trúc:** `RecordingWatchdog` trong Core, nhận đồng hồ và nguồn "thời gian rảnh" qua giao diện nên test được không cần chờ thật.
- **Kiểm tra:** unit test (đồng hồ giả): tự dừng đúng lúc, rảnh rồi tiếp tục, ghép với tạm dừng thủ công, điều kiện màn hình tĩnh. Chạy thật: quay 20 giây với tự dừng 10 giây, và không chạm chuột 10 giây.
- **Thời gian:** 1–1,5 ngày. **Rủi ro:** thấp–vừa (tương tác với tạm dừng thủ công, GIF giới hạn 60 giây).

### A4. Phát hiện máy yếu
- **Giai đoạn 1 (làm ngay):** theo dõi độ trễ ghi khung hình (đã có `FrameDropMonitor`), số khung bị trễ, độ đầy của ống dẫn tới ffmpeg. Khi trễ kéo dài (ví dụ hơn 20% khung hình trong 5 giây): toast "Máy đang không theo kịp. Nên quay ở 1080p / 30 fps" kèm nút áp dụng cho lần sau; ghi vào log; sau khi quay xong báo "video có thể khựng" nếu đã xảy ra. Gợi ý trước khi quay dựa vào kết quả đo phần cứng đã có (`BenchmarkFps`).
- **Giai đoạn 2 (nghiên cứu, làm sau):** hạ fps hoặc độ phân giải ngay trong lúc quay. Phức tạp vì đổi kích thước giữa chừng cần chia đoạn rồi ghép lại; hạ fps cần giữ dòng thời gian (có thể dùng thời gian thực của ffmpeg). Chỉ làm nếu giai đoạn 1 cho thấy cần.
- **Kiểm tra:** unit test bộ phát hiện với chuỗi độ trễ giả; chạy thật bằng cách tạo tải CPU (như lúc máy đang bận) và xem toast xuất hiện đúng lúc, không báo sai khi máy bình thường.
- **Thời gian:** 2 ngày (giai đoạn 1). **Rủi ro:** vừa (ngưỡng báo sai).

### A5. Công cụ đo và chọn màu
- **Chọn màu** (phím tắt đề xuất `Ctrl+Alt+Y`): cửa sổ kính lúp theo con trỏ (cửa sổ phủ không bị chụp: `WDA_EXCLUDEFROMCAPTURE`), phóng to vùng 11×11 điểm ảnh, hiện HEX, RGB, HSL; bấm để copy theo định dạng đang chọn, phím `Tab` đổi định dạng, `Esc` thoát; lưu 10 màu gần nhất trong menu khay. Lấy mẫu bằng chụp màn hình có sẵn của app, đúng DPI từng màn hình (app khai báo PerMonitorV2).
- **Thước đo** (phím tắt đề xuất `Ctrl+Alt+M`): dùng lại lớp chụp đóng băng của `RegionSelector`, kéo để đo, hiện rộng × cao, đường chéo, và toạ độ; giữ `Shift` để khoá ngang hoặc dọc; có thể bật "bám cạnh" (phát hiện cạnh theo độ sáng) ở bước sau.
- **Cấu trúc:** chuyển đổi màu (HEX, RGB, HSL) và định dạng trong Core, kèm tính tỉ lệ tương phản WCAG.
- **Kiểm tra:** unit test chuyển đổi màu (giá trị biên, làm tròn, chữ hoa/thường); chạy thật với ảnh màu chuẩn, đọc lại clipboard.
- **Thời gian:** 2–3 ngày. **Rủi ro:** vừa (đa màn hình và DPI, vị trí kính lúp ở mép màn hình).

**Kết thúc cột mốc A:** phát hành 1.1.0.

---

## Cột mốc B – bản 1.2.0 (tài liệu và nhận dạng chữ)

### B1. Xuất PDF nhiều trang
- **Hai cách vào:** (a) trong thư viện chọn nhiều ảnh (Ctrl+bấm, Shift+bấm, ô chọn) rồi **Xuất PDF** (thêm chọn nhiều vào thư viện); (b) chế độ "Chụp liên tiếp": một phím tắt bật gom, mỗi lần chụp được thêm vào danh sách, bấm lại để kết thúc và tạo PDF.
- **Tuỳ chọn:** thứ tự (kéo thả), khổ trang (gốc, A4, Letter), hướng tự động, lề, chất lượng JPEG, tiêu đề tài liệu, đánh số trang. File lưu vào thư mục đầu ra.
- **Kỹ thuật:** `SKDocument.CreatePdf` của SkiaSharp có sẵn, không thêm thư viện. Tính tỉ lệ và vị trí đặt ảnh trên trang đặt trong Core để test.
- **Kiểm tra:** unit test tính khổ trang và tỉ lệ; sinh PDF mẫu nhiều ảnh rồi đếm số trang (tìm `/Type /Page`) và mở thử bằng trình xem PDF của Windows. Chạy thật qua giao diện thư viện.
- **Thời gian:** 2–3 ngày. **Rủi ro:** vừa (giao diện chọn nhiều của thư viện chưa có).

### B2. OCR nhiều ngôn ngữ và dịch
- **Ngôn ngữ:** mở rộng `OcrData` thành danh sách có kê khai: `vie`, `eng` (có sẵn), thêm `chi_sim`, `chi_tra`, `jpn`, `kor` (tessdata_fast, ghim URL và SHA-256 từng tệp, kiểm tra kích thước thật khi làm). Tải theo yêu cầu khi chọn lần đầu. Ô chọn ngôn ngữ trên thanh "Copy chữ" và mặc định trong Cài đặt > Ảnh. Không trộn quá nhiều ngôn ngữ cùng lúc vì làm chậm và giảm độ chính xác; mặc định `vie+eng`.
- **Dịch:** giao diện `ITranslator`. **Cần bạn quyết định** vì app của bạn chủ trương chạy local:
  - **Phương án 1 (đề xuất cho 1.2):** bộ dịch **trực tuyến, tuỳ chọn, tắt mặc định**: người dùng tự nhập khoá (DeepL, Google hoặc địa chỉ LibreTranslate tự dựng). Có hộp thoại xác nhận rõ ràng "văn bản sẽ được gửi tới dịch vụ X". Khoá lưu bằng DPAPI.
  - **Phương án 2 (nghiên cứu cho bản sau):** dịch **hoàn toàn offline** bằng mô hình nhỏ (ví dụ Opus-MT chạy trên ONNX Runtime hoặc Bergamot), mỗi cặp ngôn ngữ khoảng vài chục MB; nhiều việc hơn và chất lượng thấp hơn dịch trực tuyến.
- **Giao diện:** sau khi copy chữ, thông báo có nút **Dịch**; chọn ngôn ngữ đích; kết quả hiện trong cửa sổ nhỏ, có nút copy.
- **Kiểm tra:** ảnh mẫu tiếng Trung, Nhật, Hàn (tự sinh bằng `System.Drawing` với phông hệ thống) rồi so chuỗi nhận được; unit test chọn dữ liệu, SHA-256; dịch dùng `HttpMessageHandler` giả.
- **Thời gian:** 2 ngày (ngôn ngữ) + 2–3 ngày (dịch trực tuyến). **Rủi ro:** vừa (độ chính xác OCR tiếng Trung, Nhật, Hàn trên chữ nhỏ; mô hình `fast` kém hơn `best`).

**Kết thúc cột mốc B:** phát hành 1.2.0.

---

## Cột mốc C – bản 1.3.0 (rủi ro cao nhất)

### C1. Quay một cửa sổ cụ thể
- **Chọn cửa sổ:** trong bộ chọn vùng thêm chế độ **Cửa sổ**: rê chuột làm nổi cửa sổ (`WindowFinder.FromPoint` có sẵn), bấm để chọn.
- **Nguồn khung hình mới** `WgcWindowFrameSource` (cùng giao diện `IVideoFrameSource`): dùng `GraphicsCaptureItem` của cửa sổ (`WgcInterop.ItemForWindow`). WGC lấy được nội dung cửa sổ **dù bị che hoặc kéo ra khỏi vị trí cũ**.
- **Các tình huống cần xử lý:**
  - **Cửa sổ đổi kích thước:** khoá kích thước đầu ra lúc bắt đầu; mỗi khung được co vừa và đệm viền đen để khớp.
  - **Thu nhỏ xuống thanh tác vụ:** WGC không gửi khung; lặp lại khung cuối, hiện thông báo, và tiếp tục khi cửa sổ trở lại.
  - **Cửa sổ đóng:** dừng quay và lưu video.
  - **Con trỏ chuột:** theo tuỳ chọn có hiện hay không (`IsCursorCaptureEnabled`); khung viền vàng của Windows 11 tắt qua `IsBorderRequired = false` khi hệ thống hỗ trợ.
- **Giới hạn cần nói rõ:** vòng tròn click, hiện phím và webcam hiện là cửa sổ phủ trên màn hình nên **sẽ không vào video** ở chế độ này. Phiên bản đầu tắt các hiệu ứng đó và hiện giải thích; ghép trực tiếp vào khung hình là việc của bước sau. Âm thanh vẫn là toàn hệ thống; âm thanh riêng của ứng dụng (Windows 10 2004+) để bước sau.
- **Kiểm tra:** unit test tính co vừa và đệm viền; chạy thật quay cửa sổ Notepad, kéo đi chỗ khác, che bằng cửa sổ khác, đổi kích thước, thu nhỏ, đóng; xem video bằng `ffprobe` và các khung trích ra.
- **Thời gian:** 4–6 ngày. **Rủi ro:** cao (hành vi WGC khác nhau giữa ứng dụng như trình duyệt, game, ứng dụng UWP; cửa sổ có chuyển động GPU).

**Kết thúc cột mốc C:** phát hành 1.3.0.

---

## Tổng hợp

| Cột mốc | Nội dung | Ước tính |
|---|---|---|
| A (1.1.0) | Đa ngôn ngữ, tự cập nhật, nhắc đang ghi, tự dừng/rảnh, máy yếu, chọn màu + thước | khoảng 2–3 tuần |
| B (1.2.0) | PDF nhiều trang, OCR nhiều ngôn ngữ + dịch | khoảng 1–1,5 tuần |
| C (1.3.0) | Quay một cửa sổ | khoảng 1 tuần |

Ước tính là thời gian làm việc thực tế cho từng tính năng gồm cả viết test và chạy thật; chưa tính thời gian bạn phản hồi hay sửa lỗi phát sinh.

## Cần bạn quyết định trước khi bắt đầu

1. **Dịch:** trực tuyến tuỳ chọn tắt mặc định (phương án 1), hay chỉ làm offline (phương án 2, chậm và chất lượng thấp hơn)?
2. **Tự cập nhật:** bật mặc định (gọi GitHub mỗi 24 giờ) hay tắt mặc định và người dùng tự bật?
3. **Phím tắt mới** `Ctrl+Alt+Y` (chọn màu) và `Ctrl+Alt+M` (thước) có ổn không? (Người dùng đổi được trong Cài đặt.)
4. **Quay cửa sổ:** chấp nhận bản đầu không có hiệu ứng click, phím, webcam?
5. **Thứ tự:** đồng ý làm đa ngôn ngữ (A0) trước tiên?
