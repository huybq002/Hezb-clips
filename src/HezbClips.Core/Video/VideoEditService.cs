using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace HezbClips.Core.Video;

/// <summary>Runs a <see cref="VideoEditPlan"/> through ffmpeg and writes a NEW file next to the original (never overwrites anything).
/// Reports progress 0..1; cancelling kills ffmpeg at once and removes the half-written file.</summary>
public sealed class VideoEditService(string ffmpeg, VideoEncoder enc = VideoEncoder.Libx264)
{
    public Task<VideoInfo> ProbeAsync(string path, CancellationToken ct) => VideoProbe.ProbeAsync(ffmpeg, path, ct);

    /// <summary>"clip.mp4" gives "clip_edit.mp4", then "clip_edit_1.mp4", "clip_edit_2.mp4" ...</summary>
    public static string NextOutputPath(string input)
    {
        var stem = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(input)) ?? "", Path.GetFileNameWithoutExtension(input) + "_edit");
        var output = stem + ".mp4";
        for (int i = 1; File.Exists(output); i++) output = $"{stem}_{i}.mp4";
        return output;
    }

    /// <summary>Edit <paramref name="input"/> into a new file and return its path. The temporary file is renamed only on success.</summary>
    public async Task<string> RunAsync(string input, VideoEditPlan plan, VideoInfo info, IProgress<double> progress, CancellationToken ct)
    {
        var output = NextOutputPath(input);
        var tmp = output + ".part.mp4";
        var total = plan.OutputDuration(info.Duration).TotalSeconds;
        // ffmpeg reports "out_time_us=..." about twice a second with -progress
        var args = "-hide_banner -loglevel error -nostats -progress pipe:1 " +
                   FfmpegCommandBuilder.EditArgs(input, tmp, plan, info.Duration, info.HasAudio, info.Width, info.Height, enc);
        var psi = new ProcessStartInfo(ffmpeg, args)
        { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        progress.Report(0);
        try
        {
            ct.ThrowIfCancellationRequested();
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("cannot start ffmpeg");
            using var kill = ct.Register(() => Kill(proc));
            var err = new StringBuilder();
            proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (err) err.AppendLine(e.Data); };
            proc.OutputDataReceived += (_, e) =>
            {
                if (e.Data is { } line && line.StartsWith("out_time_us=", StringComparison.Ordinal) && total > 0
                    && long.TryParse(line.AsSpan(12), NumberStyles.Integer, CultureInfo.InvariantCulture, out var us) && us >= 0)
                    progress.Report(Math.Min(0.99, us / 1e6 / total));
            };
            proc.BeginOutputReadLine(); proc.BeginErrorReadLine();
            await proc.WaitForExitAsync(CancellationToken.None);
            ct.ThrowIfCancellationRequested();
            if (proc.ExitCode != 0)
            {
                string tail; lock (err) tail = err.Length > 500 ? err.ToString(err.Length - 500, 500) : err.ToString();
                throw new InvalidOperationException($"ffmpeg exit {proc.ExitCode}: {tail.Trim()}");
            }
            File.Move(tmp, output, false);
            progress.Report(1);
            return output;
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch (IOException) { } }
    }

    static void Kill(Process p) { try { if (!p.HasExited) p.Kill(true); } catch (Exception) { /* already gone */ } }
}
