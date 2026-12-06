using Rectangle = System.Drawing.Rectangle;
using HezbClips.Core.Audio;
using HezbClips.Core.Capture;
using HezbClips.Core.Hardware;
using HezbClips.Core.Settings;
using HezbClips.Core.Video;

namespace HezbClips.Core.Tests;

public class FrameFitTests
{
    [Fact] public void Same_size_fills_everything() => Assert.Equal(new FitRect(0, 0, 640, 480), FrameFit.Compute(640, 480, 640, 480));

    [Fact] public void Wider_source_gets_bars_above_and_below()
    {
        var f = FrameFit.Compute(1920, 1080, 800, 800); // 16:9 into square
        Assert.Equal(800, f.Width); Assert.Equal(450, f.Height); Assert.Equal(0, f.X); Assert.Equal(175, f.Y);
    }

    [Fact] public void Taller_source_gets_bars_left_and_right()
    {
        var f = FrameFit.Compute(600, 1200, 1000, 1000);
        Assert.Equal(500, f.Width); Assert.Equal(1000, f.Height); Assert.Equal(250, f.X); Assert.Equal(0, f.Y);
    }

    [Fact] public void Smaller_source_is_scaled_up_to_fit()
    {
        var f = FrameFit.Compute(100, 50, 400, 400);
        Assert.Equal(new FitRect(0, 100, 400, 200), f);
    }

    [Fact] public void Tiny_source_never_collapses_to_zero()
    {
        var f = FrameFit.Compute(1, 1000, 640, 360);
        Assert.True(f.Width >= 1 && f.Height == 360);
    }

    [Fact] public void Odd_sizes_round_and_stay_inside()
    {
        var f = FrameFit.Compute(1001, 333, 777, 555);
        Assert.Equal(777, f.Width); Assert.Equal(258, f.Height);
        Assert.Equal((555 - f.Height) / 2, f.Y);
    }

    [Theory]
    [InlineData(1, 1, 2, 2)] [InlineData(7, 3, 640, 360)] [InlineData(5000, 100, 800, 600)] [InlineData(333, 7777, 1920, 1080)]
    [InlineData(1920, 1080, 1919, 1079)] [InlineData(3840, 2160, 3840, 2160)] [InlineData(17, 99, 1000, 3)]
    public void Never_outside_destination(int sw, int sh, int dw, int dh)
    {
        var f = FrameFit.Compute(sw, sh, dw, dh);
        Assert.True(f.X >= 0 && f.Y >= 0 && f.Width >= 1 && f.Height >= 1);
        Assert.True(f.X + f.Width <= dw && f.Y + f.Height <= dh);
    }

    [Fact] public void Invalid_sizes_give_empty() => Assert.Equal(new FitRect(0, 0, 0, 0), FrameFit.Compute(0, 10, 10, 10));

    [Theory]
    [InlineData(1001, 501, 1000, 500)] [InlineData(800, 600, 800, 600)] [InlineData(1, 1, 2, 2)] [InlineData(3, 1079, 2, 1078)]
    public void Initial_size_is_rounded_down_to_even(int w, int h, int ew, int eh) => Assert.Equal((ew, eh), FrameFit.InitialSize(w, h));

    [Fact] public void Initial_size_is_limited_to_4k_keeping_aspect()
    {
        Assert.Equal((3840, 2160), FrameFit.InitialSize(7680, 4320));
        var (w, h) = FrameFit.InitialSize(5000, 1000);
        Assert.Equal(3840, w); Assert.Equal(768, h);
    }

    [Fact] public void Blit_same_size_copies_and_other_size_letterboxes_in_black()
    {
        var src = new byte[4 * 2 * 4]; // 4 x 2, every byte 200
        Array.Fill(src, (byte)200);
        var same = new byte[src.Length];
        FrameFit.Blit(src, 4, 2, same, 4, 2);
        Assert.Equal(src, same);

        var dst = new byte[4 * 4 * 4]; Array.Fill(dst, (byte)9);
        FrameFit.Blit(src, 4, 2, dst, 4, 4); // 4x2 into 4x4: one black row above and below
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, dst[..4]);
        Assert.Equal(new byte[] { 200, 200, 200, 255 }, dst[(1 * 4 * 4)..(1 * 4 * 4 + 4)]);
        Assert.Equal(new byte[] { 200, 200, 200, 255 }, dst[(2 * 4 * 4 + 12)..(2 * 4 * 4 + 16)]);
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, dst[(3 * 4 * 4)..(3 * 4 * 4 + 4)]);
    }
}

