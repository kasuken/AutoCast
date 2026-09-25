using AutoCast.Domain.Enums;

namespace AutoCast.Application.Providers;

/// <summary>
/// Manages the provider configurations (selection, non-secret settings, and Key Vault secret
/// references) belonging to a channel, enforcing that only the owning user can read or change
/// them.
/// </summary>
public interface IProviderConfigurationService
{
    /// <summary>
    /// Retrieves all provider configurations for a channel.
    /// </summary>
    /// <param name="channelId">The channel whose provider configurations to retrieve.</param>
    /// <param name="actorUserId">The identifier of the user performing the read.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A snapshot of every provider configuration currently defined for the channel.</returns>
    Task<IReadOnlyList<ProviderConfigurationSnapshot>> GetForChannelAsync(
        Guid channelId,
        string actorUserId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Adds a new provider configuration to a channel.
    /// </summary>
    /// <param name="channelId">The channel to add the configuration to.</param>
    /// <param name="actorUserId">The identifier of the user performing the change.</param>
    /// <param name="kind">The kind of provider being configured.</param>
    /// <param name="providerName">The selected provider's name.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A snapshot of the newly added provider configuration.</returns>
    Task<ProviderConfigurationSnapshot> AddAsync(
        Guid channelId,
        string actorUserId,
        ProviderKind kind,
        string providerName,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Sets a non-secret setting on an existing provider configuration.
    /// </summary>
    /// <param name="channelId">The channel that owns the provider configuration.</param>
    /// <param name="actorUserId">The identifier of the user performing the change.</param>
    /// <param name="configurationId">The provider configuration to update.</param>
    /// <param name="key">The setting key; must not resemble a secret-bearing key name.</param>
    /// <param name="value">The setting value.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A snapshot of the updated provider configuration.</returns>
    Task<ProviderConfigurationSnapshot> SetNonSecretSettingAsync(
        Guid channelId,
        string actorUserId,
        Guid configurationId,
        string key,
        string value,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Sets a Key Vault secret reference on an existing provider configuration.
    /// </summary>
    /// <param name="channelId">The channel that owns the provider configuration.</param>
    /// <param name="actorUserId">The identifier of the user performing the change.</param>
    /// <param name="configurationId">The provider configuration to update.</param>
    /// <param name="key">The setting key that this secret reference is bound to.</param>
    /// <param name="keyVaultSecretName">The name of the secret in Key Vault; never the secret value itself.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A snapshot of the updated provider configuration.</returns>
    Task<ProviderConfigurationSnapshot> SetSecretReferenceAsync(
        Guid channelId,
        string actorUserId,
        Guid configurationId,
        string key,
        string keyVaultSecretName,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);

    /// <summary>
    /// Enables or disables an existing provider configuration.
    /// </summary>
    /// <param name="channelId">The channel that owns the provider configuration.</param>
    /// <param name="actorUserId">The identifier of the user performing the change.</param>
    /// <param name="configurationId">The provider configuration to update.</param>
    /// <param name="isEnabled">Whether the configuration should be enabled.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    /// <returns>A snapshot of the updated provider configuration.</returns>
    Task<ProviderConfigurationSnapshot> SetEnabledAsync(
        Guid channelId,
        string actorUserId,
        Guid configurationId,
        bool isEnabled,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken);
}
