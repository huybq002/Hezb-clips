# Bài viết giới thiệu Hezb Clips 1.0.0 — nội dung điền vào form "New article"

Điền từng ô theo mục bên dưới. Phần "Article body" dùng Markdown (ô soạn thảo hỗ trợ Markdown).
Ảnh bìa: dùng `Hezb-Capture-Logo` hoặc một ảnh chụp màn hình thanh quay / trình chỉnh sửa (JPEG/PNG/WebP, tối đa 20 MB).

---

## Story setup

- **Slug:** `hezb-clips-1-0-0-chup-quay-man-hinh-windows`
- **Author:** Hezb Community
- **Tags:** `Hezb Clips, Screen capture, Screen recorder, Windows, OCR, Free`

## Excerpt

- **Excerpt (VI):** Hezb Clips 1.0.0 là ứng dụng chụp và quay màn hình miễn phí cho Windows: quay video đến 4K, GIF, webcam, chỉnh sửa ảnh và copy chữ trong ảnh bằng OCR tiếng Việt.
- **Excerpt (EN):** Hezb Clips 1.0.0 is a free screen capture and recording app for Windows: video up to 4K, GIF, webcam, an image editor and OCR text copy in Vietnamese and English.

## Titles

- **Title (VI):** Hezb Clips 1.0.0: chụp và quay màn hình Windows miễn phí, có OCR tiếng Việt
- **Title (EN):** Hezb Clips 1.0.0: a free screen capture and recorder for Windows with Vietnamese OCR

## Search preview (SEO)

- **SEO title (VI):** Hezb Clips 1.0.0 – Chụp, quay màn hình Windows miễn phí
- **SEO title (EN):** Hezb Clips 1.0.0 – Free Windows screen capture and recorder
- **SEO description (VI):** Tải Hezb Clips 1.0.0: chụp vùng, chụp cuộn trang, quay video 4K, GIF, webcam, chỉnh sửa ảnh và copy chữ bằng OCR tiếng Việt. Miễn phí cho cá nhân.
- **SEO description (EN):** Download Hezb Clips 1.0.0: region and scrolling capture, 4K video, GIF, webcam, image editor and Vietnamese OCR text copy. Free for personal use.

---

## Article body (VI) — dán vào ô "Article body (VI)"

Hezb Clips là ứng dụng **chụp và quay màn hình cho Windows**, miễn phí cho mục đích cá nhân và phi thương mại. Một phím tắt để chụp, một phím tắt để quay, và có sẵn trình chỉnh sửa ảnh, thư viện quản lý file ngay trong ứng dụng.

## Hezb Clips làm được gì?

- **Chụp màn hình:** chụp vùng, toàn màn hình, cửa sổ, chụp trễ, chụp cuộn trang, chụp cả trang web qua tiện ích trình duyệt, và ghim ảnh lên màn hình.
- **Quay video:** 1080p, 2K hoặc 4K, kèm âm thanh hệ thống và micro, đếm ngược 3-2-1, vòng tròn khi bấm chuột, hiện phím bấm, tạm dừng khi cần.
- **Webcam:** hiện webcam ngay trong video, chọn hình dạng (tròn, bo góc, chữ nhật 16:9), góc đặt và kích thước.
- **Quay GIF:** tối đa 60 giây, chọn số khung hình/giây và chiều rộng.
- **Chỉnh sửa ảnh:** bút, mũi tên, hình, chữ, số, làm mờ, cắt ảnh, hoàn tác nhiều bước.
- **Copy chữ trong ảnh (OCR):** nhận dạng tiếng Việt và tiếng Anh, chỉ copy vùng bạn chọn.
- **Che thông tin nhạy cảm:** tự tìm email, số điện thoại, số thẻ trong ảnh và làm mờ.
- **Thư viện:** xem lại mọi ảnh, video, GIF; tìm kiếm, gắn sao, gắn thẻ.

## Cài đặt

