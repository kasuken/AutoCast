using AutoCast.Application.Abstractions;
using AutoCast.Application.Providers;
using AutoCast.Domain.Enums;
using AutoCast.Providers.Common;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace AutoCast.Infrastructure.HealthChecks;

/// <summary>
/// Readiness check (TASK-OBS-04) for the MVP-critical provider kinds (language model, voice,
/// video&#8212;mirroring <see cref="AutoCast.Application.Channels.ChannelReadinessService"/>) of
/// whichever single channel is configured, via the existing <see cref="IProviderReadinessService"/>.
/// </summary>
/// <remarks>
/// A fresh install with no channel yet, or a channel that has not enabled one of these provider
/// kinds, is reported as <see cref="HealthStatus.Healthy"/>: an entirely unconfigured provider is
/// not itself a failure (AGENTS.md's provider abstractions are expected to be added incrementally).
/// Only a provider the operator has explicitly enabled but which is not
/// <see cref="ProviderReadinessStatus.Ready"/> (missing configuration, unreachable, unauthorized, or
/// rate-limited) is surfaced, and even then as <see cref="HealthStatus.Degraded"/> rather than
/// <see cref="HealthStatus.Unhealthy"/>: AGENTS.md's core architecture principle assumes external
/// AI/media providers will fail, hang, or return garbage, so a provider outage must never, on its
/// own, restart the whole application (which cannot fix an upstream provider's outage). Only the
/// secret-free <see cref="ProviderReadinessResult.Status"/> values are ever surfaced, never
/// <see cref="ProviderReadinessResult.Details"/> or any exception, keeping this safe to expose on
/// an unauthenticated health endpoint.
/// </remarks>
public sealed class ProviderReadinessHealthCheck(
    IChannelRepository channelRepository,
    IProviderReadinessService providerReadinessService,
    ILogger<ProviderReadinessHealthCheck> logger) : IHealthCheck
{
    /// <summary>The maximum time this check waits for every provider connectivity probe to complete before reporting degraded.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    // Mirrors ChannelReadinessService.RequiredProviderKinds: the MVP scope supports one LLM, one
    // voice, and one video provider each (AGENTS.md); research, image, and thumbnail providers are
    // not gating prerequisites for automation and are intentionally excluded here too.
    private static readonly ProviderKind[] CriticalProviderKinds =
        [ProviderKind.LanguageModel, ProviderKind.Voice, ProviderKind.Video];

    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    private readonly IProviderReadinessService _providerReadinessService =
        providerReadinessService ?? throw new ArgumentNullException(nameof(providerReadinessService));

    private readonly ILogger<ProviderReadinessHealthCheck> _logger =
        logger ?? throw new ArgumentNullException(nameof(logger));

    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        using var timeoutSource = new CancellationTokenSource(Timeout);
        using var linkedSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutSource.Token);

        try
        {
            var channel = await _channelRepository.FindAnyAsync(linkedSource.Token).ConfigureAwait(false);
            if (channel is null)
            {
                return HealthCheckResult.Healthy("No channel is configured yet.");
            }

            var callOptions = ProviderCallOptions.Create(Timeout);
            var results = await _providerReadinessService
                .CheckChannelReadinessAsync(channel.Id, channel.OwnerUserId, callOptions, linkedSource.Token)
                .ConfigureAwait(false);

            var problems = new List<string>();
            foreach (var kind in CriticalProviderKinds)
            {
                var result = results.FirstOrDefault(candidate => candidate.Kind == kind);
                if (result is null || result.Status == ProviderReadinessStatus.Ready)
                {
                    // Not configured/enabled at all is a fresh-install state, not a failure; ready
                    // providers need no callout either.
                    continue;
                }

                problems.Add($"{kind}: {result.Status}");
            }

            return problems.Count == 0
                ? HealthCheckResult.Healthy("All configured critical providers are ready.")
                : HealthCheckResult.Degraded($"Configured provider(s) not ready: {string.Join(", ", problems)}.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("The provider readiness probe did not complete within {Timeout}.", Timeout);
            return HealthCheckResult.Degraded("Provider readiness check did not complete within the allotted time.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "The provider readiness probe failed.");
            return HealthCheckResult.Degraded("Provider readiness could not be determined.");
        }
    }
}
