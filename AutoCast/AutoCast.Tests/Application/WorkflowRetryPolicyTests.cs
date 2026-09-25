using AutoCast.Application.Workflow;
using AutoCast.Providers.Common;

namespace AutoCast.Tests.Application;

public sealed class WorkflowRetryPolicyTests
{
    private static readonly DateTimeOffset OccurredAtUtc = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static ProviderFailure CreateFailure(ProviderFailureCategory category, TimeSpan? retryAfter = null) =>
        ProviderFailure.Create(
            category, "fake-provider", "Something went wrong.", Guid.NewGuid(), OccurredAtUtc, retryAfter);

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 4)]
    [InlineData(3, 8)]
    [InlineData(4, 16)]
    public void Evaluate_for_a_transient_failure_doubles_the_backoff_base_per_attempt(int attemptNumber, int expectedSeconds)
    {
        var policy = new WorkflowRetryPolicy(
            maxAttempts: 10, backoffBase: TimeSpan.FromSeconds(2), maxBackoff: TimeSpan.FromMinutes(10), jitter: delay => delay);

        var decision = policy.Evaluate(CreateFailure(ProviderFailureCategory.Transient), attemptNumber);

        Assert.True(decision.ShouldRetry);
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), decision.Delay);
    }

    [Fact]
    public void Evaluate_for_a_transient_failure_caps_the_computed_backoff_at_the_configured_maximum()
    {
        var policy = new WorkflowRetryPolicy(
            maxAttempts: 20, backoffBase: TimeSpan.FromSeconds(2), maxBackoff: TimeSpan.FromSeconds(5), jitter: delay => delay);

        var decision = policy.Evaluate(CreateFailure(ProviderFailureCategory.Transient), attemptNumber: 10);

        Assert.True(decision.ShouldRetry);
        Assert.Equal(TimeSpan.FromSeconds(5), decision.Delay);
    }

    [Fact]
    public void Evaluate_when_attempts_are_exhausted_does_not_retry_even_for_a_transient_failure()
    {
        var policy = new WorkflowRetryPolicy(maxAttempts: 3, jitter: delay => delay);

        var decision = policy.Evaluate(CreateFailure(ProviderFailureCategory.Transient), attemptNumber: 3);

        Assert.False(decision.ShouldRetry);
        Assert.Equal(TimeSpan.Zero, decision.Delay);
    }

    [Fact]
    public void Evaluate_when_attempts_exceed_the_maximum_does_not_retry()
    {
        var policy = new WorkflowRetryPolicy(maxAttempts: 3, jitter: delay => delay);

        var decision = policy.Evaluate(CreateFailure(ProviderFailureCategory.Transient), attemptNumber: 4);

        Assert.False(decision.ShouldRetry);
    }

    [Fact]
    public void Evaluate_for_a_rate_limited_failure_honors_the_retry_after_hint_exactly()
    {
        var policy = new WorkflowRetryPolicy(maxAttempts: 10, maxBackoff: TimeSpan.FromMinutes(10), jitter: delay => delay);

        var decision = policy.Evaluate(
            CreateFailure(ProviderFailureCategory.RateLimited, TimeSpan.FromSeconds(47)), attemptNumber: 1);

        Assert.True(decision.ShouldRetry);
        Assert.Equal(TimeSpan.FromSeconds(47), decision.Delay);
    }

    [Fact]
    public void Evaluate_for_a_rate_limited_failure_caps_an_excessive_retry_after_hint_at_the_configured_maximum()
    {
        var policy = new WorkflowRetryPolicy(maxAttempts: 10, maxBackoff: TimeSpan.FromSeconds(5), jitter: delay => delay);

        var decision = policy.Evaluate(
            CreateFailure(ProviderFailureCategory.RateLimited, TimeSpan.FromMinutes(1)), attemptNumber: 1);

        Assert.True(decision.ShouldRetry);
        Assert.Equal(TimeSpan.FromSeconds(5), decision.Delay);
    }

    [Fact]
    public void Evaluate_for_a_rate_limited_failure_without_a_retry_after_hint_uses_the_configured_default()
    {
        var policy = new WorkflowRetryPolicy(
            maxAttempts: 10, defaultRateLimitBackoff: TimeSpan.FromSeconds(30), jitter: delay => delay);

        var decision = policy.Evaluate(CreateFailure(ProviderFailureCategory.RateLimited), attemptNumber: 1);

        Assert.True(decision.ShouldRetry);
        Assert.Equal(TimeSpan.FromSeconds(30), decision.Delay);
    }

    [Theory]
    [InlineData(ProviderFailureCategory.Validation)]
    [InlineData(ProviderFailureCategory.Configuration)]
    [InlineData(ProviderFailureCategory.Permanent)]
    public void Evaluate_for_a_non_retryable_category_never_retries_even_on_the_first_attempt(ProviderFailureCategory category)
    {
        var policy = new WorkflowRetryPolicy(jitter: delay => delay);

        var decision = policy.Evaluate(CreateFailure(category), attemptNumber: 1);

        Assert.False(decision.ShouldRetry);
        Assert.Equal(TimeSpan.Zero, decision.Delay);
    }

    [Fact]
    public void Evaluate_applies_the_configured_jitter_function_to_a_transient_backoff()
    {
        var policy = new WorkflowRetryPolicy(
            maxAttempts: 10, backoffBase: TimeSpan.FromSeconds(2), jitter: delay => delay + TimeSpan.FromSeconds(1));

        var decision = policy.Evaluate(CreateFailure(ProviderFailureCategory.Transient), attemptNumber: 1);

        Assert.Equal(TimeSpan.FromSeconds(3), decision.Delay);
    }

    [Fact]
    public void Evaluate_throws_for_a_null_failure()
    {
        var policy = new WorkflowRetryPolicy();

        Assert.Throws<ArgumentNullException>(() => policy.Evaluate(null!, attemptNumber: 1));
    }

    [Fact]
    public void Evaluate_throws_for_a_non_positive_attempt_number()
    {
        var policy = new WorkflowRetryPolicy();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => policy.Evaluate(CreateFailure(ProviderFailureCategory.Transient), attemptNumber: 0));
    }

    [Fact]
    public void Constructor_throws_for_a_non_positive_max_attempts()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new WorkflowRetryPolicy(maxAttempts: 0));
    }

    [Theory]
    [MemberData(nameof(NonPositiveDurationFactories))]
    public void Constructor_throws_for_a_non_positive_duration(Func<WorkflowRetryPolicy> factory)
    {
        Assert.Throws<ArgumentOutOfRangeException>(factory);
    }

    public static TheoryData<Func<WorkflowRetryPolicy>> NonPositiveDurationFactories() =>
    [
        () => new WorkflowRetryPolicy(backoffBase: TimeSpan.Zero),
        () => new WorkflowRetryPolicy(maxBackoff: TimeSpan.Zero),
        () => new WorkflowRetryPolicy(defaultRateLimitBackoff: TimeSpan.Zero)
    ];
}
