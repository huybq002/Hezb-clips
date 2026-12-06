using HezbClips.Core.Localization;
using HezbClips.Core.Recording;
using HezbClips.Core.Settings;
using Xunit;

namespace HezbClips.Core.Tests;

[Collection("Loc")]
public class RecordingHealthMonitorTests
{
    static readonly TimeSpan Iv = TimeSpan.FromSeconds(1.0 / 30);

    // feeds frames: each frame's gap = Iv * gapFactor, write time = Iv * writeFactor
    static (RecordingHealthMonitor m, List<HealthLevel> raised, Func<double, double, double, TimeSpan> run) Make()
    {
        var m = new RecordingHealthMonitor(); m.Start(Iv);
        var raised = new List<HealthLevel>(); m.LevelReached += (l, _) => raised.Add(l);
        var t = TimeSpan.Zero;
        TimeSpan Run(double seconds, double gapFactor, double writeFactor)
        {
            var end = t + TimeSpan.FromSeconds(seconds);
            while (t < end) { m.OnFrame(t, Iv * writeFactor); t += Iv * gapFactor; }
            return t;
        }
        return (m, raised, Run);
    }

    // the pump catches up after a stall by delivering frames without sleeping (gap 0.5 interval) until it is back on schedule
    static TimeSpan Recover(Func<double, double, double, TimeSpan> run, double behindSeconds) => run(behindSeconds, 0.5, 0.1);

    [Fact]
    public void Healthy_stays_silent()
    {
        var (m, raised, run) = Make();
        run(30, 1.0, 0.3);
        Assert.Equal(HealthLevel.Healthy, m.State);
        Assert.Empty(raised);
        Assert.Equal(TimeSpan.Zero, m.OverloadedTime);
    }

    [Fact]
    public void Start_up_stall_is_not_judged()
    {
        var (m, raised, run) = Make();
        m.OnFrame(TimeSpan.Zero, TimeSpan.FromSeconds(1.2)); // ffmpeg start-up blocks the first write
        m.OnFrame(TimeSpan.FromSeconds(1.2), TimeSpan.Zero);
        m.Evaluate(TimeSpan.FromSeconds(2));
        Assert.Empty(raised);
        Assert.Equal(HealthLevel.Healthy, m.State);
    }

    [Fact]
    public void Brief_hiccup_does_not_warn()
    {
        var (m, raised, run) = Make();
        run(10, 1.0, 0.3);
        m.OnFrame(TimeSpan.FromSeconds(10) + TimeSpan.FromMilliseconds(400), TimeSpan.Zero); // one 400 ms stall
        run(10, 1.0, 0.3);
        Assert.Empty(raised);
        Assert.Equal(HealthLevel.Healthy, m.State);
    }

    [Fact]
    public void Sustained_lateness_is_Struggling()
    {
        var (m, raised, run) = Make();
        var t = run(5, 1.0, 0.3);
        // cycle of three frames: normal, late (1.6 intervals), catch-up (0.4): a third of the frames late, no drift
        double[] gaps = { 1.0, 1.6, 0.4 }; var n = 0;
        var end = t + TimeSpan.FromSeconds(10);
        while (t < end) { m.OnFrame(t, Iv * 0.3); t += Iv * gaps[n++ % 3]; }
        Assert.Equal(HealthLevel.Struggling, m.State);
        Assert.Equal(new[] { HealthLevel.Struggling }, raised);
    }

    [Fact]
    public void Heavy_lateness_is_Overloaded()
    {
        var (m, raised, run) = Make();
        run(3, 1.0, 0.3);
        run(10, 2.0, 2.0); // every frame twice as slow as allowed
        Assert.Equal(HealthLevel.Overloaded, m.State);
        Assert.Contains(HealthLevel.Overloaded, raised);
        Assert.True(m.OverloadedTime > TimeSpan.FromSeconds(3));
    }

    [Fact]
    public void Pump_more_than_one_second_behind_is_Overloaded_at_once()
    {
        var (m, raised, run) = Make();
        run(5, 1.0, 0.1);
        // the frame comes 1.5 s after it was due
        m.OnFrame(TimeSpan.FromSeconds(5) + TimeSpan.FromSeconds(1.5), TimeSpan.Zero);
        Assert.Equal(HealthLevel.Overloaded, m.State);
        Assert.Equal(new[] { HealthLevel.Overloaded }, raised);
    }

