using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using HezbClips.Core.Imaging;
using HezbClips.Core.Localization;
using Forms = System.Windows.Forms;

namespace HezbClips.App.Windows;

/// <summary>Full-screen dim overlay (one window per monitor). Drag to pick a region; Esc cancels.
/// Returns the region in physical pixels (virtual-screen coordinates), converted per monitor DPI.</summary>
public static class RegionSelector
{
    static readonly HashSet<IntPtr> Overlays = new();

    /// <summary>What the user picked: a screen region (physical pixels) or a whole window (record only).</summary>
    public record Selection(System.Drawing.Rectangle? Region, WindowFinder.WindowPick? Window);

    /// <summary>Shared by the overlays of all monitors: region mode (drag / click a detected area) or window mode (click a window).</summary>
    sealed class PickMode
    {
        public bool Window;
        public event Action? Changed;
        public void Set(bool window) { if (Window == window) return; Window = window; Changed?.Invoke(); }
    }

    /// <summary>Like <see cref="SelectAsync"/>, plus window mode: the "Cửa sổ" chip or the W key switches to picking a window.</summary>
    public static Task<Selection?> SelectRegionOrWindowAsync() => SelectCoreAsync(null, allowWindow: true);

    /// <param name="frozen">Screenshots taken just before selecting, keyed by screen bounds. When given, each overlay shows
    /// its screen's frozen picture (dimmed) so nothing moves while the user picks the region.</param>
    public static async Task<System.Drawing.Rectangle?> SelectAsync(IReadOnlyDictionary<System.Drawing.Rectangle, System.Windows.Media.Imaging.BitmapSource>? frozen = null)
        => (await SelectCoreAsync(frozen, allowWindow: false))?.Region;

    static Task<Selection?> SelectCoreAsync(IReadOnlyDictionary<System.Drawing.Rectangle, System.Windows.Media.Imaging.BitmapSource>? frozen, bool allowWindow)
    {
        var tcs = new TaskCompletionSource<Selection?>();
        var windows = new List<OverlayWindow>();
        var mode = allowWindow ? new PickMode() : null;
        Overlays.Clear();
#if DEBUG
        _dbgMode = mode; _dbgWindows = windows;
#endif
        void Finish(Selection? r)
        {
            if (tcs.Task.IsCompleted) return;
            tcs.TrySetResult(r);
            foreach (var w in windows) w.Close();
        }
        foreach (var screen in Forms.Screen.AllScreens)
        {
            System.Windows.Media.Imaging.BitmapSource? pic = null;
            frozen?.TryGetValue(screen.Bounds, out pic);
            var w = new OverlayWindow(screen.Bounds, Finish, Overlays, pic, mode);
            windows.Add(w);
            w.Closed += (_, _) => Finish(null); // Alt+F4 must not leave the app stuck "busy"
            w.Show();
            Overlays.Add(new WindowInteropHelper(w).Handle);
        }
        windows[0].Activate();
        return tcs.Task;
    }

#if DEBUG
    static PickMode? _dbgMode; static List<OverlayWindow>? _dbgWindows;

    /// <summary>Test seam (Debug builds only): switch the open selector to window mode (or back) and hover a physical point there.</summary>
    public static void DebugDrive(bool windowMode, System.Drawing.Point hover)
    {
        _dbgMode?.Set(windowMode);
        if (windowMode) foreach (var w in _dbgWindows!) w.DebugHover(hover);
    }

    /// <summary>Test seam: PNG snapshot of the first overlay, and close the selector.</summary>
    public static void DebugSnapshot(string png, bool close)
    {
        var w = _dbgWindows![0];
        var dpi = VisualTreeHelper.GetDpi(w);
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(w.ActualWidth * dpi.DpiScaleX), (int)(w.ActualHeight * dpi.DpiScaleY), 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
        rtb.Render(w);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using (var f = System.IO.File.Create(png)) enc.Save(f);
        if (close) foreach (var x in _dbgWindows.ToArray()) x.Close();
    }
#endif

