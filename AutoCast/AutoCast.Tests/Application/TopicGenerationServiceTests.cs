using AutoCast.Application.Planning;
using AutoCast.Domain.Artifacts;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Providers.Common;
using AutoCast.Providers.Llm;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Application;

/// <summary>
/// Tests for <see cref="TopicGenerationService"/> covering the successful path, provider-failure
/// propagation, boundary re-validation of provider output (FR-PROVIDER-05), and the
/// <see cref="UnconfiguredLlmProvider"/> fallback (TASK-PLAN-03).
/// </summary>
public sealed class TopicGenerationServiceTests
{
    private const string OwnerUserId = "owner-user";
    private const string OtherUserId = "other-user";

    [Fact]
    public async Task GenerateTopicAsync_persists_a_generated_idea_with_provenance_from_the_artifact()
    {
        var repository = new InMemoryChannelRepository();
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        repository.Seed(channel);
        var service = new TopicGenerationService(repository, new FakeLlmProvider());

        var outcome = await service.GenerateTopicAsync(channel.Id, OwnerUserId, DomainTestData.At(1), CancellationToken.None);

        Assert.True(outcome.Success);
        Assert.NotNull(outcome.Idea);
        Assert.Equal(ContentIdeaStatus.Draft, outcome.Idea!.Status);
        Assert.Equal(ContentIdeaProvenanceKind.Generated, outcome.Idea.ProvenanceKind);
        Assert.Equal("FakeLlmProvider", outcome.Idea.ProvenanceProviderName);
        Assert.Contains(channel.Ideas, idea => idea.Id == outcome.Idea.Id);
    }

    [Fact]
    public async Task GenerateTopicAsync_returns_a_failure_outcome_when_the_provider_call_fails()
    {
        var repository = new InMemoryChannelRepository();
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        repository.Seed(channel);
        var provider = new FakeLlmProvider();
        provider.TopicBehavior.Mode = FakeProviderBehaviorMode.Fail;
        provider.TopicBehavior.FailureCategory = ProviderFailureCategory.RateLimited;
        provider.TopicBehavior.FailureMessage = "Rate limit exceeded.";
        var service = new TopicGenerationService(repository, provider);

        var outcome = await service.GenerateTopicAsync(channel.Id, OwnerUserId, DomainTestData.At(1), CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.Null(outcome.Idea);
        Assert.Equal("Rate limit exceeded.", outcome.FailureMessage);
        Assert.True(outcome.IsRetryable);
        Assert.Empty(channel.Ideas);
    }

    [Fact]
    public async Task GenerateTopicAsync_returns_a_failure_outcome_when_the_provider_output_fails_boundary_validation()
    {
        var repository = new InMemoryChannelRepository();
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        repository.Seed(channel);
        var service = new TopicGenerationService(repository, new InvalidArtifactLlmProvider());

        var outcome = await service.GenerateTopicAsync(channel.Id, OwnerUserId, DomainTestData.At(1), CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.False(outcome.IsRetryable);
        Assert.NotNull(outcome.FailureMessage);
        Assert.Empty(channel.Ideas);
    }

    [Fact]
    public async Task GenerateTopicAsync_throws_unauthorized_for_a_non_owning_actor()
    {
        var repository = new InMemoryChannelRepository();
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        repository.Seed(channel);
        var service = new TopicGenerationService(repository, new FakeLlmProvider());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.GenerateTopicAsync(channel.Id, OtherUserId, DomainTestData.At(1), CancellationToken.None));
    }

    [Fact]
    public async Task UnconfiguredLlmProvider_reports_a_configuration_failure_instead_of_a_false_success()
    {
        var repository = new InMemoryChannelRepository();
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        repository.Seed(channel);
        var service = new TopicGenerationService(repository, new UnconfiguredLlmProvider());

        var outcome = await service.GenerateTopicAsync(channel.Id, OwnerUserId, DomainTestData.At(1), CancellationToken.None);

        Assert.False(outcome.Success);
        Assert.False(outcome.IsRetryable);
        Assert.Contains("TASK-CONTENT-01", outcome.FailureMessage);
    }

    /// <summary>
    /// An <see cref="ILLMProvider"/> test double that reports success while returning a
    /// structurally-invalid <see cref="TopicArtifact"/> (bypassing <see cref="TopicArtifact.Create"/>'s
    /// own validation via its object initializer), used to prove
    /// <see cref="TopicGenerationService"/> re-validates provider output at the trust boundary
    /// rather than assuming any "successful" provider outcome is safe to persist.
    /// </summary>
    private sealed class InvalidArtifactLlmProvider : ILLMProvider
    {
        public Task<ProviderOutcome<TopicArtifact>> GenerateTopicAsync(
            TopicGenerationRequest request, ProviderCallOptions options, CancellationToken cancellationToken) =>
            Task.FromResult(ProviderOutcome<TopicArtifact>.Success(new TopicArtifact
            {
                SchemaVersion = 1,
                ArtifactVersion = 1,
                Topic = string.Empty, // Invalid: TopicArtifact.Validate requires non-blank text.
                Angle = "angle",
                TargetAudience = "audience",
                Rationale = "rationale",
                ExpectedDurationSeconds = 60,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                Provenance = new ArtifactProvenance
                {
                    Kind = ContentIdeaProvenanceKind.Generated,
                    ProviderName = "invalid-provider",
                    Model = "model",
                    PromptVersion = "v1"
                }
            }));

        public Task<ProviderOutcome<ScriptArtifact>> GenerateScriptAsync(
            ScriptGenerationRequest request, ProviderCallOptions options, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ProviderOutcome<ScriptReviewArtifact>> ReviewScriptAsync(
            ScriptReviewRequest request, ProviderCallOptions options, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ProviderOutcome<PublicationMetadataArtifact>> GenerateMetadataAsync(
            MetadataGenerationRequest request, ProviderCallOptions options, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
