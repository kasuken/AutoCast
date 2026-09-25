using AutoCast.Application.Providers;
using AutoCast.Domain.Enums;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Application;

/// <summary>
/// Tests for <see cref="ProviderConfigurationService"/> covering authorized round trips,
/// unauthorized access rejection, and the structural guarantee that a returned snapshot never
/// contains a resolved secret value (TASK-PROV-07).
/// </summary>
public sealed class ProviderConfigurationServiceTests
{
    private const string OwnerUserId = "owner-user";
    private const string OtherUserId = "other-user";

    [Fact]
    public async Task AddAsync_then_GetForChannelAsync_round_trips_the_configuration()
    {
        var (service, channel) = CreateService();

        var added = await service.AddAsync(
            channel.Id,
            OwnerUserId,
            ProviderKind.Voice,
            "elevenlabs",
            DomainTestData.At(1),
            CancellationToken.None);

        var snapshots = await service.GetForChannelAsync(channel.Id, OwnerUserId, CancellationToken.None);

        Assert.Equal(ProviderKind.Voice, added.Kind);
        Assert.Equal("elevenlabs", added.ProviderName);
        Assert.True(added.IsEnabled);
        Assert.Empty(added.NonSecretSettings);
        Assert.Empty(added.SecretReferenceKeyVaultNames);
        Assert.Contains(snapshots, snapshot => snapshot.Id == added.Id);
    }

    [Fact]
    public async Task SetNonSecretSettingAsync_returns_a_snapshot_containing_the_updated_setting()
    {
        var (service, channel) = CreateService();
        var added = await service.AddAsync(
            channel.Id, OwnerUserId, ProviderKind.Image, "stability-ai", DomainTestData.At(1), CancellationToken.None);

        var updated = await service.SetNonSecretSettingAsync(
            channel.Id, OwnerUserId, added.Id, "model", "stable-diffusion-xl", DomainTestData.At(2), CancellationToken.None);

        Assert.Equal("stable-diffusion-xl", updated.NonSecretSettings["model"]);
    }

    [Fact]
    public async Task SetSecretReferenceAsync_returns_a_snapshot_containing_only_the_key_vault_secret_name()
    {
        var (service, channel) = CreateService();
        var added = await service.AddAsync(
            channel.Id, OwnerUserId, ProviderKind.LanguageModel, "openai", DomainTestData.At(1), CancellationToken.None);

        var updated = await service.SetSecretReferenceAsync(
            channel.Id, OwnerUserId, added.Id, "apiKey", "openai-api-key", DomainTestData.At(2), CancellationToken.None);

        // Structural guarantee: ProviderConfigurationSnapshot only ever exposes a dictionary of
        // key -> Key Vault secret NAME (see SecretReferenceKeyVaultNames' type and how
        // ProviderConfigurationService.ToSnapshot builds it from KeyVaultSecretReference.SecretName).
        // There is no property anywhere on the snapshot that could hold a resolved secret value, so
        // asserting the stored value equals the configured secret name (not some other resolved
        // value) is sufficient to demonstrate no secret value ever flows through this type.
        Assert.Equal("openai-api-key", updated.SecretReferenceKeyVaultNames["apiKey"]);
    }

    [Fact]
    public async Task SetEnabledAsync_disables_and_reenables_a_configuration()
    {
        var (service, channel) = CreateService();
        var added = await service.AddAsync(
            channel.Id, OwnerUserId, ProviderKind.Video, "runpod", DomainTestData.At(1), CancellationToken.None);

        var disabled = await service.SetEnabledAsync(
            channel.Id, OwnerUserId, added.Id, isEnabled: false, DomainTestData.At(2), CancellationToken.None);
        var reenabled = await service.SetEnabledAsync(
            channel.Id, OwnerUserId, added.Id, isEnabled: true, DomainTestData.At(3), CancellationToken.None);

        Assert.False(disabled.IsEnabled);
        Assert.True(reenabled.IsEnabled);
    }

    [Fact]
    public async Task GetForChannelAsync_throws_unauthorized_when_the_actor_does_not_own_the_channel()
    {
        var (service, channel) = CreateService();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.GetForChannelAsync(channel.Id, OtherUserId, CancellationToken.None));
    }

    [Fact]
    public async Task AddAsync_throws_invalid_operation_when_the_channel_does_not_exist()
    {
        var repository = new InMemoryChannelRepository();
        var service = new ProviderConfigurationService(repository);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.AddAsync(
                Guid.NewGuid(), OwnerUserId, ProviderKind.Research, "perplexity", DomainTestData.At(1), CancellationToken.None));
    }

    private static (ProviderConfigurationService Service, AutoCast.Domain.Channels.Channel Channel) CreateService()
    {
        var repository = new InMemoryChannelRepository();
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        repository.Seed(channel);
        return (new ProviderConfigurationService(repository), channel);
    }
}
