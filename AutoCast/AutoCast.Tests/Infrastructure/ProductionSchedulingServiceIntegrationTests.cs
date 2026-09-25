using AutoCast.Application.Planning;
using AutoCast.Domain.Channels;
using AutoCast.Infrastructure.Persistence;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AutoCast.Tests.Infrastructure;

/// <summary>
/// Real-Postgres integration tests proving <see cref="ProductionSchedulingService"/> creates
/// exactly one Production per idea even under a genuine concurrent race between two separate
/// requests, each with its own <c>DbContext</c> loading the same channel (TASK-PLAN-05,
/// TASK-PLAN-06).
/// </summary>
[Collection(PostgreSqlCollection.Name)]
public sealed class ProductionSchedulingServiceIntegrationTests(PostgreSqlFixture fixture)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task AcceptIdeaAsync_creates_exactly_one_production_under_concurrent_requests()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        string ownerUserId;
        Guid channelId;
        Guid ideaId;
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
                ContentIdeaProvenance.Manual("editor"),
                DomainTestData.At(1));
            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            ownerUserId = user.Id;
            channelId = channel.Id;
            ideaId = idea.Id;
        }

        // Two independent requests, each with its own DI scope/DbContext (as separate HTTP
        // requests would have), racing to accept the same idea.
        await using var scopeA = factory.Services.CreateAsyncScope();
        await using var scopeB = factory.Services.CreateAsyncScope();
        var serviceA = scopeA.ServiceProvider.GetRequiredService<IProductionSchedulingService>();
        var serviceB = scopeB.ServiceProvider.GetRequiredService<IProductionSchedulingService>();

        var taskA = serviceA.AcceptIdeaAsync(channelId, ownerUserId, ideaId, DomainTestData.At(2), CancellationToken.None);
        var taskB = serviceB.AcceptIdeaAsync(channelId, ownerUserId, ideaId, DomainTestData.At(2), CancellationToken.None);
        var results = await Task.WhenAll(taskA, taskB);

        Assert.Equal(results[0].Id, results[1].Id);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyContext = verifyScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
        var productionCount = verifyContext.Productions.Count(production => production.ChannelId == channelId);
        Assert.Equal(1, productionCount);
    }
}
