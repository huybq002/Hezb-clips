namespace HezbClips.Core.Recording;

public static class RecordTimeFormat
{
    /// <summary>"00:12:34": hours, minutes, seconds (hours grow past 99 without wrapping, negative counts as zero).</summary>
    public static string Clock(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        var total = (long)t.TotalSeconds;
        return $"{total / 3600:00}:{total / 60 % 60:00}:{total % 60:00}";
    }
}
