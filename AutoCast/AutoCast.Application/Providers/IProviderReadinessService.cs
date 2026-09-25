using AutoCast.Providers.Common;

namespace AutoCast.Application.Providers;

/// <summary>
/// Determines whether a channel's configured providers are ready for use, without ever exposing
/// or requiring resolved secret values in its results.
/// </summary>
public interface IProviderReadinessService
{
    /// <summary>
    /// Checks the readiness of every enabled provider configured for a channel.
    /// </summary>
    /// <param name="channelId">The channel whose provider configurations to check.</param>
    /// <param name="actorUserId">The identifier of the user performing the check.</param>
    /// <param name="options">The timeout and correlation identifier applied to each connectivity probe call.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>
    /// One <see cref="ProviderReadinessResult"/> per enabled provider configuration; disabled
    /// configurations are omitted since they do not gate automation startup.
    /// </returns>
    Task<IReadOnlyList<ProviderReadinessResult>> CheckChannelReadinessAsync(
        Guid channelId,
        string actorUserId,
        ProviderCallOptions options,
        CancellationToken cancellationToken);
}
