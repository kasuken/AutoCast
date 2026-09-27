using AutoCast.Domain.Artifacts;
using AutoCast.Providers.Common;

namespace AutoCast.Providers.Llm;

/// <summary>
/// The inputs required to generate a new video topic idea.
/// </summary>
public sealed record TopicGenerationRequest
{
    /// <summary>The channel's overall subject matter or niche.</summary>
    public required string ChannelTopic { get; init; }

    /// <summary>A description of the intended audience.</summary>
    public required string Audience { get; init; }

    /// <summary>The desired tone of voice for the content.</summary>
    public required string Tone { get; init; }

    /// <summary>Topics the generated idea must stay within.</summary>
    public required IReadOnlyList<string> AllowedTopics { get; init; }

    /// <summary>Topics the generated idea must avoid.</summary>
    public required IReadOnlyList<string> ExcludedTopics { get; init; }

    /// <summary>Editorial rules the generated idea must respect.</summary>
    public required IReadOnlyList<string> EditorialConstraints { get; init; }

    /// <summary>Recently produced topics, supplied so the provider can avoid repetition.</summary>
    public required IReadOnlyList<string> RecentTopics { get; init; }

    /// <summary>The target video duration, in seconds.</summary>
    public required int TargetDurationSeconds { get; init; }
}

/// <summary>
/// The inputs required to generate a narration script from a topic and its research.
/// </summary>
public sealed record ScriptGenerationRequest
{
    /// <summary>The approved topic to write a script for.</summary>
    public required TopicArtifact Topic { get; init; }

    /// <summary>The supporting research for the topic.</summary>
    public required ResearchArtifact Research { get; init; }

    /// <summary>The desired tone of voice for the script.</summary>
    public required string Tone { get; init; }

    /// <summary>Guidance describing the desired call-to-action.</summary>
    public required string CallToActionGuidance { get; init; }

    /// <summary>The target narration duration, in seconds.</summary>
    public required int TargetDurationSeconds { get; init; }

    /// <summary>The script version being generated; defaults to the first version.</summary>
    public int VersionNumber { get; init; } = 1;
}

/// <summary>
/// The inputs required to review a generated script for quality and editorial compliance.
/// </summary>
public sealed record ScriptReviewRequest
{
    /// <summary>The script to review.</summary>
    public required ScriptArtifact Script { get; init; }

    /// <summary>The research the script was based on, used to check factual grounding.</summary>
    public required ResearchArtifact Research { get; init; }

    /// <summary>Hooks used in previous scripts, supplied so the reviewer can flag repetition.</summary>
    public required IReadOnlyList<string> PreviousScriptHooks { get; init; }

    /// <summary>The review pass number; defaults to the first review.</summary>
    public int ReviewNumber { get; init; } = 1;
}

/// <summary>
/// The inputs required to generate structured publication metadata (title candidates, description,
/// tags, etc.) from a ready script (TASK-META-03). Chapters are deliberately not requested here -
/// they are derived later, from the validated final-video duration, by a dedicated stage
/// (TASK-META-05) - so every <see cref="PublicationMetadataArtifact"/> this call produces always has
/// an empty <see cref="PublicationMetadataArtifact.Chapters"/> list.
/// </summary>
public sealed record MetadataGenerationRequest
{
    /// <summary>The production's approved topic, for editorial context.</summary>
    public required TopicArtifact Topic { get; init; }

    /// <summary>The ready script metadata is generated for.</summary>
    public required ScriptArtifact Script { get; init; }

    /// <summary>The desired tone of voice for generated copy.</summary>
    public required string Tone { get; init; }

    /// <summary>Guidance describing the desired call-to-action.</summary>
    public required string CallToActionGuidance { get; init; }

    /// <summary>The number of title candidates to generate.</summary>
    public required int TitleCandidateCount { get; init; }

    /// <summary>The metadata version being generated; defaults to the first version.</summary>
    public int VersionNumber { get; init; } = 1;
}

/// <summary>
/// A vendor-neutral contract for large language model operations used to produce the canonical
/// content artifacts (<see cref="TopicArtifact"/>, <see cref="ScriptArtifact"/>,
/// <see cref="ScriptReviewArtifact"/>, <see cref="PublicationMetadataArtifact"/>). Implementations
/// adapt a specific LLM vendor.
/// </summary>
public interface ILLMProvider
{
    /// <summary>
    /// Generates a new topic idea.
    /// </summary>
    /// <param name="request">The channel constraints and editorial guidance for the idea.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>An outcome containing the generated <see cref="TopicArtifact"/>, or a failure.</returns>
    Task<ProviderOutcome<TopicArtifact>> GenerateTopicAsync(
        TopicGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken);

    /// <summary>
    /// Generates a narration script for an approved topic.
    /// </summary>
    /// <param name="request">The topic, research, and stylistic guidance for the script.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>An outcome containing the generated <see cref="ScriptArtifact"/>, or a failure.</returns>
    Task<ProviderOutcome<ScriptArtifact>> GenerateScriptAsync(
        ScriptGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reviews a generated script for quality and editorial compliance.
    /// </summary>
    /// <param name="request">The script, research, and review context.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>An outcome containing the resulting <see cref="ScriptReviewArtifact"/>, or a failure.</returns>
    Task<ProviderOutcome<ScriptReviewArtifact>> ReviewScriptAsync(
        ScriptReviewRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken);

    /// <summary>
    /// Generates structured publication metadata (title candidates, description, tags, hashtags,
    /// playlist suggestion, thumbnail prompt, pinned comment, short/social text) for a ready script.
    /// </summary>
    /// <param name="request">The topic, script, and stylistic guidance for the metadata.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>An outcome containing the generated <see cref="PublicationMetadataArtifact"/>, or a failure.</returns>
    Task<ProviderOutcome<PublicationMetadataArtifact>> GenerateMetadataAsync(
        MetadataGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken);
}
