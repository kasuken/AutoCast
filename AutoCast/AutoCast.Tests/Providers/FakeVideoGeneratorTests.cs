using AutoCast.Providers.Common;
using AutoCast.Providers.Video;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Providers;

/// <summary>
/// Contract tests for <see cref="FakeVideoGenerator"/>, representative of the job-polling fake
/// providers (TASK-PROV-09).
/// </summary>
public sealed class FakeVideoGeneratorTests
{
    private static readonly VideoGenerationRequest Request = new()
    {
        SceneId = Guid.NewGuid(),
        Prompt = "A rocket launching at dawn.",
        DurationSeconds = 8
    };

    [Fact]
    public async Task SubmitAsync_returns_success_with_a_remote_job_id()
    {
        var generator = new FakeVideoGenerator();
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

        var outcome = await generator.SubmitAsync(Request, options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(outcome.Value!.RemoteJobId));
    }

    [Fact]
    public async Task SubmitAsync_returns_validation_failure_when_configured_to_throw_invalid_payload()
    {
        var generator = new FakeVideoGenerator();
        generator.SubmitBehavior.Mode = FakeProviderBehaviorMode.ThrowInvalidPayload;
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

        var outcome = await generator.SubmitAsync(Request, options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Validation, outcome.Failure!.Category);
    }

    [Fact]
    public async Task SubmitAsync_returns_transient_failure_when_configured()
    {
        var generator = new FakeVideoGenerator();
        generator.SubmitBehavior.Mode = FakeProviderBehaviorMode.Fail;
        generator.SubmitBehavior.FailureCategory = ProviderFailureCategory.Transient;
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

        var outcome = await generator.SubmitAsync(Request, options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, outcome.Failure!.Category);
        Assert.True(outcome.Failure.IsRetryable);
    }

    [Fact]
    public async Task SubmitAsync_returns_permanent_failure_when_configured()
    {
        var generator = new FakeVideoGenerator();
        generator.SubmitBehavior.Mode = FakeProviderBehaviorMode.Fail;
        generator.SubmitBehavior.FailureCategory = ProviderFailureCategory.Permanent;
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

        var outcome = await generator.SubmitAsync(Request, options, CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Permanent, outcome.Failure!.Category);
        Assert.False(outcome.Failure.IsRetryable);
    }

    [Fact]
    public async Task SubmitAsync_propagates_external_cancellation_when_delayed()
    {
        var generator = new FakeVideoGenerator();
        generator.SubmitBehavior.Delay = TimeSpan.FromSeconds(30);
        var options = ProviderCallOptions.Create(TimeSpan.FromMinutes(1));
        using var externalCts = new CancellationTokenSource();

        var task = generator.SubmitAsync(Request, options, externalCts.Token);
        externalCts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public async Task GetStatusAsync_returns_the_same_configured_status_for_repeated_polls_of_the_same_job_id()
    {
        var generator = new FakeVideoGenerator();
        const string jobId = "job-123";
        generator.ConfigureStatus(jobId, new VideoGenerationStatusResult
        {
            Status = VideoGenerationStatus.Completed,
            ClipContent = [0x00, 0x01],
            ContentType = "video/mp4"
        });
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

        var firstOutcome = await generator.GetStatusAsync(jobId, options, CancellationToken.None);
        var secondOutcome = await generator.GetStatusAsync(jobId, options, CancellationToken.None);

        Assert.True(firstOutcome.IsSuccess);
        Assert.True(secondOutcome.IsSuccess);
        Assert.Equal(VideoGenerationStatus.Completed, firstOutcome.Value!.Status);
        Assert.Equal(firstOutcome.Value.Status, secondOutcome.Value!.Status);
        Assert.Equal(firstOutcome.Value.ContentType, secondOutcome.Value.ContentType);
    }

    [Fact]
    public async Task GetStatusAsync_defaults_to_queued_for_an_unconfigured_job_id()
    {
        var generator = new FakeVideoGenerator();
        var options = ProviderCallOptions.Create(TimeSpan.FromSeconds(5));

        var outcome = await generator.GetStatusAsync("unconfigured-job", options, CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal(VideoGenerationStatus.Queued, outcome.Value!.Status);
    }
}
