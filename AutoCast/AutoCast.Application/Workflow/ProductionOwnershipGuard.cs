using AutoCast.Application.Abstractions;
using AutoCast.Domain.Productions;

namespace AutoCast.Application.Workflow;

/// <summary>
/// Shared channel-ownership authorization for production-scoped workflow commands, mirroring the
/// pattern established by
/// <see cref="AutoCast.Application.Providers.ProviderConfigurationService"/> for channel-scoped
/// provider configuration (EPIC-WF TASK-WF-07/TASK-WF-08).
/// </summary>
internal static class ProductionOwnershipGuard
{
    /// <summary>
    /// Verifies that <paramref name="actorUserId"/> owns the channel that owns
    /// <paramref name="production"/>, without leaking whether a production owned by a different
    /// user exists.
    /// </summary>
    /// <param name="channelRepository">The repository used to resolve the owning channel.</param>
    /// <param name="production">The production being acted on.</param>
    /// <param name="actorUserId">The identifier of the user attempting the action.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <exception cref="InvalidOperationException">The owning channel could not be found.</exception>
    /// <exception cref="UnauthorizedAccessException">
    /// <paramref name="actorUserId"/> does not own the channel that owns <paramref name="production"/>.
    /// </exception>
    public static async Task EnsureOwnerAsync(
        IChannelRepository channelRepository,
        Production production,
        string actorUserId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(channelRepository);
        ArgumentNullException.ThrowIfNull(production);
        ArgumentException.ThrowIfNullOrWhiteSpace(actorUserId);

        var channel = await channelRepository.FindAsync(production.ChannelId, cancellationToken).ConfigureAwait(false);
        if (channel is null)
        {
            throw new InvalidOperationException("The channel that owns this production was not found.");
        }

        if (!string.Equals(channel.OwnerUserId, actorUserId, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("The actor is not authorized to act on this production.");
        }
    }
}
