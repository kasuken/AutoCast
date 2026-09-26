using AutoCast.Application.Abstractions;

namespace AutoCast.Infrastructure.Providers;

/// <summary>
/// Default <see cref="IYouTubeConnectionStatusProvider"/> implementation used until EPIC-YT
/// (YouTube OAuth connect/refresh/revoke) is implemented. Always reports "not connected" - an
/// honest answer rather than a false positive - so channel readiness gating (TASK-CHANNEL-06)
/// correctly withholds automation until a real connection exists.
/// </summary>
public sealed class NotYetConnectedYouTubeConnectionStatusProvider : IYouTubeConnectionStatusProvider
{
    /// <inheritdoc />
    public Task<bool> IsConnectedAsync(Guid channelId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(false);
    }
}
