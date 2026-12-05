using HezbClips.Core.Recording;

namespace HezbClips.Core.Tests;

public class RecordingWatchdogTests
{
    class Rig
    {
        public TimeSpan Now;
        public bool Paused;          // what the recorder reports
        public double Idle;          // seconds since input (the test moves it with the clock)
        public bool ScreenChanged;
        public readonly List<string> Events = new();
        public readonly RecordingWatchdog Dog;

        class Idle_(Rig r) : IIdleSource { public double SecondsSinceInput() => r.Idle; }
        class Screen_(Rig r) : IScreenChange { public bool ChangedSinceLastTick() { var c = r.ScreenChanged; r.ScreenChanged = false; return c; } }

        public Rig(int autoStopSec, int idleSec, bool applyPause = true)
        {
            Dog = new RecordingWatchdog(new WatchdogOptions(TimeSpan.FromSeconds(autoStopSec), TimeSpan.FromSeconds(idleSec)), () => Now, new Idle_(this), new Screen_(this), () => Paused);
            Dog.PauseRequested += () => { Events.Add($"pause@{(int)Now.TotalSeconds}"); if (applyPause) Paused = true; };
            Dog.ResumeRequested += () => { Events.Add($"resume@{(int)Now.TotalSeconds}"); if (applyPause) Paused = false; };
            Dog.WarnStop += s => Events.Add($"warn{s}@{(int)Now.TotalSeconds}");
            Dog.StopRequested += () => Events.Add($"stop@{(int)Now.TotalSeconds}");
        }

        /// <summary>Advance by seconds in 250 ms ticks; idle grows with time unless input just happened.</summary>
        public void Run(double seconds)
        {
            for (int i = 0; i < (int)(seconds * 4); i++) { Now += TimeSpan.FromMilliseconds(250); Idle += 0.25; Dog.Tick(); }
        }
        public void Input() { Idle = 0; }
    }

    [Fact]
    public void AutoStopWarnsTenSecondsBeforeThenStops()
    {
        var r = new Rig(60, 0);
        r.Run(49); Assert.Empty(r.Events);
        r.Run(1.5);
        Assert.Equal("warn10@50", r.Events[0]);
        r.Run(20);
        Assert.Equal(2, r.Events.Count);
        Assert.Equal("stop@60", r.Events[1]);
    }

    [Fact]
    public void StopAndWarnFireOnlyOnce()
    {
        var r = new Rig(20, 0);
        r.Run(100);
        Assert.Equal(new[] { "warn10@10", "stop@20" }, r.Events);
    }

    [Fact]
    public void ShortLimitWarnsAtOnceWithTheTimeLeft()
    {
        var r = new Rig(6, 0);
        r.Run(1);
        Assert.Equal("warn6@0", r.Events[0]);
    }

    [Fact]
    public void PausedTimeDoesNotCountTowardsAutoStop()
    {
        var r = new Rig(60, 0);
        r.Run(30);
        r.Paused = true; r.Run(120); // manual pause far longer than the limit
        Assert.Empty(r.Events);
        r.Paused = false; r.Run(20);
        Assert.Empty(r.Events);
        r.Run(15);
        Assert.Contains(r.Events, e => e.StartsWith("stop@"));
        Assert.InRange(r.Dog.Recorded.TotalSeconds, 59.5, 61);
    }

    [Fact]
    public void DisabledOptionsDoNothing()
    {
        var r = new Rig(0, 0);
        r.Run(7200);
        Assert.Empty(r.Events);
    }

    [Fact]
    public void IdleAndStaticScreenPausesThenInputResumes()
    {
        var r = new Rig(0, 5);
        r.Input();
        r.Run(4.5); Assert.Empty(r.Events);
        r.Run(1); Assert.Single(r.Events); Assert.StartsWith("pause@", r.Events[0]);
        Assert.True(r.Paused);
        r.Run(20); Assert.Single(r.Events); // stays paused, no repeats
        r.Input(); r.Run(0.25);
        Assert.StartsWith("resume@", r.Events[1]);
        Assert.False(r.Paused);
    }

    [Fact]
    public void ChangingScreenPreventsPauseEvenWhenIdle()
    {
        var r = new Rig(0, 5);
        r.Idle = 100; // away from the start
        for (int i = 0; i < 40; i++) { r.ScreenChanged = i % 3 == 0; r.Run(1); } // a change every 3 s for 40 s
        Assert.Empty(r.Events);
    }

    [Fact]
    public void ScreenMustBeStaticForTheWholeThreshold()
    {
        var r = new Rig(0, 5);
        r.Idle = 100;
        r.Run(2); r.ScreenChanged = true; r.Run(0.25);
        r.Run(4); Assert.Empty(r.Events);       // changed 4.25 s ago
        r.Run(1.5); Assert.Single(r.Events);
    }

    [Fact]
    public void ScreenChangeWhilePausedResumesWithoutInputAndDoesNotFlap()
    {
        var r = new Rig(0, 5);
        r.Idle = 100;
        r.Run(5.25); Assert.True(r.Paused);
        r.ScreenChanged = true; r.Run(0.25);
        Assert.False(r.Paused);
        r.Run(3); Assert.Equal(2, r.Events.Count); // idle, but the screen changed recently: no immediate re-pause
        r.Run(3); Assert.Equal(3, r.Events.Count); // static again for 5 s: pauses again
    }

    [Fact]
    public void ManualResumeStaysResumedUntilNextIdlePeriod()
    {
        var r = new Rig(0, 5);
        r.Input();
        r.Run(5.25); Assert.True(r.Paused);
        r.Paused = false; // the user pressed Resume (hotkey), watchdog did not ask for it
        r.Run(30);        // still no input measured by the fake: must not flap
        Assert.Single(r.Events);
        r.Input(); r.Run(2); // user is active
        r.Run(6);            // idle again
        Assert.Equal(2, r.Events.Count);
        Assert.True(r.Paused);
    }

    [Fact]
    public void IdleIsIgnoredWhileManuallyPaused()
    {
        var r = new Rig(0, 5);
        r.Paused = true; r.Idle = 100;
        r.Run(60);
        Assert.Empty(r.Events);
        // resuming by hand while idle must not pause again right away
        r.Paused = false; r.Run(30);
        Assert.Empty(r.Events);
    }

    [Fact]
    public void IdlePauseDoesNotCountAsRecordedTime()
    {
        var r = new Rig(120, 5);
        r.Idle = 100;
        r.Run(60); // pauses at ~5 s, rest is paused
        Assert.True(r.Dog.Recorded.TotalSeconds < 7);
        Assert.True(r.Dog.AutoPaused);
    }

    [Fact]
    public void AutoStopStillFiresWhileAutoPausedRecordedTimeUnchanged()
    {
        var r = new Rig(30, 5);
        r.Idle = 100;
        r.Run(200);
        Assert.DoesNotContain(r.Events, e => e.StartsWith("stop"));
    }
}
