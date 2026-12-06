using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using HezbClips.Core.Localization;
using HezbClips.Core.Translation;

namespace HezbClips.App.Windows;

/// <summary>"Văn bản sẽ được gửi tới {0}. Tiếp tục?" with Continue / Always agree / Cancel.</summary>
public sealed class TranslateConsentWindow : Window
{
    public enum Result { Cancel, Once, Always }
    Result _result = Result.Cancel;

    TranslateConsentWindow(string service)
    {
        Title = Loc.T("Dịch văn bản"); SizeToContent = SizeToContent.WidthAndHeight; ResizeMode = ResizeMode.NoResize; MaxWidth = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        Background = Ui.Brush("Bg"); Foreground = Ui.Brush("Text"); Icon = Ui.Logo("logo-light.png", 64);
        var ok = new Button { Content = Loc.T("Tiếp tục"), IsDefault = true, Style = Ui.Style("PrimaryButton"), Padding = new Thickness(18, 7, 18, 7), Margin = new Thickness(0, 0, 8, 0) };
        var always = new Button { Content = Loc.T("Luôn đồng ý"), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0), ToolTip = Loc.T("Không hỏi lại cho dịch vụ này. Bạn có thể tắt dịch trong Cài đặt.") };
        var cancel = new Button { Content = Loc.T("Hủy"), IsCancel = true, Padding = new Thickness(14, 7, 14, 7) };
        ok.Click += (_, _) => { _result = Result.Once; DialogResult = true; };
        always.Click += (_, _) => { _result = Result.Always; DialogResult = true; };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, always, cancel } };
        var col = new StackPanel { Margin = new Thickness(20) };
        col.Children.Add(Ui.Label(Loc.T("Văn bản sẽ được gửi tới {0}. Tiếp tục?", service), size: 14));
        col.Children.Add(new TextBlock { Text = Loc.T("Chỉ đoạn chữ vừa copy được gửi đi, không gửi ảnh."), Foreground = Ui.Brush("TextDim"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        col.Children.Add(row);
        Content = col;
    }

    public static Result Ask(Window? owner, string service)
    {
        var w = new TranslateConsentWindow(service) { Owner = owner };
        w.ShowDialog();
        return w._result;
    }
}

/// <summary>Small window next to the editor: the translation, a target-language switch (re-translates), Copy / Close and an error line.</summary>
public sealed class TranslateWindow : Window
{
    readonly ITranslator _translator;
    readonly string _text;
    readonly Action<string> _onTarget;
    readonly ComboBox _lang = new() { MinWidth = 150 };
    readonly TextBox _out = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinHeight = 120, FontSize = 14 };
    readonly TextBlock _error = new() { Foreground = Ui.Brush("Danger"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    readonly TextBlock _busy = new() { Foreground = Ui.Brush("TextDim"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    readonly Button _copy = new() { Content = Loc.T("Sao chép"), Style = Ui.Style("PrimaryButton"), Padding = new Thickness(18, 7, 18, 7), Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
    CancellationTokenSource? _cts;
    bool _loading = true;

    public TranslateWindow(Window owner, ITranslator translator, string text, string target, Action<string> onTarget)
    {
        _translator = translator; _text = text; _onTarget = onTarget; Owner = owner;
        Title = Loc.T("Bản dịch"); Width = 460; Height = 380; MinWidth = 340; MinHeight = 260; ShowInTaskbar = false;
        Background = Ui.Brush("Bg"); Foreground = Ui.Brush("Text"); Icon = Ui.Logo("logo-light.png", 64);
        // beside the editor: right of it when there is room on the screen, otherwise inside its right edge
        WindowStartupLocation = WindowStartupLocation.Manual;
        var wa = SystemParameters.WorkArea;
        Left = Math.Max(wa.Left, Math.Min(owner.Left + owner.ActualWidth - Width - 24, wa.Right - Width));
        Top = Math.Max(wa.Top, Math.Min(owner.Top + 90, wa.Bottom - Height));

        _lang.ItemsSource = TranslateLanguages.All.Select(l => l.Native).ToList();
        _lang.SelectedIndex = Math.Max(0, TranslateLanguages.All.ToList().FindIndex(l => l.Code == TranslateLanguages.Normalize(target)));
        _lang.SelectionChanged += (_, _) => { if (_loading || _lang.SelectedIndex < 0) return; _onTarget(Target()); _ = RunAsync(); };
        var close = new Button { Content = Loc.T("Đóng"), IsCancel = true, Padding = new Thickness(18, 7, 18, 7) };
        close.Click += (_, _) => Close();
        _copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(_out.Text); _copy.Content = Loc.T("Đã copy"); }
            catch (Exception) { _copy.Content = Loc.T("Clipboard đang bận, thử lại"); }
        };

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var lbl = new TextBlock { Text = Loc.T("Dịch sang"), Foreground = Ui.Brush("TextDim"), FontSize = 12, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        head.Children.Add(lbl); head.Children.Add(_lang); head.Children.Add(_busy);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { _copy, close } };
        var note = new TextBlock { Text = Loc.T("Đã gửi tới {0}", translator.ServiceName), Foreground = Ui.Brush("Disabled"), FontSize = 11, Margin = new Thickness(0, 8, 0, 0) };
        var root = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(buttons, Dock.Bottom); DockPanel.SetDock(note, Dock.Bottom); DockPanel.SetDock(_error, Dock.Bottom);
        root.Children.Add(head); root.Children.Add(buttons); root.Children.Add(note); root.Children.Add(_error); root.Children.Add(_out);
        Content = root;
        Closed += (_, _) => { _cts?.Cancel(); _cts?.Dispose(); };
        Loaded += (_, _) => { _loading = false; _ = RunAsync(); };
    }

    string Target() => TranslateLanguages.All[Math.Max(0, _lang.SelectedIndex)].Code;

    async System.Threading.Tasks.Task RunAsync()
    {
        _cts?.Cancel(); _cts?.Dispose();
        var cts = _cts = new CancellationTokenSource();
        _error.Visibility = Visibility.Collapsed; _copy.IsEnabled = false; _copy.Content = Loc.T("Sao chép");
        _busy.Text = Loc.T("Đang dịch…");
        try
        {
            var result = await _translator.TranslateAsync(_text, Target(), cts.Token);
            if (cts.IsCancellationRequested) return;
            _out.Text = result; _copy.IsEnabled = result.Length > 0; _busy.Text = "";
#if DEBUG
            ImageEditorWindow.DebugLog($"translate[{Target()}] {result.Replace("\r", "").Replace("\n", "|")}");
#endif
        }
        catch (OperationCanceledException) { }
        catch (TranslateException ex) when (!cts.IsCancellationRequested)
        {
            _busy.Text = ""; _out.Text = ""; _error.Text = ex.Message; _error.Visibility = Visibility.Visible;
#if DEBUG
            ImageEditorWindow.DebugLog($"translate-error[{ex.Kind} {ex.Status}] {ex.Message}");
#endif
        }
        catch (Exception ex) when (!cts.IsCancellationRequested)
        {
            _busy.Text = ""; _out.Text = ""; _error.Text = Loc.T("Dịch lỗi: ") + ex.GetType().Name; _error.Visibility = Visibility.Visible; // type only: messages might echo the text
        }
    }
}
