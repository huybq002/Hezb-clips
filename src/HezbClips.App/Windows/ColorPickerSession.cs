using System;
using System.Collections.Generic;

using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using HezbClips.Core.Localization;
using HezbClips.Core.Tools;
using Forms = System.Windows.Forms;

namespace HezbClips.App.Windows;

/// <summary>
/// Colour picker: a click-through, capture-excluded loupe follows the cursor on any monitor and shows a magnified
/// area (7/11/15/21 px) around it with the centre pixel marked, plus the colour in the chosen format. Pixels come from a
/// fresh screen grab (BitBlt from the screen DC) about 30 times a second. Because the loupe cannot take input, one
/// near-invisible overlay per monitor (also capture-excluded) catches click / Enter / Tab / Esc / wheel.
/// </summary>
public sealed class ColorPickerSession
{
    static readonly int[] Zooms = { 7, 11, 15, 21 };
    [DllImport("user32.dll")] static extern bool GetCursorPos(out System.Drawing.Point p);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);

    readonly Action<Rgb, ColorFormat> _picked;
    readonly Action<ColorFormat> _formatChanged;
    readonly Action _closed;
    readonly List<InputWindow> _inputs = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    readonly Loupe _loupe = new();
    ColorFormat _format;
    int _zoomIndex = 1;
    bool _done;
    Rgb _center; bool _hasSample;

    public ColorPickerSession(ColorFormat format, Action<Rgb, ColorFormat> picked, Action<ColorFormat> formatChanged, Action closed)
    {
        _format = format; _picked = picked; _formatChanged = formatChanged; _closed = closed;
    }

    /// <summary>The colour under the cursor at the last tick (debug / tests).</summary>
    public Rgb? Current => _hasSample ? _center : null;

    public void Start()
    {
        foreach (var screen in Forms.Screen.AllScreens)
        {
            var w = new InputWindow(screen.Bounds, this);
            _inputs.Add(w);
            w.Show();
        }
        _loupe.Show();
        _inputs[0].Activate();
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Tick();
    }

    public void Cancel() => Finish(null);

    void Finish(Rgb? pick)
    {
        if (_done) return;
        _done = true;
        _timer.Stop();
        foreach (var w in _inputs) w.Close();
        _loupe.Close();
        if (pick is { } c) _picked(c, _format);
        _closed();
    }

    void Pick() { if (_hasSample) Finish(_center); }

    void CycleFormat() { _format = ColorFormats.Next(_format); _formatChanged(_format); Tick(); }

    void Zoom(int delta)
    {
        _zoomIndex = Math.Clamp(_zoomIndex + (delta > 0 ? 1 : -1), 0, Zooms.Length - 1);
        Tick();
    }

    void Tick()
    {
        if (_done || !GetCursorPos(out var p)) return;
        var n = Zooms[_zoomIndex];
        var px = Grab(p.X - n / 2, p.Y - n / 2, n);
        if (px is null) return;
        _center = new Rgb(px[(n / 2 * n + n / 2) * 4 + 2], px[(n / 2 * n + n / 2) * 4 + 1], px[(n / 2 * n + n / 2) * 4]);
        _hasSample = true;
        _loupe.Update(px, n, _center, _format);
        _loupe.PlaceNear(p);
#if DEBUG
        DebugLog?.Invoke($"picker cursor={p.X},{p.Y} zoom={n} center={ColorFormats.Hex(_center)} value={ColorFormats.Format(_center, _format)} loupe={_loupe.PhysicalBounds}");
#endif
    }

#if DEBUG
    /// <summary>Test seam (Debug builds only): receives the sampled centre pixel and the loupe position.</summary>
    public static Action<string>? DebugLog;
