using AutoCast.Domain.Artifacts;
using AutoCast.Providers.Common;

namespace AutoCast.Providers.Llm;

/// <summary>
/// The inputs required to research a topic before script writing.
/// </summary>
public sealed record ResearchRequest
{
    /// <summary>The approved topic to research.</summary>
    public required TopicArtifact Topic { get; init; }

    /// <summary>The sources the provider is allowed to draw from or must prioritize.</summary>
    public required IReadOnlyList<string> TrustedSources { get; init; }

    /// <summary>The research version being generated; defaults to the first version.</summary>
    public int VersionNumber { get; init; } = 1;
}

/// <summary>
/// A vendor-neutral contract for topic research operations that produce a
/// <see cref="ResearchArtifact"/>. Implementations adapt a specific research/search vendor.
/// </summary>
public interface IResearchProvider
{
    /// <summary>
    /// Researches an approved topic.
    /// </summary>
    /// <param name="request">The topic and trusted sources to research from.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>An outcome containing the generated <see cref="ResearchArtifact"/>, or a failure.</returns>
    Task<ProviderOutcome<ResearchArtifact>> ResearchTopicAsync(
        ResearchRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken);
}
