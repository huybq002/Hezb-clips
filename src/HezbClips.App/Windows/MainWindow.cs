using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HezbClips.Core.Hotkeys;
using HezbClips.Core.Settings;
using HezbClips.Core.Localization;

namespace HezbClips.App.Windows;

public sealed record MainActions(Action Region, Action Full, Action Window, Action Delay, Action CopyRegion, Action Pin, Action Scroll, Action Picker, Action Ruler,
    Action Record, Action Gif, Action<string> Edit, Action<string> PinFile, Action<AppSettings> Save, Action Redetect, Action<AppTheme> Theme);

/// <summary>Main app window: quick capture buttons on top, the media library below, and a gear button
/// that swaps the library for the settings sections.</summary>
public sealed class MainWindow : Window
{
    readonly LibraryView _library;
    readonly SettingsView _settings;
    readonly ContentControl _body = new();
    readonly Button _gear = new() { Content = Ui.Glyph("\uE713", 16), ToolTip = Loc.T("Cài đặt"), Style = Ui.Style("IconButton") };
    readonly TextBlock _title = new() { FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Ui.Brush("Text"), VerticalAlignment = VerticalAlignment.Center };
    bool _inSettings;
    readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 10, 0) };
    readonly WrapPanel _tools = new() { Margin = new Thickness(20, 0, 20, 10) };
    readonly MainActions _a;
    readonly Action? _settingsOpened;

    public MainWindow(AppSettings s, string? ffmpeg, string dataDir, IReadOnlyList<HotkeyFailure> failures, MainActions a, Func<AppSettings, Action<Action>, UIElement>? advanced = null, Action? settingsOpened = null)
    {
        _a = a; _settingsOpened = settingsOpened;
        Title = "Hezb Clips"; Width = 1040; Height = 700; MinWidth = 760; MinHeight = 480;
        Icon = Ui.Logo("logo-light.png", 64); Background = Ui.Brush("Bg"); WindowStartupLocation = WindowStartupLocation.CenterScreen;
        _library = new LibraryView(s.OutputDir, ffmpeg, dataDir, a.Edit, a.PinFile);
        _settings = new SettingsView(s, failures, a.Save, a.Redetect, a.Theme, advanced);

        var header = new DockPanel { Margin = new Thickness(20, 16, 20, 12) };
        var logo = new Ui.LogoImage { Width = 36, Height = 36, Margin = new Thickness(0, 0, 10, 0) };
        _title.Text = "Hezb Clips";
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(logo); left.Children.Add(_title);
        DockPanel.SetDock(left, Dock.Left); header.Children.Add(left);

        _gear.Click += (_, _) => { if (_inSettings) ShowLibrary(); else ShowSettings(); };
        DockPanel.SetDock(_gear, Dock.Right); header.Children.Add(_gear);

        DockPanel.SetDock(_actions, Dock.Right); header.Children.Add(_actions);
        header.Children.Add(new Border()); // fills the gap

        // second row: the other capture functions, each with its own hotkey
        var tools = _tools;
        UpdateHotkeys(s);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        DockPanel.SetDock(tools, Dock.Top); root.Children.Add(tools);
        _body.Margin = new Thickness(20, 0, 20, 16);
        root.Children.Add(_body);
        Content = root;

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.F5 && !_inSettings) _library.Reload();
            else if (e.Key == Key.Escape && _inSettings) ShowLibrary();
        };
        Activated += (_, _) => { if (!_inSettings) _library.Reload(); };
        ShowLibrary();
    }

    /// <summary>Rebuild the capture buttons so their hotkey labels match the saved settings.</summary>
    public void UpdateHotkeys(AppSettings s)
    {
        _actions.Children.Clear();
        _actions.Children.Add(Action("\uE7A8", Loc.T("Chụp vùng"), s.HotkeyRegionShot, _a.Region, primary: true));
        _actions.Children.Add(Action("\uE7F4", Loc.T("Toàn màn hình"), s.HotkeyFullShot, _a.Full));
        _actions.Children.Add(Action("\uE7C8", Loc.T("Quay video"), s.HotkeyRecord, _a.Record));
        _actions.Children.Add(Action("GIF", Loc.T("Quay GIF"), s.HotkeyGif, _a.Gif));
        _tools.Children.Clear();
        _tools.Children.Add(new TextBlock { Text = Loc.T("Công cụ nhanh"), Foreground = Ui.Brush("TextDim"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 4) });
        _tools.Children.Add(Chip("\uE8A7", Loc.T("Cửa sổ"), Loc.T("Chụp cửa sổ đang focus"), s.HotkeyWindowShot, _a.Window));
        _tools.Children.Add(Chip("\uE916", Loc.T("Chụp trễ"), Loc.T("Đếm ngược {0} giây rồi chụp toàn màn hình", s.DelaySeconds), s.HotkeyDelayShot, _a.Delay));
        _tools.Children.Add(Chip("\uE718", Loc.T("Chụp & ghim"), Loc.T("Chụp vùng và ghim lên màn hình"), s.HotkeyPinShot, _a.Pin));
        _tools.Children.Add(Chip("\uE70D", Loc.T("Cuộn trang"), Loc.T("Chụp trang dài bằng cách tự cuộn"), s.HotkeyScroll, _a.Scroll));
        _tools.Children.Add(Chip("\uEF3C", Loc.T("Chọn màu"), Loc.T("Lấy màu của một điểm ảnh trên màn hình"), s.HotkeyColorPicker, _a.Picker));
        _tools.Children.Add(Chip("\uE7C9", Loc.T("Thước đo"), Loc.T("Đo khoảng cách bằng điểm ảnh trên màn hình"), s.HotkeyRuler, _a.Ruler));
    }

    static Button Chip(string icon, string text, string tip, string hotkey, Action click)
    {
        var b = new Button { Content = Ui.Content($"{icon} {text}", 13), Margin = new Thickness(0, 0, 6, 4), Padding = new Thickness(11, 4, 11, 4), FontSize = 12, ToolTip = $"{tip} ({hotkey})" };
        b.Click += (_, _) => click();
        return b;
    }

    static Button Action(string icon, string text, string hotkey, Action click, bool primary = false)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        var ic = Ui.Glyph(icon, 16); ic.Margin = new Thickness(0, 0, 9, 0); content.Children.Add(ic);
        var col = new StackPanel();
        col.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.SemiBold });
        col.Children.Add(new TextBlock { Text = hotkey, FontSize = 10, Opacity = 0.7 });
        content.Children.Add(col);
        var b = new Button { Content = content, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(14, 6, 14, 6), ToolTip = $"{text} ({hotkey})" };
        if (primary) b.Style = Ui.Style("PrimaryButton");
        b.Click += (_, _) => click();
        return b;
    }

    public void ShowLibrary()
    {
        _inSettings = false; _body.Content = _library; _gear.Content = Ui.Glyph("\uE713", 16); _gear.ToolTip = Loc.T("Cài đặt");
        _library.Reload();
    }

    public void ShowSettings(string? section = null)
    {
        _inSettings = true; _body.Content = _settings; _gear.Content = Ui.Glyph("\uE711", 14); _gear.ToolTip = Loc.T("Đóng cài đặt (Esc)");
        if (section is not null) _settings.ShowSection(section);
        _settingsOpened?.Invoke();
    }

    public void RefreshLibrary() => _library.Reload();
    public void SetFolder(string dir) => _library.SetFolder(dir);
}
