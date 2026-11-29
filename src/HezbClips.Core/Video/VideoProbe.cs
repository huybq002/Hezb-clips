using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HezbClips.Core.Video;

public sealed record VideoInfo(int Width, int Height, double Fps, TimeSpan Duration, bool HasAudio);

/// <summary>Reads size, frame rate, length and whether there is sound: with ffprobe next to ffmpeg when it exists, else from "ffmpeg -i".</summary>
public static class VideoProbe
{
    public static async Task<VideoInfo> ProbeAsync(string ffmpeg, string path, CancellationToken ct)
    {
        var ffprobe = Path.Combine(Path.GetDirectoryName(ffmpeg) ?? "", "ffprobe" + Path.GetExtension(ffmpeg));
        if (!File.Exists(ffprobe)) return await ProbeWithFfmpegAsync(ffmpeg, path, ct);
        var json = await RunCapture(ffprobe,
            $"-v error -show_entries stream=codec_type,width,height,r_frame_rate:format=duration -of json \"{path}\"", ct);
        using var doc = JsonDocument.Parse(json);
        int w = 0, h = 0; double fps = 0; var audio = false;
        foreach (var s in doc.RootElement.GetProperty("streams").EnumerateArray())
        {
            var type = s.GetProperty("codec_type").GetString();
            if (type == "audio") audio = true;
            else if (type == "video" && w == 0)
            {
                w = s.GetProperty("width").GetInt32(); h = s.GetProperty("height").GetInt32();
                fps = ParseRate(s.GetProperty("r_frame_rate").GetString() ?? "0");
            }
        }
        if (w == 0) throw new InvalidOperationException("no video stream in " + Path.GetFileName(path));
        var seconds = doc.RootElement.TryGetProperty("format", out var f) && f.TryGetProperty("duration", out var d)
            ? double.Parse(d.GetString()!, CultureInfo.InvariantCulture) : 0;
        return new VideoInfo(w, h, fps, TimeSpan.FromSeconds(seconds), audio);
    }

    static double ParseRate(string rate)
    {
        var p = rate.Split('/');
        return p.Length == 2 && double.Parse(p[1], CultureInfo.InvariantCulture) != 0
            ? double.Parse(p[0], CultureInfo.InvariantCulture) / double.Parse(p[1], CultureInfo.InvariantCulture)
            : double.Parse(p[0], CultureInfo.InvariantCulture);
    }

    /// <summary>Fallback when only ffmpeg.exe is installed: read everything from "ffmpeg -i" output.</summary>
    static async Task<VideoInfo> ProbeWithFfmpegAsync(string ffmpeg, string path, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(ffmpeg, $"-hide_banner -i \"{path}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardError = true };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("cannot start ffmpeg");
        var err = await proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        var m = Regex.Match(err, @"Video:.*?(\d{2,5})x(\d{2,5}).*?([\d.]+) fps");
        if (!m.Success) throw new InvalidOperationException("cannot read video size: " + err[^Math.Min(err.Length, 300)..]);
        var d = Regex.Match(err, @"Duration: (\d+):(\d+):(\d+(?:\.\d+)?)");
        var duration = d.Success
            ? TimeSpan.FromSeconds(int.Parse(d.Groups[1].Value) * 3600 + int.Parse(d.Groups[2].Value) * 60 + double.Parse(d.Groups[3].Value, CultureInfo.InvariantCulture))
            : TimeSpan.Zero;
        return new VideoInfo(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture),
            duration, Regex.IsMatch(err, @"Stream #\S+.*: Audio:"));
    }

    internal static async Task<string> RunCapture(string exe, string args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(exe, args)
        { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"cannot start {exe}");
        var stdout = proc.StandardOutput.ReadToEndAsync(ct);
        var stderr = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        var o = await stdout; var e = await stderr;
        if (proc.ExitCode != 0) throw new InvalidOperationException($"{Path.GetFileName(exe)} exit {proc.ExitCode}: {e[^Math.Min(e.Length, 400)..]}");
        return o;
    }
}
