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

    [Fact]
    [Trait("Category", "Integration")]
    public async Task FindByOwnerAsync_returns_the_owners_channel()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        string ownerUserId;
        Guid channelId;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var context = seedScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
            await context.Database.MigrateAsync();

            var user = new TestIdentityUserBuilder().Build();
            context.Users.Add(user);
            await context.SaveChangesAsync();

            var channel = DomainTestData.CreateChannel(user.Id);
            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            ownerUserId = user.Id;
            channelId = channel.Id;
        }

        await using var readScope = factory.Services.CreateAsyncScope();
        var repository = readScope.ServiceProvider.GetRequiredService<IChannelRepository>();

        var found = await repository.FindByOwnerAsync(ownerUserId, CancellationToken.None);

        Assert.NotNull(found);
        Assert.Equal(channelId, found.Id);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task AddAsync_then_SaveChangesAsync_persists_a_new_channel()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        string ownerUserId;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var context = seedScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
            await context.Database.MigrateAsync();

            var user = new TestIdentityUserBuilder().Build();
            context.Users.Add(user);
            await context.SaveChangesAsync();
            ownerUserId = user.Id;
        }

        await using var writeScope = factory.Services.CreateAsyncScope();
        var repository = writeScope.ServiceProvider.GetRequiredService<IChannelRepository>();
        var channel = DomainTestData.CreateChannel(ownerUserId);

        await repository.AddAsync(channel, CancellationToken.None);
        await repository.SaveChangesAsync(CancellationToken.None);

        var persisted = await repository.FindAsync(channel.Id, CancellationToken.None);
        Assert.NotNull(persisted);
        Assert.Equal(ownerUserId, persisted.OwnerUserId);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task SaveChangesAsync_throws_duplicate_channel_owner_when_the_database_unique_constraint_is_violated()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        string ownerUserId;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var context = seedScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
            await context.Database.MigrateAsync();

            var user = new TestIdentityUserBuilder().Build();
            context.Users.Add(user);
            await context.SaveChangesAsync();
            ownerUserId = user.Id;

            var firstChannel = DomainTestData.CreateChannel(ownerUserId);
            context.Channels.Add(firstChannel);
            await context.SaveChangesAsync();
        }

        await using var writeScope = factory.Services.CreateAsyncScope();
        var repository = writeScope.ServiceProvider.GetRequiredService<IChannelRepository>();
        var secondChannel = DomainTestData.CreateChannel(ownerUserId);
        await repository.AddAsync(secondChannel, CancellationToken.None);

        await Assert.ThrowsAsync<DuplicateChannelOwnerException>(
            () => repository.SaveChangesAsync(CancellationToken.None));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task FindAsync_round_trips_ideas_calendar_slots_and_productions()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        Guid channelId;
        Guid ideaId;
        Guid slotId;
        Guid productionId;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var context = seedScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
            await context.Database.MigrateAsync();

            var user = new TestIdentityUserBuilder().Build();
            context.Users.Add(user);
            await context.SaveChangesAsync();

            var channel = DomainTestData.CreateChannel(user.Id);
            var idea = channel.AddIdea(
                "Rainbows",
                "Explain refraction",
                "A familiar optical effect",
                "General audience",
                600,
                AutoCast.Domain.Channels.ContentIdeaProvenance.Manual("editor"),
                DomainTestData.At(1));
            var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));
            var slot = channel.AddCalendarSlot(DomainTestData.At(60), DomainTestData.At(3));

            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            channelId = channel.Id;
            ideaId = idea.Id;
            slotId = slot.Id;
            productionId = production.Id;
        }

        await using var readScope = factory.Services.CreateAsyncScope();
        var repository = readScope.ServiceProvider.GetRequiredService<IChannelRepository>();

        var persistedChannel = await repository.FindAsync(channelId, CancellationToken.None);

        Assert.NotNull(persistedChannel);
        Assert.Contains(persistedChannel.Ideas, idea => idea.Id == ideaId);
        Assert.Contains(persistedChannel.Calendar.Slots, slot => slot.Id == slotId);
        Assert.Contains(persistedChannel.Productions, production => production.Id == productionId);

        // Re-loading and re-accepting the same idea must not create a second Production - the
        // in-memory duplicate check in Channel.AcceptIdeaAndCreateProduction only works when the
        // ProductionEntries collection has actually been loaded from the database.
        var secondAcceptance = persistedChannel.AcceptIdeaAndCreateProduction(ideaId, DomainTestData.At(4));
        Assert.Equal(productionId, secondAcceptance.Id);
        Assert.Single(persistedChannel.Productions);
    }
}