    sealed class OverlayWindow : Window
    {
#if DEBUG
        public void DebugHover(System.Drawing.Point physical) => UpdateWindowHover(new Point((physical.X - _bounds.X) / Scale, (physical.Y - _bounds.Y) / Scale));
#endif
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
        static readonly IntPtr HWND_TOPMOST = new(-1);
        const uint SWP_SHOWWINDOW = 0x0040;

        readonly System.Drawing.Rectangle _bounds;
        readonly Action<Selection?> _finish;
        readonly PickMode? _mode;
        readonly Border _chip = new() { CornerRadius = new CornerRadius(14), Padding = new Thickness(12, 5, 12, 5), Cursor = Cursors.Hand, Background = new SolidColorBrush(Color.FromArgb(230, 27, 28, 34)), BorderThickness = new Thickness(1) };
        readonly TextBlock _chipText = new() { FontSize = 13, Foreground = Brushes.White };
        WindowFinder.WindowPick? _hoverWindow;
        readonly Canvas _canvas = new();
        // dark veil over everything EXCEPT the region being picked, so the chosen area stays bright and clear
        readonly System.Windows.Shapes.Path _dim = new() { Fill = new SolidColorBrush(Color.FromArgb(140, 12, 14, 22)), IsHitTestVisible = false };
        readonly Rectangle _sel = new() { Stroke = Ui.Brush("Accent"), StrokeThickness = 2, RadiusX = 2, RadiusY = 2, Fill = Brushes.Transparent, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        readonly TextBlock _label = new() { Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(220, 27, 28, 34)), FontSize = 12, FontFamily = new FontFamily("Consolas"), Padding = new Thickness(8, 3, 8, 3), Visibility = Visibility.Collapsed };
        readonly Rectangle _hover = new() { Stroke = Ui.Brush("Accent"), StrokeThickness = 2, RadiusX = 3, RadiusY = 3, Fill = Brushes.Transparent, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        readonly HashSet<IntPtr> _ignore;
        System.Drawing.Rectangle? _hoverPhysical;
        Point _start; bool _dragging, _moved;

        public OverlayWindow(System.Drawing.Rectangle bounds, Action<Selection?> finish, HashSet<IntPtr> ignore, System.Windows.Media.Imaging.BitmapSource? frozen = null, PickMode? mode = null)
        {
            _bounds = bounds; _finish = finish; _ignore = ignore; _mode = mode;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; ResizeMode = ResizeMode.NoResize;
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); // nearly invisible, but still receives the mouse
            Topmost = true; ShowInTaskbar = false; Cursor = Cursors.Cross;
            WindowStartupLocation = WindowStartupLocation.Manual;
            _canvas.Children.Add(_dim); _canvas.Children.Add(_hover); _canvas.Children.Add(_sel); _canvas.Children.Add(_label);
            if (_mode is not null)
            {
                _chip.Child = _chipText; _canvas.Children.Add(_chip);
                _chip.MouseLeftButtonDown += (_, e) => e.Handled = true; // no drag from the chip
                _chip.MouseLeftButtonUp += (_, e) => { e.Handled = true; _mode.Set(!_mode.Window); };
                _mode.Changed += ApplyMode;
                _canvas.SizeChanged += (_, _) => PlaceChip();
                ApplyMode();
            }
            Content = _canvas;
            if (frozen is not null)
            {
                // frozen screen underneath the veil
                Background = new ImageBrush(frozen) { Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
            }
            SourceInitialized += (_, _) => Place();
            Loaded += (_, _) => { Place(); UpdateDim(null); };
            _canvas.SizeChanged += (_, _) => UpdateDim(_dimHole); // re-cut the veil whenever the real size is known
            MouseLeftButtonDown += OnDown; MouseMove += OnMove; MouseLeftButtonUp += OnUp;
            KeyDown += (_, e) =>
            {
                // an input method (Vietnamese Telex typing tools) can report the letter as "processed by the IME"
                var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key == Key.System ? e.SystemKey : e.Key;
                if (key == Key.Escape)
                {
                    if (_mode?.Window == true) _mode.Set(false); // Esc first leaves window mode
                    else _finish(null);
                }
                else if (key == Key.W && _mode is not null) _mode.Set(!_mode.Window);
            };
            // Telex tools turn a lone "w" into "ư" and never send the W key itself
            TextInput += (_, e) => { if (_mode is not null && e.Text is "ư" or "Ư") _mode.Set(!_mode.Window); };
        }

        void PlaceChip()
        {
            _chip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(_chip, Math.Max(0, (_canvas.ActualWidth - _chip.DesiredSize.Width) / 2)); Canvas.SetTop(_chip, 18);
        }

        /// <summary>Mode switched (W key or the chip): drop the region/window highlight and update the hint.</summary>
        void ApplyMode()
        {
            var win = _mode!.Window;
            _hoverWindow = null; _hoverPhysical = null; _dragging = false; _moved = false;
            _hover.Visibility = _sel.Visibility = _label.Visibility = Visibility.Collapsed; UpdateDim(null);
            Cursor = win ? Cursors.Hand : Cursors.Cross;
            _chipText.Text = win ? Loc.T("Bấm vào cửa sổ cần quay · W: về chọn vùng · Esc: thoát chế độ này") : Loc.T("Cửa sổ (W)");
            _chip.BorderBrush = win ? Ui.Brush("Accent") : Brushes.Transparent;
            PlaceChip();
        }

        Rect? _dimHole;

        /// <summary>Veil over the whole screen with a hole for the area being picked (null = no hole).</summary>
        void UpdateDim(Rect? hole)
        {
            _dimHole = hole;
            var cw = _canvas.ActualWidth > 1 ? _canvas.ActualWidth : _bounds.Width / Scale;
            var ch = _canvas.ActualHeight > 1 ? _canvas.ActualHeight : _bounds.Height / Scale;
            var full = new Rect(0, 0, cw, ch);
            var g = new GeometryGroup { FillRule = FillRule.EvenOdd };
            g.Children.Add(new RectangleGeometry(full));
            if (hole is { } h) { var i = Rect.Intersect(full, h); if (!i.IsEmpty) g.Children.Add(new RectangleGeometry(i)); }
            _dim.Data = g;
        }

        void Place()
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowPos(h, HWND_TOPMOST, _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height, SWP_SHOWWINDOW);
        }