    [Fact]
    public void Stalled_pump_is_noticed_by_Evaluate()
    {
        var (m, raised, run) = Make();
        var t = run(5, 1.0, 0.1);
        m.Evaluate(t + TimeSpan.FromSeconds(0.5));
        Assert.Equal(HealthLevel.Healthy, m.State);
        m.Evaluate(t + TimeSpan.FromSeconds(2));
        Assert.Equal(HealthLevel.Overloaded, m.State);
    }

    [Fact]
    public void Hysteresis_needs_ten_clean_seconds_and_does_not_flap()
    {
        var (m, raised, run) = Make();
        run(3, 1.0, 0.3);
        run(8, 2.0, 2.0);                 // 4 s behind afterwards
        Assert.Equal(HealthLevel.Overloaded, m.State);
        var t = Recover(run, 4.1);
        var start = t;
        var states = new List<(TimeSpan, HealthLevel)>();
        while (t - start < TimeSpan.FromSeconds(14))
        {
            m.OnFrame(t, Iv * 0.2); t += Iv;
            states.Add((t - start, m.State));
        }
        Assert.NotEqual(HealthLevel.Healthy, states.First(x => x.Item1 >= TimeSpan.FromSeconds(6)).Item2);
        Assert.Equal(HealthLevel.Healthy, m.State);
        // never goes back up while clean: no flapping
        for (int i = 1; i < states.Count; i++) Assert.True(states[i].Item2 <= states[i - 1].Item2);
        Assert.Single(raised, HealthLevel.Overloaded);
    }

    [Fact]
    public void A_late_burst_inside_the_calm_period_restarts_it()
    {
        var (m, _, run) = Make();
        run(3, 1.0, 0.3);
        run(8, 2.0, 2.0);
        Recover(run, 4.1);
        run(7, 1.0, 0.2);                 // calm for a while: not yet Healthy
        Assert.NotEqual(HealthLevel.Healthy, m.State);
        run(3, 2.0, 2.0);                 // trouble again
        Assert.Equal(HealthLevel.Overloaded, m.State);
    }

    [Fact]
    public void One_event_per_level_per_recording_and_reset_between_recordings()
    {
        var (m, raised, run) = Make();
        run(3, 1.0, 0.3);
        run(8, 2.0, 2.0);
        Recover(run, 4.1);
        run(30, 1.0, 0.2);                // recovers fully
        Assert.Equal(HealthLevel.Healthy, m.State);
        run(8, 2.0, 2.0);                 // second overload: no second event
        Assert.Equal(1, raised.Count(l => l == HealthLevel.Overloaded));

        m.Start(Iv);                      // next recording
        Assert.Equal(HealthLevel.Healthy, m.State);
        Assert.Equal(TimeSpan.Zero, m.OverloadedTime);
        var t = TimeSpan.Zero;
        while (t < TimeSpan.FromSeconds(8)) { m.OnFrame(t, Iv * 2); t += Iv * 2; }
        Assert.Equal(2, raised.Count(l => l == HealthLevel.Overloaded));
    }

    [Fact]
    public void Pause_baseline_reset_does_not_count_the_paused_gap()
    {
        var (m, raised, run) = Make();
        var t = run(5, 1.0, 0.1);
        m.ResumeBaseline();               // recording paused for 60 s
        t += TimeSpan.FromSeconds(60);
        for (int i = 0; i < 300; i++) { m.OnFrame(t, Iv * 0.1); t += Iv; }
        Assert.Empty(raised);
    }

    [Theory]
    [InlineData(ExportQuality.P2160, 60, "2K (1440p)")]
    [InlineData(ExportQuality.P2160, 30, "2K (1440p)")]
    [InlineData(ExportQuality.P1440, 60, "1080p")]
    [InlineData(ExportQuality.P1440, 30, "1080p")]
    [InlineData(ExportQuality.P1080, 60, "30 fps")]
    [InlineData(ExportQuality.P1080, 45, "30 fps")]
    public void Advice_steps_down_quality_then_fps(ExportQuality q, int fps, string expected)
    {
        Loc.SetLanguage("vi");
        Assert.Equal(expected, PerformanceAdvice.Suggest(q, fps, effectsOn: true));
    }

    [Fact]
    public void Advice_at_floor_mentions_effects_or_other_apps()
    {
        Loc.SetLanguage("vi");
        Assert.Equal("tắt webcam và hiệu ứng", PerformanceAdvice.Suggest(ExportQuality.P1080, 30, true));
        Assert.Equal("đóng bớt ứng dụng đang chạy", PerformanceAdvice.Suggest(ExportQuality.P1080, 30, false));
        Assert.Equal("đóng bớt ứng dụng đang chạy", PerformanceAdvice.Suggest(ExportQuality.P1080, 15, false));
    }
}