#endif

    /// <summary>BGRA bytes of a size x size area of the screen (virtual-desktop physical pixels), or null if the grab failed.</summary>
    static byte[]? Grab(int x, int y, int size)
    {
        try
        {
            using var bmp = new System.Drawing.Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = System.Drawing.Graphics.FromImage(bmp))
            {
                // CAPTUREBLT: layered windows are included; our own windows are excluded by WDA_EXCLUDEFROMCAPTURE
                var screen = GetDC(IntPtr.Zero);
                var dest = g.GetHdc();
                try { BitBlt(dest, 0, 0, size, size, screen, x, y, 0x00CC0020 | 0x40000000); }
                finally { g.ReleaseHdc(dest); ReleaseDC(IntPtr.Zero, screen); }
            }
            var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, size, size), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var bytes = new byte[size * size * 4];
                for (int row = 0; row < size; row++) Marshal.Copy(data.Scan0 + row * data.Stride, bytes, row * size * 4, size * 4);
                return bytes;
            }
            finally { bmp.UnlockBits(data); }
        }
        catch (Exception) { return null; }
    }

    static bool ExcludeDisabled =>
#if DEBUG
        Environment.GetEnvironmentVariable("HEZB_NO_EXCLUDE") == "1"; // test seam: let screenshots see the loupe
#else
        false;
