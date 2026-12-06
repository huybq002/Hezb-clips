using System.Text;
using System.Text.RegularExpressions;
using HezbClips.Core.Documents;
using HezbClips.Core.Imaging;
using Xunit;

namespace HezbClips.Core.Tests;

public class PageLayoutTests
{
    const double A4W = 595.2756, A4H = 841.8898;

    [Fact]
    public void Original_page_is_image_in_points_at_96_dpi()
    {
        var (w, h, d) = PageLayout.Fit(800, 600, PdfPageSize.Original, 0);
        Assert.Equal(600, w, 6); Assert.Equal(450, h, 6);
        Assert.Equal(new PtRect(0, 0, 600, 450), d);
    }

    [Fact]
    public void Original_page_grows_by_the_margin_on_every_side()
    {
        var m = PageLayout.MmToPt(10); // 28.3465 pt
        var (w, h, d) = PageLayout.Fit(800, 600, PdfPageSize.Original, m);
        Assert.Equal(600 + 2 * m, w, 6); Assert.Equal(450 + 2 * m, h, 6);
        Assert.Equal(m, d.X, 6); Assert.Equal(m, d.Y, 6); Assert.Equal(600, d.Width, 6); Assert.Equal(450, d.Height, 6);
    }

    [Fact]
    public void A4_portrait_image_fits_by_height_and_is_centred()
    {
        var (w, h, d) = PageLayout.Fit(1000, 2000, PdfPageSize.A4, 0);
        Assert.Equal(A4W, w, 3); Assert.Equal(A4H, h, 3);
        Assert.Equal(A4H / 2, d.Width, 3); Assert.Equal(A4H, d.Height, 3);
        Assert.Equal((A4W - A4H / 2) / 2, d.X, 3); Assert.Equal(0, d.Y, 6);
    }

    [Fact]
    public void A4_wide_image_goes_landscape_and_fits_by_width()
    {
        var (w, h, d) = PageLayout.Fit(1920, 1080, PdfPageSize.A4, 0);
        Assert.Equal(A4H, w, 3); Assert.Equal(A4W, h, 3);
        Assert.Equal(A4H, d.Width, 3); Assert.Equal(A4H * 1080 / 1920, d.Height, 3);
        Assert.Equal(0, d.X, 6); Assert.Equal((A4W - d.Height) / 2, d.Y, 3);
    }

    [Fact]
    public void Letter_square_image_stays_portrait_with_margin()
    {
        var m = PageLayout.MmToPt(20);
        var (w, h, d) = PageLayout.Fit(500, 500, PdfPageSize.Letter, m);
        Assert.Equal(612, w); Assert.Equal(792, h);
        Assert.Equal(612 - 2 * m, d.Width, 6); Assert.Equal(d.Width, d.Height, 6);
        Assert.Equal(m, d.X, 6); Assert.Equal((792 - d.Height) / 2, d.Y, 6);
    }

    [Fact]
    public void Tiny_image_is_scaled_up_and_huge_image_down_to_fit()
    {
        var (_, _, tiny) = PageLayout.Fit(16, 16, PdfPageSize.Letter, 0);
        Assert.Equal(612, tiny.Width, 6);
        var (_, _, huge) = PageLayout.Fit(7680, 4320, PdfPageSize.Letter, 0);
        Assert.Equal(792, huge.Width, 6); Assert.Equal(792 * 4320.0 / 7680, huge.Height, 6); // landscape page
    }

    [Fact]
    public void Margin_larger_than_page_still_gives_positive_rect()
    {
        var (_, _, d) = PageLayout.Fit(100, 100, PdfPageSize.A4, 1000);
        Assert.True(d.Width > 0 && d.Height > 0);
    }

    [Fact]
    public void Mm_to_points() => Assert.Equal(72, PageLayout.MmToPt(25.4), 9);

    [Fact]
    public void Bad_size_throws() => Assert.Throws<ArgumentOutOfRangeException>(() => PageLayout.Fit(0, 10, PdfPageSize.A4, 0));

    [Fact]
    public void Target_pixels_never_upscale_and_cap_the_long_side()
    {
        // small image on a big page: unchanged
        Assert.Equal((100, 50), PageLayout.TargetPixels(100, 50, new PtRect(0, 0, 595, 297)));
        // 8K on A4 landscape (842 x 473 pt) at 150 dpi: 1754 x 987
        var (_, _, d) = PageLayout.Fit(7680, 4320, PdfPageSize.A4, 0);
        var (w, h) = PageLayout.TargetPixels(7680, 4320, d);
        Assert.InRange(w, 1753, 1755); Assert.InRange(h, 986, 988);
        // 8K in original size: 5760 x 3240 pt would be 12000 px, capped to 4096 on the long side
        var (_, _, o) = PageLayout.Fit(7680, 4320, PdfPageSize.Original, 0);
        Assert.Equal((4096, 2304), PageLayout.TargetPixels(7680, 4320, o));
    }
}

