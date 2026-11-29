using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using HezbClips.Core.Video;

namespace HezbClips.App.Windows;

/// <summary>Drawn over the video preview: dims everything outside the crop rectangle. While <see cref="Editing"/> the user drags a new
/// rectangle, moves it, or pulls one of its 8 handles. The rectangle is kept in source pixels so it does not depend on the window size.</summary>
public sealed class VideoCropOverlay : FrameworkElement
{
    enum Drag { None, New, Move, NW, N, NE, E, SE, S, SW, W }
    static readonly Drag[] HandleKinds = { Drag.NW, Drag.N, Drag.NE, Drag.E, Drag.SE, Drag.S, Drag.SW, Drag.W };
    const double MinSize = 16;

    Size _source;
    Rect? _crop;
    bool _editing;
    Drag _drag; Point _from; Rect _start;

    /// <summary>The rectangle changed while the user was dragging (source pixels; null = removed).</summary>
    public event Action<Rect?>? CropChanged;
    /// <summary>The drag ended.</summary>
    public event Action? DragEnded;

    public VideoCropOverlay() { SnapsToDevicePixels = true; IsHitTestVisible = false; }

    public Size SourceSize { get => _source; set { _source = value; InvalidateVisual(); } }
    public Rect? Crop { get => _crop; set { _crop = value; InvalidateVisual(); } }
    public bool Editing { get => _editing; set { _editing = value; IsHitTestVisible = value; Cursor = Cursors.Cross; InvalidateVisual(); } }

    /// <summary>Where the picture is shown inside this element (uniform fit).</summary>
    Rect Video()
    {
        if (_source.Width <= 0 || _source.Height <= 0 || ActualWidth <= 0 || ActualHeight <= 0) return Rect.Empty;
        var s = Math.Min(ActualWidth / _source.Width, ActualHeight / _source.Height);
        var w = _source.Width * s; var h = _source.Height * s;
        return new Rect((ActualWidth - w) / 2, (ActualHeight - h) / 2, w, h);
    }

    double Scale => Video() is { IsEmpty: false } v ? v.Width / _source.Width : 1;
    Point ToSource(Point p) { var v = Video(); var s = Scale; return new Point(Math.Clamp((p.X - v.X) / s, 0, _source.Width), Math.Clamp((p.Y - v.Y) / s, 0, _source.Height)); }
    Rect ToView(Rect r) { var v = Video(); var s = Scale; return new Rect(v.X + r.X * s, v.Y + r.Y * s, r.Width * s, r.Height * s); }

    static Rect[] Handles(Rect r)
    {
        const double s = 11;
        double X(int i) => i switch { 0 or 6 or 7 => r.Left, 1 or 5 => r.Left + r.Width / 2, _ => r.Right };
        double Y(int i) => i switch { 0 or 1 or 2 => r.Top, 3 or 7 => r.Top + r.Height / 2, _ => r.Bottom };
        return Enumerable.Range(0, 8).Select(i => new Rect(X(i) - s / 2, Y(i) - s / 2, s, s)).ToArray();
    }

    Drag Hit(Point viewPoint, Rect viewRect)
    {
        var hs = Handles(viewRect);
        for (int i = 0; i < 8; i++) { var hr = hs[i]; hr.Inflate(5, 5); if (hr.Contains(viewPoint)) return HandleKinds[i]; }
        return viewRect.Contains(viewPoint) ? Drag.Move : Drag.None;
    }

