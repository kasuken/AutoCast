using AutoCast.Providers.Assembly;
using AutoCast.Providers.Common;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// A deterministic, network-free <see cref="IVideoValidationProvider"/> test double whose behavior
/// is configured via <see cref="Behavior"/>.
/// </summary>
public sealed class FakeVideoValidationProvider : IVideoValidationProvider
{
    private const string ProviderName = "FakeVideoValidationProvider";

    /// <summary>The behavior applied by <see cref="ValidateAsync"/>.</summary>
    public FakeProviderBehavior Behavior { get; } = new();

    /// <inheritdoc />
    public Task<ProviderOutcome<VideoValidationResult>> ValidateAsync(
        VideoValidationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FakeProviderExecutor.ExecuteAsync(
            Behavior,
            ProviderName,
            options,
            _ => Task.FromResult(new VideoValidationResult
            {
                IsValid = true,
                Findings = [],
                ActualDuration = TimeSpan.FromSeconds(request.ExpectedDurationSeconds),
                HasAudio = true,
                Codec = "h264",
                Width = 1920,
                Height = 1080
            }),
            cancellationToken);
    }
}
