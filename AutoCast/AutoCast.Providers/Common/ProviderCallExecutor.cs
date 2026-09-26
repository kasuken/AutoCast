using System.Diagnostics;
using AutoCast.Domain.Artifacts;

namespace AutoCast.Providers.Common;

/// <summary>
/// Executes a single provider call under an explicit timeout, translating timeouts and malformed
/// provider responses into a <see cref="ProviderOutcome{TValue}"/> instead of letting them surface
/// as unhandled exceptions from adapters.
/// </summary>
public static class ProviderCallExecutor
{
    /// <summary>
    /// Runs <paramref name="operation"/> with the timeout configured in <paramref name="options"/>,
    /// linked to <paramref name="cancellationToken"/>.
    /// </summary>
    /// <remarks>
    /// Only two failure modes are translated into a failed outcome: the call exceeding its timeout,
    /// and the operation throwing <see cref="ArtifactContractException"/> because the provider
    /// returned a structurally or semantically invalid response. Cancellation requested by the
    /// caller via <paramref name="cancellationToken"/> is deliberately rethrown unwrapped rather than
    /// swallowed, and any other exception is left to propagate unchanged so that unexpected adapter
    /// bugs fail fast instead of being silently converted into a generic failure.
    /// </remarks>
    /// <typeparam name="TValue">The type of the value produced by the provider call.</typeparam>
    /// <param name="providerName">The provider name recorded on any resulting failure.</param>
    /// <param name="options">The timeout and correlation identifier for this call.</param>
    /// <param name="operation">The provider call to execute, given the linked (call + timeout) cancellation token.</param>
    /// <param name="cancellationToken">The caller's external cancellation token.</param>
    /// <returns>A successful outcome with the produced value, or a failed outcome describing why the call did not complete.</returns>
    public static async Task<ProviderOutcome<TValue>> ExecuteAsync<TValue>(
        string providerName,
        ProviderCallOptions options,
        Func<CancellationToken, Task<TValue>> operation,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(operation);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(options.Timeout);

        // Measures every call through this shared seam (TASK-OBS-03), so latency is recorded for
        // whichever concrete provider adapter is plugged in later without further instrument
        // registration work - see ProviderTelemetry for the shared Meter this feeds.
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var value = await operation(timeoutCts.Token).ConfigureAwait(false);
            ProviderTelemetry.RecordCall(
                providerName, ProviderTelemetry.Outcomes.Succeeded, null, stopwatch.Elapsed.TotalMilliseconds);
            return ProviderOutcome<TValue>.Success(value);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The linked token was cancelled but the caller did not request it, so the internal
            // timeout must have fired.
            ProviderTelemetry.RecordCall(
                providerName,
                ProviderTelemetry.Outcomes.Failed,
                ProviderFailureCategory.Transient,
                stopwatch.Elapsed.TotalMilliseconds);
            return ProviderOutcome<TValue>.Failed(ProviderFailure.Create(
                ProviderFailureCategory.Transient,
                providerName,
                "The provider call timed out.",
                options.CorrelationId,
                DateTimeOffset.UtcNow,
                retryAfter: null));
        }
        catch (ArtifactContractException exception)
        {
            ProviderTelemetry.RecordCall(
                providerName,
                ProviderTelemetry.Outcomes.Failed,
                ProviderFailureCategory.Validation,
                stopwatch.Elapsed.TotalMilliseconds);
            return ProviderOutcome<TValue>.Failed(ProviderFailure.Create(
                ProviderFailureCategory.Validation,
                providerName,
                "The provider response failed artifact validation: " + string.Join(' ', exception.Errors),
                options.CorrelationId,
                DateTimeOffset.UtcNow,
                retryAfter: null));
        }
    }
}
