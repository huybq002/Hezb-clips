using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using HezbClips.Core.Imaging;
using HezbClips.Core.Localization;
using HezbClips.Core.Settings;
using HezbClips.Core.Translation;

namespace HezbClips.App.Windows;

/// <summary>Settings > Ảnh, part 2: OCR languages (tick = use; data downloads when ticked) and the opt-in online translation.
/// Owns its controls so the lazily built settings page and Apply() stay simple.</summary>
sealed class OcrTranslatePanel
{
    readonly AppSettings _s;
    string _ocr;
    readonly Dictionary<string, (CheckBox Box, TextBlock Status)> _langs = new();
    bool _syncing;

    readonly CheckBox _tEnable = new() { Content = Loc.T("Bật dịch (gửi văn bản tới dịch vụ bên ngoài)") };
    readonly ComboBox _tProvider = new(), _tTarget = new();
    readonly TextBox _tUrl = new();
    readonly PasswordBox _tKey = new() { Padding = new Thickness(10, 8, 10, 8), BorderThickness = new Thickness(1), BorderBrush = Ui.Brush("Border"), Background = Ui.Brush("Surface"), Foreground = Ui.Brush("Text") };
    readonly TextBlock _tKeyNote = new() { Foreground = Ui.Brush("Disabled"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
    readonly TextBlock _tTest = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), FontSize = 12 };
    readonly StackPanel _tUrlRow = new();
    readonly StackPanel _tFields = new();
    string _keyProtected;

    public OcrTranslatePanel(AppSettings s)
    {
        _s = s; _ocr = OcrData.Normalize(s.OcrLanguages); _keyProtected = s.TranslateKeyProtected ?? "";
        _tEnable.IsChecked = s.TranslateEnabled;
        _tProvider.ItemsSource = new[] { "DeepL", Loc.T("LibreTranslate (máy chủ của bạn)") };
        _tProvider.SelectedIndex = TranslateConfig.Provider(s) == TranslateConfig.Libre ? 1 : 0;
        _tTarget.ItemsSource = TranslateLanguages.All.Select(l => l.Native).ToList();
        _tTarget.SelectedIndex = Math.Max(0, TranslateLanguages.All.ToList().FindIndex(l => l.Code == TranslateLanguages.Normalize(s.TranslateTarget)));
        _tUrl.Text = s.TranslateUrl ?? "";
        _tProvider.SelectionChanged += (_, _) => SyncVisibility();
        _tEnable.Checked += (_, _) => SyncVisibility(); _tEnable.Unchecked += (_, _) => SyncVisibility();
    }

