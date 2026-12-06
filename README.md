# Hezb Clips

Ứng dụng chụp và quay màn hình cho Windows (miễn phí, **không dùng cho mục đích thương mại**, xem [Giấy phép](#giấy-phép)).

- Chụp vùng, toàn màn hình, cửa sổ, chụp trễ, chụp cuộn trang, chụp cả trang qua tiện ích trình duyệt, ghim ảnh lên màn hình.
- Quay video (1080p / 2K / 4K), GIF, âm thanh hệ thống và mic, vòng tròn click, hiện phím bấm, webcam (tròn / bo góc / 16:9, chọn góc và kích thước).
- Trình chỉnh sửa ảnh: bút, mũi tên, hình, chữ, số, làm mờ, cắt, hoàn tác nhiều bước, copy chữ trong ảnh (OCR tiếng Việt, tiếng Anh, tiếng Trung, Nhật, Hàn; dịch trực tuyến tùy chọn, tắt mặc định), che thông tin nhạy cảm.
- Thư viện có tìm kiếm, gắn sao, thẻ.
- Quay một cửa sổ cụ thể: nhấn Ctrl+Alt+R rồi nhấn W và chọn cửa sổ; video vẫn theo cửa sổ khi bạn kéo nó đi hoặc có cửa sổ khác che lên (hiệu ứng click, phím và webcam chưa hỗ trợ ở chế độ này).
- Quay: biểu tượng khay đổi màu khi đang quay và hiện thời gian, tự dừng sau một khoảng thời gian, tự tạm dừng khi không thao tác, cảnh báo khi máy không theo kịp.
- Công cụ trên màn hình: chọn màu (HEX / RGB / HSL) và thước đo pixel.
- Xuất nhiều ảnh thành một file PDF (chọn nhiều ảnh trong thư viện, hoặc gom ảnh vừa chụp qua nút "Thêm vào PDF").
- OCR tiếng Việt, tiếng Anh, tiếng Trung (giản thể, phồn thể), tiếng Nhật và tiếng Hàn; tuỳ chọn dịch văn bản vừa copy (gửi tới DeepL hoặc máy chủ LibreTranslate của bạn, tắt mặc định).
- Giao diện tiếng Việt và tiếng Anh (Cài đặt > Giao diện > Ngôn ngữ), tự cập nhật qua GitHub (Cài đặt > Nâng cao).

Yêu cầu: Windows 10 (19041) trở lên, 64-bit.

## Phím tắt mặc định

| Phím | Việc |
|---|---|
| Ctrl+Alt+S | chụp vùng |
| Ctrl+Alt+F | chụp toàn màn hình |
| Ctrl+Alt+R | quay video |
| Ctrl+Alt+G | quay GIF |
| Ctrl+Alt+L | mở thư viện |
| Ctrl+Alt+Y | chọn màu trên màn hình (kính lúp, copy HEX / RGB / HSL) |
| Ctrl+Alt+M | thước đo trên màn hình (kéo để đo rộng × cao, đường chéo, toạ độ) |

Đổi trong Cài đặt > Phím tắt.

## Build installer

Cần .NET 8 SDK và Inno Setup 6 (`winget install JRSoftware.InnoSetup`).

```
powershell -File installer\build.ps1
```

Kết quả: `artifacts\installer\HezbClips-Setup-<version>.exe` (+ `.sha256`). Ứng dụng được publish tự chứa (không cần cài .NET).
Installer tải ffmpeg 8.1.1 (bản GPL "essentials", ~110 MB) từ bản phát hành GyanD/codexffmpeg, kiểm tra SHA-256 rồi đặt vào `<thư mục cài>\tools`.
Muốn đổi phiên bản ffmpeg, sửa `FfmpegUrl`, `FfmpegSha256`, `FfmpegDir` trong `installer\HezbClips.iss`.
Installer chưa ký số: Windows SmartScreen hiện "More info → Run anyway".

### Dữ liệu OCR

Nhận dạng chữ dùng Tesseract với dữ liệu `vie` + `eng` (~4,6 MB, tessdata_fast). Installer tải về `<thư mục cài>\tools\tessdata`;
nếu chưa có, ứng dụng tự tải lần đầu bấm "Copy chữ" vào `%LOCALAPPDATA%\HezbClips\tessdata` (kiểm tra SHA-256). Không có mạng thì dùng OCR của Windows (chữ có dấu có thể sai).

Thêm `chi_sim`, `chi_tra`, `jpn`, `kor` (mỗi tệp 1,5–3 MB): tải khi bạn đánh dấu ngôn ngữ trong Cài đặt > Ảnh hoặc chọn ngôn ngữ trên thanh "Copy chữ" lần đầu (kiểm tra SHA-256). Danh sách, kích thước và mã băm nằm trong `OcrData.All`; installer chỉ kèm `vie` + `eng`.

### Dịch (tùy chọn)

Tắt mặc định. Bật trong Cài đặt > Ảnh > Dịch rồi chọn DeepL (khóa của bạn) hoặc một máy chủ LibreTranslate. Khi bấm "Dịch", chỉ đoạn chữ vừa copy được gửi tới dịch vụ đó (lần đầu có hộp thoại xác nhận). Khóa API được mã hóa bằng Windows DPAPI trong `settings.json`.

## Giấy phép

Hezb Clips được phát hành theo [PolyForm Noncommercial License 1.0.0](LICENSE):

- Được dùng, sao chép, sửa đổi **miễn phí cho mục đích cá nhân và phi thương mại**.
- **Không được** dùng cho mục đích thương mại (bán, đóng gói vào sản phẩm trả phí, dùng trong hoặc cho doanh nghiệp, cung cấp dịch vụ thu phí...). Muốn dùng thương mại, hãy liên hệ chủ sở hữu để xin giấy phép riêng.

Các thành phần bên thứ ba (NAudio, SkiaSharp, Tesseract, Vortice, FFmpeg...) giữ giấy phép riêng của chúng, xem [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
