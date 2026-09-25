using AutoCast.Providers.Common;

namespace AutoCast.Application.Providers;

/// <summary>
/// Default <see cref="IProviderReadinessService"/> implementation. For each enabled provider
/// configuration it first attempts to resolve every configured Key Vault secret reference, then
/// (if all secrets resolved) delegates to a matching <see cref="IProviderConnectivityProbe"/> when
/// one is registered for that provider kind.
/// </summary>
/// <remarks>
/// When no connectivity probe is registered for a provider kind, the result is
/// <see cref="ProviderReadinessStatus.Unavailable"/> rather than <see cref="ProviderReadinessStatus.Ready"/>:
/// claiming readiness without having actually checked connectivity would be a false-ready fallback.
/// </remarks>
public sealed class ProviderReadinessService(
    IProviderConfigurationService providerConfigurationService,
    ISecretResolver secretResolver,
    IEnumerable<IProviderConnectivityProbe> connectivityProbes) : IProviderReadinessService
{
    private readonly IProviderConfigurationService _providerConfigurationService =
        providerConfigurationService ?? throw new ArgumentNullException(nameof(providerConfigurationService));

    private readonly ISecretResolver _secretResolver =
        secretResolver ?? throw new ArgumentNullException(nameof(secretResolver));

    private readonly IReadOnlyList<IProviderConnectivityProbe> _connectivityProbes =
        (connectivityProbes ?? throw new ArgumentNullException(nameof(connectivityProbes))).ToArray();

    /// <inheritdoc />
    public async Task<IReadOnlyList<ProviderReadinessResult>> CheckChannelReadinessAsync(
        Guid channelId,
        string actorUserId,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Authorization (ownership) is enforced by GetForChannelAsync; it is not duplicated here.
        var configurations = await _providerConfigurationService
            .GetForChannelAsync(channelId, actorUserId, cancellationToken)
            .ConfigureAwait(false);

        var results = new List<ProviderReadinessResult>();
        foreach (var configuration in configurations)
        {
            if (!configuration.IsEnabled)
            {
                continue;
            }

            results.Add(await CheckConfigurationAsync(configuration, options, cancellationToken).ConfigureAwait(false));
        }

        return results;
    }

    private async Task<ProviderReadinessResult> CheckConfigurationAsync(
        ProviderConfigurationSnapshot configuration,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
    {
        var checkedAtUtc = DateTimeOffset.UtcNow;

        foreach (var (key, secretName) in configuration.SecretReferenceKeyVaultNames)
        {
            var resolved = await _secretResolver.TryResolveSecretAsync(secretName, cancellationToken).ConfigureAwait(false);
            if (resolved is null)
            {
                return BuildResult(
                    configuration,
                    ProviderReadinessStatus.MissingConfiguration,
                    [$"The secret configured for '{key}' could not be resolved from Key Vault."],
                    checkedAtUtc);
            }
        }

        var probe = _connectivityProbes.FirstOrDefault(candidate => candidate.Kind == configuration.Kind);
        if (probe is null)
        {
            return BuildResult(
                configuration,
                ProviderReadinessStatus.Unavailable,
                ["No connectivity probe registered for this provider kind."],
                checkedAtUtc);
        }

        var outcome = await probe.CheckAsync(options, cancellationToken).ConfigureAwait(false);
        return outcome.Match(
            onSuccess: (_, _) => BuildResult(configuration, ProviderReadinessStatus.Ready, [], checkedAtUtc),
            onFailure: failure => BuildResult(
                configuration,
                MapFailureCategory(failure.Category),
                [failure.Message],
                checkedAtUtc));
    }

    private static ProviderReadinessStatus MapFailureCategory(ProviderFailureCategory category) => category switch
    {
        ProviderFailureCategory.Configuration => ProviderReadinessStatus.MissingConfiguration,
        ProviderFailureCategory.Permanent => ProviderReadinessStatus.AuthorizationFailed,
        ProviderFailureCategory.RateLimited => ProviderReadinessStatus.QuotaExceeded,
        ProviderFailureCategory.Transient => ProviderReadinessStatus.Unavailable,
        ProviderFailureCategory.Validation => ProviderReadinessStatus.Unavailable,
        _ => ProviderReadinessStatus.Unavailable
    };

    private static ProviderReadinessResult BuildResult(
        ProviderConfigurationSnapshot configuration,
        ProviderReadinessStatus status,
        IReadOnlyList<string> details,
        DateTimeOffset checkedAtUtc) =>
        new()
        {
            Kind = configuration.Kind,
            ProviderName = configuration.ProviderName,
            Status = status,
            Details = details,
            CheckedAtUtc = checkedAtUtc
        };
}
