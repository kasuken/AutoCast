namespace AutoCast.Application.Abstractions;

/// <summary>
/// Reports whether a channel currently has a working YouTube publishing connection, independent of
/// how that connection is established (EPIC-YT). Kept as its own abstraction - rather than folded
/// into <c>IProviderReadinessService</c> - because YouTube is an OAuth-connected publishing
/// destination, not a <c>ProviderKind</c> the channel selects an adapter for.
/// </summary>
public interface IYouTubeConnectionStatusProvider
{
    /// <summary>
    /// Checks whether the channel has a usable YouTube connection.
    /// </summary>
    /// <param name="channelId">The channel to check.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns><see langword="true"/> when the channel can currently publish to YouTube.</returns>
    Task<bool> IsConnectedAsync(Guid channelId, CancellationToken cancellationToken);
}
