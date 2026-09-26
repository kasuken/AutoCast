using AutoCast.Application.Planning;
using AutoCast.Domain.Enums;
using AutoCast.Infrastructure.Persistence;
using AutoCast.Providers.Llm;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support;
using AutoCast.Tests.Support.Fakes;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AutoCast.Tests.Infrastructure;

/// <summary>
/// Real-Postgres integration tests exercising the full editorial-planning flow together -
/// generate, review, and accept - through the real DI-wired application services (TASK-PLAN-06),
/// with a <see cref="FakeLlmProvider"/> substituted for the default
/// <see cref="UnconfiguredLlmProvider"/> so generation succeeds deterministically without a live
/// LLM call.
/// </summary>
[Collection(PostgreSqlCollection.Name)]
public sealed class PlanningWorkflowIntegrationTests(PostgreSqlFixture fixture)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Generate_edit_and_accept_persists_exactly_one_idea_and_one_production()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var baseFactory = new AutoCastWebApplicationFactory(database.ConnectionString);
        using var factory = baseFactory.WithWebHostBuilder(
            builder => builder.ConfigureTestServices(
                services => services.AddSingleton<ILLMProvider, FakeLlmProvider>()));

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

        Guid ideaId;
        await using (var generateScope = factory.Services.CreateAsyncScope())
        {
            var topicGenerationService = generateScope.ServiceProvider.GetRequiredService<ITopicGenerationService>();
            var outcome = await topicGenerationService.GenerateTopicAsync(
                channelId, ownerUserId, DomainTestData.At(1), CancellationToken.None);

            Assert.True(outcome.Success);
            ideaId = outcome.Idea!.Id;
        }

        await using (var editScope = factory.Services.CreateAsyncScope())
        {
            var contentIdeaService = editScope.ServiceProvider.GetRequiredService<IContentIdeaService>();
            var edited = await contentIdeaService.EditIdeaAsync(
                channelId, ownerUserId, ideaId, "Edited topic", "Edited angle", "Edited rationale", "Edited audience", 420,
                DomainTestData.At(2), CancellationToken.None);

            Assert.Equal("Edited topic", edited.Topic);
        }

        ProductionSnapshot firstAcceptance;
        await using (var acceptScope = factory.Services.CreateAsyncScope())
        {
            var productionSchedulingService = acceptScope.ServiceProvider.GetRequiredService<IProductionSchedulingService>();
            firstAcceptance = await productionSchedulingService.AcceptIdeaAsync(
                channelId, ownerUserId, ideaId, DomainTestData.At(3), CancellationToken.None);
        }

        // A repeated accept request (double click, redelivered message) must not create a second
        // Production for the same idea.
        await using (var repeatScope = factory.Services.CreateAsyncScope())
        {
            var productionSchedulingService = repeatScope.ServiceProvider.GetRequiredService<IProductionSchedulingService>();
            var secondAcceptance = await productionSchedulingService.AcceptIdeaAsync(
                channelId, ownerUserId, ideaId, DomainTestData.At(4), CancellationToken.None);

            Assert.Equal(firstAcceptance.Id, secondAcceptance.Id);
        }

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyContext = verifyScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
        Assert.Equal(1, verifyContext.Set<AutoCast.Domain.Channels.ContentIdea>().Count(idea => idea.ChannelId == channelId));
        Assert.Equal(1, verifyContext.Productions.Count(production => production.ChannelId == channelId));
        var persistedIdea = await verifyContext.Set<AutoCast.Domain.Channels.ContentIdea>().SingleAsync(idea => idea.Id == ideaId);
        Assert.Equal(ContentIdeaStatus.InProduction, persistedIdea.Status);
        Assert.Equal("Edited topic", persistedIdea.Topic);
    }
}
