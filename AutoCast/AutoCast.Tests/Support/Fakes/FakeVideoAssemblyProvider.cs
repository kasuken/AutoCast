using AutoCast.Providers.Assembly;
using AutoCast.Providers.Common;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// A deterministic, network-free <see cref="IVideoAssemblyProvider"/> test double whose behavior is
/// configured via <see cref="Behavior"/>.
/// </summary>
public sealed class FakeVideoAssemblyProvider : IVideoAssemblyProvider
{
    private const string ProviderName = "FakeVideoAssemblyProvider";

    /// <summary>The behavior applied by <see cref="AssembleAsync"/>.</summary>
    public FakeProviderBehavior Behavior { get; } = new();

    /// <inheritdoc />
    public Task<ProviderOutcome<VideoAssemblyResult>> AssembleAsync(
        VideoAssemblyRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FakeProviderExecutor.ExecuteAsync(
            Behavior,
            ProviderName,
            options,
            _ => Task.FromResult(new VideoAssemblyResult
            {
                VideoContent = [0x00, 0x01, 0x02],
                ContentType = "video/mp4",
                Duration = TimeSpan.FromSeconds(request.Clips.Sum(clip => clip.DurationSeconds))
            }),
            cancellationToken);
    }
}
