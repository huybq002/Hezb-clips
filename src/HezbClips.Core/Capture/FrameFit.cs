namespace HezbClips.Core.Capture;

/// <summary>Where a source frame lands inside a fixed-size output frame (aspect kept, black bars around).</summary>
public readonly record struct FitRect(int X, int Y, int Width, int Height);

/// <summary>Window recording keeps one output size for the whole video; frames of a resized window are scaled to fit it.</summary>
public static class FrameFit
{
    /// <summary>Largest rectangle with the source's aspect that fits the destination, centred; never outside the destination.</summary>
    public static FitRect Compute(int srcW, int srcH, int dstW, int dstH)
    {
        if (srcW <= 0 || srcH <= 0 || dstW <= 0 || dstH <= 0) return new FitRect(0, 0, 0, 0);
        if (srcW == dstW && srcH == dstH) return new FitRect(0, 0, dstW, dstH);
        // compare srcW/srcH with dstW/dstH without floating point
        long wide = (long)srcW * dstH, tall = (long)dstW * srcH;
        int w, h;
        if (wide >= tall) { w = dstW; h = (int)Math.Min(dstH, Math.Max(1, ((long)srcH * dstW * 2 + srcW) / (2L * srcW))); }
        else { h = dstH; w = (int)Math.Min(dstW, Math.Max(1, ((long)srcW * dstH * 2 + srcH) / (2L * srcH))); }
        return new FitRect((dstW - w) / 2, (dstH - h) / 2, w, h);
    }

    /// <summary>Output size chosen once at the start: the window size rounded down to even numbers (the encoder needs them),
    /// shrunk with the same aspect when it exceeds the limit (4K by default). Never below 2 x 2.</summary>
    public static (int W, int H) InitialSize(int w, int h, int maxW = 3840, int maxH = 2160)
    {
        if (w <= 0 || h <= 0) return (0, 0);
        if (w > maxW || h > maxH) { var f = Compute(w, h, maxW, maxH); w = f.Width; h = f.Height; }
        return (Math.Max(2, w & ~1), Math.Max(2, h & ~1));
    }

    /// <summary>Scales a BGRA frame into the destination buffer inside the fitted rectangle and paints the rest opaque black.
    /// Same size: one block copy. Otherwise nearest-neighbour with a precomputed column map: cost is about one pass over the
    /// destination pixels (roughly 2-4 ms for 1080p on a laptop CPU), paid at most once per output frame, and only while the
    /// window size differs from the output size.</summary>
    public static void Blit(byte[] src, int srcW, int srcH, byte[] dst, int dstW, int dstH)
    {
        if (src.Length < srcW * srcH * 4 || dst.Length < dstW * dstH * 4) throw new ArgumentException("buffer too small");
        if (srcW == dstW && srcH == dstH) { Buffer.BlockCopy(src, 0, dst, 0, dstW * dstH * 4); return; }
        var fit = Compute(srcW, srcH, dstW, dstH);
        var span = dst.AsSpan(0, dstW * dstH * 4);
        for (int i = 0; i < span.Length; i += 4) { span[i] = 0; span[i + 1] = 0; span[i + 2] = 0; span[i + 3] = 255; }
        if (fit.Width == 0) return;
        var map = new int[fit.Width];
        for (int x = 0; x < fit.Width; x++) map[x] = Math.Min(srcW - 1, (int)((x + 0.5) * srcW / fit.Width)) * 4;
        for (int y = 0; y < fit.Height; y++)
        {
            int sy = Math.Min(srcH - 1, (int)((y + 0.5) * srcH / fit.Height));
            int srow = sy * srcW * 4, drow = ((fit.Y + y) * dstW + fit.X) * 4;
            for (int x = 0; x < fit.Width; x++)
            {
                int so = srow + map[x], d = drow + x * 4;
                dst[d] = src[so]; dst[d + 1] = src[so + 1]; dst[d + 2] = src[so + 2]; dst[d + 3] = 255;
            }
        }
    }
}