    static TextBlock Heading(string t) => new() { Text = t, FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Ui.Brush("Text"), Margin = new Thickness(0, 24, 0, 0) };
    static TextBlock Note(string t, double top = 3) => new() { Text = t, Foreground = Ui.Brush("Disabled"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
    static TextBlock Lbl(string t) => new() { Text = t, Margin = new Thickness(0, 12, 0, 4), FontWeight = FontWeights.SemiBold, FontSize = 12, Foreground = Ui.Brush("TextDim") };

    /// <summary>Appends both sections to the Ảnh page.</summary>
    public void AddTo(Panel p)
    {
        // ---- OCR languages ----
        p.Children.Add(Heading(Loc.T("Ngôn ngữ nhận dạng chữ (OCR)")));
        p.Children.Add(Note(Loc.T("Chọn các ngôn ngữ có trong ảnh của bạn (ít nhất một). Chọn nhiều ngôn ngữ cùng lúc làm nhận dạng chậm hơn và kém chính xác hơn, nên chỉ chọn những gì cần. Dữ liệu ngôn ngữ chưa có sẽ được tải về khi bạn đánh dấu (khoảng 1,5–3 MB mỗi ngôn ngữ)."), 3));
        foreach (var l in OcrData.All)
        {
            var box = new CheckBox { Content = l.DisplayName, IsChecked = OcrData.Parse(_ocr).Any(x => x.Code == l.Code), VerticalAlignment = VerticalAlignment.Center, MinWidth = 140 };
            var status = new TextBlock { FontSize = 12, Foreground = Ui.Brush("Disabled"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            var code = l.Code;
            box.Checked += (_, _) => OnToggle(code, true);
            box.Unchecked += (_, _) => OnToggle(code, false);
            _langs[l.Code] = (box, status);
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            DockPanel.SetDock(box, Dock.Left); row.Children.Add(box); row.Children.Add(status);
            p.Children.Add(row);
            RefreshStatus(l.Code);
        }

        // ---- translation ----
        p.Children.Add(Heading(Loc.T("Dịch")));
        p.Children.Add(new TextBlock { Text = Loc.T("Mặc định tắt. Khi bật, đoạn chữ vừa copy (chỉ chữ, không phải ảnh) sẽ được gửi tới dịch vụ bạn chọn bên dưới khi bạn bấm \"Dịch\". Ứng dụng không gửi gì khác. Khóa API được mã hóa bằng Windows (DPAPI) trên máy này."),
            Foreground = Ui.Brush("Danger"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
        _tEnable.Margin = new Thickness(0, 10, 0, 0); p.Children.Add(_tEnable);

        _tFields.Children.Add(Lbl(Loc.T("Dịch vụ")));
        _tFields.Children.Add(_tProvider);
        _tUrlRow.Children.Add(Lbl(Loc.T("Địa chỉ máy chủ LibreTranslate")));
        _tUrlRow.Children.Add(_tUrl);
        _tUrlRow.Children.Add(Note(Loc.T("Ví dụ http://localhost:5000. http chỉ dùng cho máy này hoặc mạng nội bộ, địa chỉ khác cần https.")));
        _tFields.Children.Add(_tUrlRow);
        _tFields.Children.Add(Lbl(Loc.T("Khóa API")));
        _tFields.Children.Add(_tKey);
        var clear = new Button { Content = Loc.T("Xóa khóa đã lưu"), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        clear.Click += (_, _) => { _keyProtected = ""; _tKey.Clear(); RefreshKeyNote(); };
        _tFields.Children.Add(_tKeyNote); _tFields.Children.Add(clear);
        _tFields.Children.Add(Lbl(Loc.T("Dịch sang")));
        _tFields.Children.Add(_tTarget);
        var test = new Button { Content = Loc.T("Thử kết nối"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        test.Click += async (_, _) => await TestAsync(test);
        _tFields.Children.Add(test); _tFields.Children.Add(_tTest);
        p.Children.Add(_tFields);
        RefreshKeyNote(); SyncVisibility();
    }

    void SyncVisibility()
    {
        _tFields.IsEnabled = _tEnable.IsChecked == true;
        _tFields.Opacity = _tFields.IsEnabled ? 1 : 0.5;
        _tUrlRow.Visibility = _tProvider.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    void RefreshKeyNote() =>
        _tKeyNote.Text = !string.IsNullOrEmpty(_keyProtected) ? Loc.T("Đã lưu một khóa (được mã hóa). Nhập khóa mới để thay, hoặc để trống để giữ nguyên.") : Loc.T("Chưa có khóa. DeepL: khóa miễn phí kết thúc bằng :fx. LibreTranslate: có thể để trống.");

    // ---------- OCR languages ----------

    void OnToggle(string code, bool on)
    {
        if (_syncing) return;
        if (!OcrLanguageChoice.TryToggle(_ocr, code, on, out var next))
        {
            _syncing = true; _langs[code].Box.IsChecked = true; _syncing = false; // at least one stays selected
            _langs[code].Status.Foreground = Ui.Brush("Danger"); _langs[code].Status.Text = Loc.T("Cần giữ ít nhất một ngôn ngữ.");
            return;
        }
        _ocr = next;
        if (on) _ = DownloadAsync(code);
        else RefreshStatus(code);
    }

    void RefreshStatus(string code)
    {
        var (box, status) = _langs[code];
        status.Foreground = Ui.Brush("Disabled");
        var l = OcrData.All.First(x => x.Code == code);
        status.Text = OcrEngines.IsInstalled(code) ? Loc.T("✓ Đã có trên máy") : Loc.T("Chưa tải về (khoảng {0} MB)", Math.Round(l.Size / 1048576.0, 1).ToString("0.0"));
    }

    async Task DownloadAsync(string code)
    {
        var (box, status) = _langs[code];
        if (OcrEngines.IsInstalled(code)) { RefreshStatus(code); return; }
        status.Foreground = Ui.Brush("Accent");
        var progress = new Progress<double>(v => status.Text = Loc.T("Đang tải… {0}%", (int)(v * 100)));
        status.Text = Loc.T("Đang tải… {0}%", 0);
        try { await OcrEngines.DownloadAsync(code, progress); RefreshStatus(code); }
        catch (Exception ex)
        {
            status.Foreground = Ui.Brush("Danger");
            status.Text = (ex is System.Net.Http.HttpRequestException or TaskCanceledException ? Loc.T("Không tải được (không có mạng?). Sẽ thử lại khi dùng.") : Loc.T("Lỗi tải: ") + ex.Message);
        }
    }

    // ---------- translation ----------

    ITranslator? BuildForTest(out string? problem)
    {
        problem = null;
        var key = _tKey.Password.Length > 0 ? _tKey.Password : KeyProtector.Unprotect(_keyProtected) ?? "";
        if (_tProvider.SelectedIndex == 0)
        {
            if (string.IsNullOrWhiteSpace(key)) { problem = Loc.T("Chưa nhập khóa API."); return null; }
            return new DeepLTranslator(TranslateHttp.Client, key);
        }
        if (LibreTranslateTranslator.EndpointFor(_tUrl.Text) is null) { problem = Loc.T("Địa chỉ máy chủ không hợp lệ. Dùng https, hoặc http chỉ cho máy này và mạng nội bộ."); return null; }
        return new LibreTranslateTranslator(TranslateHttp.Client, _tUrl.Text, key);
    }

    async Task TestAsync(Button b)
    {
        var t = BuildForTest(out var problem);
        if (t is null) { _tTest.Foreground = Ui.Brush("Danger"); _tTest.Text = problem; return; }
        b.IsEnabled = false; _tTest.Foreground = Ui.Brush("TextDim"); _tTest.Text = Loc.T("Đang thử… (gửi từ \"Hello\" tới {0})", t.ServiceName);
        try
        {
            var target = TranslateLanguages.All[Math.Max(0, _tTarget.SelectedIndex)].Code;
            var r = await t.TranslateAsync("Hello", target);
            _tTest.Foreground = Ui.Brush("Accent"); _tTest.Text = Loc.T("✓ Kết nối được: Hello → {0}", r);
        }
        catch (TranslateException ex) { _tTest.Foreground = Ui.Brush("Danger"); _tTest.Text = ex.Message; }
        catch (Exception ex) { _tTest.Foreground = Ui.Brush("Danger"); _tTest.Text = Loc.T("Dịch lỗi: ") + ex.GetType().Name; }
        finally { b.IsEnabled = true; }
    }

    /// <summary>Copy the controls into the settings (called from Save).</summary>
    public void Apply(AppSettings s)
    {
        s.OcrLanguages = _ocr;
        s.TranslateEnabled = _tEnable.IsChecked == true;
        s.TranslateProvider = _tProvider.SelectedIndex == 1 ? TranslateConfig.Libre : TranslateConfig.DeepL;
        s.TranslateUrl = _tUrl.Text.Trim();
        s.TranslateTarget = TranslateLanguages.All[Math.Max(0, _tTarget.SelectedIndex)].Code;
        if (_tKey.Password.Length > 0 && KeyProtector.IsAvailable) { _keyProtected = KeyProtector.Protect(_tKey.Password.Trim()); _tKey.Clear(); RefreshKeyNote(); }
        s.TranslateKeyProtected = _keyProtected;
    }
}
