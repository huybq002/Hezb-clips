using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using HezbClips.Core.Documents;
using HezbClips.Core.Localization;

namespace HezbClips.App.Windows;

/// <summary>Modal "make a PDF from these images" dialog: page order, page size, margin, quality, page numbers, title; then a
/// progress bar with Cancel, and buttons to open the file or its folder.</summary>
public sealed class PdfExportWindow : Window
{
    readonly string _outputDir;
    readonly ListBox _list = new() { Height = 190, MinWidth = 420 };
    readonly ComboBox _size = new(), _margin = new(), _quality = new();
    readonly CheckBox _numbers = new() { Content = Loc.T("Đánh số trang") };
    readonly TextBox _title = new();
    readonly ProgressBar _bar = new() { Height = 8, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
    readonly TextBlock _status = new() { Foreground = Ui.Brush("TextDim"), FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, Margin = new Thickness(0, 6, 0, 0) };
    readonly Button _create, _cancel, _openFile = new(), _openDir = new(), _up, _down, _remove;
    readonly StackPanel _doneRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    readonly List<string> _paths;
    CancellationTokenSource? _cts;
    string? _result;

    /// <summary>Raised on the UI thread with the page count when a PDF was written.</summary>
    public int PagesCreated { get; private set; }

    PdfExportWindow(IEnumerable<string> paths, string outputDir, int ignoredNonImages)
    {
        _outputDir = outputDir; _paths = paths.ToList();
        Title = Loc.T("Xuất PDF"); SizeToContent = SizeToContent.WidthAndHeight; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        Background = Ui.Brush("Bg"); Foreground = Ui.Brush("Text"); Icon = Ui.Logo("logo-light.png", 64);

        _up = SmallButton("", Loc.T("Lên"), () => Move(-1));
        _down = SmallButton("", Loc.T("Xuống"), () => Move(1));
        _remove = SmallButton("", Loc.T("Bỏ khỏi PDF"), RemoveSelected);
        FillList(0);
        _list.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Delete) { RemoveSelected(); e.Handled = true; } };

        _size.Items.Add(Loc.T("Kích thước gốc")); _size.Items.Add("A4"); _size.Items.Add("Letter"); _size.SelectedIndex = 1;
        _margin.Items.Add(Loc.T("Không lề")); _margin.Items.Add("10 mm"); _margin.Items.Add("20 mm"); _margin.SelectedIndex = 1;
        _quality.Items.Add(Loc.T("Nhỏ gọn (60)")); _quality.Items.Add(Loc.T("Cân bằng (80)")); _quality.Items.Add(Loc.T("Chất lượng cao (95)")); _quality.SelectedIndex = 1;
        _title.Text = Loc.T("Báo cáo ảnh chụp màn hình");

        var side = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
        side.Children.Add(_up); side.Children.Add(_down); side.Children.Add(_remove);
        var listRow = new DockPanel();
        DockPanel.SetDock(side, Dock.Right); listRow.Children.Add(side); listRow.Children.Add(_list);

        var form = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int row = 0;
        void Row(string label, FrameworkElement c)
        {
            form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = Ui.Label(label, dim: true); l.VerticalAlignment = VerticalAlignment.Center; l.Margin = new Thickness(0, 0, 14, 8);
            c.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetRow(l, row); Grid.SetRow(c, row); Grid.SetColumn(c, 1);
            form.Children.Add(l); form.Children.Add(c); row++;
        }
        Row(Loc.T("Khổ trang"), _size); Row(Loc.T("Lề"), _margin); Row(Loc.T("Chất lượng ảnh"), _quality); Row(Loc.T("Tiêu đề"), _title);