        double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;

        void OnDown(object s, MouseButtonEventArgs e)
        {
            if (_mode?.Window == true) return; // window mode: a click picks on release
            _start = e.GetPosition(_canvas); _dragging = true; _moved = false; CaptureMouse();
        }

        Rect Current(Point p) => new(Math.Min(_start.X, p.X), Math.Min(_start.Y, p.Y), Math.Abs(p.X - _start.X), Math.Abs(p.Y - _start.Y));

        void UpdateHover(Point dip)
        {
            var phys = DpiMath.ToPhysical(dip.X, dip.Y, 0, 0, Scale);
            var pt = new System.Drawing.Point(_bounds.X + phys.X, _bounds.Y + phys.Y);
            _hoverPhysical = WindowFinder.FromPoint(pt, _ignore);
            if (_hoverPhysical is not { } r) { _hover.Visibility = Visibility.Collapsed; UpdateDim(null); return; }
            var vis = System.Drawing.Rectangle.Intersect(r, _bounds);
            if (vis.IsEmpty) { _hover.Visibility = Visibility.Collapsed; _hoverPhysical = null; UpdateDim(null); return; }
            Canvas.SetLeft(_hover, (vis.X - _bounds.X) / Scale); Canvas.SetTop(_hover, (vis.Y - _bounds.Y) / Scale);
            _hover.Width = vis.Width / Scale; _hover.Height = vis.Height / Scale;
            _hover.Visibility = Visibility.Visible;
            UpdateDim(new Rect((vis.X - _bounds.X) / Scale, (vis.Y - _bounds.Y) / Scale, vis.Width / Scale, vis.Height / Scale)); // detected window stays bright
        }

