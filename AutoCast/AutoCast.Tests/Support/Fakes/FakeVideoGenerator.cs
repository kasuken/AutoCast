using System.Collections.Concurrent;
using AutoCast.Providers.Common;
using AutoCast.Providers.Video;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// A deterministic, network-free <see cref="IVideoGenerator"/> test double. <see cref="SubmitAsync"/>
/// behavior is configured via <see cref="SubmitBehavior"/>; <see cref="GetStatusAsync"/> results are
/// configured per remote job ID via <see cref="ConfigureStatus"/>/<see cref="ConfigureStatusBehavior"/>
/// so that polling the same job ID always returns the same result deterministically.
/// </summary>
public sealed class FakeVideoGenerator : IVideoGenerator
{
    private const string ProviderName = "FakeVideoGenerator";

    private readonly ConcurrentDictionary<string, VideoGenerationStatusResult> _configuredStatuses = new();
    private readonly ConcurrentDictionary<string, FakeProviderBehavior> _configuredStatusBehaviors = new();

    /// <summary>The behavior applied by <see cref="SubmitAsync"/>.</summary>
    public FakeProviderBehavior SubmitBehavior { get; } = new();

    /// <summary>
    /// Configures the status that <see cref="GetStatusAsync"/> deterministically returns for
    /// <paramref name="remoteJobId"/> once resolved successfully.
    /// </summary>
    public void ConfigureStatus(string remoteJobId, VideoGenerationStatusResult result)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(remoteJobId);
        ArgumentNullException.ThrowIfNull(result);
        _configuredStatuses[remoteJobId] = result;
    }

    /// <summary>
    /// Configures the <see cref="FakeProviderBehavior"/> applied when <see cref="GetStatusAsync"/> is
    /// called for <paramref name="remoteJobId"/> (e.g. to simulate a transient failure while polling).
    /// </summary>
    public void ConfigureStatusBehavior(string remoteJobId, FakeProviderBehavior behavior)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(remoteJobId);
        ArgumentNullException.ThrowIfNull(behavior);
        _configuredStatusBehaviors[remoteJobId] = behavior;
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<VideoGenerationSubmission>> SubmitAsync(
        VideoGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FakeProviderExecutor.ExecuteAsync(
            SubmitBehavior,
            ProviderName,
            options,
            _ => Task.FromResult(new VideoGenerationSubmission
            {
                RemoteJobId = Guid.NewGuid().ToString("N")
            }),
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<ProviderOutcome<VideoGenerationStatusResult>> GetStatusAsync(
        string remoteJobId,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(remoteJobId);

        var behavior = _configuredStatusBehaviors.GetValueOrDefault(remoteJobId) ?? new FakeProviderBehavior();
        var result = _configuredStatuses.GetValueOrDefault(remoteJobId)
            ?? new VideoGenerationStatusResult { Status = VideoGenerationStatus.Queued };

        return FakeProviderExecutor.ExecuteAsync(
            behavior,
            ProviderName,
            options,
            _ => Task.FromResult(result),
            cancellationToken);
    }
}