        _create = new Button { Content = Loc.T("Tạo PDF"), IsDefault = true, Style = Ui.Style("PrimaryButton"), Padding = new Thickness(20, 7, 20, 7), Margin = new Thickness(0, 0, 8, 0) };
        _cancel = new Button { Content = Loc.T("Đóng"), Padding = new Thickness(16, 7, 16, 7) };
        _create.Click += async (_, _) => await RunAsync();
        // while exporting this button cancels the export; otherwise it closes the dialog (Esc does the same)
        _cancel.Click += (_, _) => { if (_cts is { } c) c.Cancel(); else Close(); };
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { _cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); e.Handled = true; } };
        _openFile.Content = Ui.Content(Loc.T(" Mở file")); _openFile.Margin = new Thickness(0, 0, 8, 0); _openFile.Padding = new Thickness(12, 6, 12, 6);
        _openDir.Content = Ui.Content(Loc.T(" Mở thư mục")); _openDir.Padding = new Thickness(12, 6, 12, 6);
        _openFile.Click += (_, _) => { if (_result is not null) try { Process.Start(new ProcessStartInfo(_result) { UseShellExecute = true }); } catch (Exception) { } };
        _openDir.Click += (_, _) => { if (_result is not null) try { Process.Start("explorer.exe", $"/select,\"{_result}\""); } catch (Exception) { } };
        _doneRow.Children.Add(_openFile); _doneRow.Children.Add(_openDir);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(_create); buttons.Children.Add(_cancel);

        var col = new StackPanel { Margin = new Thickness(20) };
        col.Children.Add(Ui.Label(Loc.T("Thứ tự trang (dùng nút Lên/Xuống để sắp xếp):"), dim: true));
        _list.Margin = new Thickness(0, 6, 0, 0);
        col.Children.Add(listRow); col.Children.Add(form);
        _numbers.Margin = new Thickness(0, 0, 0, 0); col.Children.Add(_numbers);
        if (ignoredNonImages > 0) col.Children.Add(new TextBlock { Text = Loc.T("Bỏ qua {0} video/GIF", ignoredNonImages), Foreground = Ui.Brush("Accent"), FontSize = 12, Margin = new Thickness(0, 8, 0, 0) });
        col.Children.Add(_bar); col.Children.Add(_status); col.Children.Add(_doneRow); col.Children.Add(buttons);
        Content = col;
        UpdateButtons();
        _list.SelectionChanged += (_, _) => UpdateButtons();
        Closing += (_, e) => { if (_cts is not null) { _cts.Cancel(); e.Cancel = true; } }; // let the export finish cancelling first
    }

    Button SmallButton(string glyph, string tip, Action click)
    {
        var b = new Button { Content = Ui.Glyph(glyph, 14), ToolTip = tip, Width = 34, Height = 32, Margin = new Thickness(0, 0, 0, 6), Padding = new Thickness(0) };
        b.Click += (_, _) => click();
        return b;
    }

    void FillList(int select)
    {
        _list.Items.Clear();
        foreach (var p in _paths) _list.Items.Add(Path.GetFileName(p));
        if (_paths.Count > 0) _list.SelectedIndex = Math.Clamp(select, 0, _paths.Count - 1);
        UpdateButtons();
    }

    void UpdateButtons()
    {
        var i = _list.SelectedIndex; var busy = _cts is not null;
        _up.IsEnabled = !busy && i > 0; _down.IsEnabled = !busy && i >= 0 && i < _paths.Count - 1; _remove.IsEnabled = !busy && i >= 0;
        _create.IsEnabled = !busy && _paths.Count > 0;
    }

    void Move(int d)
    {
        var i = _list.SelectedIndex; var j = i + d;
        if (i < 0 || j < 0 || j >= _paths.Count) return;
        (_paths[i], _paths[j]) = (_paths[j], _paths[i]);
        FillList(j); _list.Focus();
    }

    void RemoveSelected()
    {
        var i = _list.SelectedIndex;
        if (_cts is not null || i < 0) return;
        _paths.RemoveAt(i); FillList(i);
    }

    PdfOptions Options() => new(
        _size.SelectedIndex switch { 1 => PdfPageSize.A4, 2 => PdfPageSize.Letter, _ => PdfPageSize.Original },
        _margin.SelectedIndex switch { 1 => 10, 2 => 20, _ => 0 },
        _quality.SelectedIndex switch { 0 => 60, 2 => 95, _ => 80 },
        _numbers.IsChecked == true, string.IsNullOrWhiteSpace(_title.Text) ? null : _title.Text.Trim());

    async Task RunAsync()
    {
        var files = _paths.ToList(); var opts = Options();
        var path = PdfExporter.NextOutputPath(_outputDir, DateTime.Now, File.Exists);
        _cts = new CancellationTokenSource(); var ct = _cts.Token;
        _cancel.Content = Loc.T("Hủy"); _doneRow.Visibility = Visibility.Collapsed;
        _bar.Value = 0; _bar.Visibility = Visibility.Visible; _status.Text = Loc.T("Đang tạo PDF… {0}/{1}", 0, files.Count);
        _size.IsEnabled = _margin.IsEnabled = _quality.IsEnabled = _numbers.IsEnabled = _title.IsEnabled = _list.IsEnabled = false;
        UpdateButtons();
        try
        {
            var res = await Task.Run(() => PdfExporter.Export(files, path, opts,
                (d, t) => Dispatcher.BeginInvoke(() => { _bar.Maximum = t; _bar.Value = d; _status.Text = Loc.T("Đang tạo PDF… {0}/{1}", d, t); }), ct));
            _result = res.Path; PagesCreated = res.Pages;
            _status.Text = Loc.T("Đã tạo PDF ({0} trang)", res.Pages) + (res.Skipped.Count > 0
                ? "\n" + Loc.T("Bỏ qua {0} ảnh không đọc được: {1}", res.Skipped.Count, string.Join(", ", res.Skipped.Select(s => Path.GetFileName(s.File)))) : "");
            _doneRow.Visibility = Visibility.Visible;
            Toast.Show(Loc.T("Đã tạo PDF ({0} trang)", res.Pages));
        }
        catch (OperationCanceledException) { _status.Text = Loc.T("Đã hủy."); _bar.Visibility = Visibility.Collapsed; }
        catch (Exception ex) { _status.Text = Loc.T("Không tạo được PDF: ") + ex.Message; _bar.Visibility = Visibility.Collapsed; }
        finally
        {
            _cts.Dispose(); _cts = null; _cancel.Content = Loc.T("Đóng");
            _size.IsEnabled = _margin.IsEnabled = _quality.IsEnabled = _numbers.IsEnabled = _title.IsEnabled = _list.IsEnabled = true;
            UpdateButtons();
        }
    }

    /// <summary>Opens the dialog for <paramref name="paths"/> (image files in the wanted order). Returns the number of pages
    /// created (0 when nothing was made). <paramref name="ignoredNonImages"/> is shown as "skipped N videos/GIFs".</summary>
    public static int Show(Window? owner, IEnumerable<string> paths, string outputDir, int ignoredNonImages = 0)
    {
        var w = new PdfExportWindow(paths, outputDir, ignoredNonImages) { Owner = owner };
        w.ShowDialog();
        return w.PagesCreated;
    }
}