**Yêu cầu:** Windows 10 (bản 2004, build 19041) trở lên, 64-bit. Không cần cài thêm .NET.

1. Mở trang phát hành và tải file `HezbClips-Setup-1.0.0.exe`:
   https://github.com/huybq002/Hezb-clips/releases/tag/v1.0.0
2. (Tuỳ chọn) kiểm tra SHA-256 của file với file `HezbClips-Setup-1.0.0.exe.sha256` đi kèm.
3. Chạy file cài đặt. Vì installer **chưa ký số**, Windows SmartScreen có thể hiện cảnh báo: bấm **More info** rồi **Run anyway**.
4. Giữ nguyên các tuỳ chọn mặc định. Installer sẽ tải **ffmpeg** (khoảng 110 MB, dùng để quay video và GIF) và **dữ liệu OCR** (khoảng 4,6 MB); cần kết nối mạng trong lúc cài.
5. Bấm **Launch Hezb Clips**. Ứng dụng nằm ở khay hệ thống và mở cửa sổ chính (thư viện).

Mặc định, ảnh và video được lưu trong `Videos\HezbClips` (đổi trong **Cài đặt > Lưu trữ**).

> Lưu ý: nếu cài lại hoặc cập nhật, hãy đóng Hezb Clips trước.

## Phím tắt mặc định

- **Ctrl+Alt+S**: Chụp vùng
- **Ctrl+Alt+F**: Chụp toàn màn hình
- **Ctrl+Alt+W**: Chụp cửa sổ
- **Ctrl+Alt+T**: Chụp trễ (3, 5 hoặc 10 giây)
- **Ctrl+Alt+C**: Chụp vùng và chỉ copy vào clipboard
- **Ctrl+Alt+P**: Chụp vùng và ghim lên màn hình
- **Ctrl+Alt+K**: Chụp cuộn trang
- **Ctrl+Alt+R**: Quay video
- **Ctrl+Alt+G**: Quay GIF
- **Ctrl+Alt+E**: Tạm dừng hoặc tiếp tục khi đang quay
- **Ctrl+Alt+L**: Mở thư viện

Đổi phím tắt trong **Cài đặt > Phím tắt** (mỗi phím phải kèm Ctrl, Alt, Shift hoặc Win).

## Hướng dẫn từng tính năng

### 1. Chụp vùng màn hình

1. Nhấn **Ctrl+Alt+S**. Màn hình đóng băng và mờ đi.
2. Kéo chuột để chọn vùng cần chụp. Nhấn **Esc** nếu muốn huỷ.
3. Thả chuột: ảnh được lưu, và (theo cài đặt) tự mở trình chỉnh sửa hoặc hiện cửa sổ nhỏ ở góc phải dưới với các nút **Copy**, **Mở thư mục**, **Xóa**, **Sửa**.

### 2. Chụp cuộn trang và chụp cả trang web

- **Chụp cuộn:** nhấn **Ctrl+Alt+K**, chọn vùng chứa nội dung cần cuộn, rồi **không di chuột** trong khi ứng dụng tự cuộn và ghép ảnh. Nhấn lại phím tắt để dừng sớm.
- **Chụp cả trang web (không cần cuộn):**
  1. Mở **Cài đặt > Nâng cao > Chụp cả trang qua trình duyệt**, bấm **Copy** để lấy token và **Mở thư mục tiện ích**.
  2. Trong Chrome hoặc Edge, mở trang tiện ích (`chrome://extensions`), bật **Chế độ nhà phát triển**, chọn **Tải tiện ích đã giải nén** và trỏ tới thư mục vừa mở.
  3. Trong trang **Tùy chọn** của tiện ích, dán token.
  4. Ở trang web cần chụp, bấm biểu tượng tiện ích (hoặc **Alt+Shift+H**). Ảnh cả trang được gửi về Hezb Clips.

  Cầu nối chỉ nhận từ máy của bạn (127.0.0.1) và cần token, không gửi gì ra Internet.

