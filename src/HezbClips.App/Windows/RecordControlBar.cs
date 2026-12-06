using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using HezbClips.Core.Audio;
using HezbClips.Core.Settings;
using HezbClips.Core.Localization;

namespace HezbClips.App.Windows;

/// <summary>Everything the user picked on the record bar.</summary>
public record RecordChoices(AudioSources Audio, ExportQuality Quality, bool Gif, int GifFps, int GifWidth, bool Clicks, bool Keys, bool Webcam, WebcamLayout Cam, int AutoStopMinutes, int IdlePauseSeconds, bool WindowCursor = true);

/// <summary>Bar shown after picking a region: choose audio, quality, GIF options and effects, press Record,
/// then Pause / Stop. Excluded from screen capture (WDA_EXCLUDEFROMCAPTURE) so it never appears in the video.</summary>
public sealed class RecordControlBar : Window
{
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    const uint WDA_EXCLUDEFROMCAPTURE = 0x11;
    const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;

    static readonly int[] GifFpsValues = { 10, 15, 20, 30 };
    static readonly int[] GifWidthValues = { 480, 720, 960, 0 };
    /// <summary>"Tự dừng sau" minutes and "Tạm dừng khi không thao tác" seconds (0 = off); shared with Settings > Video.</summary>
    public static readonly int[] AutoStopValues = { 0, 1, 5, 10, 30, 60 };
    public static readonly int[] IdlePauseValues = { 0, 5, 10, 30 };
    public static string[] AutoStopNames => new[] { Loc.T("Tắt"), Loc.T("1 phút"), Loc.T("5 phút"), Loc.T("10 phút"), Loc.T("30 phút"), Loc.T("60 phút") };
    public static string[] IdlePauseNames => new[] { Loc.T("Tắt"), Loc.T("5 giây"), Loc.T("10 giây"), Loc.T("30 giây") };

    readonly ToggleButton _sys = new() { Content = Ui.Content(Loc.T("\uE767 Âm thanh máy")), Margin = new Thickness(0, 0, 6, 0) };
    readonly ToggleButton _mic = new() { Content = Ui.Content("\uE720 Mic"), Margin = new Thickness(0, 0, 6, 0) };
    readonly ToggleButton _gif = new() { Content = "GIF ≤60s", Margin = new Thickness(0, 0, 10, 0), ToolTip = Loc.T("Quay thành ảnh GIF, tối đa 60 giây, không có âm thanh") };
    readonly ComboBox _quality = new() { Margin = new Thickness(0, 0, 10, 0), Width = 76 };
    readonly ComboBox _gifFps = new() { Margin = new Thickness(0, 0, 6, 0), Width = 74, Visibility = Visibility.Collapsed, ToolTip = Loc.T("Số khung hình/giây của GIF") };
    readonly ComboBox _gifWidth = new() { Margin = new Thickness(0, 0, 10, 0), Width = 92, Visibility = Visibility.Collapsed, ToolTip = Loc.T("Chiều rộng tối đa của GIF") };
    readonly ToggleButton _clicks = new() { Content = "Click", Margin = new Thickness(0, 0, 6, 0), ToolTip = Loc.T("Hiện vòng tròn khi bấm chuột trong video") };
    readonly ToggleButton _keys = new() { Content = Ui.Content(Loc.T("\uE765 Phím")), Margin = new Thickness(0, 0, 6, 0), ToolTip = Loc.T("Hiện phím bấm trong video") };
    readonly ToggleButton _cam = new() { Content = Ui.Content("\uE8B8 Webcam"), ToolTip = Loc.T("Hiện webcam ở góc vùng quay") };
    static string[] ShapeNames => new[] { Loc.T("Tròn"), Loc.T("Bo góc"), Loc.T("Chữ nhật 16:9") };
    static string[] CornerNames => new[] { Loc.T("Dưới phải"), Loc.T("Dưới trái"), Loc.T("Trên phải"), Loc.T("Trên trái") };
    static string[] SizeNames => new[] { Loc.T("Nhỏ"), Loc.T("Vừa"), Loc.T("Lớn") };
    readonly ComboBox _camShape = new() { Margin = new Thickness(6, 0, 0, 0), Width = 118, Visibility = Visibility.Collapsed, ToolTip = Loc.T("Hình dạng webcam") };
    readonly ComboBox _camCorner = new() { Margin = new Thickness(6, 0, 0, 0), Width = 96, Visibility = Visibility.Collapsed, ToolTip = Loc.T("Vị trí webcam (vẫn kéo thả được khi đang quay)") };
    readonly ComboBox _camSize = new() { Margin = new Thickness(6, 0, 0, 0), Width = 74, Visibility = Visibility.Collapsed, ToolTip = Loc.T("Kích thước webcam") };
    // compact: the combos sit on the second row (before Quay), so the options row does not grow wider
    readonly ComboBox _autoStop = new() { Margin = new Thickness(0, 0, 6, 0), Width = 140, ToolTip = Loc.T("Tự dừng sau") };
    readonly ComboBox _idlePause = new() { Margin = new Thickness(0, 0, 10, 0), Width = 140, ToolTip = Loc.T("Tạm dừng khi không thao tác") };
    readonly System.Windows.Shapes.Ellipse _dot = new() { Width = 9, Height = 9, Fill = Ui.Brush("Disabled"), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _timer = new() { Text = "00:00", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 12, 0), FontFamily = new FontFamily("Consolas"), FontSize = 15, Foreground = Ui.Brush("Text") };
    readonly Button _go = new() { Content = Ui.Content(Loc.T("\uE7C8 Quay")), Padding = new Thickness(16, 6, 16, 6), Style = Ui.Style("DangerButton") };
    readonly Button _pause = new() { Content = Ui.Content(Loc.T("\uE769 Tạm dừng")), Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Collapsed };
    readonly Button _cancel = new() { Content = Loc.T("Hủy"), Margin = new Thickness(6, 0, 0, 0) };
    readonly CheckBox _cursor = new() { Content = Loc.T("Hiện con trỏ chuột"), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = Ui.Brush("Text") };
    readonly bool _windowMode;
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly Stopwatch _sw = new();
    readonly System.Drawing.Rectangle _region;
    bool _recording, _paused, _starting, _autoPaused;

