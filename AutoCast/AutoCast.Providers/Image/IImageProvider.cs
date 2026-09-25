using AutoCast.Providers.Common;

namespace AutoCast.Providers.Image;

/// <summary>
/// The inputs required to generate one or more image candidates from a prompt.
/// </summary>
public sealed record ImageGenerationRequest
{
    /// <summary>The generation prompt describing the desired image.</summary>
    public required string Prompt { get; init; }

    /// <summary>An optional visual style hint (e.g. "photorealistic", "flat illustration").</summary>
    public string? Style { get; init; }

    /// <summary>The number of candidate images to generate.</summary>
    public required int CandidateCount { get; init; }
}

/// <summary>
/// A single generated image candidate.
/// </summary>
public sealed record ImageCandidate
{
    /// <summary>A provider-scoped key identifying this candidate among the generated set.</summary>
    public required string CandidateKey { get; init; }

    /// <summary>The raw encoded image bytes.</summary>
    public required byte[] Content { get; init; }

    /// <summary>The MIME content type of <see cref="Content"/> (e.g. "image/png").</summary>
    public required string ContentType { get; init; }
}

/// <summary>
/// The set of image candidates produced by a generation call.
/// </summary>
public sealed record ImageGenerationResult
{
    /// <summary>The generated image candidates.</summary>
    public required IReadOnlyList<ImageCandidate> Candidates { get; init; }
}

/// <summary>
/// A vendor-neutral contract for general-purpose scene/illustration image generation.
/// Implementations adapt a specific image generation vendor.
/// </summary>
public interface IImageProvider
{
    /// <summary>
    /// Generates one or more image candidates for the given prompt.
    /// </summary>
    /// <param name="request">The prompt, style, and candidate count.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>An outcome containing the generated <see cref="ImageGenerationResult"/>, or a failure.</returns>
    Task<ProviderOutcome<ImageGenerationResult>> GenerateImageAsync(
        ImageGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken);
}