### 3. Chỉnh sửa ảnh

Sau khi chụp, trình chỉnh sửa mở ra với các công cụ (phím tắt trong ngoặc):

- **Chọn** (V), **Bút** (P), **Tô sáng** (H), **Đường thẳng** (L), **Mũi tên** (A), **Chữ nhật** (R), **Elip** (O), **Chữ** (T), **Số** (N), **Làm mờ** (M), **Cắt ảnh** (X).
- Phím **1–9** đổi màu nhanh; phím **C** chọn màu tuỳ ý. Phím **[** và **]** đổi độ dày nét.
- **Ctrl+Z / Ctrl+Y** hoàn tác / làm lại nhiều bước, **Ctrl+S** lưu, **Ctrl+C** copy ảnh, **Ctrl + lăn chuột** để phóng to thu nhỏ.
- **Cắt ảnh:** kéo vùng cần giữ (có tay nắm để chỉnh), nhấn **Enter** để cắt hoặc **Esc** để huỷ.
- Nút **Trái / Phải** xoay ảnh, **Gốc** đặt lại, **Ghim** ghim ảnh lên màn hình.

### 4. Copy chữ trong ảnh (OCR)

1. Mở ảnh trong trình chỉnh sửa và bấm **Copy chữ**.
2. Kéo chọn vùng chứa chữ cần lấy. Muốn lấy cả ảnh, nhấn **Ctrl+A**.
3. Nhấn **Enter** (hoặc nút **Copy chữ**). Ứng dụng nhận dạng tiếng Việt và tiếng Anh, bỏ các ký tự rác từ viền và đường kẻ, rồi đưa chữ vào clipboard.
4. Lần đầu dùng, nếu chưa có dữ liệu OCR, ứng dụng tự tải (khoảng 4,6 MB).

### 5. Che thông tin nhạy cảm

Trong trình chỉnh sửa, bấm **Che nhạy cảm**. Ứng dụng tìm email, số điện thoại và số thẻ trong ảnh rồi làm mờ chúng; **Ctrl+Z** hoàn tác toàn bộ một lần.

### 6. Quay video

1. Nhấn **Ctrl+Alt+R** và kéo chọn vùng cần quay.
2. Trên thanh quay, chọn:
   - **Âm thanh máy** và/hoặc **Mic**;
   - chất lượng **1080p**, **2K** hoặc **4K**;
   - **Click** (vòng tròn khi bấm chuột), **Phím** (hiện phím bấm), **Webcam**.
3. Bấm **Quay**. Ứng dụng đếm ngược 3-2-1 (đổi hoặc tắt trong **Cài đặt > Video & âm thanh**), rồi bắt đầu quay. Bấm **Hủy** nếu đổi ý trong lúc đếm.
4. Khi đang quay, dùng **Tạm dừng** (hoặc **Ctrl+Alt+E**) để bỏ qua một đoạn. Bấm **Dừng** để kết thúc.
5. Video được ghép và lưu; cửa sổ nhỏ ở góc phải dưới cho phép **Copy**, **Mở thư mục**, **Xóa** (vào Thùng rác) hoặc **Cắt** đầu/đuôi video bằng cách nhập thời điểm bắt đầu và kết thúc.

> Mẹo: máy yếu quay ở độ phân giải gốc rồi tự nâng lên chất lượng đã chọn ở nền; nâng cấp bằng AI (Real-ESRGAN) là tuỳ chọn trong **Cài đặt > Nâng cao**.

### 7. Webcam trong video

1. Trên thanh quay, bật **Webcam**. Ba ô chọn xuất hiện:
   - **Hình dạng:** Tròn, Bo góc, Chữ nhật 16:9;
   - **Vị trí:** Dưới phải, Dưới trái, Trên phải, Trên trái;
   - **Kích thước:** Nhỏ, Vừa, Lớn.
