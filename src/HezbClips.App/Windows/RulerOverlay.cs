using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using HezbClips.Core.Localization;
using HezbClips.Core.Tools;
using Forms = System.Windows.Forms;

namespace HezbClips.App.Windows;

/// <summary>
/// Ruler: the screen is frozen (same frozen pictures as the region selector, one overlay per monitor), drag from A to B
/// (or click A, move, click B) to read width x height, the diagonal and both coordinates in physical pixels. A live
/// crosshair follows the cursor, Shift locks horizontal / vertical, Enter or the second click ends, Esc / right click
/// cancels. On finish the "320 × 180 px" text is handed to <c>onResult</c> (the app copies it), the result stays visible
/// for a moment, then the overlay closes.
/// </summary>
public static class RulerOverlay
{
    public static Task MeasureAsync(IReadOnlyDictionary<System.Drawing.Rectangle, System.Windows.Media.Imaging.BitmapSource>? frozen, Action<string> onResult)
    {
        var tcs = new TaskCompletionSource();
        var session = new Session(frozen, onResult, () => tcs.TrySetResult());
        session.Start();
        return tcs.Task;
    }

    sealed class Session
    {
        readonly List<Win> _wins = new();
        readonly Action<string> _onResult;
        readonly Action _closed;
        System.Drawing.Point? _a, _b;
        bool _dragging, _placed, _finished, _closing;

        public Session(IReadOnlyDictionary<System.Drawing.Rectangle, System.Windows.Media.Imaging.BitmapSource>? frozen, Action<string> onResult, Action closed)
        {
            _onResult = onResult; _closed = closed;
            foreach (var sc in Forms.Screen.AllScreens)
            {
                System.Windows.Media.Imaging.BitmapSource? pic = null;
                frozen?.TryGetValue(sc.Bounds, out pic);
                _wins.Add(new Win(sc.Bounds, pic, this));
            }
        }

        public void Start()
        {
            foreach (var w in _wins) w.Show();
            _wins[0].Activate();
        }

        static System.Drawing.Point Cursor() => Forms.Cursor.Position; // physical pixels (the app is per-monitor DPI aware)

        System.Drawing.Point Current(bool shift)
        {
            var p = Cursor();
            if (shift && _a is { } a) { var (x, y) = HezbClips.Core.Tools.Measure.SnapToAxis(a.X, a.Y, p.X, p.Y); return new System.Drawing.Point(x, y); }
            return p;
        }

        public void Move()
        {
            if (_finished) return;
            if (_dragging || _placed) _b = Current(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            Render();
        }

        public void Down(Win origin)
        {
            if (_finished) return;
            if (_placed) { _b = Current(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); Finish(); return; }
            _a = Cursor(); _b = _a; _dragging = true; origin.CaptureMouse(); Render();
        }

        public void Up(Win origin)
        {
            if (!_dragging || _finished) return;
            _dragging = false; origin.ReleaseMouseCapture();
            _b = Current(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            // a drag ends the measurement; a plain click places A and the second click (or Enter) ends it
            if (_a is { } a && _b is { } b && (Math.Abs(b.X - a.X) > 3 || Math.Abs(b.Y - a.Y) > 3)) Finish();
            else _placed = true;
            Render();
        }

        public void Enter()
        {
            if (_finished || _a is null) return;
            _b = Current(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            Finish();
        }

        void Finish()
        {
            if (_a is not { } a || _b is not { } b) return;
            _finished = true; _dragging = _placed = false;
            Render();
            _onResult(HezbClips.Core.Tools.Measure.Size(HezbClips.Core.Tools.Measure.Width(a.X, b.X), HezbClips.Core.Tools.Measure.Height(a.Y, b.Y)));
            // leave the result on screen for a moment, then close
            var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1300) };
            t.Tick += (_, _) => { t.Stop(); Close(); };
            t.Start();
        }

        public void Close()
        {
            if (_closing) return;
            _closing = true;
            foreach (var w in _wins) w.Close();
            _closed();
        }

        void Render()
        {
            foreach (var w in _wins) w.Render(Cursor(), _a, _b, _finished);
        }
    }

    sealed class Win : Window
    {
        readonly System.Drawing.Rectangle _bounds;
        readonly Canvas _canvas = new();
        readonly Line _h = new() { Stroke = Brushes.Cyan, StrokeThickness = 1, Opacity = 0.8, IsHitTestVisible = false };
        readonly Line _v = new() { Stroke = Brushes.Cyan, StrokeThickness = 1, Opacity = 0.8, IsHitTestVisible = false };
        readonly Rectangle _box = new() { Stroke = Brushes.Yellow, StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 3 }, Fill = new SolidColorBrush(Color.FromArgb(40, 255, 235, 59)), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        readonly Line _diag = new() { Stroke = Brushes.Orange, StrokeThickness = 1.5, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        readonly Border _label = new() { Background = new SolidColorBrush(Color.FromArgb(230, 27, 28, 34)), CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 4, 8, 4), IsHitTestVisible = false };
        readonly TextBlock _text = new() { Foreground = Brushes.White, FontSize = 12, FontFamily = new FontFamily("Consolas") };
        double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;

