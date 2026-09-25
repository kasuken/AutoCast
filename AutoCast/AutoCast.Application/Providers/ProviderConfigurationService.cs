using AutoCast.Application.Abstractions;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;

namespace AutoCast.Application.Providers;

/// <summary>
/// Default <see cref="IProviderConfigurationService"/> implementation backed by
/// <see cref="IChannelRepository"/> and the <see cref="Channel"/> aggregate's provider
/// configuration mutators.
/// </summary>
public sealed class ProviderConfigurationService(IChannelRepository channelRepository) : IProviderConfigurationService
{
    private readonly IChannelRepository _channelRepository =
        channelRepository ?? throw new ArgumentNullException(nameof(channelRepository));

    /// <inheritdoc />
    public async Task<IReadOnlyList<ProviderConfigurationSnapshot>> GetForChannelAsync(
        Guid channelId,
        string actorUserId,
        CancellationToken cancellationToken)
    {
        var channel = await LoadAuthorizedChannelAsync(channelId, actorUserId, cancellationToken).ConfigureAwait(false);
        return channel.ProviderConfigurations.Select(ToSnapshot).ToArray();
    }

    /// <inheritdoc />
    public async Task<ProviderConfigurationSnapshot> AddAsync(
        Guid channelId,
        string actorUserId,
        ProviderKind kind,
        string providerName,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var channel = await LoadAuthorizedChannelAsync(channelId, actorUserId, cancellationToken).ConfigureAwait(false);
        var configuration = channel.AddProviderConfiguration(kind, providerName, nowUtc);
        await _channelRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToSnapshot(configuration);
    }

    /// <inheritdoc />
    public async Task<ProviderConfigurationSnapshot> SetNonSecretSettingAsync(
        Guid channelId,
        string actorUserId,
        Guid configurationId,
        string key,
        string value,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var channel = await LoadAuthorizedChannelAsync(channelId, actorUserId, cancellationToken).ConfigureAwait(false);
        channel.SetProviderNonSecretSetting(configurationId, key, value, nowUtc);
        await _channelRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToSnapshot(channel.GetProviderConfiguration(configurationId));
    }

    /// <inheritdoc />
    public async Task<ProviderConfigurationSnapshot> SetSecretReferenceAsync(
        Guid channelId,
        string actorUserId,
        Guid configurationId,
        string key,
        string keyVaultSecretName,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var channel = await LoadAuthorizedChannelAsync(channelId, actorUserId, cancellationToken).ConfigureAwait(false);
        channel.SetProviderSecretReference(configurationId, key, keyVaultSecretName, nowUtc);
        await _channelRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToSnapshot(channel.GetProviderConfiguration(configurationId));
    }

    /// <inheritdoc />
    public async Task<ProviderConfigurationSnapshot> SetEnabledAsync(
        Guid channelId,
        string actorUserId,
        Guid configurationId,
        bool isEnabled,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var channel = await LoadAuthorizedChannelAsync(channelId, actorUserId, cancellationToken).ConfigureAwait(false);
        channel.SetProviderEnabled(configurationId, isEnabled, nowUtc);
        await _channelRepository.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return ToSnapshot(channel.GetProviderConfiguration(configurationId));
    }

    /// <summary>
    /// Loads a channel and verifies that <paramref name="actorUserId"/> owns it, without leaking
    /// whether a channel owned by a different user exists.
    /// </summary>
    private async Task<Channel> LoadAuthorizedChannelAsync(
        Guid channelId,
        string actorUserId,
        CancellationToken cancellationToken)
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

        return channel;
    }

    private static ProviderConfigurationSnapshot ToSnapshot(ProviderConfiguration configuration) =>
        new()
        {
            Id = configuration.Id,
            Kind = configuration.Kind,
            ProviderName = configuration.ProviderName,
            IsEnabled = configuration.IsEnabled,
            NonSecretSettings = configuration.NonSecretSettings.ToDictionary(
                setting => setting.Key,
                setting => setting.Value),
            SecretReferenceKeyVaultNames = configuration.KeyVaultSecretReferences.ToDictionary(
                reference => reference.Key,
                reference => reference.SecretName),
            UpdatedAtUtc = configuration.UpdatedAtUtc
        };
}
