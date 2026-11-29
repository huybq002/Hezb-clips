using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace HezbClips.App.Windows;

/// <summary>Bottom-right popup after a capture: copy, open folder, delete, edit (picture editor / video editor).
/// Closes itself after 8 seconds unless the mouse is over it.</summary>
public sealed class PostCapturePopup : Window
{
    readonly DispatcherTimer _auto = new() { Interval = TimeSpan.FromSeconds(8) };
    readonly TextBlock _title = new() { Foreground = Ui.Brush("Text"), FontWeight = FontWeights.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320 };
    readonly TextBlock _note = new() { Foreground = Ui.Brush("TextDim"), FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 320, Margin = new Thickness(0, 2, 0, 0) };
    string _path;
    readonly bool _video;

    public PostCapturePopup(string path, bool isVideo, string? note, Action<string>? edit = null, Action<string>? editVideo = null)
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
        B("\uE838 Mở thư mục", () => Process.Start("explorer.exe", $"/select,\"{_path}\""));
        B("\uE74D Xóa", () =>
        {
            try { Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(_path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin); Close(); }
            catch (Exception ex) { ShowNote("Không xóa được: " + ex.Message); }
        });
        if (!isVideo && edit is not null && Path.GetExtension(path).ToLowerInvariant() != ".gif") B("\uE70F Sửa", () => { edit(_path); Close(); });
        if (isVideo && editVideo is not null) B(" Sửa video", () => { editVideo(_path); Close(); });
        var col = new StackPanel();
        var thumb = Thumbnail(path, isVideo);
        if (thumb is not null) col.Children.Add(thumb);
        col.Children.Add(_title); col.Children.Add(_note); col.Children.Add(buttons);
        Content = Ui.Card(col, 12);

        _auto.Tick += (_, _) => { if (!IsMouseOver) Close(); };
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
        b.Background = brush; b.Content = Ui.Content("\uE73E Đã copy");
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
