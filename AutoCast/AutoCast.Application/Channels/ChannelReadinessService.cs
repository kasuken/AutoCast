using AutoCast.Application.Abstractions;
using AutoCast.Application.Providers;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Providers.Common;

namespace AutoCast.Application.Channels;

/// <summary>
/// Default <see cref="IChannelReadinessService"/> implementation. Combines provider readiness
/// (<see cref="IProviderReadinessService"/>) for the MVP-required provider kinds with the
/// channel's YouTube connection status (<see cref="IYouTubeConnectionStatusProvider"/>); channel
/// profile/strategy completeness is guaranteed by construction (<see cref="Channel.Create"/>
/// validates every required field), so it is not re-checked here.
/// </summary>
public sealed class ChannelReadinessService(
    IChannelRepository channelRepository,
    IProviderReadinessService providerReadinessService,
    IYouTubeConnectionStatusProvider youTubeConnectionStatusProvider) : IChannelReadinessService
{
    // The MVP scope supports one LLM, one voice, and one video provider each (AGENTS.md); research,
    // image, and thumbnail providers are not gating prerequisites for starting automation.
    private static readonly ProviderKind[] RequiredProviderKinds =
        [ProviderKind.LanguageModel, ProviderKind.Voice, ProviderKind.Video];

    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    private readonly IProviderReadinessService _providerReadinessService =
        providerReadinessService ?? throw new ArgumentNullException(nameof(providerReadinessService));

    private readonly IYouTubeConnectionStatusProvider _youTubeConnectionStatusProvider =
        youTubeConnectionStatusProvider ?? throw new ArgumentNullException(nameof(youTubeConnectionStatusProvider));

    /// <inheritdoc />
    public async Task<ChannelReadinessResult> CheckReadinessAsync(
        Guid channelId,
        string actorUserId,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        await EnsureOwnedChannelExistsAsync(channelId, actorUserId, cancellationToken).ConfigureAwait(false);

        var failures = new List<string>();

        var providerResults = await _providerReadinessService
            .CheckChannelReadinessAsync(channelId, actorUserId, options, cancellationToken)
            .ConfigureAwait(false);

        foreach (var kind in RequiredProviderKinds)
        {
            var result = providerResults.FirstOrDefault(candidate => candidate.Kind == kind);
            if (result is null)
            {
                failures.Add($"The {kind} provider is not configured and enabled.");
            }
            else if (result.Status != ProviderReadinessStatus.Ready)
            {
                var detail = result.Details.Count > 0 ? string.Join(" ", result.Details) : result.Status.ToString();
                failures.Add($"The {kind} provider is not ready: {detail}");
            }
        }

        var youTubeConnected = await _youTubeConnectionStatusProvider
            .IsConnectedAsync(channelId, cancellationToken)
            .ConfigureAwait(false);
        if (!youTubeConnected)
        {
            failures.Add("The YouTube account is not connected.");
        }

        return new ChannelReadinessResult { IsReady = failures.Count == 0, Failures = failures };
    }

    private async Task EnsureOwnedChannelExistsAsync(Guid channelId, string actorUserId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actorUserId);

        var channel = await _channelRepository.FindAsync(channelId, cancellationToken).ConfigureAwait(false);
        if (channel is null)
        {
            throw new InvalidOperationException("The channel was not found.");
        }

        if (!string.Equals(channel.OwnerUserId, actorUserId, StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("The actor is not authorized to access this channel.");
        }
    }
}