public class WindowPickRulesTests
{
    static WindowFacts Ok() => new(true, false, false, false, false, false, false, 800, 600, "Notepad");

    [Fact] public void Normal_window_is_pickable() => Assert.True(WindowPickRules.IsPickable(Ok()));
    [Fact] public void Invisible_is_not() => Assert.False(WindowPickRules.IsPickable(Ok() with { Visible = false }));
    [Fact] public void Minimised_is_not() => Assert.False(WindowPickRules.IsPickable(Ok() with { Minimized = true }));
    [Fact] public void Cloaked_is_not() => Assert.False(WindowPickRules.IsPickable(Ok() with { Cloaked = true }));
    [Fact] public void Our_own_window_is_not() => Assert.False(WindowPickRules.IsPickable(Ok() with { Ours = true }));
    [Fact] public void Ignored_overlay_is_not() => Assert.False(WindowPickRules.IsPickable(Ok() with { Ignored = true }));
    [Fact] public void Tool_window_is_not_unless_it_is_an_app_window()
    {
        Assert.False(WindowPickRules.IsPickable(Ok() with { ToolWindow = true }));
        Assert.True(WindowPickRules.IsPickable(Ok() with { ToolWindow = true, AppWindow = true }));
    }
    [Theory] [InlineData(0, 600)] [InlineData(800, 0)] [InlineData(15, 15)]
    public void Tiny_is_not(int w, int h) => Assert.False(WindowPickRules.IsPickable(Ok() with { Width = w, Height = h }));
    [Theory] [InlineData("Progman")] [InlineData("WorkerW")] [InlineData("Shell_TrayWnd")] [InlineData("Shell_SecondaryTrayWnd")]
    public void Shell_windows_are_not(string cls) => Assert.False(WindowPickRules.IsPickable(Ok() with { ClassName = cls }));
}

public class WindowRecorderTests
{
    class Proc : IFfmpegProcess
    {
        public string Args = ""; public MemoryStream Stream { get; } = new();
        public Stream StdIn => Stream;
        public void Start(string args) => Args = args;
        public Task<int> ExitAsync() => Task.FromResult(0);
    }
    class Src : IVideoFrameSource
    {
        public Rectangle Got; public bool Stopped;
        public void Start(Rectangle r, int fps, Action<ReadOnlyMemory<byte>> cb) { Got = r; }
        public void Stop() { Stopped = true; }
    }
    class NoRunner : IUpscaleRunner { public Task RunAsync(UpscaleJob j, IProgress<double> p, CancellationToken ct) => Task.CompletedTask; }
    class NoInput : IAudioInput { public event Action<Exception?>? Stopped { add { } remove { } } public void Start(Stream w) { } public void Stop() { } }
    class Factory : IAudioInputFactory { public IAudioInput? CreateSystem() => new NoInput(); public IAudioInput? CreateMicrophone() => null; }

    static (VideoRecorder rec, List<Proc> procs, Src own) Make()
    {
        var procs = new List<Proc>(); var own = new Src();
        var rec = new VideoRecorder(own, new AudioRecorder(new Factory()), () => { var p = new Proc(); lock (procs) procs.Add(p); return p; },
            new BackgroundUpscaleQueue(new NoRunner()), VideoEncoder.Libx264, new AppSettings { OutputDir = Directory.CreateTempSubdirectory().FullName });
        return (rec, procs, own);
    }

    [Fact] public async Task Window_source_is_used_and_gets_the_even_window_size_not_a_screen_position()
    {
        var (rec, procs, own) = Make();
        var win = new Src();
        rec.Start(new RecordRequest(new Rectangle(0, 0, 1001, 601), 30, AudioSources.None, ExportQuality.P1080, RecordMode.Background, Source: win));
        Assert.Equal(new Rectangle(0, 0, 1000, 600), win.Got);
        Assert.Equal(default, own.Got);
        Assert.Contains("-s 1000x600", procs.First(p => p.Args.Contains("-f rawvideo")).Args);
        await rec.StopAsync();
        Assert.True(win.Stopped); Assert.False(own.Stopped);
    }

    [Fact] public async Task Region_recording_still_uses_the_injected_source()
    {
        var (rec, _, own) = Make();
        rec.Start(new RecordRequest(new Rectangle(10, 20, 640, 360), 30, AudioSources.None, ExportQuality.P1080, RecordMode.Background));
        Assert.Equal(new Rectangle(10, 20, 640, 360), own.Got);
        await rec.StopAsync();
        Assert.True(own.Stopped);
    }
}
