using System.Diagnostics;
using Rectangle = System.Drawing.Rectangle;
using HezbClips.Core.Audio;
using HezbClips.Core.Capture;
using HezbClips.Core.Hardware;
using HezbClips.Core.Imaging;
using HezbClips.Core.Output;
using HezbClips.Core.Recording;
using HezbClips.Core.Settings;

namespace HezbClips.Core.Video;

public class VideoRecorder(IVideoFrameSource frames, AudioRecorder audio, Func<IFfmpegProcess> ffmpegFactory,
    BackgroundUpscaleQueue queue, VideoEncoder enc, AppSettings s)
{
    readonly object _lock = new();
    readonly SegmentPlan _plan = new();
    readonly List<string> _warnings = new();
    IFfmpegProcess? _proc;
    IVideoFrameSource? _active; // a per-request source (window recording); null = the injected region source
    IVideoFrameSource _src => _active ?? frames;
    RecordRequest _req = null!;
    FrameDropMonitor _monitor = new();
    TimeSpan _interval;
    int _w, _h; (int W, int H) _target;
    string _dir = "";
    bool _writeFailed;
    volatile bool _paused;

    /// <summary>Pause: frames and audio are dropped, so the result simply skips the paused stretch.</summary>
    public void Pause() { _paused = true; _clock.Stop(); audio.SetPaused(true); }
    public void Resume() { audio.SetPaused(false); if (_written > 0) _clock.Start(); Health.ResumeBaseline(); _paused = false; }

    /// <summary>Whether the machine keeps up (frame lateness, encoder write time): fed by every written frame, reset on Start.</summary>
    public RecordingHealthMonitor Health { get; } = new();
    /// <summary>Let the health monitor notice a stalled frame pump (call a few times a second while recording, not paused).</summary>
    public void CheckHealth() { if (!_paused) Health.Evaluate(_sinceStart.Elapsed); }
#if DEBUG
    /// <summary>Test seam (Debug builds only): extra milliseconds the pump callback stalls, from HEZB_FORCE_LAG.</summary>
    public int DebugLagMs { get; set; }
#endif

    // Recorded (not paused) time and frames written so far: when the encoder lags, the capture pump falls behind and
    // the video would end up shorter than the audio, so on stop the missing frames are repeated to match the clock.
    // The clock starts with the first frame (audio / ffmpeg / capture start-up is not video time), or the end would be padded.
    readonly Stopwatch _clock = new();
    readonly Stopwatch _sinceStart = new();
    TimeSpan _audioAt, _firstFrameAt;
    long _written;
    ReadOnlyMemory<byte> _lastFrame;
    public bool IsPaused => _paused;
    /// <summary>Recorded (not paused) time so far: the same clock the output length follows.</summary>
    public TimeSpan RecordedTime => _clock.Elapsed;
    /// <summary>Every captured frame, also while paused, before it is written. The buffer is reused: look at it inside the call.</summary>
    public event Action<ReadOnlyMemory<byte>>? FrameObserved;

    /// <summary>Warm up the audio devices (they take about a second to start) while a countdown runs.</summary>
    public void PrepareAudio(AudioSources which) => audio.Prepare(which);
    /// <summary>The recording was cancelled before it started: release prepared audio devices.</summary>
    public void DiscardAudio() => audio.Discard();

    /// <summary>Raised when a recording that was downgraded mid-way has been fully assembled.</summary>
    public event Action<string>? Finalized;
    public event Action<Exception, string>? FinalizeFailed;

    public void Start(RecordRequest r)
    {
        _req = r; _active = r.Source;
        _w = r.Region.Width & ~1; _h = r.Region.Height & ~1;
        if (_w < 2 || _h < 2) throw new ArgumentException("region too small", nameof(r));
        _target = TargetSizeCalculator.Calculate(_w, _h, r.Quality);
        _dir = Directory.CreateTempSubdirectory("hezb-rec").FullName;
        _paused = false; _written = 0; _lastFrame = default; _clock.Reset(); _sinceStart.Restart(); _audioAt = _firstFrameAt = default;
        _plan.Clear(); _warnings.Clear(); _monitor = new FrameDropMonitor(); _writeFailed = false;
        _interval = TimeSpan.FromSeconds(1.0 / r.Fps); Health.Start(_interval);
        // Starting audio takes about a second. Run it beside the video start-up, not before it: otherwise the first
        // frame comes ~1 s late and that opening stretch is lost. The mux shifts the audio by (first frame - audioAt).
        var audioStart = Task.Run(() =>
        {
            audio.Start(r.Audio, Path.Combine(_dir, "sys.wav"), Path.Combine(_dir, "mic.wav"));
            return _sinceStart.Elapsed; // audio capture is running from here
        });
        try
        {
            OpenSegment(scaled: r.Mode == RecordMode.Live);
            _src.Start(new Rectangle(r.Region.X, r.Region.Y, _w, _h), r.Fps, OnFrame);
            _audioAt = audioStart.GetAwaiter().GetResult();
        }
        catch
        {
            // do not leave audio capture / ffmpeg running when capture could not start
            try { _src.Stop(); } catch (Exception) { }
            try { audioStart.GetAwaiter().GetResult(); } catch (Exception) { } // let audio.Start finish before audio.Stop
            audio.Stop();
            lock (_lock) { var p = _proc; _proc = null; try { p?.StdIn.Dispose(); } catch (IOException) { } }
            TryDeleteDir(_dir);
            throw;
        }
    }

    void OpenSegment(bool scaled)
    {
        var path = Path.Combine(_dir, $"seg{_plan.Segments.Count}.mp4");
        var p = ffmpegFactory();
        p.Start(FfmpegCommandBuilder.VideoPipeArgs(_w, _h, _req.Fps, scaled ? _target : null, enc, path));
        _plan.Add(path, scaled);
        _proc = p;
    }

    void CloseCurrent()
    {
        var p = _proc; _proc = null;
        if (p is null) return;
        try { p.StdIn.Dispose(); } catch (IOException) { }
        if (p.ExitAsync().GetAwaiter().GetResult() != 0) _warnings.Add("ffmpeg segment exited with an error.");
    }

    void OnFrame(ReadOnlyMemory<byte> frame)
    {
        FrameObserved?.Invoke(frame);
        lock (_lock)
        {
            if (_proc is null || _writeFailed || _paused) return;
            var at = _sinceStart.Elapsed;
            var sw = Stopwatch.StartNew();
#if DEBUG
            if (DebugLagMs > 0) Thread.Sleep(DebugLagMs);
#endif
            try
            {
                _proc.StdIn.Write(frame.Span); _written++; _lastFrame = frame;
                if (_written == 1) { _firstFrameAt = _sinceStart.Elapsed; _clock.Start(); }
            }
            catch (IOException) { _writeFailed = true; _warnings.Add("Video encoder stopped accepting frames."); return; }
            Health.OnFrame(at, sw.Elapsed);
            _monitor.Report(sw.Elapsed > _interval * 1.5);
            if (_req.Mode == RecordMode.Live && _plan.CurrentScaled && _monitor.ShouldDowngrade)
            {
                CloseCurrent();
                OpenSegment(scaled: false);
                _monitor = new FrameDropMonitor();
            }
        }
    }

    public async Task<RecordResult> StopAsync()
    {
        _clock.Stop();
        _src.Stop();
        // Stop audio first: flushing the video encoder can take seconds, and audio must not outlast the video.
        var a = audio.Stop();
        lock (_lock)
        {
            // repeat the last frame for the time the encoder could not keep up with (static copies are cheap to encode)
            var missing = (long)(_clock.Elapsed.TotalSeconds * _req.Fps) - _written;
            if (_proc is not null && !_writeFailed && !_lastFrame.IsEmpty && missing > 0)
            {
                try { for (long i = 0; i < Math.Min(missing, _req.Fps * 3600L); i++) _proc.StdIn.Write(_lastFrame.Span); }
                catch (IOException) { _warnings.Add("Video encoder stopped accepting frames."); }
            }
            CloseCurrent();
        }
        // snapshot everything: a new recording may start on this recorder while we are still muxing
        var dir = _dir; var req = _req; var target = _target; var w = _w; var h = _h;
        var segs = _plan.Segments.ToList(); var lead = _firstFrameAt - _audioAt;
        var warnings = new List<string>(_warnings); warnings.AddRange(a.Warnings);

        Directory.CreateDirectory(s.OutputDir);
        var final = FileNamer.Next(s.OutputDir, "Clip", "mp4", DateTime.Now, File.Exists);
        Guid? job = null;

        if (segs.Count == 1)
        {
            try
            {
                await RunFfmpeg(FfmpegCommandBuilder.MuxArgs(segs[0].Path, a.SystemWav, a.MicWav, final, lead));
                // only when the export size is really bigger than what was recorded
                if (!segs[0].Scaled && !req.SkipUpscale && (w < target.W || h < target.H))
                {
                    var up = Path.ChangeExtension(final, null) + $"_{(int)req.Quality}p.mp4";
                    job = queue.Enqueue(final, up, target);
                }
            }
            finally { TryDeleteDir(dir); }
        }
        else
        {
            job = FinalizeAfterUpscale(segs, a, final, dir, target, lead);
        }
        return new RecordResult(final, job, warnings.ToArray());
    }

    // Live recording that was downgraded: [scaled segment, unscaled segment]. Upscale the tail in the
    // background queue, then concat + mux and raise Finalized.
    Guid FinalizeAfterUpscale(IReadOnlyList<Segment> segs, AudioResult a, string final, string dir, (int W, int H) target, TimeSpan lead)
    {
        var tail = segs[^1].Path;
        var head = segs[0].Path;
        var tailUp = Path.Combine(dir, "tail_up.mp4");
        var gate = new object(); Guid? mine = null; var early = new List<Guid>();

        async Task Go()
        {
            try
            {
                var list = Path.Combine(dir, "list.txt");
                File.WriteAllLines(list, new[] { head, tailUp }.Select(p => "file '" + p.Replace('\\', '/') + "'"));
                var joined = Path.Combine(dir, "joined.mp4");
                await RunFfmpeg(FfmpegCommandBuilder.ConcatArgs(list, joined));
                await RunFfmpeg(FfmpegCommandBuilder.MuxArgs(joined, a.SystemWav, a.MicWav, final, lead));
                Finalized?.Invoke(final);
                TryDeleteDir(dir);
            }
            catch (Exception ex) { FinalizeFailed?.Invoke(ex, dir); }
        }

        void OnDone(Guid id, string outputPath)
        {
            lock (gate) { if (mine is null) { early.Add(id); return; } if (id != mine) return; }
            queue.Completed -= OnDone; queue.Failed -= OnFail;
            _ = Go();
        }
        void OnFail(Guid id, Exception ex)
        {
            lock (gate) { if (mine is null || id != mine) return; }
            queue.Completed -= OnDone; queue.Failed -= OnFail;
            FinalizeFailed?.Invoke(ex, dir);
        }

        queue.Completed += OnDone; queue.Failed += OnFail;
        Guid job; bool already;
        lock (gate) { job = queue.Enqueue(tail, tailUp, target); mine = job; already = early.Contains(job); }
        if (already) { queue.Completed -= OnDone; queue.Failed -= OnFail; _ = Go(); }
        return job;
    }

    async Task RunFfmpeg(string args)
    {
        var p = ffmpegFactory();
        p.Start(args);
        var code = await p.ExitAsync();
        if (code != 0) throw new InvalidOperationException($"ffmpeg exited with code {code}");
    }

    static void TryDeleteDir(string d)
    {
        try { Directory.Delete(d, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
