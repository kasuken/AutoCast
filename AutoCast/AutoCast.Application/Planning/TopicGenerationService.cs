using AutoCast.Application.Abstractions;
using AutoCast.Domain.Artifacts;
using AutoCast.Domain.Channels;
using AutoCast.Providers.Common;
using AutoCast.Providers.Llm;

namespace AutoCast.Application.Planning;

/// <summary>
/// Default <see cref="ITopicGenerationService"/> implementation. Assembles a
/// <see cref="TopicGenerationRequest"/> from the channel's strategy, profile, and prior idea
/// topics, calls the configured <see cref="ILLMProvider"/>, re-validates the returned artifact at
/// the trust boundary (FR-PROVIDER-05), and persists it as a new <see cref="ContentIdea"/> with
/// <c>Generated</c> provenance carried over from the artifact's own provenance.
/// </summary>
public sealed class TopicGenerationService(
    IChannelRepository channelRepository,
    ILLMProvider llmProvider) : ITopicGenerationService
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(30);
    private const int RecentTopicCount = 10;

    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    private readonly ILLMProvider _llmProvider =
        llmProvider ?? throw new ArgumentNullException(nameof(llmProvider));

    /// <inheritdoc />
    public async Task<TopicGenerationOutcome> GenerateTopicAsync(
        Guid channelId,
        string actorUserId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var channel = await LoadAuthorizedChannelAsync(channelId, actorUserId, cancellationToken).ConfigureAwait(false);

        var request = BuildRequest(channel);
        var options = ProviderCallOptions.Create(CallTimeout);
        var outcome = await _llmProvider.GenerateTopicAsync(request, options, cancellationToken).ConfigureAwait(false);

        if (!outcome.IsSuccess)
        {
            return TopicGenerationOutcome.Failed(outcome.Failure!.Message, outcome.Failure.IsRetryable);
        }

        return await Accept(channel, outcome.Value!, nowUtc, cancellationToken).ConfigureAwait(false);
    }

    private async Task<TopicGenerationOutcome> Accept(
        Channel channel,
        TopicArtifact artifact,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        try
        {
            artifact.Validate();
        }
        catch (ArtifactContractException ex)
        {
            return TopicGenerationOutcome.Failed(
                $"The language model provider returned an invalid topic: {ex.Message}", isRetryable: false);
        }

        if (artifact.Provenance.ProviderName is not { } providerName ||
            artifact.Provenance.Model is not { } model ||
            artifact.Provenance.PromptVersion is not { } promptVersion)
        {
            return TopicGenerationOutcome.Failed(
                "The language model provider did not report generation provenance.", isRetryable: false);
        }

        var provenance = ContentIdeaProvenance.Generated(providerName, model, promptVersion, nowUtc);
        var idea = channel.AddIdea(
            artifact.Topic,
            artifact.Angle,
            artifact.Rationale,
            artifact.TargetAudience,
            artifact.ExpectedDurationSeconds,
            provenance,
            nowUtc);

        await _channelRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return TopicGenerationOutcome.Succeeded(ContentIdeaSnapshot.FromIdea(idea));
    }

    private static TopicGenerationRequest BuildRequest(Channel channel) => new()
    {
        ChannelTopic = channel.Profile.Topic,
        Audience = channel.Profile.Audience,
        Tone = channel.Profile.Tone,
        AllowedTopics = channel.Strategy.AllowedTopicNames.ToArray(),
        ExcludedTopics = channel.Strategy.ExcludedTopicNames.ToArray(),
        EditorialConstraints = channel.Strategy.EditorialConstraintTexts.ToArray(),
        RecentTopics = channel.Ideas
            .OrderByDescending(idea => idea.CreatedAtUtc)
            .Take(RecentTopicCount)
            .Select(idea => idea.Topic)
            .ToArray(),
        TargetDurationSeconds = channel.Profile.TargetDurationMinutes * 60
    };

    private async Task<Channel> LoadAuthorizedChannelAsync(
        Guid channelId,
        string actorUserId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorUserId);

        var channel = await _channelRepository.FindAsync(channelId, cancellationToken).ConfigureAwait(false);
        if (channel is null)
        {
            throw new InvalidOperationException("The channel was not found.");
        }

        if (!string.Equals(channel.OwnerUserId, actorUserId, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("The actor is not authorized to access this channel.");
        }

        return channel;
    }
}
