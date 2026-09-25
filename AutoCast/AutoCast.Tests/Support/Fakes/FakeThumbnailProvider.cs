using AutoCast.Providers.Common;
using AutoCast.Providers.Image;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// A deterministic, network-free <see cref="IThumbnailProvider"/> test double whose behavior is
/// configured via <see cref="Behavior"/>.
/// </summary>
public sealed class FakeThumbnailProvider : IThumbnailProvider
{
    private const string ProviderName = "FakeThumbnailProvider";

    /// <summary>The behavior applied by <see cref="GenerateThumbnailAsync"/>.</summary>
    public FakeProviderBehavior Behavior { get; } = new();

    /// <inheritdoc />
    public Task<ProviderOutcome<ThumbnailGenerationResult>> GenerateThumbnailAsync(
        ThumbnailGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FakeProviderExecutor.ExecuteAsync(
            Behavior,
            ProviderName,
            options,
            _ => Task.FromResult(new ThumbnailGenerationResult
            {
                Candidates = Enumerable.Range(1, request.CandidateCount)
                    .Select(index => new ThumbnailCandidateResult
                    {
                        CandidateKey = $"candidate-{index}",
                        Content = [0x00, 0x01],
                        ContentType = "image/png"
                    })
                    .ToList()
            }),
            cancellationToken);
    }
}