        void UpdateWindowHover(Point dip)
        {
            var phys = DpiMath.ToPhysical(dip.X, dip.Y, 0, 0, Scale);
            var hw = _hoverWindow = WindowFinder.PickAt(new System.Drawing.Point(_bounds.X + phys.X, _bounds.Y + phys.Y), _ignore);
            var vis = hw is null ? System.Drawing.Rectangle.Empty : System.Drawing.Rectangle.Intersect(hw.Bounds, _bounds);
            if (vis.IsEmpty) { _hoverWindow = null; _hover.Visibility = _label.Visibility = Visibility.Collapsed; UpdateDim(null); return; }
            var rc = new Rect((vis.X - _bounds.X) / Scale, (vis.Y - _bounds.Y) / Scale, vis.Width / Scale, vis.Height / Scale);
            Canvas.SetLeft(_hover, rc.X); Canvas.SetTop(_hover, rc.Y); _hover.Width = rc.Width; _hover.Height = rc.Height; _hover.Visibility = Visibility.Visible;
            UpdateDim(rc);
            var t = hw!.Title.Length > 60 ? hw.Title[..60] + "…" : hw.Title;
            _label.Text = $"{(t.Length > 0 ? t + " · " : "")}{hw.Bounds.Width} x {hw.Bounds.Height}";
            Canvas.SetLeft(_label, rc.X); Canvas.SetTop(_label, Math.Max(0, rc.Y - 22)); _label.Visibility = Visibility.Visible;
        }

        void OnMove(object s, MouseEventArgs e)
        {
            if (_mode?.Window == true) { UpdateWindowHover(e.GetPosition(_canvas)); return; }
            if (!_dragging) { UpdateHover(e.GetPosition(_canvas)); return; }
            var cur = e.GetPosition(_canvas);
            if (!_moved && (Math.Abs(cur.X - _start.X) > 4 || Math.Abs(cur.Y - _start.Y) > 4))
            {
                _moved = true; _hover.Visibility = Visibility.Collapsed;
                _sel.Visibility = _label.Visibility = Visibility.Visible;
            }
            if (!_moved) return;
            var r = Current(cur);
            Canvas.SetLeft(_sel, r.X); Canvas.SetTop(_sel, r.Y); _sel.Width = r.Width; _sel.Height = r.Height;
            UpdateDim(r); // everything outside the dragged rectangle gets darker
            Canvas.SetLeft(_label, r.X); Canvas.SetTop(_label, Math.Max(0, r.Y - 22));
            _label.Text = $"{Math.Round(r.Width * Scale)} x {Math.Round(r.Height * Scale)}";
        }

        void OnUp(object s, MouseButtonEventArgs e)
        {
            if (_mode?.Window == true)
            {
                UpdateWindowHover(e.GetPosition(_canvas));
                if (_hoverWindow is { } w) _finish(new Selection(null, w));
                return;
            }
            if (!_dragging) return;
            _dragging = false; ReleaseMouseCapture();
            if (!_moved)
            {
                // plain click: take the auto-detected window/frame under the cursor
                if (_hoverPhysical is { } auto) _finish(new Selection(auto, null));
                return;
            }
            var r = Current(e.GetPosition(_canvas));
            var phys = DpiMath.ToPhysical(r.X, r.Y, r.Width, r.Height, Scale);
            if (phys.Width < 16 || phys.Height < 16) { _sel.Visibility = _label.Visibility = Visibility.Collapsed; UpdateDim(null); return; }
            _finish(new Selection(new System.Drawing.Rectangle(_bounds.X + phys.X, _bounds.Y + phys.Y, phys.Width, phys.Height), null));
        }
    }
}
