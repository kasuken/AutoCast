namespace AutoCast.Providers.Assembly;

/// <summary>
/// The resolved configuration an <see cref="FfprobeVideoValidationProvider"/> needs to shell out to
/// <c>ffprobe</c> (the inspection counterpart to <c>ffmpeg</c>, DISC-05's toolchain).
/// </summary>
/// <param name="ExecutablePath">The <c>ffprobe</c> executable name or full path; resolved via <c>PATH</c> when not a full path.</param>
/// <param name="TempRootPath">The local directory root under which a per-call temp working directory is created and always deleted afterward.</param>
/// <param name="ProcessTimeout">The maximum time to let the <c>ffprobe</c> process run before it is killed and treated as timed out.</param>
public sealed record FfprobeProviderSettings(string ExecutablePath, string TempRootPath, TimeSpan ProcessTimeout)
{
    /// <summary>Creates <see cref="FfprobeProviderSettings"/> with MVP-reasonable defaults: <c>ffprobe</c> on <c>PATH</c>, the OS temp directory, and a 2-minute process timeout.</summary>
    public static FfprobeProviderSettings CreateDefault() =>
        new("ffprobe", Path.Combine(Path.GetTempPath(), "autocast-validation"), TimeSpan.FromMinutes(2));
}
