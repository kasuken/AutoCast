namespace AutoCast.Providers.Assembly;

/// <summary>
/// The resolved configuration an <see cref="FfmpegVideoAssemblyProvider"/> needs to shell out to
/// <c>ffmpeg</c> (DISC-05).
/// </summary>
/// <param name="ExecutablePath">The <c>ffmpeg</c> executable name or full path; resolved via <c>PATH</c> when not a full path.</param>
/// <param name="TempRootPath">The local directory root under which a per-call temp working directory is created and always deleted afterward.</param>
/// <param name="ProcessTimeout">The maximum time to let the <c>ffmpeg</c> process run before it is killed and treated as timed out.</param>
public sealed record FfmpegProviderSettings(string ExecutablePath, string TempRootPath, TimeSpan ProcessTimeout)
{
    /// <summary>Creates <see cref="FfmpegProviderSettings"/> with MVP-reasonable defaults: <c>ffmpeg</c> on <c>PATH</c>, the OS temp directory, and a 10-minute process timeout.</summary>
    public static FfmpegProviderSettings CreateDefault() =>
        new("ffmpeg", Path.Combine(Path.GetTempPath(), "autocast-assembly"), TimeSpan.FromMinutes(10));
}
