using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using HezbClips.App.Tray;
using HezbClips.Core.Localization;
using HezbClips.Core.Recording;
using HezbClips.Core.Settings;
using HezbClips.Core.Video;

namespace HezbClips.App;

/// <summary>Real keyboard / mouse idle time from GetLastInputInfo.</summary>
sealed class SystemIdleSource : IIdleSource
{
    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO info);

    public double SecondsSinceInput()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return 0; // unknown: treat as active
        return (uint)(Environment.TickCount - (int)info.dwTime) / 1000.0;
    }
}

/// <summary>Per recording: ticks the watchdog (auto-stop, idle pause), keeps the tray icon and tooltip in step
/// (red dot while recording, orange while paused, "Đang quay 00:12:34" every second) and shows the one-time
/// "recording for a long time" balloon.</summary>
sealed class RecordingMonitor : IDisposable
{
    readonly VideoRecorder _rec;
    readonly TrayHost? _tray;
    readonly AppSettings _s;
    readonly RecordingWatchdog? _dog;
    readonly FrameChangeDetector? _screen;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly Action<string>? _log;
    readonly SystemIdleSource _idleSrc = new();
    readonly Action<HealthLevel> _health;
    bool _lastOverloaded;
    void OnLevel(HealthLevel level, TimeSpan at) => _health(level);
    long _lastSecond = -1; bool _longShown; TrayState _lastState = TrayState.Normal;

    /// <param name="applyPause">(pause, automatic): pause or resume the recording through the normal pause path.</param>
    public RecordingMonitor(AppSettings s, VideoRecorder rec, TrayHost? tray, int width, int height, bool watch,
        Action<bool, bool> applyPause, Action stop, Action<int> warn, Action<HealthLevel> health, Action<string>? log = null)
    {
        _s = s; _rec = rec; _tray = tray; _log = log;
        var opts = new WatchdogOptions(TimeSpan.FromMinutes(watch ? s.AutoStopMinutes : 0), TimeSpan.FromSeconds(watch ? s.IdlePauseSeconds : 0));
        if (opts.AutoStop || opts.IdlePause)
        {
            _screen = new FrameChangeDetector(width, height, () => _clock.Elapsed);
            _rec.FrameObserved += _screen.Observe;
            _dog = new RecordingWatchdog(opts, () => _clock.Elapsed, _idleSrc, _screen, () => _rec.IsPaused);
            _dog.PauseRequested += () => { _log?.Invoke("watchdog PauseRequested"); applyPause(true, true); };
            _dog.ResumeRequested += () => { _log?.Invoke("watchdog ResumeRequested"); applyPause(false, true); };
            _dog.WarnStop += n => { _log?.Invoke($"watchdog WarnStop {n}"); warn(n); };
            _dog.StopRequested += () => { _log?.Invoke("watchdog StopRequested"); stop(); };
        }
        _health = level => System.Windows.Application.Current.Dispatcher.BeginInvoke(() => health(level));
        _rec.Health.LevelReached += OnLevel;
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        UpdateTray();
    }

    public bool AutoPaused => _dog?.AutoPaused == true && _rec.IsPaused;

    void Tick()
    {
        _dog?.Tick();
        _rec.CheckHealth();
        UpdateTray();
        var mins = _s.RecordLongWarningMinutes;
        if (!_longShown && mins > 0 && _rec.RecordedTime >= TimeSpan.FromMinutes(mins))
        {
            _longShown = true;
            _tray?.Balloon("Hezb Clips", Loc.T("Đã quay {0} phút", mins));
        }
    }

    void UpdateTray()
    {
        if (_tray is null) return;
        var paused = _rec.IsPaused;
        var state = paused ? TrayState.Paused : TrayState.Recording;
        var t = _rec.RecordedTime;
        // the tooltip changes once a second (or when the state flips), not on every tick
        var over = _s.WarnWhenOverloaded && !paused && _rec.Health.State == HealthLevel.Overloaded;
        if (state == _lastState && (long)t.TotalSeconds == _lastSecond && over == _lastOverloaded) return;
        _lastState = state; _lastSecond = (long)t.TotalSeconds; _lastOverloaded = over;
        _tray.SetState(state);
        var clock = RecordTimeFormat.Clock(t);
        _tray.SetTooltip(!paused ? Loc.T("Đang quay {0}", clock) + (over ? " - " + Loc.T("Máy quá tải") : "") : AutoPaused ? Loc.T("Tự động tạm dừng {0}", clock) : Loc.T("Tạm dừng {0}", clock));
        _log?.Invoke($"tray icon={state} tooltip=\"{_tray.Tooltip}\" idle={_idleSrc.SecondsSinceInput():F1}s" + DbgGdi());
    }

#if DEBUG
    [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr hProcess, uint flags);
    static string DbgGdi() => $" gdi={GetGuiResources(Process.GetCurrentProcess().Handle, 0)} user={GetGuiResources(Process.GetCurrentProcess().Handle, 1)}";
#else
    static string DbgGdi() => "";
#endif

    public void Dispose()
    {
        _timer.Stop();
        _rec.Health.LevelReached -= OnLevel;
        if (_screen is not null) _rec.FrameObserved -= _screen.Observe;
        _tray?.SetState(TrayState.Normal);
        _tray?.SetTooltip("Hezb Clips");
    }
}
