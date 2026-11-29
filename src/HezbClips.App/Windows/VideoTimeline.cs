using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace HezbClips.App.Windows;

/// <summary>The video editor's timeline: whole clip as one bar with a time ruler, kept parts in the accent colour, removed parts as red
/// blocks, the in / out marks of the section about to be cut, and the playhead. Click or drag anywhere to seek.</summary>
public sealed class VideoTimeline : FrameworkElement
{
    const double Pad = 12, RulerH = 20, TrackTop = 24, TrackH = 34;
    static readonly double[] TickSteps = { 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600 };

    TimeSpan _duration, _position;
    IReadOnlyList<(TimeSpan Start, TimeSpan End)> _cuts = Array.Empty<(TimeSpan, TimeSpan)>();
    TimeSpan? _in, _out, _hover;
    bool _dragging;

    /// <summary>The user pressed or dragged on the bar: seek here.</summary>
    public event Action<TimeSpan>? SeekRequested;

    public VideoTimeline()
    {
        Height = 72; Focusable = false; Cursor = Cursors.Hand;
        ClipToBounds = true; SnapsToDevicePixels = true;
        Loaded += (_, _) => ThemeManager.Changed += OnTheme;
        Unloaded += (_, _) => ThemeManager.Changed -= OnTheme;
    }

    void OnTheme() => InvalidateVisual();

    public TimeSpan Duration { get => _duration; set { _duration = value; InvalidateVisual(); } }
    public TimeSpan Position { get => _position; set { _position = value; InvalidateVisual(); } }
    public IReadOnlyList<(TimeSpan Start, TimeSpan End)> Cuts { get => _cuts; set { _cuts = value; InvalidateVisual(); } }
    public TimeSpan? MarkIn { get => _in; set { _in = value; InvalidateVisual(); } }
    public TimeSpan? MarkOut { get => _out; set { _out = value; InvalidateVisual(); } }

    double X(TimeSpan t) => Pad + (_duration.TotalSeconds <= 0 ? 0 : Math.Clamp(t.TotalSeconds / _duration.TotalSeconds, 0, 1)) * Math.Max(1, ActualWidth - 2 * Pad);

