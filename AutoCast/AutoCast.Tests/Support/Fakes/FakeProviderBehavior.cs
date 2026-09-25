using AutoCast.Domain.Artifacts;
using AutoCast.Providers.Common;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// The behavior a fake provider should exhibit for a single call, configured by tests to exercise
/// success, invalid-payload, delay/cancellation, and categorized-failure paths deterministically.
/// </summary>
public enum FakeProviderBehaviorMode
{
    /// <summary>Return a valid success value (after any configured <see cref="FakeProviderBehavior.Delay"/>).</summary>
    Succeed = 1,

    /// <summary>Throw <see cref="ArtifactContractException"/> to simulate a malformed provider response.</summary>
    ThrowInvalidPayload,

    /// <summary>Return a <see cref="ProviderOutcome{TValue}.Failed"/> outcome with a configurable category, bypassing any delay.</summary>
    Fail
}

/// <summary>
/// A mutable, test-only configuration object controlling how a fake provider call behaves.
/// </summary>
public sealed class FakeProviderBehavior
{
    /// <summary>The behavior to exhibit; defaults to <see cref="FakeProviderBehaviorMode.Succeed"/>.</summary>
    public FakeProviderBehaviorMode Mode { get; set; } = FakeProviderBehaviorMode.Succeed;

    /// <summary>
    /// An optional delay applied before producing a <see cref="FakeProviderBehaviorMode.Succeed"/> or
    /// <see cref="FakeProviderBehaviorMode.ThrowInvalidPayload"/> result, honoring cancellation.
    /// Used to exercise caller-side timeout/cancellation behavior through <see cref="ProviderCallExecutor"/>.
    /// </summary>
    public TimeSpan Delay { get; set; } = TimeSpan.Zero;

    /// <summary>The failure category to report when <see cref="Mode"/> is <see cref="FakeProviderBehaviorMode.Fail"/>.</summary>
    public ProviderFailureCategory FailureCategory { get; set; } = ProviderFailureCategory.Transient;

    /// <summary>The secret-free failure message to report when <see cref="Mode"/> is <see cref="FakeProviderBehaviorMode.Fail"/>.</summary>
    public string FailureMessage { get; set; } = "Simulated provider failure.";
}

/// <summary>
/// Shared execution helper reused by every fake provider to apply a <see cref="FakeProviderBehavior"/>
/// consistently, without network calls or secrets.
/// </summary>
internal static class FakeProviderExecutor
{
    /// <summary>
    /// Produces a <see cref="ProviderOutcome{TValue}"/> according to <paramref name="behavior"/>.
    /// </summary>
    /// <typeparam name="TValue">The type of the value produced on success.</typeparam>
    /// <param name="behavior">The configured behavior for this call.</param>
    /// <param name="providerName">The fake provider's name, recorded on any resulting failure.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="createSuccessValue">Produces the success value; invoked only when the call ultimately succeeds.</param>
    /// <param name="cancellationToken">The caller's external cancellation token.</param>
    public static Task<ProviderOutcome<TValue>> ExecuteAsync<TValue>(
        FakeProviderBehavior behavior,
        string providerName,
        ProviderCallOptions options,
        Func<CancellationToken, Task<TValue>> createSuccessValue,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(behavior);
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(createSuccessValue);

        if (behavior.Mode == FakeProviderBehaviorMode.Fail)
        {
            return Task.FromResult(ProviderOutcome<TValue>.Failed(ProviderFailure.Create(
                behavior.FailureCategory,
                providerName,
                behavior.FailureMessage,
                options.CorrelationId,
                DateTimeOffset.UtcNow)));
        }

        return ProviderCallExecutor.ExecuteAsync(
            providerName,
            options,
            async linkedToken =>
            {
                if (behavior.Delay > TimeSpan.Zero)
                {
                    await Task.Delay(behavior.Delay, linkedToken).ConfigureAwait(false);
                }

                if (behavior.Mode == FakeProviderBehaviorMode.ThrowInvalidPayload)
                {
                    throw new ArtifactContractException(["Simulated malformed provider response."]);
                }

                return await createSuccessValue(linkedToken).ConfigureAwait(false);
            },
            cancellationToken);
    }
}
