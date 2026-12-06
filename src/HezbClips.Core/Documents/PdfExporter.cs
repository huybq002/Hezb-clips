using HezbClips.Core.Imaging;
using HezbClips.Core.Output;
using SkiaSharp;

namespace HezbClips.Core.Documents;

public sealed record PdfOptions(PdfPageSize PageSize = PdfPageSize.Original, int MarginMm = 0, int JpegQuality = 80, bool PageNumbers = false, string? Title = null);

/// <summary>Result of an export: pages written, and the files that could not be read (skipped, with the reason).</summary>
public sealed record PdfResult(string Path, int Pages, IReadOnlyList<(string File, string Reason)> Skipped);

/// <summary>Images -> one multi-page PDF with SkiaSharp's own PDF writer. One decoded image is held at a time; each is flattened
/// on white, shrunk to a sensible resolution and embedded as JPEG (PDF stores the JPEG bytes as they are).</summary>
public static class PdfExporter
{
    /// <summary>Documents\Hezb_yyyyMMdd_HHmmss.pdf under <paramref name="outputDir"/>; never an existing name.</summary>
    public static string NextOutputPath(string outputDir, DateTime now, Func<string, bool> exists) =>
        FileNamer.Next(System.IO.Path.Combine(outputDir, "Documents"), "Hezb", "pdf", now, exists);

    /// <summary>Writes the PDF to <paramref name="outputPath"/> (folder created). Cancelling deletes the partial file and throws
    /// <see cref="OperationCanceledException"/>. Throws <see cref="InvalidOperationException"/> (file removed) when no image was readable.
    /// <paramref name="progress"/> gets (done, total) after each image.</summary>
    public static PdfResult Export(IReadOnlyList<string> images, string outputPath, PdfOptions options, Action<int, int>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(outputPath))!);
        var skipped = new List<(string, string)>();
        int pages = 0;
        var margin = PageLayout.MmToPt(options.MarginMm);
        var quality = Math.Clamp(options.JpegQuality, 1, 100);
        var meta = new SKDocumentPdfMetadata
        {
            Title = options.Title, Author = "Hezb Clips", Creator = "Hezb Clips", Producer = "Hezb Clips",
            Creation = DateTime.Now, Modified = DateTime.Now,
        };
        try
        {
            using (var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.Read))
            using (var doc = SKDocument.CreatePdf(fs, meta))
            {
                for (int i = 0; i < images.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        using var raster = Raster.Load(images[i]);
                        var (pw, ph, dest) = PageLayout.Fit(raster.Width, raster.Height, options.PageSize, margin);
                        var (tw, th) = PageLayout.TargetPixels(raster.Width, raster.Height, dest);
                        using var jpeg = Flatten(raster, tw, th, quality);
                        using var canvasPage = doc.BeginPage((float)pw, (float)ph);
                        using var skImage = SKImage.FromEncodedData(jpeg);
                        canvasPage.DrawImage(skImage, new SKRect((float)dest.X, (float)dest.Y, (float)(dest.X + dest.Width), (float)(dest.Y + dest.Height)),
                            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                        if (options.PageNumbers) DrawPageNumber(canvasPage, pw, ph, pages + 1, images.Count);
                        doc.EndPage();
                        pages++;
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        skipped.Add((images[i], ex.Message));
                    }
                    progress?.Invoke(i + 1, images.Count);
                }
                ct.ThrowIfCancellationRequested();
                if (pages == 0) { doc.Abort(); }
                else doc.Close();
            }
            if (pages == 0) throw new InvalidOperationException("no readable image");
            return new PdfResult(outputPath, pages, skipped);
        }
        catch
        {
            try { File.Delete(outputPath); } catch (IOException) { }
            throw;
        }
    }

    /// <summary>White background, image scaled to w x h, encoded as JPEG (PDF cannot hold transparency from a JPEG).</summary>
    static SKData Flatten(Raster src, int w, int h, int quality)
    {
        using var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bmp))
        {
            canvas.Clear(SKColors.White);
            using var img = SKImage.FromBitmap(src.Bitmap);
            canvas.DrawImage(img, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        using var pix = SKImage.FromBitmap(bmp);
        return pix.Encode(SKEncodedImageFormat.Jpeg, quality) ?? throw new InvalidDataException("JPEG encode failed");
    }

    /// <summary>Drawn as vector outlines, not as text: a text run makes Skia embed the font (about 0.5 MB per file).</summary>
    static void DrawPageNumber(SKCanvas c, double pw, double ph, int n, int total)
    {
        using var font = new SKFont(SKTypeface.Default, 9);
        using var paint = new SKPaint { Color = new SKColor(90, 90, 90), IsAntialias = true, Style = SKPaintStyle.Fill };
        var text = $"{n} / {total}";
        var width = font.MeasureText(text);
        using var path = font.GetTextPath(text, new SKPoint((float)(pw / 2) - width / 2, (float)(ph - 12)));
        c.DrawPath(path, paint);
    }
}
