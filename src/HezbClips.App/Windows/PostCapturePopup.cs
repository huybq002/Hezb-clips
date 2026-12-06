using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HezbClips.Core.Localization;

namespace HezbClips.App.Windows;

/// <summary>Bottom-right popup after a capture: copy, open folder, delete, and (video) trim head/tail.
/// Closes itself after 8 seconds unless the mouse is over it.</summary>
public sealed class PostCapturePopup : Window
{
    readonly DispatcherTimer _auto = new() { Interval = TimeSpan.FromSeconds(8) };
    readonly TextBlock _title = new() { Foreground = Ui.Brush("Text"), FontWeight = FontWeights.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320 };
    readonly TextBlock _note = new() { Foreground = Ui.Brush("TextDim"), FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 320, Margin = new Thickness(0, 2, 0, 0) };
    readonly StackPanel _trimPanel = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
    readonly TextBox _from = new() { Width = 64, Text = "00:00" };
    readonly TextBox _to = new() { Width = 64, Text = "00:10", Margin = new Thickness(6, 0, 6, 0) };
    string _path;
    readonly bool _video;

    /// <param name="trim">Called with (path, from, to); returns the trimmed file path.</param>
    public PostCapturePopup(string path, bool isVideo, string? note, Func<string, TimeSpan, TimeSpan, System.Threading.Tasks.Task<string?>> trim, Action<string>? edit = null, Func<string, bool>? addToPdf = null)
    {
        _path = path; _video = isVideo;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Topmost = true; ShowInTaskbar = false;
        SizeToContent = SizeToContent.WidthAndHeight; ShowActivated = false;
        AllowsTransparency = true; Background = Brushes.Transparent;
        _title.Text = Path.GetFileName(path);
        _note.Text = note ?? ""; _note.Visibility = string.IsNullOrEmpty(note) ? Visibility.Collapsed : Visibility.Visible;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        Button B(string t, Action a) { var b = new Button { Content = Ui.Content(t), Margin = new Thickness(0, 0, 6, 0), Padding = new Thickness(10, 5, 10, 5) }; b.Click += (_, _) => a(); buttons.Children.Add(b); return b; }
        var copyBtn = B("\uE8C8 Copy", () => { });
        copyBtn.Style = Ui.Style("PrimaryButton");
        copyBtn.Click += (_, _) => { if (Copy()) FlashCopied(copyBtn); };
        B(Loc.T("\uE838 Mở thư mục"), () => Process.Start("explorer.exe", $"/select,\"{_path}\""));
        B(Loc.T("\uE74D Xóa"), () =>
        {
            try { Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(_path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); Close(); }
            catch (Exception ex) { ShowNote(Loc.T("Không xóa được: ") + ex.Message); }
        });
        if (!isVideo && edit is not null && Path.GetExtension(path).ToLowerInvariant() != ".gif") B(Loc.T("\uE70F Sửa"), () => { edit(_path); Close(); });
        // add this image to the running "PDF cart" (tray: Tài liệu PDF); webp/png/jpg only, not GIF
        if (!isVideo && addToPdf is not null && Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp")
        {
            Button? pdfBtn = null;
            pdfBtn = B(Loc.T("\uE8A5 Thêm vào PDF"), () =>
            {
                if (!addToPdf(_path)) return;
                pdfBtn!.Content = Ui.Content(Loc.T("\uE73E Đã thêm")); pdfBtn.IsEnabled = false;
            });
        }
        if (isVideo) B(Loc.T("\uE7A8 Cắt"), () => _trimPanel.Visibility = Visibility.Visible);

        var apply = new Button { Content = Loc.T("Cắt ngay"), Padding = new Thickness(10, 5, 10, 5), Style = Ui.Style("PrimaryButton") };
        apply.Click += async (_, _) =>
        {
            if (!TryParseTime(_from.Text, out var a) || !TryParseTime(_to.Text, out var b)) { ShowNote(Loc.T("Nhập thời gian dạng giây, phút:giây (vd 1:30) hoặc giờ:phút:giây.")); return; }
            if (b <= a) { ShowNote(Loc.T("Thời điểm kết thúc phải sau thời điểm bắt đầu.")); return; }
            {
                apply.IsEnabled = false; apply.Content = Loc.T("Đang cắt…");
                var res = await trim(_path, a, b);
                apply.IsEnabled = true; apply.Content = Loc.T("Cắt ngay");
                if (res is not null) { _path = res; _title.Text = Path.GetFileName(res); _trimPanel.Visibility = Visibility.Collapsed; }
            }
        };
        _trimPanel.Children.Add(new TextBlock { Text = Loc.T("từ"), Foreground = Ui.Brush("TextDim"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        _trimPanel.Children.Add(_from);
        _trimPanel.Children.Add(new TextBlock { Text = Loc.T("đến"), Foreground = Ui.Brush("TextDim"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) });
        _trimPanel.Children.Add(_to); _trimPanel.Children.Add(apply);

        var col = new StackPanel();
        var thumb = Thumbnail(path, isVideo);
        if (thumb is not null) col.Children.Add(thumb);
        col.Children.Add(_title); col.Children.Add(_note); col.Children.Add(buttons); col.Children.Add(_trimPanel);
        Content = Ui.Card(col, 12);

        _auto.Tick += (_, _) => { if (!IsMouseOver && _trimPanel.Visibility != Visibility.Visible) Close(); };
        MouseEnter += (_, _) => _auto.Stop();
        MouseLeave += (_, _) => { _auto.Stop(); _auto.Start(); };
        Loaded += (_, _) =>
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - ActualWidth; Top = wa.Bottom - ActualHeight;
            _auto.Start();
        };
        Closed += (_, _) => _auto.Stop();
    }

    void ShowNote(string text) { _note.Text = text; _note.Visibility = Visibility.Visible; }

    /// <summary>"90" = 90 seconds, "1:30" = 1 min 30 s, "0:01:30" = 1 min 30 s.</summary>
    internal static bool TryParseTime(string text, out TimeSpan t)
    {
        t = default;
        var parts = (text ?? "").Trim().Split(':');
        if (parts.Length is < 1 or > 3) return false;
        var nums = new double[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            if (!double.TryParse(parts[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out nums[i]) || nums[i] < 0) return false;
        t = parts.Length switch { 1 => TimeSpan.FromSeconds(nums[0]), 2 => TimeSpan.FromSeconds(nums[0] * 60 + nums[1]), _ => TimeSpan.FromSeconds(nums[0] * 3600 + nums[1] * 60 + nums[2]) };
        return true;
    }

    static UIElement? Thumbnail(string path, bool isVideo)
    {
        if (isVideo) return null;
        if (Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase))
        {
            var g = Ui.AnimatedGif(path, 180, 360, 150); g.Width = 320; g.Stretch = Stretch.Uniform;
            return new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Margin = new Thickness(0, 0, 0, 8), Child = g };
        }
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit(); bmp.UriSource = new Uri(path); bmp.DecodePixelWidth = 320; bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.EndInit();
            bmp.Freeze();
            return new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Margin = new Thickness(0, 0, 0, 8), Child = new Image { Source = bmp, Width = 320, Stretch = Stretch.Uniform } };
        }
        catch (Exception) { return null; } // e.g. WebP is not decodable by WPF: show no thumbnail
    }

    static void FlashCopied(Button b)
    {
        var accent = ((SolidColorBrush)Ui.Brush("Accent")).Color;
        var brush = new SolidColorBrush(Color.FromRgb(46, 160, 67));
        b.Background = brush; b.Content = Ui.Content(Loc.T("\uE73E Đã copy"));
        b.RenderTransformOrigin = new Point(0.5, 0.5);
        var st = new ScaleTransform(1, 1); b.RenderTransform = st;
        var pulse = new System.Windows.Media.Animation.DoubleAnimation(1, 1.12, TimeSpan.FromMilliseconds(120)) { AutoReverse = true };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, pulse); st.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
        t.Tick += (_, _) =>
        {
            t.Stop(); b.Content = Ui.Content("\uE8C8 Copy");
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new System.Windows.Media.Animation.ColorAnimation(accent, TimeSpan.FromMilliseconds(250)));
        };
        t.Start();
    }

    bool Copy()
    {
        try
        {
            if (!_video && Path.GetExtension(_path).ToLowerInvariant() is ".png" or ".jpg")
            {
                var bmp = new BitmapImage();
                bmp.BeginInit(); bmp.UriSource = new Uri(_path); bmp.CacheOption = BitmapCacheOption.OnLoad; bmp.EndInit();
                Clipboard.SetImage(bmp);
            }
            else
            {
                var list = new System.Collections.Specialized.StringCollection { _path };
                Clipboard.SetFileDropList(list);
            }
            return true;
        }
        catch (Exception) { return false; /* clipboard busy */ }
    }
}