    static Cursor CursorFor(Drag d) => d switch
    {
        Drag.NW or Drag.SE => Cursors.SizeNWSE, Drag.NE or Drag.SW => Cursors.SizeNESW,
        Drag.N or Drag.S => Cursors.SizeNS, Drag.E or Drag.W => Cursors.SizeWE, Drag.Move => Cursors.SizeAll, _ => Cursors.Cross,
    };

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!_editing || Video().IsEmpty) return;
        var vp = e.GetPosition(this);
        if (!Video().Contains(vp) && _crop is null) return;
        var p = ToSource(vp);
        CaptureMouse();
        if (_crop is { } r)
        {
            var hit = Hit(vp, ToView(r));
            if (hit != Drag.None) { _drag = hit; _from = p; _start = r; e.Handled = true; return; }
        }
        _drag = Drag.New; _from = p; _crop = new Rect(p, new Size(0, 0));
        InvalidateVisual(); e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var vp = e.GetPosition(this);
        if (_drag == Drag.None)
        {
            if (_editing) Cursor = _crop is { } rr ? CursorFor(Hit(vp, ToView(rr))) : Cursors.Cross;
            return;
        }
        var p = ToSource(vp); var W = _source.Width; var H = _source.Height;
        switch (_drag)
        {
            case Drag.New:
                _crop = new Rect(Math.Min(_from.X, p.X), Math.Min(_from.Y, p.Y), Math.Abs(p.X - _from.X), Math.Abs(p.Y - _from.Y));
                break;
            case Drag.Move:
            {
                var d = p - _from;
                _crop = new Rect(Math.Clamp(_start.X + d.X, 0, W - _start.Width), Math.Clamp(_start.Y + d.Y, 0, H - _start.Height), _start.Width, _start.Height);
                break;
            }
            default:
            {
                double l = _start.Left, t = _start.Top, r = _start.Right, b = _start.Bottom;
                if (_drag is Drag.NW or Drag.W or Drag.SW) l = p.X;
                if (_drag is Drag.NE or Drag.E or Drag.SE) r = p.X;
                if (_drag is Drag.NW or Drag.N or Drag.NE) t = p.Y;
                if (_drag is Drag.SW or Drag.S or Drag.SE) b = p.Y;
                _crop = new Rect(Math.Min(l, r), Math.Min(t, b), Math.Abs(r - l), Math.Abs(b - t));
                break;
            }
        }
        InvalidateVisual();
        CropChanged?.Invoke(_crop);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_drag == Drag.None) return;
        ReleaseMouseCapture(); _drag = Drag.None;
        if (_crop is { } r && (r.Width < MinSize || r.Height < MinSize)) { _crop = null; CropChanged?.Invoke(null); }
        InvalidateVisual();
        DragEnded?.Invoke();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var v = Video();
        if (v.IsEmpty) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight)); // hit target while editing
        if (_crop is not { } c || c.Width < 1 || c.Height < 1) return;
        var r = ToView(c);
        var dim = new GeometryGroup { FillRule = FillRule.EvenOdd };
        dim.Children.Add(new RectangleGeometry(v)); dim.Children.Add(new RectangleGeometry(r));
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(170, 8, 10, 18)), null, dim);
        dc.DrawRectangle(null, new Pen(Brushes.White, 2), r);
        if (!_editing) return;
        var thin = new Pen(new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), 1);
        for (int i = 1; i <= 2; i++)
        {
            dc.DrawLine(thin, new Point(r.X + r.Width * i / 3, r.Top), new Point(r.X + r.Width * i / 3, r.Bottom));
            dc.DrawLine(thin, new Point(r.Left, r.Y + r.Height * i / 3), new Point(r.Right, r.Y + r.Height * i / 3));
        }
        var hp = new Pen(new SolidColorBrush(Color.FromRgb(76, 141, 255)), 1.5);
        foreach (var h in Handles(r)) dc.DrawRectangle(Brushes.White, hp, h);

        // size label above (or inside) the rectangle, in source pixels as they will be exported (even numbers)
        var n = new CropRect((int)c.X, (int)c.Y, (int)Math.Round(c.Width), (int)Math.Round(c.Height)).Normalized((int)_source.Width, (int)_source.Height);
        var t = new FormattedText($"{n.Width} × {n.Height} px", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Consolas"), 13, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var ly = r.Top - t.Height - 10 >= 0 ? r.Top - t.Height - 10 : r.Top + 6;
        var lx = Math.Clamp(r.Left, 0, Math.Max(0, ActualWidth - t.Width - 14));
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(225, 20, 22, 30)), null, new Rect(lx, ly, t.Width + 14, t.Height + 6), 5, 5);
        dc.DrawText(t, new Point(lx + 7, ly + 3));
    }
}
