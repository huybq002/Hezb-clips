namespace HezbClips.Core.Recording;

/// <summary>Seconds since the last keyboard / mouse input.</summary>
public interface IIdleSource { double SecondsSinceInput(); }

/// <summary>Whether the captured screen changed since the previous call (the call resets the flag).</summary>
public interface IScreenChange { bool ChangedSinceLastTick(); }

/// <summary>What the watchdog should do. A zero or negative value switches that option off.</summary>
public record WatchdogOptions(TimeSpan AutoStopAfter, TimeSpan IdlePauseAfter)
{
    public bool AutoStop => AutoStopAfter > TimeSpan.Zero;
    public bool IdlePause => IdlePauseAfter > TimeSpan.Zero;
}

/// <summary>
/// Watches a running recording: stops it after a recorded-time limit (with a warning first) and pauses it while the
/// user is away and the screen is static. Pure logic: call <see cref="Tick"/> regularly (about 4 times a second); the
/// clock, the idle time, the screen-change flag and "is the recording paused" are all injected, so tests never sleep.
/// Recorded time does not count paused stretches, whoever paused (the user or this watchdog).
/// </summary>
public sealed class RecordingWatchdog
{
    /// <summary>Seconds of warning before an automatic stop.</summary>
    public const int WarnSeconds = 10;

    readonly Func<TimeSpan> _now;
    readonly IIdleSource _idle;
    readonly IScreenChange _screen;
    readonly Func<bool> _isPaused;
    readonly WatchdogOptions _o;

    TimeSpan _last, _recorded, _lastScreenChange;
    bool _prevPaused, _autoPaused, _suppressIdle, _warned, _stopped;

    public event Action? PauseRequested;
    public event Action? ResumeRequested;
    /// <summary>Raised once, <see cref="WarnSeconds"/> before the stop (or at once for a shorter limit), with the seconds left.</summary>
    public event Action<int>? WarnStop;
    public event Action? StopRequested;

    public RecordingWatchdog(WatchdogOptions options, Func<TimeSpan> clock, IIdleSource idle, IScreenChange screen, Func<bool> isPaused)
    {
        _o = options; _now = clock; _idle = idle; _screen = screen; _isPaused = isPaused;
        _last = _lastScreenChange = clock();
    }

    /// <summary>Recorded (not paused) time so far.</summary>
    public TimeSpan Recorded => _recorded;
    /// <summary>True while the watchdog itself holds the recording paused.</summary>
    public bool AutoPaused => _autoPaused;

    public void Tick()
    {
        if (_stopped) return;
        var now = _now();
        var paused = _isPaused();
        // the interval since the last tick counts as recorded time only when the recording ran for all of it (error: under one tick per pause)
        if (!_prevPaused && !paused) _recorded += now - _last;
        _last = now;

        if (_o.AutoStop && CheckAutoStop()) return;

        var changed = _screen.ChangedSinceLastTick();
        if (changed) _lastScreenChange = now;
        if (!_o.IdlePause) { _prevPaused = paused; return; }

        var threshold = _o.IdlePauseAfter.TotalSeconds;
        var idle = _idle.SecondsSinceInput();

        // someone resumed by hand (or the pause never took effect): stay running until a new idle period starts
        if (_autoPaused && !paused) { _autoPaused = false; _suppressIdle = true; }
        else if (_prevPaused && !paused) _suppressIdle = true; // manual resume of a manual pause
        if (_suppressIdle && idle < threshold) _suppressIdle = false; // input seen: the next idle period may pause again

        if (_autoPaused)
        {
            // first input, or the screen changed (a video started, a build printed): carry on
            if (idle < threshold || changed) { _autoPaused = false; ResumeRequested?.Invoke(); paused = _isPaused(); }
        }
        else if (!paused && !_suppressIdle && idle >= threshold && (now - _lastScreenChange).TotalSeconds >= threshold)
        {
            _autoPaused = true; PauseRequested?.Invoke(); paused = _isPaused();
        }
        _prevPaused = paused;
    }

    bool CheckAutoStop()
    {
        var left = _o.AutoStopAfter - _recorded;
        if (left <= TimeSpan.Zero) { _stopped = true; StopRequested?.Invoke(); return true; }
        if (!_warned && left <= TimeSpan.FromSeconds(WarnSeconds))
        {
            _warned = true;
            WarnStop?.Invoke((int)Math.Ceiling(left.TotalSeconds));
        }
        return false;
    }
}