public class SelectionModelTests
{
    static readonly string[] L = { "a", "b", "c", "d", "e", "f" };

    [Fact]
    public void Ctrl_click_toggles_and_keeps_others()
    {
        var s = new SelectionModel();
        s.CtrlClick("b"); s.CtrlClick("d");
        Assert.Equal(new[] { "b", "d" }, s.Ordered(L));
        s.CtrlClick("b");
        Assert.Equal(new[] { "d" }, s.Ordered(L));
    }

    [Fact]
    public void Shift_click_selects_range_from_anchor_both_directions_and_replaces()
    {
        var s = new SelectionModel();
        s.CtrlClick("c");
        s.ShiftClick(L, "e");
        Assert.Equal(new[] { "c", "d", "e" }, s.Ordered(L));
        s.ShiftClick(L, "a"); // anchor is still c
        Assert.Equal(new[] { "a", "b", "c" }, s.Ordered(L));
    }

    [Fact]
    public void Ctrl_shift_extends_instead_of_replacing()
    {
        var s = new SelectionModel();
        s.CtrlClick("a"); s.CtrlClick("e");
        s.ShiftClick(L, "f", extend: true); // anchor e
        Assert.Equal(new[] { "a", "e", "f" }, s.Ordered(L));
    }

    [Fact]
    public void Shift_click_without_anchor_selects_just_that_item()
    {
        var s = new SelectionModel();
        s.ShiftClick(L, "d");
        Assert.Equal(new[] { "d" }, s.Ordered(L));
        s.ShiftClick(L, "f");
        Assert.Equal(new[] { "d", "e", "f" }, s.Ordered(L));
    }

    [Fact]
    public void Plain_click_selects_only_that_item_and_sets_anchor()
    {
        var s = new SelectionModel();
        s.CtrlClick("a"); s.CtrlClick("b");
        s.Click("c");
        Assert.Equal(new[] { "c" }, s.Ordered(L));
        s.ShiftClick(L, "e");
        Assert.Equal(new[] { "c", "d", "e" }, s.Ordered(L));
    }

    [Fact]
    public void Select_all_and_clear()
    {
        var s = new SelectionModel();
        s.SelectAll(L);
        Assert.Equal(6, s.Count);
        s.Clear();
        Assert.Equal(0, s.Count);
        Assert.False(s.IsSelected("a"));
    }

    [Fact]
    public void Retain_drops_items_no_longer_shown_and_anchor_with_them()
    {
        var s = new SelectionModel();
        s.CtrlClick("a"); s.CtrlClick("c");
        s.Retain(new[] { "a", "b" });
        Assert.Equal(new[] { "a" }, s.Ordered(L));
        s.ShiftClick(new[] { "a", "b" }, "b"); // anchor c is gone: starts at b
        Assert.Equal(new[] { "b" }, s.Ordered(L));
    }

    [Fact]
    public void Ordered_follows_the_shown_order_not_the_click_order()
    {
        var s = new SelectionModel();
        s.CtrlClick("e"); s.CtrlClick("a");
        Assert.Equal(new[] { "a", "e" }, s.Ordered(L));
        Assert.Equal(new[] { "e", "a" }, s.Ordered(new[] { "e", "x", "a" }));
    }
}

