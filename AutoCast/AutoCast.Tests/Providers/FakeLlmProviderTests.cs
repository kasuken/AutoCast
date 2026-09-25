using AutoCast.Providers.Common;
using AutoCast.Providers.Llm;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Providers;

/// <summary>
/// Contract tests for <see cref="FakeLlmProvider"/>, representative of the artifact-returning
/// fake providers (TASK-PROV-09).
/// </summary>
public sealed class FakeLlmProviderTests
{
    private static readonly TopicGenerationRequestFixture TopicRequest = new();

    [Fact]
    public async Task GenerateTopicAsync_returns_success_with_a_valid_topic_artifact()
    {
        var provider = new FakeLlmProvider();
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

        var outcome = await provider.GenerateTopicAsync(TopicRequest.Request, options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(TopicRequest.Request.ChannelTopic, outcome.Value!.Topic);
    }

    [Fact]
    public async Task GenerateTopicAsync_returns_validation_failure_when_configured_to_throw_invalid_payload()
    {
        var provider = new FakeLlmProvider();
        provider.TopicBehavior.Mode = FakeProviderBehaviorMode.ThrowInvalidPayload;
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

        var outcome = await provider.GenerateTopicAsync(TopicRequest.Request, options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
    }

    [Fact]
    public async Task GenerateTopicAsync_returns_transient_failure_when_configured()
    {
        var provider = new FakeLlmProvider();
        provider.TopicBehavior.Mode = FakeProviderBehaviorMode.Fail;
        provider.TopicBehavior.FailureCategory = ProviderFailureCategory.Transient;
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

        var outcome = await provider.GenerateTopicAsync(TopicRequest.Request, options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, outcome.Failure!.Category);
        Assert.True(outcome.Failure.IsRetryable);
    }

    [Fact]
    public async Task GenerateTopicAsync_returns_permanent_failure_when_configured()
    {
        var provider = new FakeLlmProvider();
        provider.TopicBehavior.Mode = FakeProviderBehaviorMode.Fail;
        provider.TopicBehavior.FailureCategory = ProviderFailureCategory.Permanent;
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

        var outcome = await provider.GenerateTopicAsync(TopicRequest.Request, options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Permanent, outcome.Failure!.Category);
        Assert.False(outcome.Failure.IsRetryable);
    }

    [Fact]
    public async Task GenerateTopicAsync_propagates_external_cancellation_when_delayed()
    {
        var provider = new FakeLlmProvider();
        provider.TopicBehavior.Delay = TimeSpan.FromSeconds(30);
        var options = ProviderCallOptions.Create(TimeSpan.FromMinutes(1));
        using var externalCts = new CancellationTokenSource();

        var task = provider.GenerateTopicAsync(TopicRequest.Request, options, externalCts.Token);
        externalCts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    private sealed class TopicGenerationRequestFixture
    {
        public TopicGenerationRequest Request { get; } = new()
        {
            ChannelTopic = "Space exploration",
            Audience = "Curious adults",
            Tone = "Energetic",
            AllowedTopics = ["astronomy"],
            ExcludedTopics = ["politics"],
            EditorialConstraints = ["cite sources"],
            RecentTopics = [],
            TargetDurationSeconds = 180
        };
    }
}
