using System.Globalization;
using System.Text;

namespace AutoCast.Application.Metadata;

/// <summary>One timed caption cue: a start/end offset (in whole seconds from the start of the narration) and its text.</summary>
public sealed record CaptionCue(int StartSeconds, int EndSeconds, string Text);

/// <summary>
/// Formats a sequence of <see cref="CaptionCue"/> into a standard SubRip (<c>.srt</c>) document
/// (TASK-META-06). Purely a formatter: it does not validate timing (ordering/overlap/duration bounds
/// are <c>GenerateCaptionsJob</c>'s responsibility, since only it knows the narration's true duration).
/// </summary>
public static class SrtCaptionFormatter
{
    /// <summary>Renders <paramref name="cues"/>, in the given order, as SubRip text.</summary>
    public static string Format(IReadOnlyList<CaptionCue> cues)
    {
        ArgumentNullException.ThrowIfNull(cues);

        var builder = new StringBuilder();
        for (var index = 0; index < cues.Count; index++)
        {
            var cue = cues[index];
            builder.Append(index + 1).Append('\n');
            builder.Append(FormatTimestamp(cue.StartSeconds)).Append(" --> ").Append(FormatTimestamp(cue.EndSeconds)).Append('\n');
            builder.Append(cue.Text).Append('\n');
            builder.Append('\n');
        }

        return builder.ToString();
    }

    private static string FormatTimestamp(int totalSeconds)
    {
        var timeSpan = TimeSpan.FromSeconds(totalSeconds);
        return string.Create(CultureInfo.InvariantCulture, $"{(int)timeSpan.TotalHours:00}:{timeSpan.Minutes:00}:{timeSpan.Seconds:00},000");
    }
}
