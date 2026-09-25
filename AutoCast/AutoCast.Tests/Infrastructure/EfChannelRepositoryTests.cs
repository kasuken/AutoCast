using AutoCast.Application.Abstractions;
using AutoCast.Domain.Enums;
using AutoCast.Infrastructure.Persistence;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AutoCast.Tests.Infrastructure;

/// <summary>
/// Real-Postgres integration tests proving <see cref="AutoCast.Infrastructure.Persistence.EfChannelRepository"/>
/// round-trips a channel's provider configurations, including non-secret settings and Key Vault
/// secret references, exactly as configured (TASK-PROV-07).
/// </summary>
[Collection(PostgreSqlCollection.Name)]
public sealed class EfChannelRepositoryTests(PostgreSqlFixture fixture)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task FindAsync_round_trips_provider_configurations_with_settings_and_secret_references()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        Guid channelId;
        Guid configurationId;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var context = seedScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
            await context.Database.MigrateAsync();

            var user = new TestIdentityUserBuilder().Build();
            context.Users.Add(user);
            await context.SaveChangesAsync();

            var channel = DomainTestData.CreateChannel(user.Id);
            var configuration = channel.AddProviderConfiguration(ProviderKind.Voice, "elevenlabs", DomainTestData.At(1));
            channel.SetProviderNonSecretSetting(configuration.Id, "voiceId", "en-US-Standard", DomainTestData.At(2));
            channel.SetProviderSecretReference(configuration.Id, "apiKey", "elevenlabsApiKey", DomainTestData.At(3));
            channel.AddProviderConfiguration(ProviderKind.Image, "stability-ai", DomainTestData.At(4));

            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            channelId = channel.Id;
            configurationId = configuration.Id;
        }

        await using var readScope = factory.Services.CreateAsyncScope();
        var repository = readScope.ServiceProvider.GetRequiredService<IChannelRepository>();

        var persistedChannel = await repository.FindAsync(channelId, CancellationToken.None);

        Assert.NotNull(persistedChannel);
        Assert.Equal(2, persistedChannel.ProviderConfigurations.Count);
        var persistedConfiguration = persistedChannel.GetProviderConfiguration(configurationId);
        Assert.Equal(ProviderKind.Voice, persistedConfiguration.Kind);
        Assert.Equal("elevenlabs", persistedConfiguration.ProviderName);
        Assert.True(persistedConfiguration.IsEnabled);
        var setting = Assert.Single(persistedConfiguration.NonSecretSettings);
        Assert.Equal("voiceId", setting.Key);
        Assert.Equal("en-US-Standard", setting.Value);
        var secretReference = Assert.Single(persistedConfiguration.KeyVaultSecretReferences);
        Assert.Equal("apiKey", secretReference.Key);
        Assert.Equal("elevenlabsApiKey", secretReference.SecretName);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SaveChangesAsync_persists_mutations_made_through_the_loaded_aggregate()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        Guid channelId;
        Guid configurationId;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var context = seedScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
            await context.Database.MigrateAsync();

            var user = new TestIdentityUserBuilder().Build();
            context.Users.Add(user);
            await context.SaveChangesAsync();

            var channel = DomainTestData.CreateChannel(user.Id);
            var configuration = channel.AddProviderConfiguration(ProviderKind.LanguageModel, "openai", DomainTestData.At(1));

            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            channelId = channel.Id;
            configurationId = configuration.Id;
        }

        await using (var updateScope = factory.Services.CreateAsyncScope())
        {
            var repository = updateScope.ServiceProvider.GetRequiredService<IChannelRepository>();
            var channel = await repository.FindAsync(channelId, CancellationToken.None);
            Assert.NotNull(channel);
            channel.SetProviderEnabled(configurationId, isEnabled: false, DomainTestData.At(2));
            await repository.SaveChangesAsync(CancellationToken.None);
        }

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyRepository = verifyScope.ServiceProvider.GetRequiredService<IChannelRepository>();
        var persistedChannel = await verifyRepository.FindAsync(channelId, CancellationToken.None);

        Assert.NotNull(persistedChannel);
        Assert.False(persistedChannel.GetProviderConfiguration(configurationId).IsEnabled);
    }
}
