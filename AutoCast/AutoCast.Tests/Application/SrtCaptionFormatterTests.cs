using AutoCast.Application.Metadata;

namespace AutoCast.Tests.Application;

public sealed class SrtCaptionFormatterTests
{
    [Fact]
    public void Format_ProducesStandardSrtStructureWithOneBasedSequentialIndices()
    {
        var cues = new[]
        {
            new CaptionCue(0, 4, "Hook one."),
            new CaptionCue(4, 8, "Intro two.")
        };

        var srt = SrtCaptionFormatter.Format(cues);

        Assert.Equal(
            "1\n00:00:00,000 --> 00:00:04,000\nHook one.\n\n2\n00:00:04,000 --> 00:00:08,000\nIntro two.\n\n",
            srt);
    }

    [Fact]
    public void Format_WithHourScaleTimestamps_FormatsHoursMinutesSeconds()
    {
        var cues = new[] { new CaptionCue(3661, 3665, "Later.") };

        var srt = SrtCaptionFormatter.Format(cues);

        Assert.Contains("01:01:01,000 --> 01:01:05,000", srt, StringComparison.Ordinal);
    }

    [Fact]
    public void Format_WithNoCues_ProducesEmptyDocument()
    {
        var srt = SrtCaptionFormatter.Format([]);

        Assert.Equal(string.Empty, srt);
    }
}
