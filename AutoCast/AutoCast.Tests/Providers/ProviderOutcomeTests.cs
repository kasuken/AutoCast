using AutoCast.Providers.Common;

namespace AutoCast.Tests.Providers;

public sealed class ProviderOutcomeTests
{
    [Fact]
    public void Success_sets_IsSuccess_true_and_exposes_value()
    {
        var outcome = ProviderOutcome<string>.Success("script-payload");

        Assert.True(outcome.IsSuccess);
        Assert.Equal("script-payload", outcome.Value);
        Assert.Null(outcome.Failure);
    }

    [Fact]
    public void Success_carries_optional_usage_metadata()
    {
        var usage = new ProviderUsageMetadata { Duration = TimeSpan.FromSeconds(2) };

        var outcome = ProviderOutcome<string>.Success("value", usage);

        Assert.Same(usage, outcome.Usage);
    }

    [Fact]
    public void Success_throws_when_value_is_null()
    {
        Assert.Throws<ArgumentNullException>(() => ProviderOutcome<string>.Success(null!));
    }

    [Fact]
    public void Failed_sets_IsSuccess_false_and_exposes_failure()
    {
        var failure = CreateFailure();

        var outcome = ProviderOutcome<string>.Failed(failure);

        Assert.False(outcome.IsSuccess);
        Assert.Same(failure, outcome.Failure);
        Assert.Null(outcome.Value);
    }

    [Fact]
    public void Failed_throws_when_failure_is_null()
    {
        Assert.Throws<ArgumentNullException>(() => ProviderOutcome<string>.Failed(null!));
    }

    [Fact]
    public void Match_invokes_onSuccess_for_a_successful_outcome()
    {
        var outcome = ProviderOutcome<string>.Success("value");

        var result = outcome.Match(
            (value, _) => $"success:{value}",
            failure => $"failure:{failure.Message}");

        Assert.Equal("success:value", result);
    }

    [Fact]
    public void Match_invokes_onFailure_for_a_failed_outcome()
    {
        var failure = CreateFailure();
        var outcome = ProviderOutcome<string>.Failed(failure);

        var result = outcome.Match(
            (value, _) => $"success:{value}",
            f => $"failure:{f.Message}");

        Assert.Equal($"failure:{failure.Message}", result);
    }

    [Fact]
    public void Match_throws_when_onSuccess_is_null()
    {
        var outcome = ProviderOutcome<string>.Success("value");

        Assert.Throws<ArgumentNullException>(() => outcome.Match(null!, failure => failure.Message));
    }

    [Fact]
    public void Match_throws_when_onFailure_is_null()
    {
        var outcome = ProviderOutcome<string>.Success("value");

        Assert.Throws<ArgumentNullException>(() => outcome.Match((value, _) => value, null!));
    }

    private static ProviderFailure CreateFailure() =>
        ProviderFailure.Create(
            ProviderFailureCategory.Transient,
            "test-provider",
            "Something went wrong.",
            Guid.NewGuid(),
            DateTimeOffset.UtcNow);
}
