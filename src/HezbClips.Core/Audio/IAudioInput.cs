namespace HezbClips.Core.Audio;

public interface IAudioInput
{
    /// <summary>Do the slow device start-up (about a second) now, discarding what is captured, so <see cref="Start"/> is instant.
    /// Default: nothing to prepare (Start does everything).</summary>
    void Prepare() { }
    void Start(Stream wavOut);
    void Stop();
    event Action<Exception?> Stopped;
    /// <summary>Drop incoming audio while paused (default: ignored).</summary>
    void SetPaused(bool paused) { }
}

public interface IAudioInputFactory
{
    IAudioInput? CreateSystem();
    IAudioInput? CreateMicrophone();
}

public record AudioResult(string? SystemWav, string? MicWav, IReadOnlyList<string> Warnings);
