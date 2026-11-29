using HezbClips.Core.Audio;

namespace HezbClips.Core.Tests;

public class AudioRecorderTests
{
    class FakeInput : IAudioInput
    {
        public bool Started, Prepared, WasStopped;
        public event Action<Exception?>? Stopped;
        public void Prepare() => Prepared = true;
        public void Start(Stream wavOut) => Started = true;
        public void Stop() => WasStopped = true;
        public void RaiseStopped(Exception? e) => Stopped?.Invoke(e);
    }

    class FakeFactory(IAudioInput? system, IAudioInput? mic) : IAudioInputFactory
    {
        public IAudioInput? CreateSystem() => system;
        public IAudioInput? CreateMicrophone() => mic;
    }

    static (string Sys, string Mic) Paths()
    {
        var d = Directory.CreateTempSubdirectory().FullName;
        return (Path.Combine(d, "s.wav"), Path.Combine(d, "m.wav"));
    }

    [Fact] public void Missing_mic_warns_and_does_not_throw()
    {
        var (s, m) = Paths();
        var rec = new AudioRecorder(new FakeFactory(new FakeInput(), null));
        rec.Start(AudioSources.System | AudioSources.Microphone, s, m);
        var r = rec.Stop();
        Assert.Null(r.MicWav);
        Assert.NotNull(r.SystemWav);
        Assert.Contains(r.Warnings, w => w.Contains("mic", StringComparison.OrdinalIgnoreCase));
    }

    [Fact] public void Mic_unplugged_midway_keeps_file_and_warns()
    {
        var (s, m) = Paths();
        var mic = new FakeInput();
        var rec = new AudioRecorder(new FakeFactory(null, mic));
        rec.Start(AudioSources.Microphone, s, m);
        mic.RaiseStopped(new InvalidOperationException("device removed"));
        var r = rec.Stop();
        Assert.Equal(m, r.MicWav);
        Assert.Single(r.Warnings);
    }

    [Fact] public void Prepared_inputs_are_reused_by_Start()
    {
        var (s, m) = Paths();
        var sys = new FakeInput(); var mic = new FakeInput();
        var factory = new CountingFactory(sys, mic);
        var rec = new AudioRecorder(factory);
        rec.Prepare(AudioSources.System | AudioSources.Microphone);
        rec.Start(AudioSources.System | AudioSources.Microphone, s, m);
        Assert.True(sys.Prepared && mic.Prepared);
        Assert.True(sys.Started && mic.Started);
        Assert.Equal(1, factory.SystemCreated); // not created a second time
        var r = rec.Stop();
        Assert.Equal(s, r.SystemWav); Assert.Equal(m, r.MicWav);
    }

    [Fact] public void Prepared_for_other_sources_is_dropped_and_started_clean()
    {
        var (s, m) = Paths();
        var sys = new FakeInput(); var mic = new FakeInput();
        var rec = new AudioRecorder(new FakeFactory(sys, mic));
        rec.Prepare(AudioSources.Microphone);
        rec.Start(AudioSources.System, s, m);
        Assert.True(mic.WasStopped);   // the unused prepared mic was released
        Assert.True(sys.Started);
        Assert.False(mic.Started);
    }

    [Fact] public void Discard_releases_prepared_inputs()
    {
        var sys = new FakeInput();
        var rec = new AudioRecorder(new FakeFactory(sys, null));
        rec.Prepare(AudioSources.System);
        rec.Discard();
        Assert.True(sys.Prepared && sys.WasStopped && !sys.Started);
    }

    [Fact] public void A_failing_prepare_falls_back_to_a_normal_start()
    {
        var (s, m) = Paths();
        var sys = new ThrowingPrepareInput();
        var rec = new AudioRecorder(new FakeFactory(sys, null));
        rec.Prepare(AudioSources.System);
        rec.Start(AudioSources.System, s, m);
        var r = rec.Stop();
        Assert.Equal(s, r.SystemWav); // prepare failed, the normal start still records
        Assert.Empty(r.Warnings);
    }

    class ThrowingPrepareInput : IAudioInput
    {
        public event Action<Exception?>? Stopped { add { } remove { } }
        public void Prepare() => throw new InvalidOperationException("device busy");
        public void Start(Stream wavOut) { }
        public void Stop() { }
    }

    class CountingFactory(IAudioInput system, IAudioInput mic) : IAudioInputFactory
    {
        public int SystemCreated;
        public IAudioInput? CreateSystem() { SystemCreated++; return system; }
        public IAudioInput? CreateMicrophone() => mic;
    }

    [Fact] public void Only_requested_sources_are_started()
    {
        var (s, m) = Paths();
        var sys = new FakeInput(); var mic = new FakeInput();
        new AudioRecorder(new FakeFactory(sys, mic)).Start(AudioSources.System, s, m);
        Assert.True(sys.Started);
        Assert.False(mic.Started);
    }
}