    public event Action<RecordChoices>? RecordClicked;
    public event Action? StopClicked;
    public event Action<bool>? PauseToggled;
    public event Action? Cancelled;

    /// <param name="windowTitle">Set when a whole window is recorded: shows its title and replaces the click/keys/webcam effects (which are
    /// separate windows on the desktop, not part of the captured window) with a note and the cursor option.</param>
    public RecordControlBar(System.Drawing.Rectangle regionPhysical, AppSettings s, string? windowTitle = null)
    {
        _region = regionPhysical; _windowMode = windowTitle is not null;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; Topmost = true; ShowInTaskbar = false;
        SizeToContent = SizeToContent.WidthAndHeight; ShowActivated = false;
        AllowsTransparency = true; Background = Brushes.Transparent;
        // names for screen readers and UI automation (the visible content is icon + text)
        AutomationProperties.SetName(_sys, Loc.T("Âm thanh máy")); AutomationProperties.SetName(_mic, "Mic"); AutomationProperties.SetName(_gif, "GIF");
        AutomationProperties.SetName(_clicks, Loc.T("Hiện click")); AutomationProperties.SetName(_keys, Loc.T("Hiện phím")); AutomationProperties.SetName(_cam, "Webcam");
        AutomationProperties.SetName(_go, Loc.T("Quay")); AutomationProperties.SetName(_pause, Loc.T("Tạm dừng")); AutomationProperties.SetName(_cancel, Loc.T("Hủy"));
        _sys.IsChecked = s.CaptureSystemAudio; _mic.IsChecked = s.CaptureMicrophone;
        _clicks.IsChecked = s.ShowClicks; _keys.IsChecked = s.ShowKeys; _cam.IsChecked = s.Webcam;
        foreach (var n in ShapeNames) _camShape.Items.Add(n);
        foreach (var n in CornerNames) _camCorner.Items.Add(n);
        foreach (var n in SizeNames) _camSize.Items.Add(n);
        _camShape.SelectedIndex = (int)s.WebcamShape; _camCorner.SelectedIndex = (int)s.WebcamCorner; _camSize.SelectedIndex = (int)s.WebcamSize;
        AutomationProperties.SetName(_camShape, Loc.T("Hình dạng webcam")); AutomationProperties.SetName(_camCorner, Loc.T("Vị trí webcam")); AutomationProperties.SetName(_camSize, Loc.T("Kích thước webcam"));
        _quality.Items.Add("1080p"); _quality.Items.Add("2K"); _quality.Items.Add("4K");
        _quality.SelectedIndex = s.VideoQuality switch { ExportQuality.P1440 => 1, ExportQuality.P2160 => 2, _ => 0 };
        foreach (var f in GifFpsValues) _gifFps.Items.Add($"{f} fps");
        _gifFps.SelectedIndex = Math.Max(0, Array.IndexOf(GifFpsValues, s.GifFps));
        foreach (var w in GifWidthValues) _gifWidth.Items.Add(w == 0 ? Loc.T("Gốc") : $"{w}px");
        _gifWidth.SelectedIndex = Math.Max(0, Array.IndexOf(GifWidthValues, s.GifWidth));

        foreach (var n in AutoStopNames) _autoStop.Items.Add(Loc.T("Dừng sau: {0}", n));
        foreach (var n in IdlePauseNames) _idlePause.Items.Add(Loc.T("Nghỉ sau: {0}", n));
        _autoStop.SelectedIndex = Math.Max(0, Array.IndexOf(AutoStopValues, s.AutoStopMinutes));
        _idlePause.SelectedIndex = Math.Max(0, Array.IndexOf(IdlePauseValues, s.IdlePauseSeconds));
        AutomationProperties.SetName(_autoStop, Loc.T("Tự dừng sau")); AutomationProperties.SetName(_idlePause, Loc.T("Tạm dừng khi không thao tác"));

        var options = new StackPanel { Orientation = Orientation.Horizontal };
        // window recording: no click / keys / webcam (they are overlays on the desktop, not in the captured window); a cursor option instead
        var optionControls = _windowMode ? new UIElement[] { _sys, _mic, _gif, _quality, _gifFps, _gifWidth, _cursor }
            : new UIElement[] { _sys, _mic, _gif, _quality, _gifFps, _gifWidth, _clicks, _keys, _cam, _camShape, _camCorner, _camSize };
        foreach (var c in optionControls) options.Children.Add(c);
        _cursor.IsChecked = s.WindowShowCursor;
        AutomationProperties.SetName(_cursor, Loc.T("Hiện con trỏ chuột"));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var c in new UIElement[] { _autoStop, _idlePause, _dot, _timer, _go, _pause, _cancel }) actions.Children.Add(c);
        var col = new StackPanel();
        if (_windowMode)
        {
            var title = new TextBlock { Text = Loc.T("Cửa sổ: {0}", windowTitle!), Foreground = Ui.Brush("Text"), FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8), ToolTip = windowTitle };
            AutomationProperties.SetName(title, "WindowTitle");
            col.Children.Add(title);
        }
        col.Children.Add(options);
        if (_windowMode)
            col.Children.Add(new TextBlock
            {
                Text = Loc.T("Hiệu ứng chuột/phím/webcam chưa hỗ trợ khi quay cửa sổ.") + "\n" + Loc.T("Cửa sổ có bảo vệ bản quyền hoặc vẽ bằng GPU riêng có thể ra hình đen."),
                Foreground = Ui.Brush("TextDim"), FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0),
            });
        col.Children.Add(actions);
        Content = Ui.Card(col, 10);

        _gif.Click += (_, _) =>
        {
            var g = _gif.IsChecked == true;
            ApplyGifState(g);
        };
        _cam.Click += (_, _) => ApplyCamState();
        ApplyCamState();
        _go.Click += (_, _) => OnGo();
        _pause.Click += (_, _) => { SetPaused(!_paused); PauseToggled?.Invoke(_paused); };
        _cancel.Click += (_, _) => Cancelled?.Invoke();
        _tick.Tick += (_, _) =>
        {
            var t = _sw.Elapsed.ToString(@"mm\:ss");
            _timer.Text = _gif.IsChecked == true ? t + " / 01:00" : t + (_autoPaused ? " · " + Loc.T("Tự động tạm dừng") : "");
        };
        SourceInitialized += (_, _) => SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, WDA_EXCLUDEFROMCAPTURE);
        Loaded += (_, _) => PlaceNearRegion();
    }

    void ApplyCamState()
    {
        var v = _cam.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        _camShape.Visibility = _camCorner.Visibility = _camSize.Visibility = v;
        Dispatcher.BeginInvoke(PlaceNearRegion, DispatcherPriority.Loaded);
    }

    void ApplyGifState(bool g)
    {
        _sys.IsEnabled = _mic.IsEnabled = _quality.IsEnabled = !g;
        // GIF already stops at 60 s and has no audio to cut: the two timers do not apply
        _autoStop.Visibility = _idlePause.Visibility = g ? Visibility.Collapsed : (_recording ? Visibility.Collapsed : Visibility.Visible);
        _gifFps.Visibility = _gifWidth.Visibility = g ? Visibility.Visible : Visibility.Collapsed;
        _quality.Visibility = g ? Visibility.Collapsed : Visibility.Visible;
        _timer.Text = g ? "00:00 / 01:00" : "00:00";
        Dispatcher.BeginInvoke(PlaceNearRegion, DispatcherPriority.Loaded);
    }

    /// <summary>Open with GIF mode already on (GIF hotkey).</summary>
    public void PresetGif() { _gif.IsChecked = true; ApplyGifState(true); }

    public void SetPaused(bool paused)
    {
        if (!_recording || _paused == paused) return;
        _paused = paused;
        if (paused) _sw.Stop(); else _sw.Start();
        _pause.Content = Ui.Content(paused ? Loc.T("\uE768 Tiếp tục") : Loc.T("\uE769 Tạm dừng"));
        AutomationProperties.SetName(_pause, paused ? Loc.T("Tiếp tục") : Loc.T("Tạm dừng"));
        _dot.Fill = Ui.Brush(paused ? "Disabled" : "Danger");
    }

    /// <summary>The pause was started (true) or ended (false) by the idle watchdog, not the user.</summary>
    public void SetAutoPaused(bool auto) { _autoPaused = auto; }

    void OnGo()
    {
        if (_recording) { StopClicked?.Invoke(); return; }
        if (_starting) return;
        var q = _quality.SelectedIndex switch { 1 => ExportQuality.P1440, 2 => ExportQuality.P2160, _ => ExportQuality.P1080 };
        var a = (_sys.IsChecked == true ? AudioSources.System : 0) | (_mic.IsChecked == true ? AudioSources.Microphone : 0);
        var isGif = _gif.IsChecked == true;
        var choices = new RecordChoices(a, q, isGif, GifFpsValues[Math.Max(0, _gifFps.SelectedIndex)], GifWidthValues[Math.Max(0, _gifWidth.SelectedIndex)],
            !_windowMode && _clicks.IsChecked == true, !_windowMode && _keys.IsChecked == true, !_windowMode && _cam.IsChecked == true,
            new WebcamLayout((WebcamShape)Math.Max(0, _camShape.SelectedIndex), (WebcamCorner)Math.Max(0, _camCorner.SelectedIndex), (WebcamSize)Math.Max(0, _camSize.SelectedIndex)),
            AutoStopValues[Math.Max(0, _autoStop.SelectedIndex)], IdlePauseValues[Math.Max(0, _idlePause.SelectedIndex)], _cursor.IsChecked == true);
        // the countdown (if any) runs before the recording: options are locked, "Hủy" still works until MarkStarted
        _starting = true;
        foreach (var c in new Control[] { _sys, _mic, _quality, _gif, _gifFps, _gifWidth, _clicks, _keys, _cam, _camShape, _camCorner, _camSize, _autoStop, _idlePause, _go, _cursor }) c.IsEnabled = false;
        _timer.Text = Loc.T("Chuẩn bị…");
        RecordClicked?.Invoke(choices);
    }

    /// <summary>The recording has really started (after the countdown): run the timer and show Stop / Pause.</summary>
    public void MarkStarted()
    {
        if (_recording) return;
        _starting = false; _recording = true; _sw.Restart(); _tick.Start();
        _timer.Text = _gif.IsChecked == true ? "00:00 / 01:00" : "00:00";
        _cancel.IsEnabled = false; _go.IsEnabled = true; _autoStop.Visibility = _idlePause.Visibility = Visibility.Collapsed;
        _go.Content = Ui.Content(Loc.T("\uE71A Dừng")); AutomationProperties.SetName(_go, Loc.T("Dừng")); _dot.Fill = Ui.Brush("Danger"); _pause.Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(PlaceNearRegion, DispatcherPriority.Loaded);
    }

    void PlaceNearRegion()
    {
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int w = (int)(ActualWidth * scale), h = (int)(ActualHeight * scale);
        var screen = System.Windows.Forms.Screen.FromRectangle(_region).Bounds;
        int x = Math.Clamp(_region.X + _region.Width / 2 - w / 2, screen.Left, Math.Max(screen.Left, screen.Right - w));
        int below = _region.Bottom + 12;
        int y = below + h <= screen.Bottom ? below : Math.Max(screen.Top, _region.Top - h - 12);
        SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    protected override void OnClosed(EventArgs e) { _tick.Stop(); base.OnClosed(e); }
}
