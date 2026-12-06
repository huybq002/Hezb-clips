using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using HezbClips.Core.Localization;
using HezbClips.Core.Settings;
using HezbClips.Core.Translation;

namespace HezbClips.App.Windows;

/// <summary>What the editor needs from the app: the live settings object and a way to save it.</summary>
public sealed class EditorServices(AppSettings settings, Action save)
{
    public AppSettings Settings { get; } = settings;
    public void Save() => save();
}

/// <summary>Opt-in translation of the text "Copy chữ" just copied: a "Dịch" chip appears (only when translation is on and set up),
/// the first use asks for consent, the result opens in a small window.</summary>
public sealed partial class ImageEditorWindow
{
    readonly EditorServices _svc;
    readonly Border _translateChip = new()
    {
        Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 72),
        CornerRadius = new CornerRadius(12), Padding = new Thickness(8), Background = new SolidColorBrush(Color.FromArgb(240, 22, 24, 32)),
        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.55 },
    };
    readonly DispatcherTimer _chipTimer = new() { Interval = TimeSpan.FromSeconds(12) };
    string _lastCopied = "";

    UIElement BuildTranslateChip()
    {
        var b = new Button { Content = Ui.Content(Loc.T(" Dịch")), Style = Ui.Style("PrimaryButton"), Padding = new Thickness(14, 7, 14, 7), ToolTip = Loc.T("Dịch đoạn chữ vừa copy (gửi tới dịch vụ bên ngoài)") };
        b.Click += (_, _) => { var text = _lastCopied; HideTranslateChip(); StartTranslate(text); };
        _translateChip.Child = b;
        _chipTimer.Tick += (_, _) => HideTranslateChip();
        return _translateChip;
    }

    void HideTranslateChip() { _chipTimer.Stop(); _translateChip.Visibility = Visibility.Collapsed; }

    /// <summary>Show the "Dịch" chip for <paramref name="text"/> when translation is enabled and configured in Settings.</summary>
    void OfferTranslate(string text)
    {
        if (!TranslateConfig.IsReady(_svc.Settings)) return;
        _lastCopied = text;
        _translateChip.Visibility = Visibility.Visible;
        _chipTimer.Stop(); _chipTimer.Start();
    }

    void StartTranslate(string text)
    {
        var s = _svc.Settings;
        if (!TranslateConfig.IsReady(s) || string.IsNullOrWhiteSpace(text)) return;
        if (TranslateConfig.NeedsConsent(s))
        {
            var answer = TranslateConsentWindow.Ask(this, TranslateConfig.ServiceName(s));
            if (answer == TranslateConsentWindow.Result.Cancel) return;
            if (answer == TranslateConsentWindow.Result.Always) { TranslateConfig.GiveConsent(s); _svc.Save(); }
        }
        new TranslateWindow(this, TranslateConfig.Create(TranslateHttp.Client, s), text, s.TranslateTarget, code => { s.TranslateTarget = code; _svc.Save(); }).Show();
    }
}

/// <summary>One shared HttpClient for translation: no automatic redirects (a redirect must never carry the key to another host).</summary>
static class TranslateHttp
{
    public static readonly System.Net.Http.HttpClient Client = Make();
    static System.Net.Http.HttpClient Make()
    {
        var c = new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("HezbClips");
        return c;
    }
}
