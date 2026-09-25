using AutoCast.Providers.Common;

namespace AutoCast.Providers.Image;

/// <summary>
/// The inputs required to generate one or more thumbnail candidates for a video.
/// </summary>
/// <remarks>
/// Thumbnail generation is intentionally modeled as an independent contract from
/// <see cref="IImageProvider"/> and from publication metadata generation, per FR-META-03: a
/// thumbnail provider may use a different vendor, style pipeline, or prompt strategy than the
/// general-purpose image provider, and thumbnail candidates are not derived from
/// <c>PublicationMetadataArtifact</c>.
/// </remarks>
public sealed record ThumbnailGenerationRequest
{
    /// <summary>The working video title, used to inform thumbnail composition.</summary>
    public required string Title { get; init; }

    /// <summary>The script hook, used to convey the video's core promise visually.</summary>
    public required string ScriptHook { get; init; }

    /// <summary>Guidance describing the channel's visual identity/branding to apply.</summary>
    public required string VisualIdentityGuidance { get; init; }

    /// <summary>The desired thumbnail style (e.g. "bold text overlay", "minimalist").</summary>
    public required string ThumbnailStyle { get; init; }

    /// <summary>The number of thumbnail candidates to generate.</summary>
    public required int CandidateCount { get; init; }
}

/// <summary>
/// A single generated thumbnail candidate.
/// </summary>
public sealed record ThumbnailCandidateResult
{
    /// <summary>A provider-scoped key identifying this candidate among the generated set.</summary>
    public required string CandidateKey { get; init; }

    /// <summary>The raw encoded image bytes.</summary>
    public required byte[] Content { get; init; }

    /// <summary>The MIME content type of <see cref="Content"/> (e.g. "image/png").</summary>
    public required string ContentType { get; init; }
}

/// <summary>
/// The set of thumbnail candidates produced by a generation call.
/// </summary>
public sealed record ThumbnailGenerationResult
{
    /// <summary>The generated thumbnail candidates.</summary>
    public required IReadOnlyList<ThumbnailCandidateResult> Candidates { get; init; }
}

/// <summary>
/// A vendor-neutral contract for video thumbnail generation. Implementations adapt a specific
/// image/thumbnail generation vendor.
/// </summary>
public interface IThumbnailProvider
{
    /// <summary>
    /// Generates one or more thumbnail candidates for a video.
    /// </summary>
    /// <param name="request">The title, hook, and visual/style guidance for the thumbnail.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>An outcome containing the generated <see cref="ThumbnailGenerationResult"/>, or a failure.</returns>
    Task<ProviderOutcome<ThumbnailGenerationResult>> GenerateThumbnailAsync(
        ThumbnailGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken);
}
