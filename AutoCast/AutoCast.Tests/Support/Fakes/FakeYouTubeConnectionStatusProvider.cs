using AutoCast.Application.Abstractions;

namespace AutoCast.Tests.Support.Fakes;

/// <summary>
/// A deterministic <see cref="IYouTubeConnectionStatusProvider"/> test double with a settable
/// connection state, used to exercise <c>ChannelReadinessService</c> without EPIC-YT.
/// </summary>
public sealed class FakeYouTubeConnectionStatusProvider : IYouTubeConnectionStatusProvider
{
    public bool IsConnected { get; set; }

    public Task<bool> IsConnectedAsync(Guid channelId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(IsConnected);
    }
}
