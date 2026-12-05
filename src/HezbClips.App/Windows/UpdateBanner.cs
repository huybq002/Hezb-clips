using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using HezbClips.Core.Localization;

namespace HezbClips.App.Windows;

/// <summary>Non-modal strip at the top of the main window: "Có bản X", the first lines of the notes and the three choices.</summary>
public sealed class UpdateBanner : Border
{
    readonly UpdateFlow _flow;
    readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = Ui.Brush("Text") };
    readonly TextBlock _notes = new() { FontSize = 12, Foreground = Ui.Brush("TextDim"), TextWrapping = TextWrapping.Wrap, MaxHeight = 54, Margin = new Thickness(0, 2, 0, 0) };
    readonly TextBlock _status = new() { FontSize = 12, Foreground = Ui.Brush("TextDim"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    readonly ProgressBar _bar = new() { Height = 6, Maximum = 1, Margin = new Thickness(0, 6, 0, 0) };
    readonly Button _update = Btn(Loc.T("Cập nhật"), "UpdateNow", primary: true), _skip = Btn(Loc.T("Bỏ qua bản này"), "UpdateSkip"),
        _later = Btn(Loc.T("Nhắc sau"), "UpdateLater"), _cancel = Btn(Loc.T("Hủy"), "UpdateCancel");

    static Button Btn(string text, string id, bool primary = false)
    {
        var b = new Button { Content = text, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 5, 12, 5) };
        if (primary) b.Style = Ui.Style("PrimaryButton");
        AutomationProperties.SetAutomationId(b, id);
        return b;
    }

    public UpdateBanner(UpdateFlow flow)
    {
        _flow = flow;
        Background = Ui.Brush("Surface"); BorderBrush = Ui.Brush("Accent"); BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(10); Padding = new Thickness(14, 10, 14, 10); Margin = new Thickness(20, 0, 20, 10);
        AutomationProperties.SetAutomationId(this, "UpdateBanner");

        var text = new StackPanel();
        text.Children.Add(_title); text.Children.Add(_notes); text.Children.Add(_bar); text.Children.Add(_status);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(_update); buttons.Children.Add(_skip); buttons.Children.Add(_later); buttons.Children.Add(_cancel);
        var row = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Right); row.Children.Add(buttons); row.Children.Add(text);
        Child = row;

        _update.Click += async (_, _) =>
        {
            if (_flow.Pending is not { } info) return;
            try { await _flow.InstallAsync(info); } catch (Exception) { /* the flow put the reason in Status */ }
        };
        _skip.Click += (_, _) => _flow.Skip();
        _later.Click += (_, _) => _flow.Later();
        _cancel.Click += (_, _) => _flow.Cancel();

        Loaded += (_, _) => { _flow.Changed += Refresh; Refresh(); };
        Unloaded += (_, _) => _flow.Changed -= Refresh;
    }

    void Refresh()
    {
        var info = _flow.Pending;
        Visibility = info is null ? Visibility.Collapsed : Visibility.Visible;
        if (info is null) return;
        _title.Text = Loc.T("Có bản {0}", info.Version);
        var notes = string.Join("\n", info.Notes.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(3));
        _notes.Text = notes.Length > 240 ? notes[..240] + "…" : notes;
        _notes.Visibility = notes.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _bar.Visibility = _flow.Busy ? Visibility.Visible : Visibility.Collapsed; _bar.Value = _flow.Progress;
        _status.Text = _flow.Recording && !_flow.Busy ? Loc.T("Đang quay: cập nhật sau khi dừng quay.") : _flow.Status;
        _status.Visibility = _status.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _update.IsEnabled = !_flow.Busy && !_flow.Recording; _skip.IsEnabled = _later.IsEnabled = !_flow.Busy;
        _cancel.Visibility = _flow.Busy ? Visibility.Visible : Visibility.Collapsed;
    }
}
