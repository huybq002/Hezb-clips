using HezbClips.Core.Localization;
using HezbClips.Core.Settings;

namespace HezbClips.Core.Recording;

public enum HealthLevel { Healthy, Struggling, Overloaded }

/// <summary>
/// Tells whether the machine keeps up with a recording. Fed with the time each frame was due to be written (the frame
/// pump's callback time on a monotonic clock) and how long the write to the encoder blocked; a frame is "late" when
/// it came more than 1.5 intervals after the previous one or its write took that long. Over a sliding 5 s window
/// more than 20 % late frames = Struggling, more than 50 % (or the pump more than 1 s behind schedule) = Overloaded.
/// Back to a lower level only after 10 s below it (no flapping). <see cref="LevelReached"/> fires once per level per
/// recording. Pure logic: all times are passed in, so tests never sleep. Thread-safe (pump thread + UI timer).
/// </summary>
public sealed class RecordingHealthMonitor
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan CalmTime = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan MaxLag = TimeSpan.FromSeconds(1);
    public const double StrugglingRatio = 0.2, OverloadedRatio = 0.5;
    /// <summary>Fewer frames than this in the window: no ratio yet (one hiccup at the start must not warn).</summary>
    public const int MinSamples = 15;
    /// <summary>Encoder / capture start-up stalls the first frames (the pipe fills before ffmpeg reads): not judged.</summary>
    public static readonly TimeSpan Warmup = TimeSpan.FromSeconds(2.5);

    readonly object _lock = new();
    readonly Queue<(TimeSpan At, bool Late)> _window = new();
    readonly HashSet<HealthLevel> _raised = new();
    TimeSpan _interval = TimeSpan.FromSeconds(1.0 / 30);
    TimeSpan _lag;
    TimeSpan _first, _prev, _lastUpdate, _calmSince, _overloaded;
    long _count; int _late;
    bool _hasPrev, _calm, _warm;
    TimeSpan _began;
    HealthLevel _state;

    /// <summary>A level was reached for the first time in this recording (level, time of the update).</summary>
    public event Action<HealthLevel, TimeSpan>? LevelReached;

    public HealthLevel State { get { lock (_lock) return _state; } }
    /// <summary>Total time spent Overloaded in this recording (including a stretch that is still going on).</summary>
    public TimeSpan OverloadedTime { get { lock (_lock) return _overloaded; } }
    /// <summary>Fraction of late frames in the current window (0 until there are <see cref="MinSamples"/> frames).</summary>
    /// <summary>How far the pump was behind schedule at the last update.</summary>
    public TimeSpan Lag { get { lock (_lock) return _lag; } }
    public double LateRatio { get { lock (_lock) return Ratio(); } }

    /// <summary>New recording: forget everything.</summary>
    public void Start(TimeSpan frameInterval)
    {
        lock (_lock)
        {
            _interval = frameInterval; _window.Clear(); _raised.Clear(); _late = 0; _count = 0;
            _hasPrev = _calm = _warm = false; _state = HealthLevel.Healthy; _overloaded = TimeSpan.Zero;
            _first = _prev = _lastUpdate = _calmSince = TimeSpan.Zero;
        }
    }

    /// <summary>After a pause: frames were not expected meanwhile, so the schedule starts over.</summary>
    public void ResumeBaseline() { lock (_lock) { _hasPrev = false; _count = 0; } }

    /// <param name="at">When the frame callback ran.</param>
    /// <param name="writeTime">How long writing the frame to the encoder blocked.</param>
    public void OnFrame(TimeSpan at, TimeSpan writeTime)
    {
        List<HealthLevel>? fire = null;
        lock (_lock)
        {
            var late = writeTime > _interval * 1.5;
            if (!_warm) { _warm = true; _began = at; }
            if (at - _began < Warmup) { _hasPrev = true; _first = at; _count = 1; _prev = at; _lastUpdate = at; return; }
            if (!_hasPrev) { _hasPrev = true; _first = at; _count = 0; _lastUpdate = at; }
            else if (at - _prev > _interval * 1.5) late = true;
            var lag = at - _first - _interval * _count;
            _count++; _prev = at;
            _window.Enqueue((at, late)); if (late) _late++;
            fire = Update(at, lag);
        }
        Raise(fire);
    }

    /// <summary>Call about 4 times a second while recording (not paused): catches a pump that stopped delivering frames.</summary>
    public void Evaluate(TimeSpan now)
    {
        List<HealthLevel>? fire;
        lock (_lock)
        {
            if (!_hasPrev || now - _began < Warmup) return;
            fire = Update(now, now - _first - _interval * _count);
        }
        Raise(fire);
    }

    double Ratio() => _window.Count >= MinSamples ? (double)_late / _window.Count : 0;

    List<HealthLevel>? Update(TimeSpan now, TimeSpan lag)
    {
        _lag = lag;
        if (_state == HealthLevel.Overloaded && now > _lastUpdate) _overloaded += now - _lastUpdate;
        if (now > _lastUpdate) _lastUpdate = now;
        while (_window.Count > 0 && now - _window.Peek().At > Window)
            if (_window.Dequeue().Late) _late--;
        var ratio = Ratio();
        var target = lag > MaxLag || ratio > OverloadedRatio ? HealthLevel.Overloaded
            : ratio > StrugglingRatio ? HealthLevel.Struggling : HealthLevel.Healthy;
        List<HealthLevel>? fire = null;
        if (target >= _state)
        {
            _calm = false;
            if (target > _state)
            {
                _state = target;
                if (_raised.Add(target)) fire = new List<HealthLevel> { target };
            }
        }
        else
        {
            if (!_calm) { _calm = true; _calmSince = now; }
            else if (now - _calmSince >= CalmTime) { _state = target; _calm = false; }
        }
        return fire;
    }

    void Raise(List<HealthLevel>? fire)
    {
        if (fire is null) return;
        foreach (var l in fire) LevelReached?.Invoke(l, _lastUpdate);
    }
}

/// <summary>What to change next time when the machine could not keep up.</summary>
public static class PerformanceAdvice
{
    /// <summary>Step down quality (4K to 2K to 1080p), then fps (to 30), then effects, then other apps.
    /// Returns the part after "Lần sau hãy quay ở": a setting, or an instruction.</summary>
    public static string Suggest(ExportQuality quality, int fps, bool effectsOn)
    {
        if (quality > ExportQuality.P1440) return Loc.T("2K (1440p)");
        if (quality > ExportQuality.P1080) return Loc.T("1080p");
        if (fps > 30) return Loc.T("30 fps");
        return effectsOn ? Loc.T("tắt webcam và hiệu ứng") : Loc.T("đóng bớt ứng dụng đang chạy");
    }
}