2. Bấm **Quay**. Khi đang quay vẫn có thể **kéo webcam** sang vị trí khác.
3. Lựa chọn của bạn được nhớ cho lần sau.

### 8. Quay GIF

1. Nhấn **Ctrl+Alt+G** (hoặc bật **GIF ≤60s** trên thanh quay).
2. Chọn **số khung hình/giây** (10–30) và **chiều rộng** (480, 720, 960 hoặc gốc).
3. Bấm **Quay** rồi **Dừng**. GIF tối đa 60 giây, không có âm thanh.

### 9. Thư viện

Nhấn **Ctrl+Alt+L** hoặc mở cửa sổ chính:

- Lọc **Tất cả / Ảnh / Video / GIF**, tìm theo tên hoặc thẻ, lọc **Gắn sao**.
- Trên mỗi thẻ: gắn sao, gắn thẻ, copy đường dẫn, mở trong trình chỉnh sửa, xóa (vào Thùng rác).
- Thư viện tự cập nhật khi có file mới trong thư mục lưu.

## Câu hỏi thường gặp

**Có miễn phí không?** Có, cho mục đích cá nhân và phi thương mại, theo giấy phép PolyForm Noncommercial 1.0.0. Dùng thương mại cần giấy phép riêng từ tác giả.

**Vì sao Windows cảnh báo khi cài?** Installer chưa ký số. Bạn có thể kiểm tra SHA-256 của file tải về với file `.sha256` đi kèm trước khi chạy.

**Không quay được video?** Kiểm tra ffmpeg đã được cài cùng ứng dụng (thư mục `tools` trong thư mục cài). Nếu bước tải ffmpeg lỗi, hãy chạy lại installer khi có mạng.

**Chữ có dấu bị sai khi copy?** Đảm bảo dữ liệu OCR đã được tải (cần mạng lần đầu). Khi không có dữ liệu OCR, ứng dụng dùng OCR của Windows và chữ có dấu có thể sai.

**Mã nguồn và giấy phép bên thứ ba?** Xem https://github.com/huybq002/Hezb-clips. FFmpeg (GPL) và dữ liệu OCR chỉ được tải khi cài, không nằm trong file ứng dụng.

---

## Article body (EN) — paste into "Article body (EN)" (if the form has one)

Hezb Clips is a **screen capture and recording app for Windows**, free for personal and non-commercial use. One hotkey to capture, one to record, with an image editor and a file library built in.

## What it does

- **Capture:** region, full screen, window, delayed, scrolling capture, whole web page through a browser extension, and pin an image on screen.
- **Record video:** 1080p, 2K or 4K, with system audio and microphone, a 3-2-1 countdown, click circles, key display and pause.
- **Webcam:** show your webcam in the video; choose shape (round, rounded square, 16:9), corner and size.
- **GIF:** up to 60 seconds, with your choice of frame rate and width.
- **Image editor:** pen, arrow, shapes, text, numbers, blur, crop, multi-step undo.
- **Copy text from images (OCR):** Vietnamese and English, only the area you select.
- **Hide sensitive data:** finds emails, phone numbers and card numbers and blurs them.
- **Library:** browse, search, star and tag everything you captured.

## Install

**Requirements:** Windows 10 (version 2004, build 19041) or later, 64-bit. No .NET install needed.

1. Download `HezbClips-Setup-1.0.0.exe` from https://github.com/huybq002/Hezb-clips/releases/tag/v1.0.0
2. (Optional) check its SHA-256 against the attached `.sha256` file.
3. Run the installer. It is **not code-signed**, so Windows SmartScreen may warn: click **More info**, then **Run anyway**.
4. Keep the default options. The installer downloads **ffmpeg** (about 110 MB, used for video and GIF) and **OCR data** (about 4.6 MB); an internet connection is needed during setup.
5. Click **Launch Hezb Clips**. The app lives in the system tray and opens the library.

Files are saved to `Videos\HezbClips` by default (change it in **Settings > Storage**).

## Default hotkeys

