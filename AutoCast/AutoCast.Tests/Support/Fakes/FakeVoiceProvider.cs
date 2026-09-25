using AutoCast.Providers.Common;
using AutoCast.Providers.Voice;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// A deterministic, network-free <see cref="IVoiceProvider"/> test double whose behavior is
/// configured via <see cref="Behavior"/>.
/// </summary>
public sealed class FakeVoiceProvider : IVoiceProvider
{
    private const string ProviderName = "FakeVoiceProvider";

    /// <summary>The behavior applied by <see cref="GenerateNarrationAsync"/>.</summary>
    public FakeProviderBehavior Behavior { get; } = new();

    /// <inheritdoc />
    public Task<ProviderOutcome<NarrationResult>> GenerateNarrationAsync(
        NarrationRequest request,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FakeProviderExecutor.ExecuteAsync(
            Behavior,
            ProviderName,
            options,
            _ => Task.FromResult(new NarrationResult
            {
                AudioContent = [0x00, 0x01, 0x02],
                ContentType = "audio/mpeg",
                Duration = TimeSpan.FromSeconds(Math.Max(1, request.ScriptText.Length / 15)),
                VoiceId = request.VoiceId
            }),
            cancellationToken);
    }
}
