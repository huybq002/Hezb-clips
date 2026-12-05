using HezbClips.Core.Recording;

namespace HezbClips.Core.Tests;

public class FrameChangeDetectorTests
{
    const int W = 1280, H = 720;

    static byte[] Frame(byte value)
    {
        var f = new byte[W * H * 4];
        Array.Fill(f, value);
        return f;
    }

    static void Paint(byte[] f, int x0, int y0, int w, int h, byte value)
    {
        for (int y = y0; y < y0 + h; y++)
            for (int x = x0; x < x0 + w; x++)
            { var i = (y * W + x) * 4; f[i] = f[i + 1] = f[i + 2] = value; }
    }

    // a detector with a clock the test moves by 600 ms per observation, so every frame is sampled
    static (FrameChangeDetector D, Action<byte[]> Feed) Make()
    {
        var now = TimeSpan.Zero;
        var d = new FrameChangeDetector(W, H, () => now);
        return (d, f => { now += TimeSpan.FromMilliseconds(600); d.Observe(f); });
    }

    [Fact]
    public void IdenticalFramesAreStatic()
    {
        var (d, feed) = Make();
        feed(Frame(40)); feed(Frame(40)); feed(Frame(40));
        Assert.False(d.ChangedSinceLastTick());
    }

    [Fact]
    public void SmallChangeBelowTheThresholdIsIgnored()
    {
        var (d, feed) = Make();
        var a = Frame(40); feed(a);
        var b = Frame(40); Paint(b, 500, 300, 3, 12, 255); // a text caret
        feed(b);
        Assert.False(d.ChangedSinceLastTick());
    }

    [Fact]
    public void BigChangeIsReportedOnceThenCleared()
    {
        var (d, feed) = Make();
        feed(Frame(40));
        feed(Frame(200));
        Assert.True(d.ChangedSinceLastTick());
        Assert.False(d.ChangedSinceLastTick());
        feed(Frame(200));
        Assert.False(d.ChangedSinceLastTick());
    }

    [Fact]
    public void ALargeWindowAppearingIsAChange()
    {
        var (d, feed) = Make();
        feed(Frame(30));
        var b = Frame(30); Paint(b, 160, 120, 800, 400, 220);
        feed(b);
        Assert.True(d.ChangedSinceLastTick());
    }

    [Fact]
    public void FramesCloserThanTheSampleIntervalAreSkipped()
    {
        var now = TimeSpan.Zero;
        var d = new FrameChangeDetector(W, H, () => now);
        d.Observe(Frame(10));
        now += TimeSpan.FromMilliseconds(100);
        d.Observe(Frame(250)); // too soon: not looked at
        Assert.False(d.ChangedSinceLastTick());
        now += TimeSpan.FromMilliseconds(500);
        d.Observe(Frame(250));
        Assert.True(d.ChangedSinceLastTick());
    }

    [Fact]
    public void WrongSizedBufferCountsAsChange()
    {
        var (d, feed) = Make();
        feed(Frame(40));
        feed(new byte[100]);
        Assert.True(d.ChangedSinceLastTick());
    }

    [Fact]
    public void SignatureOfDifferentSizesIsComparableAndNullForShortBuffers()
    {
        var small = FrameChangeDetector.Signature(new byte[64 * 36 * 4], 64, 36);
        var big = FrameChangeDetector.Signature(new byte[640 * 360 * 4], 640, 360);
        Assert.NotNull(small); Assert.NotNull(big);
        Assert.Equal(small!.Length, big!.Length);
        Assert.False(FrameChangeDetector.Differs(small, big));
        Assert.Null(FrameChangeDetector.Signature(new byte[10], 64, 36));
    }
}
