using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using HezbClips.Core.Localization;

namespace HezbClips.App.Tray;

public enum TrayState { Normal, Recording, Paused }

public sealed class TrayHost : IDisposable
{
    readonly NotifyIcon _icon;
    readonly ToolStripMenuItem _record, _recent = new(Loc.T("Màu gần đây")), _pdf = new() { Visible = false };
    readonly System.Collections.Generic.List<Image> _swatches = new();
    // the normal icon plus two copies with a dot in the corner, built once and reused (no handles are created per second)
    readonly Icon _normal, _recIcon, _pausedIcon;
    TrayState _state;
    Action? _balloonClick;

    public TrayHost(System.Collections.Generic.IReadOnlyList<(string Text, Action Click)> items, Action toggleRecord, Action settings, Action exit, Action library)
    {
        var menu = new ContextMenuStrip();
        foreach (var (text, click) in items) menu.Items.Add(text, null, (_, _) => click());
        menu.Items.Add(_recent);
        menu.Items.Add(_pdf);
        _record = new ToolStripMenuItem(Loc.T("Quay màn hình"), null, (_, _) => toggleRecord());
        menu.Items.Add(_record);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Loc.T("Thư viện"), null, (_, _) => library());
        menu.Items.Add(Loc.T("Cài đặt"), null, (_, _) => settings());
        menu.Items.Add(Loc.T("Thoát"), null, (_, _) => exit());
        _normal = LoadIcon();
        _recIcon = WithDot(_normal, Color.FromArgb(0xE5, 0x39, 0x35));
        _pausedIcon = WithDot(_normal, Color.FromArgb(0xFB, 0x8C, 0x00));
        _icon = new NotifyIcon { Icon = _normal, Text = "Hezb Clips", ContextMenuStrip = menu, Visible = true };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) library(); };
        // a click on an old balloon must not run the newest balloon's action
        _icon.BalloonTipClicked += (_, _) => { var act = _balloonClick; _balloonClick = null; act?.Invoke(); };
        _icon.BalloonTipClosed += (_, _) => _balloonClick = null;
    }

    static Icon LoadIcon()
    {
        try
        {
            var info = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/" + "app-light.ico"));
            if (info is not null) return new Icon(info.Stream, SystemInformation.SmallIconSize);
        }
        catch (Exception) { /* fall back */ }
        return SystemIcons.Application;
    }

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr hIcon);

    /// <summary>A copy of <paramref name="src"/> with a filled circle in the bottom-right corner. The temporary HICON is
    /// destroyed; the returned Icon owns its own copy and is disposed with the tray.</summary>
    static Icon WithDot(Icon src, Color color)
    {
        using var bmp = new Bitmap(src.Width, src.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.DrawIcon(src, new Rectangle(0, 0, src.Width, src.Height));
            var d = Math.Max(6, src.Width * 11 / 20);
            var r = new Rectangle(src.Width - d, src.Height - d, d - 1, d - 1);
            using var ring = new SolidBrush(Color.White); g.FillEllipse(ring, r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2);
            using var fill = new SolidBrush(color); g.FillEllipse(fill, r);
        }
        var h = bmp.GetHicon();
        try { using var tmp = Icon.FromHandle(h); return (Icon)tmp.Clone(); }
        finally { DestroyIcon(h); }
    }

    /// <summary>Icon kind (normal / red dot / orange dot) as shown now; for tests and the debug log.</summary>
    public TrayState State => _state;

    public void SetState(TrayState state)
    {
        if (state == _state) return;
        _state = state;
        _icon.Icon = state switch { TrayState.Recording => _recIcon, TrayState.Paused => _pausedIcon, _ => _normal };
    }

    /// <summary>"Màu gần đây" submenu: a swatch and the value (in the chosen format) per colour; a click runs <paramref name="click"/> with the "#RRGGBB" value.</summary>
    public void SetRecentColors(System.Collections.Generic.IEnumerable<string> hexes, HezbClips.Core.Tools.ColorFormat format, Action<string> click)
    {
        _recent.DropDownItems.Clear();
        foreach (var i in _swatches) i.Dispose();
        _swatches.Clear();
        foreach (var hex in hexes)
        {
            if (!HezbClips.Core.Tools.ColorFormats.TryParse(hex, out var c)) continue;
            var bmp = new Bitmap(16, 16);
            using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.FromArgb(c.R, c.G, c.B)); g.DrawRectangle(Pens.Gray, 0, 0, 15, 15); }
            _swatches.Add(bmp);
            var h = hex;
            _recent.DropDownItems.Add(new ToolStripMenuItem(HezbClips.Core.Tools.ColorFormats.Format(c, format), bmp, (_, _) => click(h)));
        }
        _recent.Enabled = _recent.DropDownItems.Count > 0;
    }

    /// <summary>"Tài liệu PDF ({0} ảnh)" submenu (create / clear); hidden while the cart is empty.</summary>
    public void SetPdfCart(int count, Action create, Action clear)
    {
        _pdf.DropDownItems.Clear();
        _pdf.Text = Loc.T("Tài liệu PDF ({0} ảnh)", count);
        _pdf.DropDownItems.Add(Loc.T("Tạo PDF…"), null, (_, _) => create());
        _pdf.DropDownItems.Add(Loc.T("Xoá danh sách"), null, (_, _) => clear());
        _pdf.Visible = count > 0;
    }

    public void SetRecording(bool on) => _record.Text = on ? Loc.T("Dừng quay") : Loc.T("Quay màn hình");

#if DEBUG
    /// <summary>Test aid: write the three icons as PNG (enlarged) so the dots can be looked at.</summary>
    public void DebugDumpIcons(string dir)
    {
        foreach (var (name, ic) in new[] { ("normal", _normal), ("recording", _recIcon), ("paused", _pausedIcon) })
        {
            using var b = ic.ToBitmap(); using var big = new Bitmap(b.Width * 8, b.Height * 8);
            using (var g = Graphics.FromImage(big)) { g.Clear(Color.FromArgb(40, 40, 40)); g.InterpolationMode = InterpolationMode.NearestNeighbor; g.DrawImage(b, 0, 0, big.Width, big.Height); }
            big.Save(System.IO.Path.Combine(dir, $"icon-{name}.png"));
        }
    }
#endif

    public string Tooltip => _icon.Text;

    public void SetTooltip(string text) => _icon.Text = text.Length > 63 ? text[..63] : text;

    public void Balloon(string title, string text, Action? onClick = null)
    {
        _balloonClick = onClick;
        _icon.ShowBalloonTip(4000, title, text, ToolTipIcon.Info);
    }

    public void Dispose() { _icon.Visible = false; _icon.Dispose(); _recIcon.Dispose(); _pausedIcon.Dispose(); if (!ReferenceEquals(_normal, SystemIcons.Application)) _normal.Dispose(); }
}
