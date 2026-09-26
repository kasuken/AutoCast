using AutoCast.Application.Abstractions;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Persistence;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support;
using AutoCast.Web.Models;
using AutoCast.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AutoCast.Tests.Infrastructure;

/// <summary>
/// Real-Postgres integration tests proving that research documents and script versions (with
/// their reviews and findings) written through the domain aggregate are read back correctly by
/// <see cref="ProductionService"/> after a simulated restart (a fresh scope/DbContext) - exercising
/// the <see cref="EfWorkflowExecutionRepository"/> eager-loading fix these reads depend on
/// (TASK-CONTENT-02/04/05 write ResearchDocuments/Scripts; TASK-CONTENT-03/06 read them back).
/// </summary>
[Collection(PostgreSqlCollection.Name)]
public sealed class ProductionServiceContentIntegrationTests(PostgreSqlFixture fixture)
{
    private const string OtherUserId = "someone-else-entirely";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetResearchDocumentsAsync_reflects_a_ready_research_document_after_a_simulated_restart()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);
        var (productionId, ownerUserId) = await SeedProductionAsync(factory);

        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var repository = seedScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
            var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
            var research = production!.AddResearchDocument("A research summary.", DomainTestData.At(3));
            var source = production.AddResearchSource(
                research.Id, "https://example.test/a", "Title", "Publisher", null, null,
                ["A fact."], [], [], DomainTestData.At(3));
            production.AddResearchClaim(research.Id, "A claim.", [source.Id], DomainTestData.At(3));
            production.AddResearchCounterargument(research.Id, "A counterargument.", DomainTestData.At(3));
            production.MarkResearchReady(research.Id, DomainTestData.At(3));
            await repository.SaveChangesAsync(CancellationToken.None);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IProductionService>();
        var documents = await service.GetResearchDocumentsAsync(productionId, ownerUserId, CancellationToken.None);

        var document = Assert.Single(documents);
        Assert.Equal(ResearchDocumentStatus.Ready.ToString(), document.Status);
        var source2 = Assert.Single(document.Sources);
        var claim = Assert.Single(document.Claims);
        Assert.Contains(source2.Id, claim.SourceIds);
        Assert.Single(document.Counterarguments);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetResearchDocumentsAsync_rejects_a_user_who_does_not_own_the_channel()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);
        var (productionId, _) = await SeedProductionAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IProductionService>();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.GetResearchDocumentsAsync(productionId, OtherUserId, CancellationToken.None));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetScriptVersionsAsync_reflects_a_script_version_with_its_review_findings_after_a_simulated_restart()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);
        var (productionId, ownerUserId) = await SeedProductionAsync(factory);

        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var repository = seedScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
            var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
            var script = production!.AddScript(
                "Hook", "Intro",
                [new ScriptSectionDraft(1, "Section", "Narration text.", "Visuals")],
                "Conclusion", "CTA", DomainTestData.At(3));
            var section = script.Sections.Single();
            production.RecordScriptReview(
                script.Id,
                ReviewDisposition.NeedsRevision,
                "AzureOpenAI (automated review)",
                [new ReviewFindingDraft(
                    section.Id, ReviewFindingSeverity.High, ReviewFindingDisposition.Open,
                    "Unsupported claim.", "Cite a research source.")],
                DomainTestData.At(4));
            await repository.SaveChangesAsync(CancellationToken.None);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IProductionService>();
        var versions = await service.GetScriptVersionsAsync(productionId, ownerUserId, CancellationToken.None);

        var version = Assert.Single(versions);
        Assert.Equal(1, version.VersionNumber);
        Assert.Equal(ScriptStatus.Draft.ToString(), version.Status);
        var review = Assert.Single(version.Reviews);
        Assert.Equal(ReviewDisposition.NeedsRevision.ToString(), review.Disposition);
        var finding = Assert.Single(review.Findings);
        Assert.Equal(ReviewFindingSeverity.High.ToString(), finding.Severity);
        Assert.Equal(version.Sections.Single().Id, finding.ScriptSectionId);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CreateScriptRevisionAsync_adds_an_additive_version_without_removing_the_prior()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);
        var (productionId, ownerUserId) = await SeedProductionAsync(factory);

        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var repository = seedScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
            var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
            production!.AddScript(
                "Original hook", "Intro",
                [new ScriptSectionDraft(1, "Section", "Narration.", "Visuals")],
                "Conclusion", "CTA", DomainTestData.At(3));
            await repository.SaveChangesAsync(CancellationToken.None);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IProductionService>();
        var edit = new ScriptEditModel
        {
            Hook = "Edited hook",
            Intro = "Edited intro",
            Sections = [new ScriptSectionEditModel { Order = 1, Title = "Section", Narration = "Edited narration.", VisualDirection = "Visuals" }],
            Conclusion = "Edited conclusion",
            CallToAction = "Edited CTA"
        };

        var result = await service.CreateScriptRevisionAsync(productionId, ownerUserId, edit, CancellationToken.None);

        Assert.True(result.Success);
        Assert.Equal(2, result.NewVersionNumber);

        await using var readScope = factory.Services.CreateAsyncScope();
        var readService = readScope.ServiceProvider.GetRequiredService<IProductionService>();
        var versions = await readService.GetScriptVersionsAsync(productionId, ownerUserId, CancellationToken.None);

        Assert.Equal(2, versions.Count);
        Assert.Contains(versions, version => version.VersionNumber == 1 && version.Hook == "Original hook");
        Assert.Contains(versions, version => version.VersionNumber == 2 && version.Hook == "Edited hook");
    }

    private static async Task<(Guid ProductionId, string OwnerUserId)> SeedProductionAsync(AutoCastWebApplicationFactory factory)
    {
        Guid productionId;
        string ownerUserId;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var context = seedScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
            await context.Database.MigrateAsync();

            var user = new TestIdentityUserBuilder().Build();
            context.Users.Add(user);
            await context.SaveChangesAsync();

            var channel = DomainTestData.CreateChannel(user.Id);
            var idea = channel.AddIdea(
                "Test topic", "Test angle", "Test rationale", "Test audience", 600,
                ContentIdeaProvenance.Manual("test"), DomainTestData.At(0));
            var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(1));

            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            productionId = production.Id;
            ownerUserId = user.Id;
        }

        return (productionId, ownerUserId);
    }
}
