namespace HezbClips.Core.Documents;

public enum PdfPageSize { Original, A4, Letter }

/// <summary>A rectangle in PDF points (1 pt = 1/72 inch), origin top-left.</summary>
public readonly record struct PtRect(double X, double Y, double Width, double Height);

/// <summary>Where an image goes on a PDF page. Pure maths, no Skia: easy to test.</summary>
public static class PageLayout
{
    /// <summary>Screen images are 96 dpi, PDF points are 72 dpi.</summary>
    public const double PointsPerPixel = 72.0 / 96.0;
    public const double A4Width = 210 * 72 / 25.4, A4Height = 297 * 72 / 25.4;
    public const double LetterWidth = 612, LetterHeight = 792;
    /// <summary>Images are resampled to at most this many pixels per inch of their place on the page.</summary>
    public const double TargetDpi = 150;
    /// <summary>Hard cap on the longer side of an embedded image (keeps 8K screenshots from bloating the file).</summary>
    public const int MaxSidePixels = 4096;

    public static double MmToPt(double mm) => mm * 72 / 25.4;

    /// <summary>Page size and the image's destination on it. Original: the page is the image (at 96 dpi) plus the margin on every
    /// side. A4/Letter: portrait, or landscape for a wide image; the image is scaled (up or down) to fit inside the margins,
    /// keeping its aspect ratio, and centred.</summary>
    public static (double PageWidth, double PageHeight, PtRect Dest) Fit(int imageW, int imageH, PdfPageSize page, double marginPt)
    {
        if (imageW < 1 || imageH < 1) throw new ArgumentOutOfRangeException(nameof(imageW), "image size must be positive");
        var m = Math.Max(0, marginPt);
        if (page == PdfPageSize.Original)
        {
            double w = imageW * PointsPerPixel, h = imageH * PointsPerPixel;
            return (w + 2 * m, h + 2 * m, new PtRect(m, m, w, h));
        }
        var (pw, ph) = page == PdfPageSize.A4 ? (A4Width, A4Height) : (LetterWidth, LetterHeight);
        if (imageW > imageH) (pw, ph) = (ph, pw);
        var availW = Math.Max(1, pw - 2 * m); var availH = Math.Max(1, ph - 2 * m);
        var scale = Math.Min(availW / imageW, availH / imageH);
        double dw = imageW * scale, dh = imageH * scale;
        return (pw, ph, new PtRect((pw - dw) / 2, (ph - dh) / 2, dw, dh));
    }

    /// <summary>Pixel size to embed an image at: its place on the page at <see cref="TargetDpi"/>, never larger than the
    /// source and never above <see cref="MaxSidePixels"/> on the longer side. Aspect ratio is kept.</summary>
    public static (int W, int H) TargetPixels(int imageW, int imageH, PtRect dest)
    {
        double k = 1;
        k = Math.Min(k, dest.Width * TargetDpi / 72 / imageW);
        k = Math.Min(k, dest.Height * TargetDpi / 72 / imageH);
        k = Math.Min(k, (double)MaxSidePixels / Math.Max(imageW, imageH));
        return (Math.Max(1, (int)Math.Round(imageW * k)), Math.Max(1, (int)Math.Round(imageH * k)));
    }
}
