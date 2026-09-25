using AutoCast.Providers.Common;

namespace AutoCast.Providers.Assembly;

/// <summary>
/// The inputs required to validate an assembled final video against its expected properties.
/// </summary>
public sealed record VideoValidationRequest
{
    /// <summary>The video version being validated.</summary>
    public required int VersionNumber { get; init; }

    /// <summary>The location of the assembled video asset to validate.</summary>
    public required Uri VideoAssetUri { get; init; }

    /// <summary>The expected total duration, in seconds.</summary>
    public required int ExpectedDurationSeconds { get; init; }

    /// <summary>The expected number of composited scenes.</summary>
    public required int ExpectedSceneCount { get; init; }
}

/// <summary>
/// The result of validating an assembled final video.
/// </summary>
/// <remarks>
/// Per FR-VIDEO-10, when validation fails the source clips and diagnostics must be retained so the
/// failure can be investigated; retaining them is the responsibility of the caller/workflow, not
/// this contract, which only reports findings.
/// </remarks>
public sealed record VideoValidationResult
{
    /// <summary>Whether the video passed validation.</summary>
    public required bool IsValid { get; init; }

    /// <summary>Human-readable, secret-free findings describing any validation issues.</summary>
    public required IReadOnlyList<string> Findings { get; init; }

    /// <summary>The actual measured duration of the video, when determinable.</summary>
    public TimeSpan? ActualDuration { get; init; }

    /// <summary>Whether the video contains an audio track, when determinable.</summary>
    public bool? HasAudio { get; init; }

    /// <summary>The detected video codec, when determinable.</summary>
    public string? Codec { get; init; }

    /// <summary>The detected video width, in pixels, when determinable.</summary>
    public int? Width { get; init; }

    /// <summary>The detected video height, in pixels, when determinable.</summary>
    public int? Height { get; init; }
}

/// <summary>
/// A vendor-neutral contract for validating an assembled final video's technical and structural
/// properties (duration, scene count, audio presence, codec). Implementations adapt a specific
/// media inspection vendor or tool.
/// </summary>
public interface IVideoValidationProvider
{
    /// <summary>
    /// Validates an assembled final video against its expected properties.
    /// </summary>
    /// <param name="request">The video asset location and expected properties.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>An outcome containing the <see cref="VideoValidationResult"/>, or a failure.</returns>
    Task<ProviderOutcome<VideoValidationResult>> ValidateAsync(
        VideoValidationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken);
}
