using AutoCast.Providers.Common;
using AutoCast.Providers.Image;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// A deterministic, network-free <see cref="IImageProvider"/> test double whose behavior is
/// configured via <see cref="Behavior"/>.
/// </summary>
public sealed class FakeImageProvider : IImageProvider
{
    private const string ProviderName = "FakeImageProvider";

    /// <summary>The behavior applied by <see cref="GenerateImageAsync"/>.</summary>
    public FakeProviderBehavior Behavior { get; } = new();

    /// <inheritdoc />
    public Task<ProviderOutcome<ImageGenerationResult>> GenerateImageAsync(
        ImageGenerationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FakeProviderExecutor.ExecuteAsync(
            Behavior,
            ProviderName,
            options,
            _ => Task.FromResult(new ImageGenerationResult
            {
                Candidates = Enumerable.Range(1, request.CandidateCount)
                    .Select(index => new ImageCandidate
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
