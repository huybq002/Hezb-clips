using HezbClips.Core.Settings;
using HezbClips.Core.Tools;
using Xunit;

namespace HezbClips.Core.Tests;

public class ColorToolsTests
{
    static Rgb C(int r, int g, int b) => new((byte)r, (byte)g, (byte)b);

    [Theory]
    [InlineData(0, 0, 0, "#000000", "rgb(0, 0, 0)", "hsl(0, 0%, 0%)")]
    [InlineData(255, 255, 255, "#FFFFFF", "rgb(255, 255, 255)", "hsl(0, 0%, 100%)")]
    [InlineData(128, 128, 128, "#808080", "rgb(128, 128, 128)", "hsl(0, 0%, 50%)")]
    [InlineData(255, 0, 0, "#FF0000", "rgb(255, 0, 0)", "hsl(0, 100%, 50%)")]
    [InlineData(0, 255, 0, "#00FF00", "rgb(0, 255, 0)", "hsl(120, 100%, 50%)")]
    [InlineData(0, 0, 255, "#0000FF", "rgb(0, 0, 255)", "hsl(240, 100%, 50%)")]
    [InlineData(255, 255, 0, "#FFFF00", "rgb(255, 255, 0)", "hsl(60, 100%, 50%)")]
    [InlineData(0, 255, 255, "#00FFFF", "rgb(0, 255, 255)", "hsl(180, 100%, 50%)")]
    [InlineData(255, 0, 255, "#FF00FF", "rgb(255, 0, 255)", "hsl(300, 100%, 50%)")]
    [InlineData(18, 52, 86, "#123456", "rgb(18, 52, 86)", "hsl(210, 65%, 20%)")]
    [InlineData(10, 11, 12, "#0A0B0C", "rgb(10, 11, 12)", "hsl(210, 9%, 4%)")]
    public void Formats(int r, int g, int b, string hex, string rgb, string hsl)
    {
        var c = C(r, g, b);
        Assert.Equal(hex, ColorFormats.Hex(c));
        Assert.Equal(rgb, ColorFormats.RgbText(c));
        Assert.Equal($"{r}, {g}, {b}", ColorFormats.RgbPlain(c));
        Assert.Equal(hsl, ColorFormats.HslText(c));
        Assert.Equal(ColorFormats.Format(c, ColorFormat.Hex), hex);
        Assert.Equal(ColorFormats.Format(c, ColorFormat.Rgb), rgb);
    }

    [Fact]
    public void Hsl_edges_and_hue_wrap()
    {
        Assert.Equal((0, 0, 0), ColorFormats.ToHsl(C(0, 0, 0)));      // l = 0
        Assert.Equal((0, 0, 100), ColorFormats.ToHsl(C(255, 255, 255))); // l = 1
        Assert.Equal((0, 0, 50), ColorFormats.ToHsl(C(128, 128, 128)));  // s = 0
        // hue just below 360 rounds to 360 and must wrap to 0
        Assert.Equal(0, ColorFormats.ToHsl(C(255, 0, 1)).H);
        Assert.Equal(359, ColorFormats.ToHsl(C(255, 0, 5)).H);
        Assert.Equal(new Rgb(255, 0, 0), ColorFormats.FromHsl(360, 100, 50));
        Assert.Equal(new Rgb(255, 0, 0), ColorFormats.FromHsl(-360, 100, 50));
        Assert.Equal(new Rgb(0, 255, 0), ColorFormats.FromHsl(480, 100, 50));
        Assert.Equal(new Rgb(0, 0, 0), ColorFormats.FromHsl(123, 50, 0));
        Assert.Equal(new Rgb(255, 255, 255), ColorFormats.FromHsl(123, 50, 100));
        Assert.Equal(new Rgb(128, 128, 128), ColorFormats.FromHsl(77, 0, 50));
    }

    [Fact]
    public void Round_trips_through_text()
    {
        foreach (var c in new[] { C(0, 0, 0), C(255, 255, 255), C(12, 200, 99), C(1, 2, 3), C(250, 128, 114) })
        {
            Assert.True(ColorFormats.TryParse(ColorFormats.Hex(c), out var a)); Assert.Equal(c, a);
            Assert.True(ColorFormats.TryParse(ColorFormats.RgbText(c), out var b)); Assert.Equal(c, b);
            Assert.True(ColorFormats.TryParse(ColorFormats.RgbPlain(c), out var d)); Assert.Equal(c, d);
        }
        // HSL is rounded to whole numbers, so it is close, not exact
        var s = C(250, 128, 114);
        Assert.True(ColorFormats.TryParse(ColorFormats.HslText(s), out var h));
        Assert.True(Math.Abs(h.R - s.R) <= 3 && Math.Abs(h.G - s.G) <= 3 && Math.Abs(h.B - s.B) <= 3);
    }

