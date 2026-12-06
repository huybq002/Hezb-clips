using System.Globalization;
using System.Text.RegularExpressions;

namespace HezbClips.Core.Tools;

public enum ColorFormat { Hex, Rgb, Hsl }

public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>Colour value conversions for the colour picker: HEX "#RRGGBB", RGB "rgb(r, g, b)", HSL "hsl(h, s%, l%)", and back.</summary>
public static class ColorFormats
{
    public static string Hex(Rgb c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    public static string RgbText(Rgb c) => $"rgb({c.R}, {c.G}, {c.B})";
    public static string RgbPlain(Rgb c) => $"{c.R}, {c.G}, {c.B}";

    public static string HslText(Rgb c) { var (h, s, l) = ToHsl(c); return $"hsl({h}, {s}%, {l}%)"; }

    public static string Format(Rgb c, ColorFormat f) => f switch { ColorFormat.Rgb => RgbText(c), ColorFormat.Hsl => HslText(c), _ => Hex(c) };

    /// <summary>The next format in the cycle HEX, RGB, HSL (Tab in the picker).</summary>
    public static ColorFormat Next(ColorFormat f) => (ColorFormat)(((int)f + 1) % 3);

    /// <summary>Hue 0-359 (a hue that rounds to 360 wraps to 0), saturation and lightness 0-100, all rounded to whole numbers.</summary>
    public static (int H, int S, int L) ToHsl(Rgb c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double l = (max + min) / 2, h = 0, s = 0;
        if (d > 0)
        {
            s = d / (1 - Math.Abs(2 * l - 1));
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
        }
        int hi = (int)Math.Round(h, MidpointRounding.AwayFromZero) % 360;
        return (hi, (int)Math.Round(s * 100, MidpointRounding.AwayFromZero), (int)Math.Round(l * 100, MidpointRounding.AwayFromZero));
    }

    /// <summary>h in degrees (any value, wraps), s and l in 0-100 (clamped).</summary>
    public static Rgb FromHsl(double h, double s, double l)
    {
        h = ((h % 360) + 360) % 360; s = Math.Clamp(s, 0, 100) / 100; l = Math.Clamp(l, 0, 100) / 100;
        double c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = l - c / 2;
        (double r, double g, double b) = (int)(h / 60) switch
        {
            0 => (c, x, 0.0), 1 => (x, c, 0.0), 2 => (0.0, c, x), 3 => (0.0, x, c), 4 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        static byte B(double v) => (byte)Math.Clamp((int)Math.Round(v * 255, MidpointRounding.AwayFromZero), 0, 255);
        return new Rgb(B(r + m), B(g + m), B(b + m));
    }

    static readonly Regex HexRe = new(@"^#?([0-9a-fA-F]{6}|[0-9a-fA-F]{3})$", RegexOptions.Compiled);
    static readonly Regex NumsRe = new(@"^(?:(rgb|hsl)\s*\(\s*)?(-?\d+(?:\.\d+)?)\s*[, ]\s*(-?\d+(?:\.\d+)?)%?\s*[, ]\s*(-?\d+(?:\.\d+)?)%?\s*\)?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Accepts "#RRGGBB", "#RGB", "rgb(r, g, b)", "r, g, b" and "hsl(h, s%, l%)".</summary>
    public static bool TryParse(string? text, out Rgb color)
    {
        color = default;
        var t = text?.Trim();
        if (string.IsNullOrEmpty(t)) return false;
        var m = HexRe.Match(t);
        if (m.Success)
        {
            var v = m.Groups[1].Value;
            if (v.Length == 3) v = string.Concat(v.Select(ch => new string(ch, 2)));
            color = new Rgb(byte.Parse(v[..2], NumberStyles.HexNumber), byte.Parse(v[2..4], NumberStyles.HexNumber), byte.Parse(v[4..], NumberStyles.HexNumber));
            return true;
        }
        m = NumsRe.Match(t);
        if (!m.Success) return false;
        var a = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        var b = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        var c = double.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture);
        if (m.Groups[1].Value.Equals("hsl", StringComparison.OrdinalIgnoreCase))
        {
            if (b is < 0 or > 100 || c is < 0 or > 100) return false;
            color = FromHsl(a, b, c); return true;
        }
        if (a is < 0 or > 255 || b is < 0 or > 255 || c is < 0 or > 255) return false;
        color = new Rgb((byte)Math.Round(a), (byte)Math.Round(b), (byte)Math.Round(c));
        return true;
    }

    /// <summary>WCAG relative luminance (0 = black, 1 = white).</summary>
    public static double Luminance(Rgb c)
    {
        static double Lin(byte v) { var s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    /// <summary>WCAG contrast ratio, 1 to 21.</summary>
    public static double ContrastRatio(Rgb a, Rgb b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    public static double ContrastWithWhite(Rgb c) => ContrastRatio(c, new Rgb(255, 255, 255));
    public static double ContrastWithBlack(Rgb c) => ContrastRatio(c, new Rgb(0, 0, 0));
}

/// <summary>The last picked colours (newest first, no duplicates, at most <see cref="Max"/>), kept as "#RRGGBB".</summary>
public static class RecentColors
{
    public const int Max = 10;

    public static List<string> Add(IEnumerable<string>? list, string hex)
    {
        var norm = hex.Trim().ToUpperInvariant();
        var r = new List<string> { norm };
        if (list is not null) r.AddRange(list.Select(x => x.Trim().ToUpperInvariant()).Where(x => x.Length > 0 && x != norm));
        return r.Take(Max).ToList();
    }
}

/// <summary>Ruler arithmetic in whole physical pixels.</summary>
public static class Measure
{
    public static int Width(int x1, int x2) => Math.Abs(x2 - x1);
    public static int Height(int y1, int y2) => Math.Abs(y2 - y1);
    public static double Diagonal(int dx, int dy) => Math.Sqrt((double)dx * dx + (double)dy * dy);

    /// <summary>Shift held: keep the longer axis and lock the other to the start (horizontal or vertical line).</summary>
    public static (int X, int Y) SnapToAxis(int startX, int startY, int endX, int endY)
        => Math.Abs(endX - startX) >= Math.Abs(endY - startY) ? (endX, startY) : (startX, endY);

    /// <summary>"320 × 180 px".</summary>
    public static string Size(int w, int h) => $"{w} × {h} px";

    /// <summary>Diagonal with one decimal, invariant ("367.7").</summary>
    public static string DiagonalText(int dx, int dy) => Diagonal(dx, dy).ToString("0.0", CultureInfo.InvariantCulture);
}
