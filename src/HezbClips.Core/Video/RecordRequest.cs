using Rectangle = System.Drawing.Rectangle;
using HezbClips.Core.Audio;
using HezbClips.Core.Capture;
using HezbClips.Core.Hardware;
using HezbClips.Core.Settings;

namespace HezbClips.Core.Video;

/// <param name="Source">Frame source for this recording only (window recording). Then Region.Width/Height is the fixed output
/// size and the position is ignored; null = the recorder's own screen-region source.</param>
public record RecordRequest(Rectangle Region, int Fps, AudioSources Audio, ExportQuality Quality, RecordMode Mode, bool SkipUpscale = false,
    IVideoFrameSource? Source = null);

public record RecordResult(string FinalPath, Guid? PendingUpscaleJob, IReadOnlyList<string> Warnings);