#endif

    sealed class InputWindow : Window
    {
        readonly System.Drawing.Rectangle _bounds;
        public InputWindow(System.Drawing.Rectangle bounds, ColorPickerSession s)
        {
            _bounds = bounds;
            WindowStyle = WindowStyle.None; AllowsTransparency = true; ResizeMode = ResizeMode.NoResize;
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); // nearly invisible, still receives the mouse
            Topmost = true; ShowInTaskbar = false; Cursor = Cursors.Cross; WindowStartupLocation = WindowStartupLocation.Manual;
            SourceInitialized += (_, _) =>
            {
                if (!ExcludeDisabled) WinNative.ExcludeFromCapture(this);
                WinNative.SetWindowPos(new WindowInteropHelper(this).Handle, WinNative.HWND_TOPMOST, _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height, WinNative.SWP_SHOWWINDOW);
            };
            Loaded += (_, _) => WinNative.SetWindowPos(new WindowInteropHelper(this).Handle, WinNative.HWND_TOPMOST, _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height, WinNative.SWP_SHOWWINDOW);
            MouseLeftButtonDown += (_, e) => { e.Handled = true; s.Pick(); };
            MouseRightButtonDown += (_, e) => { e.Handled = true; s.Cancel(); };
            MouseWheel += (_, e) => s.Zoom(e.Delta);
            PreviewKeyDown += (_, e) =>
            {
                switch (e.Key)
                {
                    case Key.Escape: s.Cancel(); break;
                    case Key.Enter: s.Pick(); break;
                    case Key.Tab: s.CycleFormat(); break;
                    default: return;
                }
                e.Handled = true;
            };
            Closed += (_, _) => s.Cancel(); // Alt+F4 must not leave the picker stuck
        }
    }

    sealed class Loupe : Window
    {
        const double Side = 150;
        readonly Image _img = new() { Width = Side, Height = Side, Stretch = Stretch.Fill };
        readonly Canvas _marks = new() { Width = Side, Height = Side };
        readonly Border _swatch = new() { Width = 22, Height = 22, CornerRadius = new CornerRadius(4), BorderBrush = Brushes.White, BorderThickness = new Thickness(1) };
        readonly TextBlock _value = new() { Foreground = Brushes.White, FontSize = 15, FontWeight = FontWeights.SemiBold, FontFamily = new FontFamily("Consolas"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        readonly TextBlock _contrast = new() { Foreground = new SolidColorBrush(Color.FromRgb(190, 192, 205)), FontSize = 10.5, Margin = new Thickness(0, 6, 0, 0), MaxWidth = Side, TextWrapping = TextWrapping.Wrap };
        WriteableBitmap? _bmp; int _n;

        public System.Drawing.Rectangle PhysicalBounds { get; private set; }

        public Loupe()
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent; ResizeMode = ResizeMode.NoResize;
            Topmost = true; ShowInTaskbar = false; ShowActivated = false; Focusable = false; SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.Manual;
            RenderOptions.SetBitmapScalingMode(_img, BitmapScalingMode.NearestNeighbor);
            var imgHost = new Grid { Width = Side, Height = Side };
            imgHost.Children.Add(_img); imgHost.Children.Add(_marks);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            row.Children.Add(_swatch); row.Children.Add(_value);
            var hint = new TextBlock { Text = Loc.T("Bấm để copy · Tab đổi dạng · Cuộn: thu phóng · Esc: thoát"), Foreground = new SolidColorBrush(Color.FromRgb(150, 152, 168)), FontSize = 10, Margin = new Thickness(0, 4, 0, 0), MaxWidth = Side, TextWrapping = TextWrapping.Wrap };
            var col = new StackPanel();
            col.Children.Add(imgHost); col.Children.Add(row); col.Children.Add(_contrast); col.Children.Add(hint);
            Content = new Border
            {
                Child = col, Padding = new Thickness(10), CornerRadius = new CornerRadius(10), Margin = new Thickness(0),
                Background = new SolidColorBrush(Color.FromArgb(240, 27, 28, 34)), BorderBrush = new SolidColorBrush(Color.FromRgb(76, 141, 255)), BorderThickness = new Thickness(1),
            };
            SourceInitialized += (_, _) =>
            {
                WinNative.ClickThrough(this);
                if (!ExcludeDisabled) WinNative.ExcludeFromCapture(this);
            };
        }

        public void Update(byte[] bgra, int n, Rgb c, ColorFormat f)
        {
            if (_bmp is null || _n != n)
            {
                _n = n; _bmp = new WriteableBitmap(n, n, 96, 96, PixelFormats.Bgra32, null); _img.Source = _bmp;
                _marks.Children.Clear();
                var cell = Side / n; var mid = n / 2 * cell;
                _marks.Children.Add(new Rectangle { Width = cell, Height = cell, Stroke = Brushes.Black, StrokeThickness = 2, Margin = new Thickness(mid, mid, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
                _marks.Children.Add(new Rectangle { Width = cell - 2, Height = cell - 2, Stroke = Brushes.White, StrokeThickness = 1, Margin = new Thickness(mid + 1, mid + 1, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
            }
            // the grab has no meaningful alpha: force opaque
            var opaque = (byte[])bgra.Clone();
            for (int i = 3; i < opaque.Length; i += 4) opaque[i] = 255;
            _bmp.WritePixels(new Int32Rect(0, 0, n, n), opaque, n * 4, 0);
            _swatch.Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
            _value.Text = ColorFormats.Format(c, f);
            _contrast.Text = Loc.T("Tương phản: chữ trắng {0}:1, chữ đen {1}:1",
                ColorFormats.ContrastWithWhite(c).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture),
                ColorFormats.ContrastWithBlack(c).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
        }

        /// <summary>Put the loupe near the cursor (physical pixels), flipped to the other side near the edges of that monitor.</summary>
        public void PlaceNear(System.Drawing.Point cursor)
        {
            var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            int w = (int)Math.Ceiling(ActualWidth * dpi), h = (int)Math.Ceiling(ActualHeight * dpi);
            if (w < 2 || h < 2) return;
            var b = Forms.Screen.FromPoint(cursor).Bounds;
            int off = (int)Math.Round(22 * dpi);
            int x = cursor.X + off, y = cursor.Y + off;
            if (x + w > b.Right) x = cursor.X - off - w;
            if (y + h > b.Bottom) y = cursor.Y - off - h;
            x = Math.Clamp(x, b.X, Math.Max(b.X, b.Right - w)); y = Math.Clamp(y, b.Y, Math.Max(b.Y, b.Bottom - h));
            PhysicalBounds = new System.Drawing.Rectangle(x, y, w, h);
            WinNative.SetWindowPos(new WindowInteropHelper(this).EnsureHandle(), WinNative.HWND_TOPMOST, x, y, w, h, WinNative.SWP_NOACTIVATE | WinNative.SWP_SHOWWINDOW);
        }
    }
}
