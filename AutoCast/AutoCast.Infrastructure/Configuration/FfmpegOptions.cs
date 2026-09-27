namespace AutoCast.Infrastructure.Configuration;

/// <summary>
/// Configuration for the <c>ffmpeg</c>-based <c>FfmpegVideoAssemblyProvider</c> (DISC-05). Every
/// setting has an MVP-reasonable default so no environment needs to configure anything for local
/// development or CI to run (an actual assembly call still needs a real <c>ffmpeg</c> binary on
/// <c>PATH</c>, which only <c>Category=Integration</c> tests require).
/// </summary>
public sealed class FfmpegOptions
{
    /// <summary>The configuration section this binds from.</summary>
    public const string SectionName = "Media:Ffmpeg";

    /// <summary>The <c>ffmpeg</c> executable name or full path.</summary>
    public string ExecutablePath { get; set; } = "ffmpeg";

    /// <summary>The local directory root under which a per-call temp working directory is created and always deleted afterward.</summary>
    public string TempRootPath { get; set; } = Path.Combine(Path.GetTempPath(), "autocast-assembly");

    /// <summary>The maximum time, in seconds, to let the <c>ffmpeg</c> process run before it is killed and treated as timed out.</summary>
    public int ProcessTimeoutSeconds { get; set; } = 600;
}
