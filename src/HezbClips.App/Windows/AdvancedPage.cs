using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using HezbClips.Core.Settings;
using HezbClips.Core.Tools;
using HezbClips.Core.Localization;

namespace HezbClips.App.Windows;

/// <summary>What the "Nâng cao" settings page can ask the app to do.</summary>
public sealed record AdvancedHost(
    Func<string?> EsrganPath,
    Func<IProgress<double>, Task> InstallEsrgan,
    Func<string, Task<UpdateInfo?>> CheckUpdate,
    Func<UpdateInfo, IProgress<double>, Task<string>> DownloadUpdate,
    string CurrentVersion,
    Func<string> BridgeStatus,
    string ExtensionDir);

/// <summary>Settings page: AI upscaler download and app updates.</summary>
public static class AdvancedPage
{
    /// <param name="onApply">Registers what to copy into the settings when the user presses "Lưu thay đổi".</param>
    public static UIElement Build(AppSettings s, Action<Action> onApply, AdvancedHost host)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        TextBlock T(string text, double size, bool bold = false, bool dim = false, double top = 0) => new()
        {
            Text = text, FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap,
            Foreground = Ui.Brush(dim ? "TextDim" : "Text"), Margin = new Thickness(0, top, 0, 0),
        };
        p.Children.Add(T(Loc.T("Nâng cao"), 20, bold: true));
        p.Children.Add(T(Loc.T("Công cụ tùy chọn và cập nhật ứng dụng."), 12, dim: true, top: 2));

