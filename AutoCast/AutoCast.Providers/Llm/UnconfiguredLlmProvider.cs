using AutoCast.Domain.Artifacts;
using AutoCast.Providers.Common;

namespace AutoCast.Providers.Llm;

/// <summary>
/// Placeholder <see cref="ILLMProvider"/> registered until a real vendor adapter is implemented
/// (TASK-CONTENT-01). Every call fails with a <see cref="ProviderFailureCategory.Configuration"/>
/// failure rather than throwing or fabricating a result, so callers (e.g. topic generation) see an
/// honest, actionable "not yet configured" outcome instead of a false success.
/// </summary>
public sealed class UnconfiguredLlmProvider : ILLMProvider
{
    private const string ProviderName = "Unconfigured";
    private const string Message =
        "No language-model provider has been configured for this channel yet (see TASK-CONTENT-01).";

    /// <inheritdoc />
    public Task<ProviderOutcome<TopicArtifact>> GenerateTopicAsync(
        TopicGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken) =>
        Task.FromResult(ProviderOutcome<TopicArtifact>.Failed(BuildFailure(options)));

    /// <inheritdoc />
    public Task<ProviderOutcome<ScriptArtifact>> GenerateScriptAsync(
        ScriptGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken) =>
        Task.FromResult(ProviderOutcome<ScriptArtifact>.Failed(BuildFailure(options)));

    /// <inheritdoc />
    public Task<ProviderOutcome<ScriptReviewArtifact>> ReviewScriptAsync(
        ScriptReviewRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken) =>
        Task.FromResult(ProviderOutcome<ScriptReviewArtifact>.Failed(BuildFailure(options)));

    /// <inheritdoc />
    public Task<ProviderOutcome<PublicationMetadataArtifact>> GenerateMetadataAsync(
        MetadataGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken) =>
        Task.FromResult(ProviderOutcome<PublicationMetadataArtifact>.Failed(BuildFailure(options)));

    private static ProviderFailure BuildFailure(ProviderCallOptions options) => ProviderFailure.Create(
        ProviderFailureCategory.Configuration,
        ProviderName,
        Message,
        options.CorrelationId,
        DateTimeOffset.UtcNow);
}
