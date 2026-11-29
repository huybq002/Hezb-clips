using System.Globalization;
using HezbClips.Core.Hardware;

namespace HezbClips.Core.Video;

public class FfmpegUpscaleRunner(HardwareProfile p, string ffmpeg, string? realEsrganExe, VideoEncoder enc = VideoEncoder.Libx264) : IUpscaleRunner
{
    public async Task RunAsync(UpscaleJob job, IProgress<double> progress, CancellationToken ct)
    {
        progress.Report(0);
        var (sw, sh, fps) = await ProbeAsync(job.InputPath, ct);
        var downscale = sw >= job.Target.W && sh >= job.Target.H;
        var useAi = !downscale && p.VulkanAvailable && realEsrganExe is not null && File.Exists(realEsrganExe) && EnoughTempSpace(job.InputPath);
        var tmpOut = job.OutputPath + ".part.mp4";
        try
        {
            var done = false;
            if (useAi)
            {
                var factor = Math.Max(job.Target.W / (double)sw, job.Target.H / (double)sh) <= 2.0 ? 2 : 4;
                try { await AiPathAsync(job, fps, factor, tmpOut, progress, ct); done = true; }
                catch (InvalidOperationException) { /* AI tool failed: fall back to Lanczos below */ }
            }
            if (!done) await Run(ffmpeg,
                $"-y -i \"{job.InputPath}\" -vf scale={job.Target.W}:{job.Target.H}:flags=lanczos {FfmpegCommandBuilder.EncoderArgs(enc)} -pix_fmt yuv420p -c:a copy \"{tmpOut}\"", ct);
            File.Move(tmpOut, job.OutputPath, true);
            progress.Report(1);
        }
        finally { try { if (File.Exists(tmpOut)) File.Delete(tmpOut); } catch (IOException) { } }
    }

    /// <summary>The AI path writes every frame as PNG (large): only use it with plenty of free space in %TEMP%
    /// (about 400x the compressed clip, at least 20 GB free). Otherwise Lanczos is used.</summary>
    static bool EnoughTempSpace(string input)
    {
        try
        {
            var free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(Path.GetTempPath()))!).AvailableFreeSpace;
            var need = Math.Max(20L << 30, new FileInfo(input).Length * 400);
            return free > need;
        }
        catch (Exception) { return false; }
    }

    async Task AiPathAsync(UpscaleJob job, double fps, int factor, string tmpOut, IProgress<double> progress, CancellationToken ct)
    {
        var work = Directory.CreateTempSubdirectory("hezb-up").FullName;
        var inDir = Path.Combine(work, "in"); var outDir = Path.Combine(work, "out");
        Directory.CreateDirectory(inDir); Directory.CreateDirectory(outDir);
        try
        {
            await Run(ffmpeg, $"-y -i \"{job.InputPath}\" -vsync 0 \"{Path.Combine(inDir, "%08d.png")}\"", ct);
            var total = Directory.GetFiles(inDir).Length;
            var esr = Run(realEsrganExe!, $"-i \"{inDir}\" -o \"{outDir}\" -s {factor} -f png", ct);
            while (!esr.IsCompleted)
            {
                await Task.WhenAny(esr, Task.Delay(500, ct));
                if (total > 0) progress.Report(0.1 + 0.8 * Math.Min(1.0, Directory.GetFiles(outDir).Length / (double)total));
            }
            await esr;
            await Run(ffmpeg,
                $"-y -framerate {fps.ToString(CultureInfo.InvariantCulture)} -i \"{Path.Combine(outDir, "%08d.png")}\" -i \"{job.InputPath}\" -map 0:v -map 1:a? " +
                $"-vf scale={job.Target.W}:{job.Target.H}:flags=lanczos {FfmpegCommandBuilder.EncoderArgs(enc)} -pix_fmt yuv420p -c:a copy \"{tmpOut}\"", ct);
        }
        finally { try { Directory.Delete(work, true); } catch (IOException) { } }
    }

    async Task<(int W, int H, double Fps)> ProbeAsync(string path, CancellationToken ct)
    {
        var i = await VideoProbe.ProbeAsync(ffmpeg, path, ct);
        return (i.Width, i.Height, i.Fps);
    }

    static async Task Run(string exe, string args, CancellationToken ct) => await VideoProbe.RunCapture(exe, args, ct);
}
