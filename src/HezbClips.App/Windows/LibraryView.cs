using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using HezbClips.Core.Documents;
using HezbClips.Core.Output;
using Microsoft.VisualBasic.FileIO;
using HezbClips.Core.Localization;

namespace HezbClips.App.Windows;

/// <summary>Gallery of everything captured: images, videos, GIFs. Click a card to open it;
/// card buttons: open, show in folder, copy, edit (images), delete (recycle bin). Ctrl+click / Shift+click select several cards
/// (selection bar: export to PDF, delete, clear).</summary>
public sealed class LibraryView : DockPanel
{
    readonly string _thumbCache;
    readonly LibraryMetaStore _meta;
    readonly TextBox _search = new() { Width = 200, Margin = new Thickness(6, 0, 0, 0), ToolTip = Loc.T("Tìm theo tên file hoặc #thẻ") };
    readonly TextBlock _searchHint = new() { Text = Loc.T("Tìm tên hoặc #thẻ"), Foreground = Ui.Brush("Disabled"), FontSize = 13, IsHitTestVisible = false, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
    bool _starOnly;
    // cached directory scan + folder watcher: the disk is only re-read when something really changed
    IReadOnlyList<MediaItem> _all = Array.Empty<MediaItem>();
    bool _cleaned;
    List<MediaItem> _shown = new();
    int _built;                       // how many of _shown already have a card
    const int Batch = 30;             // cards are created in batches while scrolling, not all at once
    bool _dirty = true;
    FileSystemWatcher? _watcher;
    readonly System.Windows.Threading.DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(220) };
    readonly System.Windows.Threading.DispatcherTimer _watchTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    ScrollViewer? _scroll;
    readonly string? _ffmpeg;
    readonly Action<string>? _edit, _pin;
    readonly WrapPanel _grid = new() { Margin = new Thickness(-6, 4, 0, 12) };
    readonly TextBlock _summary = new() { Foreground = Ui.Brush("TextDim"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _empty = new() { Text = Loc.T("Chưa có gì ở đây.\nChụp hoặc quay để bắt đầu."), Foreground = Ui.Brush("TextDim"), FontSize = 14, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 80, 0, 0), Visibility = Visibility.Collapsed };
    readonly List<ToggleButton> _chips = new();
    MediaKind? _filter;
    int _version;
    // multi-selection: model + the live card visuals (rebuilt together with the cards)
    readonly SelectionModel _sel = new();
    readonly Dictionary<string, (Border Card, Border Check)> _cards = new(StringComparer.OrdinalIgnoreCase);
    readonly Border _selBar = new() { Background = Ui.Brush("Surface"), BorderBrush = Ui.Brush("Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
    readonly TextBlock _selText = new() { Foreground = Ui.Brush("Text"), FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };

    string _dirValue;
    string _dir => _dirValue;

    /// <summary>Point the gallery at another folder (after Settings changed it).</summary>
    public void SetFolder(string dir) { _dirValue = dir; Watch(); Invalidate(); }

    public LibraryView(string outputDir, string? ffmpeg, string dataDir, Action<string>? edit, Action<string>? pin = null)
    {
        _dirValue = outputDir; _ffmpeg = ffmpeg; _thumbCache = Path.Combine(dataDir, "thumbs"); _edit = edit; _pin = pin;
        _meta = new LibraryMetaStore(Path.Combine(dataDir, "library.json"));

        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        var openDir = new Button { Content = Ui.Content(Loc.T("\uE838 Mở thư mục")), Margin = new Thickness(8, 0, 0, 0) };
        openDir.Click += (_, _) => { try { Directory.CreateDirectory(_dir); Process.Start("explorer.exe", $"\"{_dir}\""); } catch (Exception) { } };
        var refresh = new Button { Content = Ui.Glyph("\uE72C"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(10, 6, 10, 6), ToolTip = Loc.T("Làm mới (F5)") };
        refresh.Click += (_, _) => Invalidate();
        right.Children.Add(_summary); right.Children.Add(openDir); right.Children.Add(refresh);
        DockPanel.SetDock(right, Dock.Right);
        var chips = new StackPanel { Orientation = Orientation.Horizontal };
        void Chip(string text, MediaKind? kind)
        {
            var c = new ToggleButton { Content = Ui.Content(text), Margin = new Thickness(0, 0, 6, 0), IsChecked = kind is null };
            c.Click += (_, _) => { _filter = kind; foreach (var o in _chips) o.IsChecked = o == c; Rebuild(); };
            _chips.Add(c); chips.Children.Add(c);
        }
        Chip(Loc.T("Tất cả"), null); Chip(Loc.T("\uE91B Ảnh"), MediaKind.Image); Chip("\uE714 Video", MediaKind.Video); Chip("GIF", MediaKind.Gif);
        var starChip = new ToggleButton { Content = Ui.Content(Loc.T("\uE734 Gắn sao")), Margin = new Thickness(0, 0, 6, 0), ToolTip = Loc.T("Chỉ hiện file đã gắn sao") };
        starChip.Click += (_, _) => { _starOnly = starChip.IsChecked == true; Rebuild(); };
        chips.Children.Add(starChip);
        var searchBox = new Grid(); searchBox.Children.Add(_search); searchBox.Children.Add(_searchHint);
        _search.TextChanged += (_, _) =>
        {
            _searchHint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _searchTimer.Stop(); _searchTimer.Start(); // rebuild once the user pauses typing
        };
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); Rebuild(); };
        _watchTimer.Tick += (_, _) => { _watchTimer.Stop(); if (IsVisible) Reload(); };
        chips.Children.Add(searchBox);
        bar.Children.Add(right); bar.Children.Add(chips);

        var body = new Grid();
        _scroll = new ScrollViewer { Content = _grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        // near the bottom (or the window is taller than what is built): create the next batch of cards
        _scroll.ScrollChanged += (_, e) =>
        {
            if (_built < _shown.Count && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 700) AddBatch();
        };
        body.Children.Add(_scroll);
        body.Children.Add(_empty);
        BuildSelectionBar();
        Focusable = true;
        PreviewKeyDown += OnKey;
        SetDock(bar, Dock.Top); Children.Add(bar); SetDock(_selBar, Dock.Bottom); Children.Add(_selBar); Children.Add(body);
        Loaded += (_, _) => { Watch(); Reload(); };
        Unloaded += (_, _) => { _watcher?.Dispose(); _watcher = null; };
    }

    void Watch()
    {
        _watcher?.Dispose(); _watcher = null;
        try
        {
            if (!Directory.Exists(_dir)) return;
            var w = new FileSystemWatcher(_dir) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size, EnableRaisingEvents = true };
            void Changed(object? _, EventArgs __) => Dispatcher.BeginInvoke(() => { _dirty = true; _watchTimer.Stop(); _watchTimer.Start(); });
            w.Created += Changed; w.Deleted += Changed; w.Renamed += Changed; w.Changed += Changed;
            _watcher = w;
        }
        catch (Exception) { _watcher = null; } // network share etc.: fall back to scanning on every Reload
    }

    /// <summary>Force a fresh read of the folder and redraw.</summary>
    void Invalidate() { _dirty = true; _grid.Tag = null; Reload(); }

    /// <summary>Redraw from the cached scan (filters, stars, tags changed).</summary>
    void Repaint() { _grid.Tag = null; Rebuild(); }

    /// <summary>Show current folder contents. Cheap when nothing changed (the watcher tells us).</summary>
    public void Reload()
    {
        if (_dirty || _watcher is null)
        {
            _all = LibraryScanner.Scan(_dir);
            _dirty = false;
            if (!_cleaned)
            {
                _cleaned = true; // once per session: drop stars/tags of deleted files and old thumbnails
                _meta.PruneMissing(_all.Select(i => i.Path).ToList());
                var cache = _thumbCache;
                _ = Task.Run(() => Thumbnails.CleanCache(cache, TimeSpan.FromDays(60)));
            }
        }
        Rebuild();
    }

    void Rebuild()
    {
        _shown = LibraryQuery.Filter(_all, _meta, _search.Text, _starOnly, _filter).ToList();
        _summary.Text = _shown.Count == _all.Count ? Loc.T("{0} mục · {1}", _all.Count, FormatSize(_all.Sum(i => i.Size))) : Loc.T("{0}/{1} mục", _shown.Count, _all.Count);
        _empty.Visibility = _shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _sel.Retain(_shown.Select(i => i.Path).ToList()); // filtered-out or deleted files leave the selection
        var sig = _filter + ":" + _starOnly + ":" + _search.Text + ":" + _shown.Count + ":" + (_shown.Count > 0 ? _shown[0].Path + _shown[0].Modified.Ticks + _shown[^1].Path : "") + ":" + _all.Count;
        if (_grid.Tag as string == sig) { UpdateSelection(); return; } // nothing visible changed: keep the cards
        _grid.Tag = sig; _grid.Children.Clear(); _cards.Clear(); _built = 0; _version++;
        _scroll?.ScrollToTop();
        AddBatch();
    }

    void AddBatch()
    {
        var end = Math.Min(_shown.Count, _built + Batch);
        for (; _built < end; _built++) _grid.Children.Add(Card(_shown[_built], _version));
        UpdateSelection();
    }

    UIElement Card(MediaItem item, int version)
    {
        var img = new Image { Stretch = Stretch.UniformToFill, Height = 140 };
        var thumbBox = new Grid { Height = 140, Background = Ui.Brush("Surface"), ClipToBounds = true };
        thumbBox.Children.Add(new TextBlock { Text = item.Kind == MediaKind.Video ? "🎞" : "🖼", FontSize = 30, Foreground = Ui.Brush("Disabled"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        thumbBox.Children.Add(img);
        if (item.Kind == MediaKind.Gif) thumbBox.Children.Add(Ui.AnimatedGif(item.Path, 140));
        if (item.Kind == MediaKind.Video)
            thumbBox.Children.Add(new Border
            {
                Width = 46, Height = 46, CornerRadius = new CornerRadius(23), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)), BorderBrush = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)), BorderThickness = new Thickness(2),
                IsHitTestVisible = false,
                Child = new System.Windows.Shapes.Polygon
                {
                    Points = new PointCollection { new Point(0, 0), new Point(0, 16), new Point(14, 8) }, Fill = Brushes.White,
                    Margin = new Thickness(4, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            });
        var badge = item.Kind switch { MediaKind.Video => "VIDEO", MediaKind.Gif => "GIF", _ => "" };
        if (badge.Length > 0)
            thumbBox.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(210, 27, 28, 34)), CornerRadius = new CornerRadius(5), Padding = new Thickness(6, 2, 6, 2), Margin = new Thickness(8),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
                Child = new TextBlock { Text = badge, Foreground = Brushes.White, FontSize = 10, FontWeight = FontWeights.Bold },
            });

        // top-left: star toggle · top-right: "⋯" menu with the less common actions
        var starred = _meta.IsStarred(item.Path);
        var star = OverlayButton(starred ? "\uE735" : "\uE734", starred ? Loc.T("Bỏ sao") : Loc.T("Gắn sao"), HorizontalAlignment.Left);
        if (starred) star.Foreground = new SolidColorBrush(Color.FromRgb(255, 214, 10));
        star.Click += (_, e) => { _meta.ToggleStar(item.Path); Repaint(); e.Handled = true; };
        var more = OverlayButton("\uE712", Loc.T("Thêm thao tác"), HorizontalAlignment.Right);
        var menu = new ContextMenu();
        void M(string text, Action act) { var mi = new MenuItem { Header = Ui.Content(text) }; mi.Click += (_, _) => act(); menu.Items.Add(mi); }
        if (item.Kind != MediaKind.Video && _pin is not null) M(Loc.T("\uE718 Ghim lên màn hình"), () => _pin(item.Path));
        M(Loc.T("\uE8EC Gắn thẻ…"), () => EditTags(item));
        M(Loc.T("\uE71B Copy đường dẫn"), () => { try { Clipboard.SetText(item.Path); } catch (Exception) { } });
        more.Click += (_, e) => { menu.PlacementTarget = more; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true; e.Handled = true; };
        thumbBox.Children.Add(star); thumbBox.Children.Add(more);
        // bottom-right: check mark, only visible while the card is selected
        var check = new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Margin = new Thickness(8), IsHitTestVisible = false, Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Background = Ui.Brush("Accent"),
            Child = new TextBlock { Text = "\uE73E", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 14, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        thumbBox.Children.Add(check);
        thumbBox.Clip = new RectangleGeometry(new Rect(0, 0, 204, 140), 8, 8);

        // five main actions as icons, spread evenly under the card
        var list = new List<(string Glyph, string Tip, Action Act)>
        {
            ("\uE8E5", Loc.T("Mở file"), () => Open(item.Path)),
            ("\uE838", Loc.T("Hiện trong thư mục"), () => Process.Start("explorer.exe", $"/select,\"{item.Path}\"")),
            ("\uE8C8", "Copy", () => CopyItem(item)),
        };
        if (item.Kind == MediaKind.Image && _edit is not null) list.Add(("\uE70F", Loc.T("Chỉnh sửa"), () => _edit(item.Path)));
        list.Add(("\uE74D", Loc.T("Xóa (vào thùng rác)"), () => Delete(item)));
        var actions = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Columns = list.Count, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var (glyph, tip, act) in list)
        {
            var btn = new Button { Content = Ui.Glyph(glyph, 15), ToolTip = tip, Margin = new Thickness(2, 0, 2, 0), Padding = new Thickness(0, 6, 0, 6) };
            btn.Click += (_, e) => { act(); e.Handled = true; };
            btn.MouseLeftButtonUp += (_, e) => e.Handled = true; // do not trigger card open
            actions.Children.Add(btn);
        }

        var col = new StackPanel();
        col.Children.Add(thumbBox);
        col.Children.Add(new TextBlock { Text = Path.GetFileName(item.Path), Foreground = Ui.Brush("Text"), FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0) });
        col.Children.Add(new TextBlock { Text = $"{item.Modified:dd/MM/yyyy HH:mm} · {FormatSize(item.Size)}", Foreground = Ui.Brush("TextDim"), FontSize = 11, Margin = new Thickness(0, 2, 0, 0) });
        var tags = _meta.Get(item.Path).Tags;
        if (tags.Count > 0)
            col.Children.Add(new TextBlock { Text = string.Join(" ", tags.Select(t => "#" + t)), Foreground = Ui.Brush("Accent"), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 3, 0, 0) });
        col.Children.Add(actions);

        var card = new Border
        {
            Width = 220, Margin = new Thickness(6), Padding = new Thickness(8), CornerRadius = new CornerRadius(12), Cursor = Cursors.Hand,
            Background = Ui.Brush("Bg"), BorderBrush = Ui.Brush("Border"), BorderThickness = new Thickness(1), Child = col,
        };
        _cards[item.Path] = (card, check);
        card.MouseEnter += (_, _) => card.BorderBrush = Ui.Brush("Accent");
        card.MouseLeave += (_, _) => card.BorderBrush = _sel.IsSelected(item.Path) ? Ui.Brush("Accent") : Ui.Brush("Border");
        // click opens; dragging the card out of the window copies the file into another app (Zalo, Chrome, Explorer…)
        Point? downAt = null; var dragged = false;
        card.MouseLeftButtonDown += (_, e) => { downAt = e.GetPosition(card); dragged = false; };
        card.MouseMove += (_, e) =>
        {
            if (downAt is not { } d || e.LeftButton != MouseButtonState.Pressed || dragged) return;
            var p = e.GetPosition(card);
            if (Math.Abs(p.X - d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            dragged = true;
            DragDrop.DoDragDrop(card, new DataObject(DataFormats.FileDrop, new[] { item.Path }), DragDropEffects.Copy);
        };
        card.MouseLeftButtonUp += (_, _) =>
        {
            if (!dragged) Clicked(item);
            downAt = null;
        };

        if (item.Kind != MediaKind.Gif) _ = LoadThumb(item, img, version);
        return card;
    }

    /// <summary>Click on a card: Ctrl toggles, Shift selects a range; a plain click opens the file, unless a selection exists (then it toggles).</summary>
    void Clicked(MediaItem item)
    {
        var mods = Keyboard.Modifiers; var ctrl = mods.HasFlag(ModifierKeys.Control); var shift = mods.HasFlag(ModifierKeys.Shift);
        if (shift) _sel.ShiftClick(_shown.Select(i => i.Path).ToList(), item.Path, extend: ctrl);
        else if (ctrl || _sel.Count > 0) _sel.CtrlClick(item.Path);
        else { Open(item.Path); return; }
        Focus(); // so Ctrl+A / Esc reach the library
        UpdateSelection();
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox) return; // the search box keeps its own Ctrl+A / Esc
        if (e.Key == Key.A && Keyboard.Modifiers == ModifierKeys.Control) { _sel.SelectAll(_shown.Select(i => i.Path).ToList()); UpdateSelection(); e.Handled = true; }
        else if (e.Key == Key.Escape && _sel.Count > 0) { _sel.Clear(); UpdateSelection(); e.Handled = true; }
    }

    /// <summary>Bring card highlights and the selection bar in line with the model.</summary>
    void UpdateSelection()
    {
        foreach (var (path, v) in _cards)
        {
            var on = _sel.IsSelected(path);
            v.Check.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            v.Card.BorderThickness = new Thickness(on ? 2 : 1);
            v.Card.Padding = new Thickness(on ? 7 : 8);
            v.Card.BorderBrush = on || v.Card.IsMouseOver ? Ui.Brush("Accent") : Ui.Brush("Border");
            v.Card.Background = on ? Ui.Brush("Surface") : Ui.Brush("Bg");
        }
        _selText.Text = Loc.T("{0} mục đã chọn", _sel.Count);
        _selBar.Visibility = _sel.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void BuildSelectionBar()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_selText);
        Button B(string text, Action act, bool primary = false)
        {
            var b = new Button { Content = Ui.Content(text), Margin = new Thickness(12, 0, 0, 0), Padding = new Thickness(14, 6, 14, 6) };
            if (primary) b.Style = Ui.Style("PrimaryButton");
            b.Click += (_, _) => act(); row.Children.Add(b); return b;
        }
        B(Loc.T(" Xuất PDF"), ExportPdf, primary: true);
        B(Loc.T("\uE74D Xoá"), DeleteSelected);
        B(Loc.T("Bỏ chọn"), () => { _sel.Clear(); UpdateSelection(); });
        _selBar.Child = row;
    }

    /// <summary>Selected items in shown order (newest first), as the media items.</summary>
    List<MediaItem> SelectedItems()
    {
        var keep = _sel.Ordered(_shown.Select(i => i.Path).ToList());
        var set = new HashSet<string>(keep, StringComparer.OrdinalIgnoreCase);
        return _shown.Where(i => set.Contains(i.Path)).ToList();
    }

    void ExportPdf()
    {
        var items = SelectedItems();
        var images = items.Where(i => i.Kind == MediaKind.Image).OrderBy(i => i.Modified).Select(i => i.Path).ToList(); // oldest first: reads like a report
        var ignored = items.Count - images.Count;
        if (images.Count == 0) { Toast.Show(Loc.T("Chưa chọn ảnh nào để xuất PDF (video/GIF bị bỏ qua)")); return; }
        PdfExportWindow.Show(Window.GetWindow(this), images, _dir, ignored);
    }

    void DeleteSelected()
    {
        var items = SelectedItems();
        if (items.Count == 0) return;
        if (MessageBox.Show(Window.GetWindow(this), Loc.T("Chuyển {0} mục vào thùng rác?", items.Count), Loc.T("Xoá"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        foreach (var i in items)
        {
            try { FileSystem.DeleteFile(i.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin); }
            catch (Exception) { /* locked or already gone: leave it */ }
        }
        _sel.Clear();
        Invalidate();
    }

    static Button OverlayButton(string glyph, string tip, HorizontalAlignment align)
    {
        var b = new Button
        {
            Content = Ui.Glyph(glyph, 14), Width = 30, Height = 30, Padding = new Thickness(0), Margin = new Thickness(6), ToolTip = tip,
            HorizontalAlignment = align, VerticalAlignment = VerticalAlignment.Top,
            Background = new SolidColorBrush(Color.FromArgb(190, 27, 28, 34)), BorderBrush = Brushes.Transparent, Foreground = Brushes.White,
        };
        b.MouseLeftButtonUp += (_, e) => e.Handled = true;
        return b;
    }

    void EditTags(MediaItem item)
    {
        var current = string.Join(", ", _meta.Get(item.Path).Tags);
        var text = PromptWindow.Ask(Window.GetWindow(this), Loc.T("Gắn thẻ"), Loc.T("Các thẻ cách nhau bằng dấu phẩy, ví dụ: lỗi, thiết kế, khách hàng"), current);
        if (text is null) return;
        _meta.SetTags(item.Path, LibraryMetaStore.ParseTags(text));
        Repaint();
    }

    async Task LoadThumb(MediaItem item, Image img, int version)
    {
        var src = await Thumbnails.LoadAsync(item, _ffmpeg, _thumbCache);
        if (src is not null && version == _version) img.Source = src;
    }

    static void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception) { /* no associated app */ }
    }

    static void CopyItem(MediaItem item)
    {
        try
        {
            if (item.Kind == MediaKind.Image && Path.GetExtension(item.Path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg")
            {
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit(); bmp.UriSource = new Uri(item.Path); bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; bmp.EndInit();
                Clipboard.SetImage(bmp);
            }
            else Clipboard.SetFileDropList(new System.Collections.Specialized.StringCollection { item.Path });
        }
        catch (Exception) { /* clipboard busy */ }
    }

    void Delete(MediaItem item)
    {
        try { FileSystem.DeleteFile(item.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin); }
        catch (Exception) { return; }
        Invalidate();
    }

    static string FormatSize(long b) => b switch
    {
        >= 1L << 30 => $"{b / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{b / (double)(1L << 20):0.0} MB",
        >= 1L << 10 => $"{b / (double)(1L << 10):0} KB",
        _ => $"{b} B",
    };
}
