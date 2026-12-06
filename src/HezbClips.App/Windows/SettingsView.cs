using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using HezbClips.Core.Hotkeys;
using HezbClips.Core.Settings;
using HezbClips.Core.Localization;

namespace HezbClips.App.Windows;

/// <summary>Settings shown inside the main window: a section list on the left, the section page on the right.</summary>
public sealed class SettingsView : Grid
{
    readonly AppSettings _s;
    readonly Action<AppSettings> _onSave;
    readonly Action _onRedetect;
    readonly Action<AppTheme> _onTheme;
    readonly ComboBox _theme = new(), _lang = new(), _imgQuality = new(), _imgFormat = new(), _vidQuality = new(), _mode = new(), _fps = new(),
        _delay = new(), _recCountdown = new(), _autoStop = new(), _idlePause = new(), _longWarn = new(), _gifFps = new(), _gifWidth = new(), _retention = new();
    readonly CheckBox _sys = new() { Content = Loc.T("Thu âm thanh hệ thống") }, _mic = new() { Content = Loc.T("Thu microphone") },
        _startup = new() { Content = Loc.T("Khởi động cùng Windows (chạy ẩn ở khay hệ thống)") },
        _editAfter = new() { Content = Loc.T("Tự mở trình chỉnh sửa ngay sau khi chụp ảnh") },
        _autoCopy = new() { Content = Loc.T("Tự copy ảnh vào clipboard sau mỗi lần chụp") },
        _warnLag = new() { Content = Loc.T("Cảnh báo khi máy không theo kịp") },
        _clicks = new() { Content = Loc.T("Hiện vòng tròn khi bấm chuột") }, _keys = new() { Content = Loc.T("Hiện phím bấm") }, _cam = new() { Content = Loc.T("Hiện webcam ở góc vùng quay") };
    readonly TextBox _dir = new();
    readonly Dictionary<string, TextBox> _editorKeys = new();
    readonly Dictionary<string, TextBox> _hotkeys = new();
    readonly TextBlock _error = new() { Foreground = Ui.Brush("Danger"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly ContentControl _page = new();
    readonly List<(string Name, ToggleButton Btn, Func<UIElement> Build)> _sections = new();
    readonly Dictionary<string, UIElement> _built = new();
    Action? _extraApply;
    readonly OcrTranslatePanel _ocrTr;

    // properties (not static fields) so the labels follow the language chosen in Settings
    static Dictionary<string, string> ToolLabels => new()
    {
        ["Select"] = Loc.T("Chọn / di chuyển"), ["Pen"] = Loc.T("Bút"), ["Highlighter"] = Loc.T("Tô sáng"), ["Line"] = Loc.T("Đường thẳng"), ["Arrow"] = Loc.T("Mũi tên"), ["Rect"] = Loc.T("Chữ nhật"),
        ["Ellipse"] = Loc.T("Elip"), ["Text"] = Loc.T("Chữ"), ["Number"] = Loc.T("Số"), ["Mosaic"] = Loc.T("Làm mờ"), ["Crop"] = Loc.T("Cắt ảnh"),
    };

    /// <summary>All global hotkeys: id (matches the HotkeyService names), label, getter, setter.</summary>
    static (string Name, string Label, Func<AppSettings, string> Get, Action<AppSettings, string> Set)[] Hk => new (string Name, string Label, Func<AppSettings, string> Get, Action<AppSettings, string> Set)[]
    {
        ("RegionShot", Loc.T("Chụp vùng / tự nhận khung"), s => s.HotkeyRegionShot, (s, v) => s.HotkeyRegionShot = v),
        ("FullShot", Loc.T("Chụp toàn màn hình"), s => s.HotkeyFullShot, (s, v) => s.HotkeyFullShot = v),
        ("WindowShot", Loc.T("Chụp cửa sổ đang focus"), s => s.HotkeyWindowShot, (s, v) => s.HotkeyWindowShot = v),
        ("DelayShot", Loc.T("Chụp trễ (đếm ngược)"), s => s.HotkeyDelayShot, (s, v) => s.HotkeyDelayShot = v),
        ("CopyRegion", Loc.T("Chụp vùng và copy vào clipboard"), s => s.HotkeyCopyRegion, (s, v) => s.HotkeyCopyRegion = v),
        ("PinShot", Loc.T("Chụp vùng và ghim lên màn hình"), s => s.HotkeyPinShot, (s, v) => s.HotkeyPinShot = v),
        ("Scroll", Loc.T("Chụp cuộn trang"), s => s.HotkeyScroll, (s, v) => s.HotkeyScroll = v),
        ("ColorPicker", Loc.T("Chọn màu trên màn hình"), s => s.HotkeyColorPicker, (s, v) => s.HotkeyColorPicker = v),
        ("Ruler", Loc.T("Thước đo trên màn hình"), s => s.HotkeyRuler, (s, v) => s.HotkeyRuler = v),
        ("Record", Loc.T("Quay video (bắt đầu / dừng)"), s => s.HotkeyRecord, (s, v) => s.HotkeyRecord = v),
        ("Gif", Loc.T("Quay GIF (tối đa 60 giây)"), s => s.HotkeyGif, (s, v) => s.HotkeyGif = v),
        ("Pause", Loc.T("Tạm dừng / tiếp tục khi đang quay"), s => s.HotkeyPause, (s, v) => s.HotkeyPause = v),
        ("Library", Loc.T("Mở ứng dụng / thư viện"), s => s.HotkeyLibrary, (s, v) => s.HotkeyLibrary = v),
    };

    /// <param name="extraPage">Optional extra "Nâng cao" page (updates, AI upscaler) built by the host.</param>
    public SettingsView(AppSettings s, IReadOnlyList<HotkeyFailure> hotkeyFailures, Action<AppSettings> onSave, Action onRedetect, Action<AppTheme> onTheme,
        Func<AppSettings, Action<Action>, UIElement>? extraPage = null)
    {
        _s = s; _onSave = onSave; _onRedetect = onRedetect; _onTheme = onTheme;
        _ocrTr = new OcrTranslatePanel(s);

        _theme.ItemsSource = new[] { Loc.T("Tối"), Loc.T("Sáng"), Loc.T("Theo hệ thống") }; _theme.SelectedIndex = (int)s.Theme;
        _theme.SelectionChanged += (_, _) => { if (_theme.SelectedIndex >= 0) { _s.Theme = (AppTheme)_theme.SelectedIndex; _onTheme(_s.Theme); } };
        _lang.ItemsSource = new[] { Loc.T("Tự động"), "Tiếng Việt", "English" }; _lang.SelectedIndex = s.Language switch { "vi" => 1, "en" => 2, _ => 0 };
        var qualities = new[] { "1080p (Full HD)", "1440p (2K)", "2160p (4K)" };
        _imgQuality.ItemsSource = qualities; _vidQuality.ItemsSource = qualities;
        _imgQuality.SelectedIndex = QIndex(s.Quality); _vidQuality.SelectedIndex = QIndex(s.VideoQuality);
        _imgFormat.ItemsSource = new[] { Loc.T("PNG (không nén mất dữ liệu)"), "WebP", "JPEG" }; _imgFormat.SelectedIndex = (int)s.ImageFormat;
        _delay.ItemsSource = new[] { Loc.T("3 giây"), Loc.T("5 giây"), Loc.T("10 giây") }; _delay.SelectedIndex = s.DelaySeconds >= 10 ? 2 : s.DelaySeconds >= 5 ? 1 : 0;
        _mode.ItemsSource = new[] { Loc.T("Tự động (theo cấu hình máy)"), Loc.T("Live (upscale khi quay)"), Loc.T("Nền (upscale sau khi quay)") }; _mode.SelectedIndex = (int)s.VideoMode;
        _recCountdown.ItemsSource = new[] { Loc.T("Tắt"), Loc.T("3 giây"), Loc.T("5 giây"), Loc.T("10 giây") };
        _recCountdown.SelectedIndex = s.RecordCountdownSeconds >= 10 ? 3 : s.RecordCountdownSeconds >= 5 ? 2 : s.RecordCountdownSeconds >= 1 ? 1 : 0;
        _autoStop.ItemsSource = RecordControlBar.AutoStopNames; _autoStop.SelectedIndex = Math.Max(0, Array.IndexOf(RecordControlBar.AutoStopValues, s.AutoStopMinutes));
        _idlePause.ItemsSource = RecordControlBar.IdlePauseNames; _idlePause.SelectedIndex = Math.Max(0, Array.IndexOf(RecordControlBar.IdlePauseValues, s.IdlePauseSeconds));
        _longWarn.ItemsSource = new[] { Loc.T("Tắt"), Loc.T("5 phút"), Loc.T("10 phút"), Loc.T("30 phút"), Loc.T("60 phút") };
        _longWarn.SelectedIndex = Math.Max(0, Array.IndexOf(LongWarnValues, s.RecordLongWarningMinutes));
        _fps.ItemsSource = new[] { "30", "60" }; _fps.SelectedIndex = s.Fps >= 60 ? 1 : 0;
        _gifFps.ItemsSource = new[] { "10 fps", "15 fps", "20 fps", "30 fps" }; _gifFps.SelectedIndex = Math.Max(0, Array.IndexOf(new[] { 10, 15, 20, 30 }, s.GifFps));
        _gifWidth.ItemsSource = new[] { "480 px", "720 px", "960 px", Loc.T("Giữ nguyên kích thước") }; _gifWidth.SelectedIndex = Math.Max(0, Array.IndexOf(new[] { 480, 720, 960, 0 }, s.GifWidth));
        _retention.ItemsSource = new[] { Loc.T("Không tự xóa"), Loc.T("Sau 7 ngày"), Loc.T("Sau 30 ngày"), Loc.T("Sau 90 ngày") };
        _retention.SelectedIndex = s.LibraryRetentionDays switch { >= 90 => 3, >= 30 => 2, >= 7 => 1, _ => 0 };
        _sys.IsChecked = s.CaptureSystemAudio; _mic.IsChecked = s.CaptureMicrophone; _startup.IsChecked = s.StartWithWindows;
        _editAfter.IsChecked = s.OpenEditorAfterCapture; _autoCopy.IsChecked = s.AutoCopyAfterCapture; _warnLag.IsChecked = s.WarnWhenOverloaded;
        _clicks.IsChecked = s.ShowClicks; _keys.IsChecked = s.ShowKeys; _cam.IsChecked = s.Webcam;
        _dir.Text = s.OutputDir;
        foreach (var tool in EditorShortcuts.Tools)
            _editorKeys[tool] = new TextBox { Width = 38, MaxLength = 1, TextAlignment = TextAlignment.Center, FontWeight = FontWeights.Bold };
        foreach (var h in Hk) _hotkeys[h.Name] = new TextBox();
        LoadHotkeys(s);
        foreach (var f in hotkeyFailures)
            if (_hotkeys.TryGetValue(f.Name, out var box))
            {
                box.BorderBrush = Ui.Brush("Danger"); box.ToolTip = Loc.T("Phím tắt này đang bị chương trình khác chiếm. Hãy chọn tổ hợp khác.");
                _error.Text += Loc.T("Phím tắt {0} bị chiếm. ", f.Combo);
            }

        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var nav = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
        void Section(string icon, string name, Func<UIElement> build)
        {
            var b = new ToggleButton { Content = Ui.Content($"{icon} {name}"), HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(14, 9, 14, 9), Style = Ui.Style("NavButton") };
            b.Click += (_, _) => ShowSection(name);
            _sections.Add((name, b, build)); nav.Children.Add(b);
        }
        Section("\uE790", Loc.T("Giao diện"), BuildAppearance);
        Section("\uE91B", Loc.T("Ảnh"), BuildImage);
        Section("\uE714", Loc.T("Video & âm thanh"), BuildVideo);
        Section("\uE765", Loc.T("Phím tắt"), BuildShortcuts);
        Section("\uE8B7", Loc.T("Lưu trữ"), BuildStorage);
        if (extraPage is not null) Section("\uE90F", Loc.T("Nâng cao"), () => extraPage(_s, apply => _extraApply += apply));
        SetColumn(nav, 0); Children.Add(nav);

        var right = new DockPanel();
        var save = new Button { Content = Loc.T("Lưu thay đổi"), Style = Ui.Style("PrimaryButton"), Padding = new Thickness(20, 8, 20, 8), HorizontalAlignment = HorizontalAlignment.Left };
        save.Click += (_, _) => { if (Apply()) { _onSave(_s); _error.Foreground = Ui.Brush("Accent"); _error.Text = Loc.T("✓ Đã lưu"); } else _error.Foreground = Ui.Brush("Danger"); };
        _error.Margin = new Thickness(14, 0, 0, 0);
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(save, Dock.Left); footer.Children.Add(save); footer.Children.Add(_error);
        DockPanel.SetDock(footer, Dock.Bottom); right.Children.Add(footer);
        right.Children.Add(new ScrollViewer { Content = _page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(0, 0, 8, 0) });
        SetColumn(right, 1); Children.Add(right);

        ShowSection(_sections[0].Name);
    }

    public void ShowSection(string name)
    {
        foreach (var (n, btn, build) in _sections)
        {
            btn.IsChecked = n == name;
            if (n != name) continue;
            if (!_built.TryGetValue(n, out var el)) _built[n] = el = build();
            _page.Content = el;
        }
    }

    // ---------- pages ----------

    static StackPanel Page(string title, string subtitle)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        p.Children.Add(new TextBlock { Text = title, FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Ui.Brush("Text") });
        p.Children.Add(new TextBlock { Text = subtitle, FontSize = 12, Foreground = Ui.Brush("TextDim"), Margin = new Thickness(0, 2, 0, 8), TextWrapping = TextWrapping.Wrap });
        return p;
    }

    static void Field(Panel p, string label, UIElement c, string? note = null)
    {
        p.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 12, 0, 4), FontWeight = FontWeights.SemiBold, FontSize = 12, Foreground = Ui.Brush("TextDim") });
        p.Children.Add(c);
        if (note is not null) p.Children.Add(new TextBlock { Text = note, Foreground = Ui.Brush("Disabled"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
    }

    static void Check(Panel p, CheckBox c, double top = 8) { c.Margin = new Thickness(0, top, 0, 0); p.Children.Add(c); }

    UIElement BuildAppearance()
    {
        var p = Page(Loc.T("Giao diện"), Loc.T("Chủ đề màu và hành vi chung của ứng dụng."));
        Field(p, Loc.T("Chế độ màu"), _theme, Loc.T("Đổi có hiệu lực ngay lập tức."));
        Field(p, Loc.T("Ngôn ngữ"), _lang, Loc.T("Có hiệu lực khi mở lại cửa sổ (hoặc khởi động lại ứng dụng)."));
        Check(p, _editAfter, 18);
        Check(p, _startup, 10);
        return p;
    }

    UIElement BuildImage()
    {
        var p = Page(Loc.T("Ảnh chụp"), Loc.T("Chất lượng, định dạng và hành vi sau khi chụp ảnh."));
        Field(p, Loc.T("Chất lượng ảnh xuất"), _imgQuality, Loc.T("Phóng to ảnh nhỏ hơn sẽ làm mềm ảnh. Chọn 1080p nếu muốn giữ ảnh gần với màn hình gốc."));
        Field(p, Loc.T("Định dạng ảnh"), _imgFormat);
        Field(p, Loc.T("Thời gian đếm ngược của \"Chụp trễ\""), _delay);
        Check(p, _autoCopy, 18);
        _ocrTr.AddTo(p);
        return p;
    }

    static readonly int[] LongWarnValues = { 0, 5, 10, 30, 60 };

    UIElement BuildVideo()
    {
        var p = Page(Loc.T("Video & âm thanh"), Loc.T("Cách quay màn hình."));
        Field(p, Loc.T("Chất lượng video xuất"), _vidQuality, Loc.T("Máy yếu quay ở độ phân giải gốc rồi upscale ở nền."));
        Field(p, Loc.T("Chế độ quay video"), _mode);
        Field(p, "FPS", _fps);
        Field(p, Loc.T("Đếm ngược trước khi quay"), _recCountdown, Loc.T("Cho bạn thời gian chuẩn bị, và để thiết bị âm thanh khởi động xong nên video không mất phần đầu."));
        Field(p, Loc.T("Tự dừng sau"), _autoStop, Loc.T("Dừng quay khi đủ thời gian đã quay (không tính lúc tạm dừng). Báo trước 10 giây."));
        Field(p, Loc.T("Tạm dừng khi không thao tác"), _idlePause, Loc.T("Tạm dừng khi không có thao tác bàn phím, chuột và màn hình cũng đứng yên; tiếp tục khi bạn thao tác hoặc màn hình thay đổi."));
        Field(p, Loc.T("Nhắc khi quay lâu"), _longWarn, Loc.T("Hiện một thông báo ở khay khi đã quay quá thời gian này."));
        Check(p, _warnLag, 18);
        Check(p, _sys, 8); Check(p, _mic, 6);
        p.Children.Add(new TextBlock { Text = Loc.T("Hiệu ứng mặc định khi quay"), FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Ui.Brush("Text"), Margin = new Thickness(0, 24, 0, 0) });
        Check(p, _clicks, 8); Check(p, _keys, 6); Check(p, _cam, 6);
        p.Children.Add(new TextBlock { Text = Loc.T("Ảnh GIF (tối đa 60 giây, không có âm thanh)"), FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Ui.Brush("Text"), Margin = new Thickness(0, 24, 0, 0) });
        Field(p, Loc.T("Số khung hình/giây"), _gifFps, Loc.T("Ít fps và chiều rộng nhỏ giúp file GIF nhẹ hơn."));
        Field(p, Loc.T("Chiều rộng tối đa"), _gifWidth);
        return p;
    }

    UIElement BuildStorage()
    {
        var p = Page(Loc.T("Lưu trữ"), Loc.T("Nơi lưu ảnh, video và GIF. Thư viện hiển thị nội dung của thư mục này."));
        var row = new DockPanel();
        var browse = new Button { Content = Loc.T("Chọn…"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 6, 14, 6) };
        browse.Click += (_, _) =>
        {
            using var dlg = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = _dir.Text, ShowNewFolderButton = true };
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) _dir.Text = dlg.SelectedPath;
        };
        DockPanel.SetDock(browse, Dock.Right); row.Children.Add(browse); row.Children.Add(_dir);
        Field(p, Loc.T("Thư mục lưu"), row);
        Field(p, Loc.T("Tự dọn file cũ"), _retention, Loc.T("File cũ hơn mốc này sẽ được chuyển vào thùng rác khi mở ứng dụng. File gắn sao không bao giờ bị xóa."));
        var redetect = new Button { Content = Loc.T("Dò lại cấu hình máy"), Margin = new Thickness(0, 22, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14, 7, 14, 7) };
        redetect.Click += (_, _) => { _onRedetect(); _error.Foreground = Ui.Brush("Accent"); _error.Text = Loc.T("Đang dò lại cấu hình ở nền…"); };
        p.Children.Add(redetect);
        p.Children.Add(new TextBlock { Text = Loc.T("Dùng khi bạn đổi card đồ họa hoặc cài thêm ffmpeg."), Foreground = Ui.Brush("Disabled"), FontSize = 12, Margin = new Thickness(0, 4, 0, 0) });
        return p;
    }

    UIElement BuildShortcuts()
    {
        var p = Page(Loc.T("Phím tắt"), Loc.T("Phím tắt toàn cục hoạt động ở mọi nơi. Định dạng: Ctrl+Alt+S, Alt+F1, ..."));
        foreach (var h in Hk) Field(p, h.Label, _hotkeys[h.Name]);

        p.Children.Add(new TextBlock { Text = Loc.T("Công cụ trình chỉnh sửa ảnh"), FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Ui.Brush("Text"), Margin = new Thickness(0, 24, 0, 0) });
        p.Children.Add(new TextBlock { Text = Loc.T("Mỗi công cụ một chữ cái A-Z (không dùng C, đã dành cho màu tùy chọn)."), Foreground = Ui.Brush("Disabled"), FontSize = 12, Margin = new Thickness(0, 3, 0, 8) });
        var grid = new WrapPanel();
        foreach (var tool in EditorShortcuts.Tools)
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal, Width = 160, Margin = new Thickness(0, 0, 0, 6) };
            item.Children.Add(_editorKeys[tool]);
            item.Children.Add(new TextBlock { Text = ToolLabels[tool], Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, FontSize = 13, Foreground = Ui.Brush("Text") });
            grid.Children.Add(item);
        }
        p.Children.Add(grid);
        var reset = new Button { Content = Loc.T("Khôi phục phím tắt mặc định"), Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        reset.Click += (_, _) => LoadHotkeys(new AppSettings());
        p.Children.Add(reset);
        p.Children.Add(BuildGuide());
        return p;
    }

    void LoadHotkeys(AppSettings s)
    {
        foreach (var h in Hk) _hotkeys[h.Name].Text = h.Get(s);
        var keys = EditorShortcuts.Resolve(s.EditorKeys);
        foreach (var (tool, box) in _editorKeys) box.Text = keys[tool];
    }

    /// <summary>Read-only cheat sheet of every shortcut (values as saved).</summary>
    UIElement BuildGuide()
    {
        var g = new StackPanel();
        g.Children.Add(new TextBlock { Text = Loc.T("Hướng dẫn phím tắt"), FontWeight = FontWeights.Bold, FontSize = 14, Foreground = Ui.Brush("Text"), Margin = new Thickness(0, 0, 0, 4) });
        void Group(string title, params (string Keys, string What)[] rows)
        {
            g.Children.Add(new TextBlock { Text = title, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Ui.Brush("Accent"), Margin = new Thickness(0, 10, 0, 3) });
            foreach (var (k, w) in rows)
            {
                var line = new DockPanel { Margin = new Thickness(0, 2, 0, 2), LastChildFill = true };
                var chip = new Border
                {
                    Background = Ui.Brush("Surface"), BorderBrush = Ui.Brush("Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(6, 1, 6, 1), Width = 136, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Top,
                    Child = new TextBlock { Text = k, FontFamily = new FontFamily("Consolas"), FontSize = 12, Foreground = Ui.Brush("Text"), TextWrapping = TextWrapping.Wrap },
                };
                DockPanel.SetDock(chip, Dock.Left);
                line.Children.Add(chip);
                line.Children.Add(new TextBlock { Text = w, FontSize = 12, Foreground = Ui.Brush("TextDim"), TextWrapping = TextWrapping.Wrap });
                g.Children.Add(line);
            }
        }
        var keys = EditorShortcuts.Resolve(_s.EditorKeys);
        string K(string t) => keys[t];
        Group(Loc.T("Toàn cục"), Hk.Select(h => (h.Get(_s), h.Label)).Append(("Esc", Loc.T("Hủy khi đang chọn vùng"))).ToArray());
        Group(Loc.T("Trình chỉnh sửa ảnh"),
            ($"{K("Select")} {K("Pen")} {K("Highlighter")} {K("Line")} {K("Arrow")}", Loc.T("Chọn/di chuyển · bút · tô sáng · đường thẳng · mũi tên")),
            ($"{K("Rect")} {K("Ellipse")} {K("Text")} {K("Number")} {K("Mosaic")} {K("Crop")}", Loc.T("Chữ nhật · elip · chữ · đánh số · làm mờ · cắt ảnh")),
            ("1 - 9 / C", Loc.T("Chọn màu có sẵn / màu tùy chọn")),
            ("[   ]", Loc.T("Giảm / tăng độ dày nét")),
            (Loc.T("Shift (khi vẽ)"), Loc.T("Giữ tỉ lệ: hình vuông, hình tròn, góc 45°")),
            ("Ctrl+Z / Ctrl+Y", Loc.T("Hoàn tác / làm lại (kể cả cắt, xoay, xóa hết)")),
            (Loc.T("Delete / mũi tên"), Loc.T("Xóa / nhích chú thích đang chọn")),
            (Loc.T("Ctrl+lăn chuột · Ctrl+0 / Ctrl+1"), Loc.T("Thu phóng · vừa khung / 100%")),
            ("Ctrl+Shift+Z", Loc.T("Xóa hết chú thích")),
            ("Ctrl+L / Ctrl+R", Loc.T("Xoay ảnh trái / phải")),
            ("Ctrl+S / Ctrl+C", Loc.T("Lưu file *_edit.png / copy ảnh")),
            ("Esc", Loc.T("Đóng trình chỉnh sửa")));
        Group(Loc.T("Ghim ảnh"), (Loc.T("Kéo / lăn chuột"), Loc.T("Di chuyển / phóng thu")), (Loc.T("Alt + lăn chuột"), Loc.T("Đổi độ mờ")), (Loc.T("Nhấp đúp / Esc"), Loc.T("Đóng")));
        Group(Loc.T("Thư viện"), ("F5", Loc.T("Làm mới")), (Loc.T("Click thẻ"), Loc.T("Mở file")), (Loc.T("Kéo thẻ"), Loc.T("Kéo file sang ứng dụng khác")));
        return new Border
        {
            Margin = new Thickness(0, 22, 0, 8), Padding = new Thickness(14), CornerRadius = new CornerRadius(12),
            Background = Ui.Brush("Surface"), BorderBrush = Ui.Brush("Border"), BorderThickness = new Thickness(1), Child = g,
        };
    }

    // ---------- apply ----------

    static int QIndex(ExportQuality q) => q switch { ExportQuality.P1440 => 1, ExportQuality.P2160 => 2, _ => 0 };
    static ExportQuality QFrom(int i) => i switch { 1 => ExportQuality.P1440, 2 => ExportQuality.P2160, _ => ExportQuality.P1080 };

    bool Apply()
    {
        foreach (var h in Hk)
        {
            try
            {
                var (mods, vk) = HotkeyParser.Parse(_hotkeys[h.Name].Text);
                // a bare letter / digit / Space would be taken away from every app (nobody could type it any more)
                if (mods == 0 && !(vk is >= 0x70 and <= 0x87 or 0x2C))
                { _error.Text = Loc.T("Phím tắt '{0}' cần kèm Ctrl, Alt, Shift hoặc Win (ví dụ: Ctrl+Alt+S).", h.Label); ShowSection(Loc.T("Phím tắt")); return false; }
            }
            catch (FormatException) { _error.Text = Loc.T("Phím tắt '{0}' không hợp lệ (ví dụ: Ctrl+Alt+S).", h.Label); ShowSection(Loc.T("Phím tắt")); return false; }
        }
        var combos = Hk.Select(h => _hotkeys[h.Name].Text.Trim().ToUpperInvariant().Replace(" ", "")).ToList();
        if (combos.Distinct().Count() != combos.Count) { _error.Text = Loc.T("Hai phím tắt toàn cục đang trùng nhau."); ShowSection(Loc.T("Phím tắt")); return false; }
        var editorKeys = _editorKeys.ToDictionary(kv => kv.Key, kv => kv.Value.Text.Trim().ToUpperInvariant());
        if (EditorShortcuts.Validate(editorKeys) is { } err) { _error.Text = err; ShowSection(Loc.T("Phím tắt")); return false; }
        _error.Text = "";

        _s.Quality = QFrom(_imgQuality.SelectedIndex); _s.VideoQuality = QFrom(_vidQuality.SelectedIndex);
        _s.ImageFormat = (ImageFormat)_imgFormat.SelectedIndex;
        _s.VideoMode = (VideoMode)_mode.SelectedIndex;
        _s.Fps = _fps.SelectedIndex == 1 ? 60 : 30;
        _s.DelaySeconds = _delay.SelectedIndex switch { 2 => 10, 1 => 5, _ => 3 };
        _s.RecordCountdownSeconds = _recCountdown.SelectedIndex switch { 3 => 10, 2 => 5, 1 => 3, _ => 0 };
        _s.AutoStopMinutes = RecordControlBar.AutoStopValues[Math.Max(0, _autoStop.SelectedIndex)];
        _s.IdlePauseSeconds = RecordControlBar.IdlePauseValues[Math.Max(0, _idlePause.SelectedIndex)];
        _s.WarnWhenOverloaded = _warnLag.IsChecked == true;
        _s.RecordLongWarningMinutes = LongWarnValues[Math.Max(0, _longWarn.SelectedIndex)];
        _s.GifFps = new[] { 10, 15, 20, 30 }[Math.Max(0, _gifFps.SelectedIndex)];
        _s.GifWidth = new[] { 480, 720, 960, 0 }[Math.Max(0, _gifWidth.SelectedIndex)];
        _s.LibraryRetentionDays = _retention.SelectedIndex switch { 3 => 90, 2 => 30, 1 => 7, _ => 0 };
        _s.CaptureSystemAudio = _sys.IsChecked == true; _s.CaptureMicrophone = _mic.IsChecked == true;
        _s.ShowClicks = _clicks.IsChecked == true; _s.ShowKeys = _keys.IsChecked == true; _s.Webcam = _cam.IsChecked == true;
        _s.StartWithWindows = _startup.IsChecked == true; _s.OpenEditorAfterCapture = _editAfter.IsChecked == true; _s.AutoCopyAfterCapture = _autoCopy.IsChecked == true;
        _s.Theme = (AppTheme)Math.Max(0, _theme.SelectedIndex);
        _s.Language = _lang.SelectedIndex switch { 1 => "vi", 2 => "en", _ => "auto" };
        _s.OutputDir = string.IsNullOrWhiteSpace(_dir.Text) ? _s.OutputDir : _dir.Text.Trim();
        foreach (var h in Hk) h.Set(_s, _hotkeys[h.Name].Text.Trim());
        _s.EditorKeys = editorKeys;
        _ocrTr.Apply(_s);
        _extraApply?.Invoke();
        return true;
    }
}
