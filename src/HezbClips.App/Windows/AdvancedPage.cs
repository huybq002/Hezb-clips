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
    UpdateFlow Update,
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

        // ---- updates: version text, and one button only while a newer version exists ----
        var flow = host.Update;
        p.Children.Add(T(Loc.T("Cập nhật"), 15, bold: true, top: 22));
        var version = T(Loc.T("Phiên bản {0}", flow.Current.ToString(3)), 13, top: 8);
        var auto = new CheckBox { Content = Loc.T("Tự kiểm tra cập nhật"), IsChecked = s.AutoCheckUpdates, Margin = new Thickness(0, 8, 0, 0) };
        // nothing here touches the settings until "Lưu thay đổi"
        onApply(() => s.AutoCheckUpdates = auto.IsChecked == true);
        var update = new Button { Content = Loc.T("Cập nhật ngay"), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 7, 14, 7), Style = Ui.Style("PrimaryButton"), Visibility = Visibility.Collapsed };
        var dlBar = new ProgressBar { Height = 6, Maximum = 1, MinWidth = 200, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        var cancel = new Button { Content = Loc.T("Hủy"), Padding = new Thickness(10, 3, 10, 3) };
        var downloading = new DockPanel { Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        DockPanel.SetDock(cancel, Dock.Right); downloading.Children.Add(cancel); downloading.Children.Add(dlBar);
        var status = T("", 12, dim: true, top: 6);
        p.Children.Add(version); p.Children.Add(auto); p.Children.Add(update); p.Children.Add(downloading); p.Children.Add(status);
        void Refresh()
        {
            update.Visibility = flow.Pending is not null && !flow.Busy ? Visibility.Visible : Visibility.Collapsed;
            update.IsEnabled = !flow.Recording;
            downloading.Visibility = flow.Busy ? Visibility.Visible : Visibility.Collapsed; dlBar.Value = flow.Progress;
            status.Text = flow.Recording && flow.Pending is not null ? Loc.T("Đang quay, hãy cập nhật sau khi dừng quay.") : flow.Status;
            status.Visibility = status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }
        update.Click += async (_, _) => { if (flow.Pending is { } info) await flow.InstallAsync(info); };
        cancel.Click += (_, _) => flow.Cancel();
        p.Loaded += (_, _) => { flow.Changed += Refresh; Refresh(); };
        p.Unloaded += (_, _) => flow.Changed -= Refresh;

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
        return p;
    }
}