        public Win(System.Drawing.Rectangle bounds, System.Windows.Media.Imaging.BitmapSource? frozen, Session s)
        {
            _bounds = bounds;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; ResizeMode = ResizeMode.NoResize;
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
            if (frozen is not null) { Background = new ImageBrush(frozen) { Stretch = Stretch.Fill }; RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor); }
            Topmost = true; ShowInTaskbar = false; Cursor = Cursors.Cross; WindowStartupLocation = WindowStartupLocation.Manual;
            _label.Child = _text; _label.Visibility = Visibility.Collapsed;
            foreach (UIElement e in new UIElement[] { _box, _diag, _h, _v, _label }) _canvas.Children.Add(e);
            Content = _canvas;
            SourceInitialized += (_, _) => { Place(); Exclude(); };
            Loaded += (_, _) => Place();
            MouseMove += (_, _) => s.Move();
            MouseLeftButtonDown += (_, e) => { e.Handled = true; s.Down(this); };
            MouseLeftButtonUp += (_, e) => { e.Handled = true; s.Up(this); };
            MouseRightButtonDown += (_, e) => { e.Handled = true; s.Close(); };
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { e.Handled = true; s.Close(); }
                else if (e.Key == Key.Enter) { e.Handled = true; s.Enter(); }
            };
            Closed += (_, _) => s.Close();
        }

        void Exclude()
        {
#if DEBUG
            if (Environment.GetEnvironmentVariable("HEZB_NO_EXCLUDE") == "1") return; // test seam: let screenshots see the overlay
#endif
            WinNative.ExcludeFromCapture(this);
        }

        void Place() => WinNative.SetWindowPos(new WindowInteropHelper(this).Handle, WinNative.HWND_TOPMOST, _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height, WinNative.SWP_SHOWWINDOW);

        Point Local(System.Drawing.Point p) => new((p.X - _bounds.X) / Scale, (p.Y - _bounds.Y) / Scale);

        public void Render(System.Drawing.Point cursor, System.Drawing.Point? a, System.Drawing.Point? b, bool finished)
        {
            double w = _bounds.Width / Scale, h = _bounds.Height / Scale;
            var c = Local(cursor);
            _h.X1 = 0; _h.X2 = w; _h.Y1 = _h.Y2 = c.Y; _v.Y1 = 0; _v.Y2 = h; _v.X1 = _v.X2 = c.X;
            _h.Visibility = _v.Visibility = finished ? Visibility.Collapsed : Visibility.Visible;
            if (a is { } pa && b is { } pb)
            {
                var la = Local(pa); var lb = Local(pb);
                Canvas.SetLeft(_box, Math.Min(la.X, lb.X)); Canvas.SetTop(_box, Math.Min(la.Y, lb.Y));
                _box.Width = Math.Abs(lb.X - la.X); _box.Height = Math.Abs(lb.Y - la.Y);
                _diag.X1 = la.X; _diag.Y1 = la.Y; _diag.X2 = lb.X; _diag.Y2 = lb.Y;
                _box.Visibility = _diag.Visibility = Visibility.Visible;
                int dx = HezbClips.Core.Tools.Measure.Width(pa.X, pb.X), dy = HezbClips.Core.Tools.Measure.Height(pa.Y, pb.Y);
                _text.Text = HezbClips.Core.Tools.Measure.Size(dx, dy) + "\n" + Loc.T("Đường chéo {0} px", HezbClips.Core.Tools.Measure.DiagonalText(dx, dy))
                    + $"\n({pa.X}, {pa.Y}) → ({pb.X}, {pb.Y})";
                Place(lb);
            }
            else
            {
                _box.Visibility = _diag.Visibility = Visibility.Collapsed;
                _text.Text = $"{cursor.X}, {cursor.Y}";
                Place(c);
            }
        }

        void Place(Point at)
        {
            bool onThis = at.X >= 0 && at.Y >= 0 && at.X <= _bounds.Width / Scale && at.Y <= _bounds.Height / Scale;
            _label.Visibility = onThis ? Visibility.Visible : Visibility.Collapsed;
            if (!onThis) return;
            _label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var sz = _label.DesiredSize;
            double w = _bounds.Width / Scale, h = _bounds.Height / Scale;
            double x = at.X + 16, y = at.Y + 16;
            if (x + sz.Width > w) x = at.X - 16 - sz.Width;
            if (y + sz.Height > h) y = at.Y - 16 - sz.Height;
            Canvas.SetLeft(_label, Math.Max(0, x)); Canvas.SetTop(_label, Math.Max(0, y));
        }
    }
}