    [Theory]
    [InlineData("#abc", 0xAA, 0xBB, 0xCC)]
    [InlineData("  ff8000 ", 255, 128, 0)]
    [InlineData("RGB(1,2,3)", 1, 2, 3)]
    [InlineData("hsl(120, 100%, 50%)", 0, 255, 0)]
    public void Parse_accepts(string text, int r, int g, int b)
    {
        Assert.True(ColorFormats.TryParse(text, out var c)); Assert.Equal(C(r, g, b), c);
    }

    [Theory]
    [InlineData("")] [InlineData("#12345")] [InlineData("rgb(256, 0, 0)")] [InlineData("hsl(10, 120%, 50%)")] [InlineData("blue")] [InlineData(null)]
    public void Parse_rejects(string? text) => Assert.False(ColorFormats.TryParse(text, out _));

    [Fact]
    public void Format_cycle() 
    {
        Assert.Equal(ColorFormat.Rgb, ColorFormats.Next(ColorFormat.Hex));
        Assert.Equal(ColorFormat.Hsl, ColorFormats.Next(ColorFormat.Rgb));
        Assert.Equal(ColorFormat.Hex, ColorFormats.Next(ColorFormat.Hsl));
    }

    [Fact]
    public void Contrast_known_pairs()
    {
        Assert.Equal(21.0, ColorFormats.ContrastRatio(C(0, 0, 0), C(255, 255, 255)), 3);
        Assert.Equal(1.0, ColorFormats.ContrastRatio(C(77, 77, 77), C(77, 77, 77)), 6);
        Assert.Equal(21.0, ColorFormats.ContrastWithWhite(C(0, 0, 0)), 3);
        Assert.Equal(21.0, ColorFormats.ContrastWithBlack(C(255, 255, 255)), 3);
        Assert.Equal(4.54, ColorFormats.ContrastWithWhite(C(118, 118, 118)), 2); // #767676 on white: the classic AA threshold
        Assert.InRange(ColorFormats.ContrastWithWhite(C(0, 0, 255)), 8.5, 8.7);   // pure blue on white: 8.59
    }

    [Fact]
    public void Measure_helpers()
    {
        Assert.Equal(300, Measure.Width(100, 400)); Assert.Equal(300, Measure.Width(400, 100));
        Assert.Equal(200, Measure.Height(50, 250));
        Assert.Equal(5.0, Measure.Diagonal(3, 4));
        Assert.Equal("360.6", Measure.DiagonalText(300, 200));
        Assert.Equal("320 × 180 px", Measure.Size(320, 180));
        Assert.Equal((400, 50), Measure.SnapToAxis(100, 50, 400, 70));   // mostly horizontal
        Assert.Equal((100, 250), Measure.SnapToAxis(100, 50, 130, 250)); // mostly vertical
        Assert.Equal((10, 10), Measure.SnapToAxis(10, 10, 10, 10));
    }

    [Fact]
    public void Recent_colours_max_ten_dedup_newest_first()
    {
        var l = new List<string>();
        for (int i = 0; i < 12; i++) l = RecentColors.Add(l, $"#0000{i:X2}");
        Assert.Equal(10, l.Count);
        Assert.Equal("#00000B", l[0]); Assert.Equal("#000002", l[9]);
        l = RecentColors.Add(l, "#000005");            // already there: moves to the front
        Assert.Equal(10, l.Count); Assert.Equal("#000005", l[0]); Assert.Single(l, "#000005");
        l = RecentColors.Add(l, "#ffffff"); l = RecentColors.Add(l, "#FFFFFF");
        Assert.Equal(new[] { "#FFFFFF", "#000005" }, l.Take(2));
        Assert.Equal(new[] { "#112233" }, RecentColors.Add(null, "#112233"));
    }

    [Fact]
    public void New_hotkeys_are_unique_defaults()
    {
        var s = new AppSettings();
        var all = new[] { s.HotkeyRegionShot, s.HotkeyFullShot, s.HotkeyRecord, s.HotkeyGif, s.HotkeyLibrary, s.HotkeyCopyRegion, s.HotkeyWindowShot,
            s.HotkeyDelayShot, s.HotkeyPinShot, s.HotkeyScroll, s.HotkeyPause, s.HotkeyColorPicker, s.HotkeyRuler };
        Assert.Equal("Ctrl+Alt+Y", s.HotkeyColorPicker); Assert.Equal("Ctrl+Alt+M", s.HotkeyRuler);
        Assert.Equal(all.Length, all.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(ColorFormat.Hex, s.ColorFormat);
    }
}
