using HezbClips.Core.Recording;

namespace HezbClips.Core.Tests;

public class RecordTimeFormatTests
{
    [Theory]
    [InlineData(0, "00:00:00")]
    [InlineData(59.9, "00:00:59")]
    [InlineData(754, "00:12:34")]
    [InlineData(3600, "01:00:00")]
    [InlineData(100 * 3600 + 5, "100:00:05")]
    [InlineData(-5, "00:00:00")]
    public void FormatsClock(double seconds, string expected) => Assert.Equal(expected, RecordTimeFormat.Clock(TimeSpan.FromSeconds(seconds)));
}
