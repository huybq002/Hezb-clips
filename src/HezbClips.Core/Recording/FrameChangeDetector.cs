namespace HezbClips.Core.Recording;

/// <summary>
/// Tells whether the recorded screen changed, from the BGRA frames the recorder already receives. Every
/// <see cref="SampleEvery"/> it shrinks a frame to a small grid of average brightness values (a cheap hash of a
/// downscaled copy) and compares it with the previous grid. Tiny changes (a blinking caret, a clock digit) stay
/// below <see cref="CellThreshold"/> and count as static; a window opening, a video or a scroll does not.
/// The cursor is not in the frames (capture runs without it). Frames must be consumed inside the call: the
/// capture buffer is reused.
/// </summary>
public sealed class FrameChangeDetector : IScreenChange
{
    public const int GridW = 32, GridH = 18;
    /// <summary>Brightness difference (0-255) of one grid cell that counts as a real change.</summary>
    public const int CellThreshold = 16;
    public static readonly TimeSpan SampleEvery = TimeSpan.FromMilliseconds(500);

    readonly int _w, _h;
    readonly Func<TimeSpan> _clock;
    byte[]? _prev;
    TimeSpan _nextSample;
    volatile bool _changed;

    public FrameChangeDetector(int width, int height, Func<TimeSpan> clock)
    {
        _w = width; _h = height; _clock = clock;
    }

    /// <summary>Feed every captured frame; only one per <see cref="SampleEvery"/> is looked at.</summary>
    public void Observe(ReadOnlyMemory<byte> bgra)
    {
        var now = _clock();
        if (now < _nextSample) return;
        _nextSample = now + SampleEvery;
        var grid = Signature(bgra.Span, _w, _h);
        if (grid is null) { _changed = true; _prev = null; return; } // unexpected frame size
        if (_prev is not null && Differs(_prev, grid)) _changed = true;
        _prev = grid;
    }

    public bool ChangedSinceLastTick()
    {
        var c = _changed; _changed = false; return c;
    }

    /// <summary>Average brightness per grid cell (a few pixels sampled per cell), or null when the buffer does not match the size.</summary>
    public static byte[]? Signature(ReadOnlySpan<byte> bgra, int w, int h)
    {
        if (w < 1 || h < 1 || bgra.Length < (long)w * h * 4) return null;
        var grid = new byte[GridW * GridH];
        for (int gy = 0; gy < GridH; gy++)
        {
            int y0 = gy * h / GridH, y1 = Math.Max(y0 + 1, (gy + 1) * h / GridH);
            for (int gx = 0; gx < GridW; gx++)
            {
                int x0 = gx * w / GridW, x1 = Math.Max(x0 + 1, (gx + 1) * w / GridW);
                // up to 8x8 samples per cell, evenly spread
                int sy = Math.Max(1, (y1 - y0) / 8), sx = Math.Max(1, (x1 - x0) / 8);
                long sum = 0; int n = 0;
                for (int y = y0; y < y1; y += sy)
                    for (int x = x0; x < x1; x += sx)
                    {
                        int i = (y * w + x) * 4;
                        sum += (bgra[i] * 29 + bgra[i + 1] * 150 + bgra[i + 2] * 77) >> 8;
                        n++;
                    }
                grid[gy * GridW + gx] = (byte)(sum / n);
            }
        }
        return grid;
    }

    public static bool Differs(byte[] a, byte[] b)
    {
        for (int i = 0; i < a.Length; i++)
            if (Math.Abs(a[i] - b[i]) > CellThreshold) return true;
        return false;
    }
}
