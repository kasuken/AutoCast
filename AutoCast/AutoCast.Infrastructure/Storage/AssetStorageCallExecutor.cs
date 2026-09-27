using AutoCast.Providers.Common;

namespace AutoCast.Infrastructure.Storage;

/// <summary>
/// Executes a single asset-storage operation under an explicit timeout (mirroring
/// <c>AutoCast.Providers.Common.ProviderCallExecutor</c>'s timeout/cancellation handling), while
/// letting each <see cref="IAssetStorage"/> implementation supply its own mapping from a caught,
/// transport-specific exception (a local <see cref="IOException"/>, an Azure
/// <c>RequestFailedException</c>, ...) to a <see cref="ProviderFailure"/>.
/// </summary>
/// <remarks>
/// Only two failure modes are handled here: the call exceeding its timeout, and any exception
/// <paramref name="mapException"/> recognizes and maps. Cancellation requested by the caller via
/// its own <see cref="CancellationToken"/> is deliberately rethrown unwrapped rather than swallowed
/// (so an interrupted transfer surfaces to the caller as a genuine cancellation, not a generic
/// failure), and any exception <paramref name="mapException"/> does not recognize is left to
/// propagate so an unexpected adapter bug fails fast instead of being silently downgraded.
/// </remarks>
internal static class AssetStorageCallExecutor
{
    public static async Task<ProviderOutcome<TValue>> ExecuteAsync<TValue>(
        string providerName,
        ProviderCallOptions options,
        Func<CancellationToken, Task<TValue>> operation,
        Func<Exception, ProviderFailure?> mapException,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerName);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(mapException);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(options.Timeout);

        try
        {
            var value = await operation(timeoutCts.Token).ConfigureAwait(false);
            return ProviderOutcome<TValue>.Success(value);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The linked token was cancelled but the caller did not request it, so the internal
            // timeout must have fired.
            return ProviderOutcome<TValue>.Failed(ProviderFailure.Create(
                ProviderFailureCategory.Transient,
                providerName,
                "The storage call timed out.",
                options.CorrelationId,
                DateTimeOffset.UtcNow));
        }
        catch (Exception exception) when (exception is not OperationCanceledException && mapException(exception) is { } failure)
        {
            return ProviderOutcome<TValue>.Failed(failure);
        }
    }
}
