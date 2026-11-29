namespace HezbClips.Core.Audio;

public class AudioRecorder(IAudioInputFactory factory)
{
    readonly List<string> _warnings = new();
    readonly List<(IAudioInput Input, Stream File)> _active = new();
    string? _sysPath, _micPath;

    // inputs started ahead of time (e.g. during a countdown); Start uses them when the requested sources match
    Task? _prep; AudioSources _prepared; IAudioInput? _prepSys, _prepMic;

    /// <summary>Start the audio devices in the background so a following <see cref="Start"/> loses no time.
    /// Nothing is written until Start; call <see cref="Discard"/> if the recording is cancelled.</summary>
    public void Prepare(AudioSources which)
    {
        Discard();
        if (which == AudioSources.None) return;
        _prepared = which;
        _prep = Task.Run(() =>
        {
            if (which.HasFlag(AudioSources.System)) _prepSys = Ready(factory.CreateSystem());
            if (which.HasFlag(AudioSources.Microphone)) _prepMic = Ready(factory.CreateMicrophone());
        });
    }

    static IAudioInput? Ready(IAudioInput? input)
    {
        try { input?.Prepare(); return input; }
        catch (Exception) { try { input?.Stop(); } catch (Exception) { } return null; }
    }

    /// <summary>Drop inputs that were prepared but never used.</summary>
    public void Discard()
    {
        try { _prep?.Wait(); } catch (AggregateException) { }
        _prep = null;
        foreach (var i in new[] { _prepSys, _prepMic })
            if (i is not null) { try { i.Stop(); } catch (Exception) { } }
        _prepSys = _prepMic = null; _prepared = AudioSources.None;
    }

    public void Start(AudioSources which, string systemWavPath, string micWavPath)
    {
        _warnings.Clear(); _active.Clear(); _sysPath = _micPath = null;
        IAudioInput? sys = null, mic = null; var usePrepared = _prep is not null && _prepared == which;
        if (usePrepared) { try { _prep!.Wait(); } catch (AggregateException) { } sys = _prepSys; mic = _prepMic; _prepSys = _prepMic = null; _prep = null; _prepared = AudioSources.None; }
        else Discard(); // prepared for something else (sources changed): start clean
        if (which.HasFlag(AudioSources.System))
            _sysPath = Begin(sys ?? factory.CreateSystem(), systemWavPath, "System audio"); // a failed prepare falls back to a normal start
        if (which.HasFlag(AudioSources.Microphone))
            _micPath = Begin(mic ?? factory.CreateMicrophone(), micWavPath, "Microphone");
    }

    string? Begin(IAudioInput? input, string path, string label)
    {
        if (input is null)
        {
            _warnings.Add($"{label} not available: {(label == "Microphone" ? "mic not found" : "no device")}.");
            return null;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var file = File.Create(path);
            input.Stopped += e =>
            {
                if (e is not null) lock (_warnings) _warnings.Add($"{label} stopped unexpectedly: {e.Message}");
            };
            _active.Add((input, file));
            input.Start(file);
            return path;
        }
        catch (Exception ex)
        {
            _warnings.Add($"{label} failed to start: {ex.Message}");
            return null;
        }
    }

    public void SetPaused(bool paused)
    {
        foreach (var (input, _) in _active) input.SetPaused(paused);
    }

    public AudioResult Stop()
    {
        foreach (var (input, file) in _active)
        {
            try { input.Stop(); } catch (Exception ex) { _warnings.Add($"Audio stop error: {ex.Message}"); }
            try { file.Dispose(); } catch (IOException) { }
        }
        _active.Clear();
        return new AudioResult(_sysPath, _micPath, _warnings.ToArray());
    }
}
