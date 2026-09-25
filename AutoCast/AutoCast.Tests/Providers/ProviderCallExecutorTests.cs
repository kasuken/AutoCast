using AutoCast.Domain.Artifacts;
using AutoCast.Providers.Common;

namespace AutoCast.Tests.Providers;

public sealed class ProviderCallExecutorTests
{
    [Fact]
    public async Task ExecuteAsync_returns_success_for_a_fast_completing_operation()
    {
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

        var outcome = await ProviderCallExecutor.ExecuteAsync(
            "test-provider",
            options,
            _ => Task.FromResult("script-payload"),
            CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal("script-payload", outcome.Value);
    }

    [Fact]
    public async Task ExecuteAsync_returns_transient_failure_when_the_call_times_out()
    {
        var options = ProviderCallOptions.Create(TimeSpan.FromMilliseconds(50));

        var outcome = await ProviderCallExecutor.ExecuteAsync<string>(
            "test-provider",
            options,
            async ct =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return "unreachable";
            },
            CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.NotNull(outcome.Failure);
        Assert.Equal(ProviderFailureCategory.Transient, outcome.Failure!.Category);
        Assert.True(outcome.Failure.IsRetryable);
        Assert.Contains("timed out", outcome.Failure.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExecuteAsync_rethrows_unwrapped_when_the_external_token_is_cancelled()
    {
        using var externalCts = new CancellationTokenSource();
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(30));

        var task = ProviderCallExecutor.ExecuteAsync<string>(
            "test-provider",
            options,
            async ct =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
                return "unreachable";
            },
            externalCts.Token);

        externalCts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public async Task ExecuteAsync_returns_validation_failure_for_a_malformed_provider_response()
    {
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

        var outcome = await ProviderCallExecutor.ExecuteAsync<string>(
            "test-provider",
            options,
            _ => throw new ArtifactContractException(["topic is required."]),
            CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.NotNull(outcome.Failure);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
        Assert.False(outcome.Failure.IsRetryable);
        Assert.Contains("topic is required.", outcome.Failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExecuteAsync_throws_when_providerName_is_blank()
    {
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

        await Assert.ThrowsAsync<ArgumentException>(() => ProviderCallExecutor.ExecuteAsync(
            "  ",
            options,
            _ => Task.FromResult("value"),
            CancellationToken.None));
    }

    [Fact]
    public async Task ExecuteAsync_throws_when_options_is_null()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => ProviderCallExecutor.ExecuteAsync(
            "test-provider",
            null!,
            _ => Task.FromResult("value"),
            CancellationToken.None));
    }

    [Fact]
    public async Task ExecuteAsync_throws_when_operation_is_null()
    {
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

        await Assert.ThrowsAsync<ArgumentNullException>(() => ProviderCallExecutor.ExecuteAsync<string>(
            "test-provider",
            options,
            null!,
            CancellationToken.None));
    }
}