    TimeSpan TimeAt(double x) =>
        TimeSpan.FromSeconds(Math.Clamp((x - Pad) / Math.Max(1, ActualWidth - 2 * Pad), 0, 1) * _duration.TotalSeconds);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (_duration <= TimeSpan.Zero) return;
        _dragging = true; CaptureMouse();
        SeekRequested?.Invoke(TimeAt(e.GetPosition(this).X));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var t = TimeAt(e.GetPosition(this).X);
        _hover = _duration > TimeSpan.Zero ? t : null;
        if (_dragging) SeekRequested?.Invoke(t);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false; ReleaseMouseCapture();
    }

    protected override void OnMouseLeave(MouseEventArgs e) { _hover = null; InvalidateVisual(); }

    FormattedText Text(string s, double size, Brush b) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Variable Text, Segoe UI"), size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    static StreamGeometry Triangle(Point a, Point b, Point c)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open()) { ctx.BeginFigure(a, true, true); ctx.LineTo(b, false, false); ctx.LineTo(c, false, false); }
        g.Freeze();
        return g;
    }

    static string Fmt(TimeSpan t) => VideoEditorWindow.FormatTime(t, false);

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth; var h = ActualHeight;
        var text = Ui.Brush("Text"); var dim = Ui.Brush("TextDim"); var border = Ui.Brush("Border");
        var accent = ((SolidColorBrush)Ui.Brush("Accent")).Color;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        if (_duration <= TimeSpan.Zero) return;
        var trackW = Math.Max(1, w - 2 * Pad);

        // ruler: a tick roughly every 70 px at a round number of seconds
        var step = TickSteps[^1];
        foreach (var s in TickSteps) if (s / _duration.TotalSeconds * trackW >= 70) { step = s; break; }
        var tickPen = new Pen(border, 1);
        for (double s = 0; s <= _duration.TotalSeconds + 1e-6; s += step)
        {
            var x = Math.Round(X(TimeSpan.FromSeconds(s))) + 0.5;
            dc.DrawLine(tickPen, new Point(x, RulerH - 5), new Point(x, RulerH));
            var label = Text(Fmt(TimeSpan.FromSeconds(s)), 10.5, dim);
            dc.DrawText(label, new Point(Math.Min(x + 3, w - label.Width - 2), 2));
        }

        // kept parts (accent), then removed parts (red) on top
        var trackRect = new Rect(Pad, TrackTop, trackW, TrackH);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(105, accent.R, accent.G, accent.B)), new Pen(new SolidColorBrush(Color.FromArgb(200, accent.R, accent.G, accent.B)), 1), trackRect, 4, 4);
        var red = Color.FromRgb(229, 72, 77);
        var cutFill = new SolidColorBrush(Color.FromArgb(185, red.R, red.G, red.B));
        var cutPen = new Pen(new SolidColorBrush(red), 1.5);
        var hatch = new Pen(new SolidColorBrush(Color.FromArgb(130, 255, 255, 255)), 1);
        foreach (var (s, e) in _cuts)
        {
            var r = new Rect(X(s), TrackTop, Math.Max(2, X(e) - X(s)), TrackH);
            dc.DrawRectangle(cutFill, cutPen, r);
            dc.PushClip(new RectangleGeometry(r));
            for (double x = r.Left - TrackH; x < r.Right; x += 9) dc.DrawLine(hatch, new Point(x, r.Bottom), new Point(x + TrackH, r.Top));
            dc.Pop();
        }

        // marks of the section that is about to be cut
        var yellow = Color.FromRgb(255, 214, 10);
        if (_in is { } mi && _out is { } mo && mo > mi)
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(70, yellow.R, yellow.G, yellow.B)), null, new Rect(X(mi), TrackTop - 4, Math.Max(1, X(mo) - X(mi)), TrackH + 8));
        void Mark(TimeSpan t, bool isIn)
        {
            var x = X(t); var pen = new Pen(new SolidColorBrush(yellow), 2.5);
            dc.DrawLine(pen, new Point(x, TrackTop - 6), new Point(x, TrackTop + TrackH + 6));
            var dir = isIn ? 1 : -1;
            dc.DrawGeometry(new SolidColorBrush(yellow), null, Triangle(new Point(x, TrackTop + TrackH + 6), new Point(x + 10 * dir, TrackTop + TrackH + 6), new Point(x, TrackTop + TrackH - 3)));
        }
        if (_in is { } a) Mark(a, true);
        if (_out is { } b) Mark(b, false);

        // hover time
        if (_hover is { } hv && !_dragging)
        {
            var x = X(hv);
            dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(120, 128, 128, 128)), 1), new Point(x, TrackTop), new Point(x, TrackTop + TrackH));
            var t = Text(VideoEditorWindow.FormatTime(hv, true), 11, text);
            var bx = Math.Clamp(x - t.Width / 2 - 5, 0, w - t.Width - 10);
            dc.DrawRoundedRectangle(Ui.Brush("Surface"), new Pen(border, 1), new Rect(bx, h - t.Height - 7, t.Width + 10, t.Height + 4), 4, 4);
            dc.DrawText(t, new Point(bx + 5, h - t.Height - 5));
        }

        // playhead
        var px = Math.Round(X(_position)) + 0.5;
        dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 4), new Point(px, TrackTop - 7), new Point(px, TrackTop + TrackH + 3));
        dc.DrawLine(new Pen(Brushes.White, 2), new Point(px, TrackTop - 7), new Point(px, TrackTop + TrackH + 3));
        dc.DrawGeometry(Brushes.White, new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 1), Triangle(new Point(px - 6, TrackTop - 12), new Point(px + 6, TrackTop - 12), new Point(px, TrackTop - 4)));
    }
}