public class PdfExporterTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "hezb-pdf-" + Guid.NewGuid().ToString("N"));
    public PdfExporterTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    string Png(string name, int w, int h, Rgba c)
    {
        var p = Path.Combine(_dir, name);
        using var r = new Raster(w, h, c); r.SavePng(p); return p;
    }

    string Jpg(string name, int w, int h, Rgba c)
    {
        var p = Path.Combine(_dir, name);
        using var r = new Raster(w, h, c); r.SaveJpeg(p, 90); return p;
    }

    static string Text(string path) => Encoding.Latin1.GetString(File.ReadAllBytes(path));
    static int PageCount(string pdf) => Regex.Matches(pdf, @"/Type\s*/Page(?![s\w])").Count;

    [Fact]
    public void Three_images_make_a_three_page_pdf_with_title()
    {
        var files = new[] { Png("a.png", 400, 300, new Rgba(200, 30, 30, 255)), Jpg("b.jpg", 300, 500, new Rgba(30, 200, 30, 255)), Png("c.png", 100, 100, new Rgba(30, 30, 200, 128)) };
        var calls = new List<(int, int)>();
        var res = PdfExporter.Export(files, Path.Combine(_dir, "out", "x.pdf"), new PdfOptions(PdfPageSize.A4, 10, 80, true, "Báo cáo test"), (d, t) => calls.Add((d, t)));
        Assert.Equal(3, res.Pages); Assert.Empty(res.Skipped);
        Assert.Equal(new[] { (1, 3), (2, 3), (3, 3) }, calls);
        var bytes = File.ReadAllBytes(res.Path);
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
        var text = Text(res.Path);
        Assert.Equal(3, PageCount(text));
        Assert.Matches(@"/Count 3", text);
        Assert.Contains("Hezb Clips", text);
        Assert.InRange(bytes.Length, 1000, 200_000);
    }

    [Fact]
    public void Title_metadata_is_written()
    {
        var f = Png("a.png", 50, 50, new Rgba(1, 2, 3, 255));
        var res = PdfExporter.Export(new[] { f }, Path.Combine(_dir, "t.pdf"), new PdfOptions(Title: "My Report"));
        Assert.Contains("My Report", Text(res.Path));
    }

    [Fact]
    public void Original_size_uses_image_size_in_points()
    {
        var f = Png("a.png", 800, 600, new Rgba(1, 2, 3, 255));
        var res = PdfExporter.Export(new[] { f }, Path.Combine(_dir, "o.pdf"), new PdfOptions());
        Assert.Matches(@"/MediaBox\s*\[\s*0\s+0\s+600\s+450\s*\]", Text(res.Path));
    }

    [Fact]
    public void Unreadable_file_is_skipped_and_reported()
    {
        var bad = Path.Combine(_dir, "bad.png"); File.WriteAllText(bad, "not an image");
        var missing = Path.Combine(_dir, "missing.png");
        var good = Png("g.png", 60, 40, new Rgba(9, 9, 9, 255));
        var res = PdfExporter.Export(new[] { bad, good, missing }, Path.Combine(_dir, "s.pdf"), new PdfOptions());
        Assert.Equal(1, res.Pages);
        Assert.Equal(new[] { bad, missing }, res.Skipped.Select(s => s.File).ToArray());
        Assert.Equal(1, PageCount(Text(res.Path)));
    }

    [Fact]
    public void No_readable_image_throws_and_leaves_no_file()
    {
        var bad = Path.Combine(_dir, "bad.png"); File.WriteAllText(bad, "x");
        var outp = Path.Combine(_dir, "n.pdf");
        Assert.Throws<InvalidOperationException>(() => PdfExporter.Export(new[] { bad }, outp, new PdfOptions()));
        Assert.False(File.Exists(outp));
    }

    [Fact]
    public void Cancel_deletes_the_partial_file()
    {
        var files = Enumerable.Range(0, 4).Select(i => Png($"{i}.png", 200, 200, new Rgba(5, 5, 5, 255))).ToArray();
        var outp = Path.Combine(_dir, "c.pdf");
        using var cts = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => PdfExporter.Export(files, outp, new PdfOptions(), (d, _) => { if (d == 2) cts.Cancel(); }, cts.Token));
        Assert.False(File.Exists(outp));
    }

    [Fact]
    public void Lower_jpeg_quality_makes_a_smaller_file_and_downscale_keeps_big_images_small()
    {
        // noisy image so quality matters
        var p = Path.Combine(_dir, "noise.png");
        using (var r = new Raster(1600, 1200, new Rgba(0, 0, 0, 255)))
        {
            var rnd = new Random(1); var span = r.Bitmap.GetPixelSpan();
            for (int i = 0; i < span.Length; i++) span[i] = (byte)rnd.Next(256);
            r.SavePng(p);
        }
        var hi = PdfExporter.Export(new[] { p }, Path.Combine(_dir, "hi.pdf"), new PdfOptions(PdfPageSize.A4, 0, 95));
        var lo = PdfExporter.Export(new[] { p }, Path.Combine(_dir, "lo.pdf"), new PdfOptions(PdfPageSize.A4, 0, 60));
        Assert.True(new FileInfo(lo.Path).Length < new FileInfo(hi.Path).Length);
        // A4 landscape is 1754 px wide at 150 dpi: the 1600 px source is kept; a JPEG of noise stays well under the PNG's size
        Assert.True(new FileInfo(hi.Path).Length < new FileInfo(p).Length);
    }

    [Fact]
    public void Output_path_is_under_Documents_and_never_overwrites()
    {
        var now = new DateTime(2026, 3, 4, 5, 6, 7);
        var first = PdfExporter.NextOutputPath(_dir, now, File.Exists);
        Assert.Equal(Path.Combine(_dir, "Documents", "Hezb_20260304_050607.pdf"), first);
        Directory.CreateDirectory(Path.Combine(_dir, "Documents")); File.WriteAllText(first, "x");
        Assert.Equal(Path.Combine(_dir, "Documents", "Hezb_20260304_050607_1.pdf"), PdfExporter.NextOutputPath(_dir, now, File.Exists));
    }
}