        // ---- AI upscaler ----
        p.Children.Add(T(Loc.T("Upscale bằng AI (Real-ESRGAN)"), 15, bold: true, top: 22));
        var esrgan = T("", 13, top: 8);
        void RefreshEsrgan()
        {
            var path = host.EsrganPath();
            esrgan.Text = path is null ? Loc.T("Chưa cài. Ứng dụng đang dùng Lanczos (nhanh, không cần cài thêm).") : Loc.T("✓ Đã cài: ") + path;
        }
        RefreshEsrgan();
        p.Children.Add(esrgan);
        p.Children.Add(T(Loc.T("Tải về khoảng 40 MB từ github.com/xinntao/Real-ESRGAN rồi giải nén vào thư mục dữ liệu của ứng dụng. Cần card đồ họa hỗ trợ Vulkan, nếu không app tự dùng Lanczos."), 12, dim: true, top: 6));
        var install = new Button { Content = Loc.T("⬇ Tải và cài đặt Real-ESRGAN"), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 7, 14, 7) };
        var bar = new ProgressBar { Height = 6, Maximum = 1, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        install.Click += async (_, _) =>
        {
            install.IsEnabled = false; bar.Visibility = Visibility.Visible; bar.Value = 0; esrgan.Text = Loc.T("Đang tải…");
            try
            {
                await host.InstallEsrgan(new Progress<double>(v => bar.Value = v));
                RefreshEsrgan();
            }
            catch (Exception ex) { esrgan.Text = Loc.T("Không cài được: ") + ex.Message; }
            finally { install.IsEnabled = true; bar.Visibility = Visibility.Collapsed; }
        };
        p.Children.Add(install); p.Children.Add(bar);

        // ---- browser extension: full page without scrolling ----
        p.Children.Add(T(Loc.T("Chụp cả trang qua trình duyệt"), 15, bold: true, top: 28));
        p.Children.Add(T(Loc.T("Tiện ích cho Chrome/Edge chụp toàn bộ trang web một lần, không cần cuộn, rồi gửi ảnh về đây."), 12, dim: true, top: 6));
        var bridgeOn = new CheckBox { Content = Loc.T("Bật cầu nối (chỉ nhận từ máy này, cần token)"), IsChecked = s.BrowserBridgeEnabled, Margin = new Thickness(0, 10, 0, 0) };
        p.Children.Add(bridgeOn);
        onApply(() => s.BrowserBridgeEnabled = bridgeOn.IsChecked == true);
        var bridgeStatus = T(host.BridgeStatus(), 12, dim: true, top: 6);
        p.Children.Add(bridgeStatus);
        p.Children.Add(T("Token", 12, dim: true, top: 12));
        var tokenRow = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var copy = new Button { Content = Ui.Content("\uE8C8 Copy"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 6, 12, 6) };
        DockPanel.SetDock(copy, Dock.Right);
        var tokenBox = new TextBox { Text = s.BrowserToken, IsReadOnly = true, FontFamily = new System.Windows.Media.FontFamily("Consolas") };
        copy.Click += (_, _) => { try { Clipboard.SetText(s.BrowserToken); copy.Content = Ui.Content(Loc.T("\uE73E Đã copy")); } catch (Exception) { } };
        tokenRow.Children.Add(copy); tokenRow.Children.Add(tokenBox);
        p.Children.Add(tokenRow);
        var openExt = new Button { Content = Ui.Content(Loc.T("\uE838 Mở thư mục tiện ích")), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 7, 14, 7) };
        openExt.Click += (_, _) =>
        {
            try
            {
                if (Directory.Exists(host.ExtensionDir)) Process.Start("explorer.exe", $"\"{host.ExtensionDir}\"");
                else bridgeStatus.Text = Loc.T("Không thấy thư mục tiện ích: ") + host.ExtensionDir;
            }
            catch (Exception ex) { bridgeStatus.Text = ex.Message; }
        };
        p.Children.Add(openExt);
        p.Children.Add(T(Loc.T("Cài đặt (làm một lần):\n1. Mở chrome://extensions (hoặc edge://extensions), bật Chế độ nhà phát triển.\n2. Bấm \"Tải tiện ích đã giải nén\" rồi chọn thư mục vừa mở.\n3. Mở Tùy chọn của tiện ích, dán token ở trên, bấm Lưu.\n4. Vào trang cần chụp, bấm biểu tượng tiện ích hoặc Alt+Shift+H. Trình duyệt sẽ hiện thanh \"đang gỡ lỗi\" trong lúc chụp, đó là bình thường."), 12, dim: true, top: 10));

        // ---- updates ----
        p.Children.Add(T(Loc.T("Cập nhật"), 15, bold: true, top: 28));
        p.Children.Add(T(Loc.T("Phiên bản hiện tại: {0}", host.CurrentVersion), 13, top: 8));
        p.Children.Add(T(Loc.T("Địa chỉ feed cập nhật (https)"), 12, dim: true, top: 12));
        var feed = new TextBox { Text = s.UpdateFeedUrl, Margin = new Thickness(0, 4, 0, 0) };
        p.Children.Add(feed);
        p.Children.Add(T(Loc.T("Feed là một file JSON dạng {\"version\":\"1.2.0\",\"url\":\"https://…/HezbClips.zip\",\"notes\":\"…\",\"sha256\":\"tùy chọn\"}. Nhớ bấm \"Lưu thay đổi\" để giữ địa chỉ."), 12, dim: true, top: 6));

        var auto = new CheckBox { Content = Loc.T("Tự kiểm tra khi mở ứng dụng"), IsChecked = s.AutoCheckUpdates, Margin = new Thickness(0, 10, 0, 0) };
        p.Children.Add(auto);
        // nothing here touches the settings until "Lưu thay đổi"
        onApply(() => { s.UpdateFeedUrl = feed.Text.Trim(); s.AutoCheckUpdates = auto.IsChecked == true; });
        var status = T("", 13, top: 10);
        var check = new Button { Content = Loc.T("Kiểm tra cập nhật"), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 7, 14, 7) };
        var download = new Button { Content = Loc.T("Tải bản mới"), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 7, 14, 7), Style = Ui.Style("PrimaryButton"), Visibility = Visibility.Collapsed };
        var dlBar = new ProgressBar { Height = 6, Maximum = 1, Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        UpdateInfo? found = null;
        check.Click += async (_, _) =>
        {
            check.IsEnabled = false; download.Visibility = Visibility.Collapsed; status.Text = Loc.T("Đang kiểm tra…");
            try
            {
                found = await host.CheckUpdate(feed.Text.Trim());
                if (found is null) status.Text = Loc.T("✓ Bạn đang dùng bản mới nhất.");
                else { status.Text = Loc.T("Có bản mới {0}. {1}", found.Version, found.Notes); download.Content = Loc.T("Tải bản {0}", found.Version); download.Visibility = Visibility.Visible; }
            }
            catch (Exception ex) { status.Text = Loc.T("Không kiểm tra được: ") + ex.Message; }
            finally { check.IsEnabled = true; }
        };
        download.Click += async (_, _) =>
        {
            if (found is null) return;
            download.IsEnabled = false; dlBar.Visibility = Visibility.Visible; dlBar.Value = 0;
            try
            {
                var file = await host.DownloadUpdate(found, new Progress<double>(v => dlBar.Value = v));
                status.Text = Loc.T("✓ Đã tải xong: ") + file;
                var runnable = Path.GetExtension(file).ToLowerInvariant() is ".exe" or ".msi";
                if (runnable && string.IsNullOrWhiteSpace(found.Sha256))
                {
                    // without a checksum we cannot tell the file is the one the feed meant: never run it automatically
                    status.Text = Loc.T("Đã tải: ") + file + Loc.T(". Feed không có mã SHA-256 nên ứng dụng không tự chạy file này; hãy kiểm tra trước khi mở.");
                    Process.Start("explorer.exe", $"/select,\"{file}\"");
                }
                else if (runnable)
                {
                    if (MessageBox.Show(Window.GetWindow(p), Loc.T("Chạy trình cài đặt vừa tải ngay bây giờ?\nỨng dụng sẽ đóng để cập nhật."), "Hezb Clips", MessageBoxButton.OKCancel) == MessageBoxResult.OK)
                    { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true }); Application.Current.Shutdown(); }
                }
                else Process.Start("explorer.exe", $"/select,\"{file}\"");
            }
            catch (Exception ex) { status.Text = Loc.T("Không tải được: ") + ex.Message; }
            finally { download.IsEnabled = true; dlBar.Visibility = Visibility.Collapsed; }
        };
        p.Children.Add(check); p.Children.Add(status); p.Children.Add(download); p.Children.Add(dlBar);
        return p;
    }
}
