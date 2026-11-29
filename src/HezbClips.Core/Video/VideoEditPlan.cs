namespace HezbClips.Core.Video;

/// <summary>A rectangle of the source picture to keep (source pixels).</summary>
public sealed record CropRect(int X, int Y, int Width, int Height)
{
    /// <summary>The same rectangle forced inside the frame with even x, y, width and height (yuv420p cannot be odd).</summary>
    public CropRect Normalized(int srcW, int srcH)
    {
        if (srcW < 2 || srcH < 2) throw new ArgumentException($"source too small: {srcW}x{srcH}");
        var x = Math.Clamp(X, 0, srcW - 2) & ~1;
        var y = Math.Clamp(Y, 0, srcH - 2) & ~1;
        var w = Math.Clamp(Width, 2, srcW - x) & ~1;
        var h = Math.Clamp(Height, 2, srcH - y) & ~1;
        return new CropRect(x, y, w, h);
    }
}

/// <summary>What the video editor does to a clip: sections to remove, speed, crop, mute.
/// The original file is never touched; the plan describes the new file.</summary>
public sealed record VideoEditPlan
{
    public static readonly double[] SpeedSteps = { 0.5, 0.75, 1, 1.25, 1.5, 2, 3, 4 };

    static readonly TimeSpan Tiny = TimeSpan.FromMilliseconds(1);
    double _speed = 1;

    /// <summary>Sections to REMOVE. May overlap, touch, be unsorted or run outside the clip: see <see cref="MergedCuts"/>.</summary>
    public IReadOnlyList<(TimeSpan Start, TimeSpan End)> Cuts { get; init; } = Array.Empty<(TimeSpan, TimeSpan)>();

    /// <summary>Playback speed of picture and sound (1 = unchanged, 2 = twice as fast).</summary>
    public double Speed
    {
        get => _speed;
        init => _speed = double.IsFinite(value) && value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), "speed must be above 0");
    }

    public CropRect? Crop { get; init; }
    public bool Mute { get; init; }

    /// <summary>The cuts clamped to [0, duration], sorted, and merged where they overlap or touch. Empty sections vanish.</summary>
    public IReadOnlyList<(TimeSpan Start, TimeSpan End)> MergedCuts(TimeSpan duration)
    {
        var merged = new List<(TimeSpan Start, TimeSpan End)>();
        var clamped = Cuts
            .Select(c => (Start: Clamp(c.Start, duration), End: Clamp(c.End, duration)))
            .Where(c => c.End - c.Start >= Tiny)
            .OrderBy(c => c.Start);
        foreach (var c in clamped)
        {
            if (merged.Count > 0 && c.Start <= merged[^1].End)
                merged[^1] = (merged[^1].Start, TimeSpan.FromTicks(Math.Max(merged[^1].End.Ticks, c.End.Ticks)));
            else merged.Add(c);
        }
        return merged;
    }

    /// <summary>The parts that stay, in order. Empty when the whole clip is cut.</summary>
    public IReadOnlyList<(TimeSpan Start, TimeSpan End)> KeptSegments(TimeSpan duration)
    {
        var kept = new List<(TimeSpan Start, TimeSpan End)>();
        var pos = TimeSpan.Zero;
        foreach (var (s, e) in MergedCuts(duration))
        {
            if (s - pos >= Tiny) kept.Add((pos, s));
            pos = e;
        }
        if (duration - pos >= Tiny) kept.Add((pos, duration));
        return kept;
    }

    /// <summary>Length of what stays, before the speed change.</summary>
    public TimeSpan KeptDuration(TimeSpan duration) =>
        KeptSegments(duration).Aggregate(TimeSpan.Zero, (sum, s) => sum + (s.End - s.Start));

    /// <summary>Length of the new file.</summary>
    public TimeSpan OutputDuration(TimeSpan duration) => TimeSpan.FromTicks((long)Math.Round(KeptDuration(duration).Ticks / Speed));

    public bool HasCuts(TimeSpan duration) => MergedCuts(duration).Count > 0;

    /// <summary>The crop made even and inside the frame; null when there is none or it covers the whole frame.</summary>
    public CropRect? EffectiveCrop(int srcW, int srcH)
    {
        if (Crop is null) return null;
        var c = Crop.Normalized(srcW, srcH);
        return c.X == 0 && c.Y == 0 && c.Width == srcW && c.Height == srcH ? null : c;
    }

    /// <summary>True when the result would equal the original (nothing to export).</summary>
    public bool IsNoOp(TimeSpan duration, int srcW, int srcH, bool hasAudio) =>
        !HasCuts(duration) && Speed == 1 && EffectiveCrop(srcW, srcH) is null && !(Mute && hasAudio);

    static TimeSpan Clamp(TimeSpan t, TimeSpan duration) => t < TimeSpan.Zero ? TimeSpan.Zero : t > duration ? duration : t;
}
