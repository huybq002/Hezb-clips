using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using HezbClips.Core.Video;

namespace HezbClips.App.Windows;

/// <summary>Basic video editor: cut out sections from anywhere, change speed (picture and sound), crop, mute. Preview plays the clip with
/// removed sections skipped; "Xuất video" writes a NEW file next to the original and never touches the original.
/// Every change to the edit list can be undone and gives visible feedback.</summary>
public sealed partial class VideoEditorWindow : Window
{
    /// <summary>Everything the user can change; each change replaces this whole value so undo is just going back to the old one.</summary>
    sealed record EditState(IReadOnlyList<(TimeSpan Start, TimeSpan End)> Cuts, double Speed, CropRect? Crop, bool Mute);

    static readonly Color Green = Color.FromRgb(46, 160, 67);

    readonly string _path;
    readonly VideoEditService _svc;
    readonly Action<string>? _onExported;
    readonly MediaElement _media = new() { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, ScrubbingEnabled = true, Stretch = Stretch.Uniform };
    readonly VideoCropOverlay _overlay = new();
    readonly VideoTimeline _timeline = new();
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(30) };
    readonly Grid _root = new() { Focusable = true };

    VideoInfo? _info;
    EditState _cur = new(Array.Empty<(TimeSpan, TimeSpan)>(), 1, null, false);
    TimeSpan _pos, _markIn = TimeSpan.MinValue, _markOut = TimeSpan.MinValue;
    bool _playing, _syncing, _exporting;
    double _frame = 1.0 / 30;

    // controls
    readonly Dictionary<string, Button> _actions = new();
    readonly Dictionary<Button, DispatcherTimer> _flashing = new();
    readonly Button _play = Btn("", "Phát / tạm dừng (Space)", "btnPlay");
    readonly TextBlock _time = new() { FontFamily = new FontFamily("Consolas"), FontSize = 14, Foreground = Ui.Brush("Text"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    readonly TextBlock _marks = new() { FontFamily = new FontFamily("Consolas"), FontSize = 12, Foreground = Ui.Brush("TextDim"), VerticalAlignment = VerticalAlignment.Center };
    readonly ComboBox _speed = new() { Width = 78, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 4), ToolTip = "Tốc độ phát của hình và tiếng" };
    readonly CheckBox _mute = new() { Content = "Tắt tiếng", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 10, 4), ToolTip = "Xuất video không có âm thanh (M)" };
    readonly System.Windows.Controls.Primitives.ToggleButton _cropToggle = new() { Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(10, 5, 10, 5), ToolTip = "Kéo một khung trên video để chỉ giữ phần đó (C)" };
    readonly WrapPanel _chips = new();
    readonly TextBlock _summary = new() { Foreground = Ui.Brush("Text"), FontSize = 14, FontWeight = FontWeights.SemiBold };
    readonly TextBlock _detail = new() { Foreground = Ui.Brush("TextDim"), FontSize = 12, TextWrapping = TextWrapping.Wrap };
    readonly ProgressBar _bar = new() { Height = 8, Maximum = 1, Width = 200, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    readonly TextBlock _percent = new() { Foreground = Ui.Brush("Text"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 10, 0), Visibility = Visibility.Collapsed, MinWidth = 36 };
    readonly Button _export, _cancel, _openFolder;
    readonly Border _hud = new() { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 9, 16, 9), Opacity = 0, IsHitTestVisible = false, Visibility = Visibility.Collapsed,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 22),
        Background = new SolidColorBrush(Color.FromArgb(235, 22, 24, 32)), Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.5 } };
    readonly TextBlock _hudIcon = new() { FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 9, 0), FontFamily = new FontFamily(Ui.IconFontName) };
    readonly TextBlock _hudText = new() { Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    readonly Border _cropBar = new()
    {
        Visibility = Visibility.Collapsed, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 72),
        CornerRadius = new CornerRadius(12), Padding = new Thickness(10), Background = new SolidColorBrush(Color.FromArgb(240, 22, 24, 32)),
        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 2, Opacity = 0.55 },
    };
    readonly TextBlock _cropSize = new() { Foreground = Brushes.White, FontFamily = new FontFamily("Consolas"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 14, 0) };

    static Button Btn(string text, string tip, string id, bool primary = false)
    {
        var b = new Button { Content = Ui.Content(text), ToolTip = tip, Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(10, 5, 10, 5), Tag = text };
        if (primary) b.Style = Ui.Style("PrimaryButton");
        AutomationProperties.SetAutomationId(b, id);
        return b;
    }

    public VideoEditorWindow(string path, string ffmpeg, VideoEncoder enc, Action<string>? onExported = null)
    {
        _path = path; _svc = new VideoEditService(ffmpeg, enc); _onExported = onExported;
        Title = "Hezb Clips — Sửa video · " + Path.GetFileName(path);
        Width = 1120; Height = 800; MinWidth = 860; MinHeight = 600;
        Icon = Ui.Logo("logo-light.png", 64); Background = Ui.Brush("Bg"); WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _export = Btn(" Xuất video", "Xuất thành file mới cạnh file gốc (Ctrl+E)", "btnExport", primary: true);
        _cancel = Btn(" Hủy", "Dừng xuất video", "btnCancel"); _cancel.Visibility = Visibility.Collapsed;
        _openFolder = Btn(" Mở thư mục", "Mở thư mục chứa video vừa xuất", "btnOpenFolder"); _openFolder.Visibility = Visibility.Collapsed;

        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < 4; i++) _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var top = BuildToolbar(); Grid.SetRow(top, 0); _root.Children.Add(top);
        var preview = BuildPreview(); Grid.SetRow(preview, 1); _root.Children.Add(preview);
        var transport = BuildTransport(); Grid.SetRow(transport, 2); _root.Children.Add(transport);
        _timeline.Margin = new Thickness(8, 0, 8, 0); Grid.SetRow(_timeline, 3); _root.Children.Add(_timeline);
        var chips = new Border { Child = new ScrollViewer { Content = _chips, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 78 }, Margin = new Thickness(16, 6, 16, 6), MinHeight = 30 };
        Grid.SetRow(chips, 4); _root.Children.Add(chips);
        var bottom = BuildExportBar(); Grid.SetRow(bottom, 5); _root.Children.Add(bottom);
        Content = _root;

        _timeline.SeekRequested += Seek;
        _tick.Tick += (_, _) => OnTick();
        PreviewKeyDown += OnKey;
        Closing += OnClosing;
        Closed += (_, _) => Shutdown();
        Loaded += async (_, _) => await LoadAsync();
    }

    // ---------- layout ----------

    UIElement BuildToolbar()
    {
        var wrap = new WrapPanel { Margin = new Thickness(12, 10, 12, 4) };
        void Sep() => wrap.Children.Add(new Border { Width = 1, Background = Ui.Brush("Border"), Margin = new Thickness(8, 4, 8, 8) });
        Button Act(string key, string text, string tip, string id, Action<Button> a, bool primary = false)
        {
            var b = Btn(text, tip, id, primary);
            b.Click += (_, _) => a(b); wrap.Children.Add(b); _actions[key] = b; return b;
        }
        Act("undo", "", "Hoàn tác (Ctrl+Z)", "btnUndo", _ => Undo());
        Act("redo", "", "Làm lại (Ctrl+Y)", "btnRedo", _ => Redo());
        Sep();
        Act("in", " Đặt điểm đầu (I)", "Đặt điểm đầu của đoạn cần cắt bỏ tại vị trí hiện tại (I)", "btnMarkIn", _ => SetMark(true));
        Act("out", " Đặt điểm cuối (O)", "Đặt điểm cuối của đoạn cần cắt bỏ tại vị trí hiện tại (O)", "btnMarkOut", _ => SetMark(false));
        Act("cut", " Cắt bỏ đoạn (Enter)", "Cắt bỏ đoạn giữa điểm đầu và điểm cuối (Enter)", "btnCut", b => AddCut(b), primary: true);
        Sep();
        wrap.Children.Add(new TextBlock { Text = "Tốc độ", Foreground = Ui.Brush("TextDim"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 4) });
        foreach (var s in VideoEditPlan.SpeedSteps) _speed.Items.Add(SpeedText(s));
        _speed.SelectedIndex = Array.IndexOf(VideoEditPlan.SpeedSteps, 1.0);
        AutomationProperties.SetAutomationId(_speed, "cmbSpeed");
        _speed.SelectionChanged += (_, _) => OnSpeedPicked();
        _speed.DropDownClosed += (_, _) => FocusRoot();
        wrap.Children.Add(_speed);
        AutomationProperties.SetAutomationId(_mute, "chkMute");
        _mute.Checked += (_, _) => OnMutePicked(); _mute.Unchecked += (_, _) => OnMutePicked();
        wrap.Children.Add(_mute);
        Sep();
        _cropToggle.Content = Ui.Content(" Cắt khung (C)");
        AutomationProperties.SetAutomationId(_cropToggle, "btnCrop");
        _cropToggle.Checked += (_, _) => { if (!_syncing) StartCrop(); };
        _cropToggle.Unchecked += (_, _) => { if (!_syncing) CancelCrop(true); };
        wrap.Children.Add(_cropToggle);
        Act("resetCrop", " Đặt lại khung", "Bỏ khung cắt, giữ toàn bộ khung hình", "btnResetCrop", _ => ResetCrop());
        return new Border { Child = wrap, BorderBrush = Ui.Brush("Border"), BorderThickness = new Thickness(0, 0, 0, 1) };
    }

    UIElement BuildPreview()
    {
        _media.MediaOpened += (_, _) => OnMediaOpened();
        _media.MediaEnded += (_, _) => { Pause(); Seek(_info?.Duration ?? _pos); };
        _media.MediaFailed += (_, e) => Hud("", "Không phát được video để xem trước (vẫn xuất được): " + e.ErrorException.Message, ok: false);
        _overlay.CropChanged += r => { _draft = r; UpdateCropBar(); };
        _overlay.DragEnded += UpdateCropBar;
        var applyCrop = new Button { Content = Ui.Content(" Áp dụng (Enter)"), Style = Ui.Style("PrimaryButton"), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetAutomationId(applyCrop, "btnCropApply");
        applyCrop.Click += (_, _) => ApplyCrop();
        var cancelCrop = new Button { Content = Ui.Content(" Hủy (Esc)"), Padding = new Thickness(14, 7, 14, 7) };
        AutomationProperties.SetAutomationId(cancelCrop, "btnCropCancel");
        cancelCrop.Click += (_, _) => CancelCrop(true);
        _cropBar.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _cropSize, applyCrop, cancelCrop } };
        _hud.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _hudIcon, _hudText } };

        var stage = new Grid { Background = new SolidColorBrush(Color.FromRgb(8, 9, 13)), Margin = new Thickness(12, 10, 12, 6), ClipToBounds = true };
        stage.Children.Add(_media); stage.Children.Add(_overlay); stage.Children.Add(_cropBar); stage.Children.Add(_hud);
        // a click on the picture plays / pauses it (not while dragging the crop frame)
        _media.MouseLeftButtonUp += (_, _) => { if (!_overlay.Editing) TogglePlay(); };
        return stage;
    }

    UIElement BuildTransport()
    {
        var row = new DockPanel { Margin = new Thickness(12, 2, 12, 2) };
        _play.Click += (_, _) => TogglePlay();
        row.Children.Add(_play);
        row.Children.Add(_time);
        DockPanel.SetDock(_marks, Dock.Right); row.Children.Insert(0, _marks);
        return row;
    }

    UIElement BuildExportBar()
    {
        var row = new DockPanel { Margin = new Thickness(16, 8, 16, 10) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(_openFolder); buttons.Children.Add(_bar); buttons.Children.Add(_percent); buttons.Children.Add(_cancel); buttons.Children.Add(_export);
        _export.Margin = new Thickness(6, 0, 0, 0); _cancel.Margin = new Thickness(0); _openFolder.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(buttons, Dock.Right); row.Children.Add(buttons);
        row.Children.Add(new StackPanel { Children = { _summary, _detail }, VerticalAlignment = VerticalAlignment.Center });
        _export.Click += (_, _) => _ = ExportAsync();
        _cancel.Click += (_, _) => _cts?.Cancel();
        _openFolder.Click += (_, _) => { if (_lastOutput is not null) System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{_lastOutput}\""); };
        return new Border { Child = row, BorderBrush = Ui.Brush("Border"), BorderThickness = new Thickness(0, 1, 0, 0) };
    }

    // ---------- loading and playback ----------

    async System.Threading.Tasks.Task LoadAsync()
    {
        SetEnabled(false);
        try
        {
            var info = await _svc.ProbeAsync(_path, default);
            if (info.Duration <= TimeSpan.Zero) throw new InvalidOperationException("không đọc được độ dài video");
            _info = info; _frame = info.Fps > 1 ? 1.0 / info.Fps : _frame;
            _timeline.Duration = info.Duration; _overlay.SourceSize = new Size(info.Width, info.Height);
            _mute.IsEnabled = info.HasAudio;
            if (!info.HasAudio) _mute.ToolTip = "Video này không có âm thanh";
            _media.Source = new Uri(_path);
            _media.Play(); _media.Pause(); // shows the first frame
            SetEnabled(true);
            Refresh();
            Hud("", "Sẵn sàng. Đặt điểm đầu (I) và điểm cuối (O) rồi Enter để cắt bỏ một đoạn.");
            _root.Focus();
        }
        catch (Exception ex)
        {
            Hud("", "Không mở được video: " + ex.Message, ok: false);
            Refresh();
        }
    }

    void OnMediaOpened()
    {
        if (_media.NaturalVideoWidth > 0 && _info is { } i && (i.Width != _media.NaturalVideoWidth || i.Height != _media.NaturalVideoHeight))
            _overlay.SourceSize = new Size(i.Width, i.Height); // the probe is authoritative: crop is in the file's pixels
        _media.SpeedRatio = _cur.Speed; _media.IsMuted = _cur.Mute;
    }

    void SetEnabled(bool on)
    {
        foreach (var b in _actions.Values) b.IsEnabled = on;
        _play.IsEnabled = _speed.IsEnabled = _cropToggle.IsEnabled = _export.IsEnabled = on;
        _mute.IsEnabled = on && (_info?.HasAudio ?? false);
        if (on) RefreshButtons();
    }

    void Seek(TimeSpan t)
    {
        if (_info is null) return;
        _pos = t < TimeSpan.Zero ? TimeSpan.Zero : t > _info.Duration ? _info.Duration : t;
        _media.Position = _pos;
        UpdatePlayhead();
    }

    void Pause()
    {
        if (!_playing) return;
        _playing = false; _media.Pause(); _tick.Stop();
        _play.Content = Ui.Content(""); _play.Tag = "";
        if (_info is not null) { _pos = _media.Position; UpdatePlayhead(); }
    }

    void TogglePlay()
    {
        if (_info is null || _exporting) return;
        if (_playing) { Pause(); return; }
        if (_pos >= _info.Duration - TimeSpan.FromMilliseconds(60)) Seek(TimeSpan.Zero);
        _playing = true; _media.Play(); _tick.Start();
        _play.Content = Ui.Content(""); _play.Tag = "";
    }

    /// <summary>While playing: follow the media clock, and jump over removed sections so the preview matches the exported result.</summary>
    void OnTick()
    {
        if (_info is null || !_playing) return;
        var p = _media.Position;
        foreach (var (s, e) in _cur.Cuts)
            if (p >= s && p < e)
            {
                if (e >= _info.Duration - TimeSpan.FromMilliseconds(30)) { Pause(); Seek(_info.Duration); return; }
                _media.Position = p = e; break;
            }
        _pos = p; UpdatePlayhead();
        if (p >= _info.Duration - TimeSpan.FromMilliseconds(30)) { Pause(); Seek(_info.Duration); }
    }

    void UpdatePlayhead()
    {
        _timeline.Position = _pos;
        _time.Text = FormatTime(_pos, true) + " / " + FormatTime(_info?.Duration ?? TimeSpan.Zero, true);
    }

    /// <summary>Give the keyboard back to the window (after a list or check box was used) so the shortcuts keep working.</summary>
    void FocusRoot() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Keyboard.Focus(_root));

    void Step(TimeSpan delta) { if (_info is null) return; Pause(); Seek(_pos + delta); }

    // ---------- marks, cuts ----------

    void SetMark(bool isIn)
    {
        if (_info is null) return;
        if (isIn) _markIn = _pos; else _markOut = _pos;
        UpdateMarks();
        Done(_actions[isIn ? "in" : "out"], isIn ? "Đã đặt đầu" : "Đã đặt cuối", (isIn ? "Điểm đầu: " : "Điểm cuối: ") + FormatTime(_pos, true));
    }

    void UpdateMarks()
    {
        _timeline.MarkIn = _markIn >= TimeSpan.Zero ? _markIn : null;
        _timeline.MarkOut = _markOut >= TimeSpan.Zero ? _markOut : null;
        var a = _markIn >= TimeSpan.Zero ? FormatTime(_markIn, true) : "—";
        var b = _markOut >= TimeSpan.Zero ? FormatTime(_markOut, true) : "—";
        _marks.Text = $"Đoạn cắt:  đầu {a}   cuối {b}";
    }

    void AddCut(Button? b)
    {
        if (_info is null) return;
        if (_markIn < TimeSpan.Zero || _markOut < TimeSpan.Zero) { Hud("", "Hãy đặt điểm đầu (I) và điểm cuối (O) của đoạn cần cắt bỏ trước", ok: false); return; }
        var s = _markIn; var e = _markOut;
        if (e <= s) { Hud("", "Điểm cuối phải sau điểm đầu", ok: false); return; }
        var next = Plan(_cur with { Cuts = _cur.Cuts.Append((s, e)).ToList() });
        if (next.KeptSegments(_info.Duration).Count == 0) { Hud("", "Không thể cắt bỏ toàn bộ video", ok: false); return; }
        var merged = next.MergedCuts(_info.Duration);
        Commit("cắt bỏ đoạn", _cur with { Cuts = merged });
        _markIn = _markOut = TimeSpan.MinValue; UpdateMarks();
        Done(b, "Đã cắt", $"Đã cắt bỏ {FormatTime(s, true)} – {FormatTime(e, true)} · độ dài mới {FormatTime(next.OutputDuration(_info.Duration), false)} (Ctrl+Z để hoàn tác)");
    }

    void RemoveCut(int index)
    {
        if (index < 0 || index >= _cur.Cuts.Count) return;
        var cut = _cur.Cuts[index];
        Commit("bỏ đoạn cắt", _cur with { Cuts = _cur.Cuts.Where((_, i) => i != index).ToList() });
        Hud("", $"Đã giữ lại đoạn {FormatTime(cut.Start, true)} – {FormatTime(cut.End, true)} (Ctrl+Z để cắt lại)");
    }

    // ---------- speed, mute ----------

    static string SpeedText(double s) => s == 1 ? "1x" : s.ToString("0.##", CultureInfo.InvariantCulture) + "x";

    void OnSpeedPicked()
    {
        if (_syncing || _speed.SelectedIndex < 0) return;
        var s = VideoEditPlan.SpeedSteps[_speed.SelectedIndex];
        if (s == _cur.Speed) return;
        Commit("đổi tốc độ", _cur with { Speed = s });
        var len = _info is null ? "" : $" · độ dài mới {FormatTime(Plan(_cur).OutputDuration(_info.Duration), false)}";
        Hud("", $"Tốc độ {SpeedText(s)} cho cả hình và tiếng{len}");
        FocusRoot();
    }

    void OnMutePicked()
    {
        if (_syncing) return;
        var m = _mute.IsChecked == true;
        Commit(m ? "tắt tiếng" : "bật tiếng", _cur with { Mute = m });
        Hud(m ? "" : "", m ? "Video xuất ra sẽ không có tiếng" : "Giữ nguyên tiếng");
        FocusRoot();
    }

    // ---------- shared helpers ----------

    VideoEditPlan Plan(EditState s) => new() { Cuts = s.Cuts, Speed = s.Speed, Crop = s.Crop, Mute = s.Mute };

    /// <summary>"1:05", "1:02:03"; precise adds hundredths: "1:05.25".</summary>
    internal static string FormatTime(TimeSpan t, bool precise)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        var cs = (long)Math.Round(t.TotalSeconds * 100);
        if (!precise) cs = (long)Math.Round(t.TotalSeconds) * 100;
        var total = cs / 100; var h = total / 3600; var m = total / 60 % 60; var s = total % 60;
        var main = h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m}:{s:00}";
        return precise ? $"{main}.{cs % 100:00}" : main;
    }

    // ---------- feedback ----------

    /// <summary>Bubble over the picture: icon + message, fades by itself. ok=false shows it in red.</summary>
    void Hud(string glyph, string text, bool ok = true)
    {
        _hudIcon.Text = glyph; _hudIcon.Foreground = new SolidColorBrush(ok ? Color.FromRgb(86, 211, 100) : Color.FromRgb(255, 123, 114));
        _hudText.Text = text;
        _hud.Visibility = Visibility.Visible;
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(130))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(130 + 2600))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(130 + 2600 + 350))));
        fade.Completed += (_, _) => { if (_hud.Opacity < 0.01) _hud.Visibility = Visibility.Collapsed; };
        _hud.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Make the button itself show that it worked: green, check mark and short text, then back to normal.</summary>
    void Flash(Button b, string doneText)
    {
        if (_flashing.TryGetValue(b, out var running)) running.Stop();
        var original = b.Tag as string ?? "";
        var prevBg = b.Background; var prevFg = b.Foreground;
        b.Content = Ui.Content(" " + doneText);
        b.Background = new SolidColorBrush(Green); b.Foreground = Brushes.White;
        b.RenderTransformOrigin = new Point(0.5, 0.5);
        var st = new ScaleTransform(1, 1); b.RenderTransform = st;
        var pulse = new DoubleAnimation(1, 1.1, TimeSpan.FromMilliseconds(110)) { AutoReverse = true };
        st.BeginAnimation(ScaleTransform.ScaleXProperty, pulse); st.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
        t.Tick += (_, _) =>
        {
            t.Stop(); _flashing.Remove(b);
            b.Content = Ui.Content(original); b.Background = prevBg; b.Foreground = prevFg;
        };
        _flashing[b] = t; t.Start();
    }

    void Done(Button? b, string buttonText, string message)
    {
        if (b is not null) Flash(b, buttonText);
        Hud("", message);
    }

    // ---------- keyboard ----------

    void OnKey(object s, KeyEventArgs e)
    {
        if (_exporting) return;
        if (_speed.IsDropDownOpen) return; // arrows / Enter belong to the open list
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (ctrl)
        {
            switch (key)
            {
                case Key.Z when shift: Redo(); break;
                case Key.Z: Undo(); break;
                case Key.Y: Redo(); break;
                case Key.E: _ = ExportAsync(); break;
                default: return;
            }
            e.Handled = true; return;
        }
        var step = shift ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(_frame);
        switch (key)
        {
            case Key.Space: TogglePlay(); break;
            case Key.I: SetMark(true); break;
            case Key.O: SetMark(false); break;
            case Key.Enter when _overlay.Editing: ApplyCrop(); break;
            case Key.Enter: AddCut(_actions["cut"]); break;
            case Key.Escape when _overlay.Editing: CancelCrop(true); break;
            case Key.C: if (_cropToggle.IsEnabled) { if (_overlay.Editing) CancelCrop(true); else StartCrop(); } break;
            case Key.M: if (_mute.IsEnabled) _mute.IsChecked = _mute.IsChecked != true; break;
            case Key.Left: Step(-step); break;
            case Key.Right: Step(step); break;
            case Key.Home: Pause(); Seek(TimeSpan.Zero); break;
            case Key.End: Pause(); Seek(_info?.Duration ?? TimeSpan.Zero); break;
            default: return;
        }
        e.Handled = true;
    }
}
