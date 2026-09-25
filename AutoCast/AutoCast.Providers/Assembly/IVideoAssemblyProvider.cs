using AutoCast.Providers.Common;

namespace AutoCast.Providers.Assembly;

/// <summary>
/// A single rendered scene clip to be composited into the final video, in its intended playback
/// order.
/// </summary>
public sealed record VideoAssemblyClipInput
{
    /// <summary>The identifier of the scene this clip belongs to.</summary>
    public required Guid SceneId { get; init; }

    /// <summary>The zero-based (or provider-defined) playback order of this clip among all clips.</summary>
    public required int Order { get; init; }

    /// <summary>The location of the rendered clip asset.</summary>
    public required Uri ClipAssetUri { get; init; }

    /// <summary>The clip's duration, in seconds.</summary>
    public required int DurationSeconds { get; init; }
}

/// <summary>
/// The inputs required to assemble scene clips, narration, and optional captions into a single
/// final video.
/// </summary>
public sealed record VideoAssemblyRequest
{
    /// <summary>The video version being assembled.</summary>
    public required int VersionNumber { get; init; }

    /// <summary>The scene clips to composite, in playback order.</summary>
    public required IReadOnlyList<VideoAssemblyClipInput> Clips { get; init; }

    /// <summary>The location of the narration audio asset.</summary>
    public required Uri NarrationAssetUri { get; init; }

    /// <summary>The optional location of a captions/subtitles asset.</summary>
    public Uri? CaptionsAssetUri { get; init; }
}

/// <summary>
/// The assembled final video produced by an assembly call.
/// </summary>
public sealed record VideoAssemblyResult
{
    /// <summary>The raw encoded video bytes.</summary>
    public required byte[] VideoContent { get; init; }

    /// <summary>The MIME content type of <see cref="VideoContent"/> (e.g. "video/mp4").</summary>
    public required string ContentType { get; init; }

    /// <summary>The duration of the assembled video.</summary>
    public required TimeSpan Duration { get; init; }
}

/// <summary>
/// A vendor-neutral contract for compositing scene clips, narration, and captions into a single
/// final video. Implementations adapt a specific media assembly/transcoding vendor or tool.
/// </summary>
public interface IVideoAssemblyProvider
{
    /// <summary>
    /// Assembles the given clips, narration, and optional captions into a final video.
    /// </summary>
    /// <param name="request">The clips, narration, and captions to composite.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>An outcome containing the assembled <see cref="VideoAssemblyResult"/>, or a failure.</returns>
    Task<ProviderOutcome<VideoAssemblyResult>> AssembleAsync(
        VideoAssemblyRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken);
}