`Ctrl+Alt+S` region · `Ctrl+Alt+F` full screen · `Ctrl+Alt+W` window · `Ctrl+Alt+T` delayed · `Ctrl+Alt+C` copy only · `Ctrl+Alt+P` pin · `Ctrl+Alt+K` scrolling · `Ctrl+Alt+R` record video · `Ctrl+Alt+G` record GIF · `Ctrl+Alt+E` pause/resume · `Ctrl+Alt+L` library. Change them in **Settings > Hotkeys**.

## How to use each feature

**Region capture:** press `Ctrl+Alt+S`, drag the area, release. The image is saved and opens in the editor (or a small popup with Copy, Open folder, Delete, Edit). `Esc` cancels.

**Scrolling capture:** press `Ctrl+Alt+K`, select the area, and do not move the mouse while the app scrolls and stitches. Press the hotkey again to stop early.

**Whole web page:** in **Settings > Advanced > Full-page capture through the browser**, copy the token and open the extension folder. In Chrome or Edge open `chrome://extensions`, turn on Developer mode, choose Load unpacked and select that folder, then paste the token in the extension options. On any page, click the extension icon (or `Alt+Shift+H`). The bridge only listens on your own machine (127.0.0.1) and needs the token.

**Image editor:** tools Select (V), Pen (P), Highlighter (H), Line (L), Arrow (A), Rectangle (R), Ellipse (O), Text (T), Number (N), Blur (M), Crop (X); keys 1–9 pick colors; `Ctrl+Z`/`Ctrl+Y` undo/redo, `Ctrl+S` save, `Ctrl+C` copy, `Ctrl`+wheel to zoom. For Crop, drag the area, press `Enter` to apply or `Esc` to cancel.

**Copy text (OCR):** click **Copy text**, drag the area with the text (or `Ctrl+A` for the whole image), press `Enter`. Vietnamese and English are recognized and stray border or line marks are removed before the text goes to the clipboard.

**Hide sensitive data:** click **Hide sensitive**; emails, phone numbers and card numbers are blurred, and `Ctrl+Z` undoes it all at once.

**Record video:** press `Ctrl+Alt+R`, drag the area, choose system audio and/or mic, quality (1080p, 2K, 4K), and effects (Click, Keys, Webcam), then press **Record**. After the 3-2-1 countdown (change or turn it off in **Settings > Video & audio**) recording starts. Use **Pause** (or `Ctrl+Alt+E`) to skip a part and **Stop** to finish. A small popup then lets you copy, open the folder, delete (to the Recycle Bin) or trim the start and end.

**Webcam:** turn on **Webcam** on the record bar, pick the shape, corner and size, and press Record. You can still drag the webcam while recording; your choices are remembered.

**GIF:** press `Ctrl+Alt+G`, pick frames per second (10–30) and width (480, 720, 960 or original), then Record and Stop. Up to 60 seconds, no audio.

**Library:** press `Ctrl+Alt+L`. Filter All / Images / Video / GIF, search by name or tag, filter starred items, star and tag files, copy paths, open in the editor or delete to the Recycle Bin. It refreshes by itself when new files appear.

## FAQ

**Is it free?** Yes, for personal and non-commercial use under the PolyForm Noncommercial License 1.0.0. Commercial use needs a separate license from the author.

**Why does Windows warn me?** The installer is not code-signed yet. Compare the downloaded file's SHA-256 with the attached `.sha256` before running it.

**Video recording does not work?** Check that ffmpeg was installed with the app (the `tools` folder inside the install folder). If the ffmpeg download failed, run the installer again with an internet connection.

**Accented text is wrong after OCR?** Make sure the OCR data has been downloaded (internet needed the first time). Without it, the app falls back to Windows OCR, which can misread accents.

**Source and third-party licenses?** See https://github.com/huybq002/Hezb-clips. FFmpeg (GPL) and OCR data are only downloaded during setup and are not part of the app files.
