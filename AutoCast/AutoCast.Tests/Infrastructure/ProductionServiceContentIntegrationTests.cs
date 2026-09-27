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

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CreateScriptRevisionAsync_invalidates_a_prior_approval_on_the_superseded_version()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);
        var (productionId, ownerUserId) = await SeedProductionAsync(factory);

        Guid approvalId;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var repository = seedScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
            var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
            production!.AddScript(
                "Original hook", "Intro",
                [new ScriptSectionDraft(1, "Section", "Narration.", "Visuals")],
                "Conclusion", "CTA", DomainTestData.At(3));

            // Simulate an operator having already approved the Script gate for version 1.
            var approval = production.RequestApproval(ApprovalGate.Script, artifactVersion: 1, ownerUserId, DomainTestData.At(4));
            production.DecideApproval(approval.Id, ApprovalDecision.Approved, ownerUserId, null, DomainTestData.At(5));
            approvalId = approval.Id;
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

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyRepository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var reloaded = await verifyRepository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(reloaded);
        var reloadedApproval = reloaded.Approvals.Single(a => a.Id == approvalId);
        Assert.Equal(ApprovalDecision.Invalidated, reloadedApproval.Decision);
        Assert.DoesNotContain(reloaded.Approvals, a => a.ArtifactVersion == 2);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CreateScriptRevisionAsync_racing_a_queued_approval_resume_never_lets_both_succeed()
    {
        // TASK-APPROVAL-03's concurrency edge: an operator edits the script (invalidating the
        // version-1 approval that is the reason a workflow step is paused waiting for it) at the
        // same instant a reviewer approves that same pending approval, expecting it to resume that
        // step. Both requests load the production from the same starting state; only one write can
        // commit. Whichever loses relies on Production.EnsureApprovalIsCurrent (already exercised by
        // DecideApproval's resume path) and/or the repository's optimistic concurrency check to fail
        // safely rather than silently letting a stale resume and the invalidation both "succeed".
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);
        var (productionId, ownerUserId) = await SeedProductionAsync(factory);

        Guid executionId;
        Guid stepId;
        Guid approvalId;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var repository = seedScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
            var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
            production!.AddScript(
                "Original hook", "Intro",
                [new ScriptSectionDraft(1, "Section", "Narration.", "Visuals")],
                "Conclusion", "CTA", DomainTestData.At(3));
            var execution = production.StartWorkflow(DomainTestData.At(4));
            var step = production.StartWorkflowStep(execution.Id, "review-script", DomainTestData.At(5), null);
            var approval = production.RequestApproval(ApprovalGate.Script, artifactVersion: 1, ownerUserId, DomainTestData.At(6));
            production.WaitWorkflowStepForApproval(execution.Id, step.Id, approval.Id, DomainTestData.At(7));
            await repository.SaveChangesAsync(CancellationToken.None);

            executionId = execution.Id;
            stepId = step.Id;
            approvalId = approval.Id;
        }

        // Both scopes load the aggregate before either mutates/commits it, guaranteeing a true
        // concurrent race (matching ApprovalGateServiceTests's cancellation-race pattern).
        await using var editScope = factory.Services.CreateAsyncScope();
        await using var decisionScope = factory.Services.CreateAsyncScope();
        var editRepository = editScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var decisionRepository = decisionScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        await editRepository.FindByProductionIdAsync(productionId, CancellationToken.None);
        await decisionRepository.FindByWorkflowExecutionIdAsync(executionId, CancellationToken.None);

        var editService = editScope.ServiceProvider.GetRequiredService<IProductionService>();
        var editResult = await editService.CreateScriptRevisionAsync(
            productionId, ownerUserId, new ScriptEditModel
            {
                Hook = "Edited hook",
                Intro = "Edited intro",
                Sections = [new ScriptSectionEditModel { Order = 1, Title = "Section", Narration = "Edited narration.", VisualDirection = "Visuals" }],
                Conclusion = "Edited conclusion",
                CallToAction = "Edited CTA"
            },
            CancellationToken.None);

        var decisionService = decisionScope.ServiceProvider.GetRequiredService<IProductionService>();
        var decisionResult = await decisionService.DecideWorkflowApprovalAsync(
            executionId, stepId, approved: true, ownerUserId, reason: null, CancellationToken.None);

        // The edit committed first (it opened its scope's DbContext work first, above); the
        // decision's stale-loaded aggregate must not also be allowed to commit a resume.
        Assert.True(editResult.Success);
        Assert.False(decisionResult.Success);

        await using var finalScope = factory.Services.CreateAsyncScope();
        var finalRepository = finalScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var final = await finalRepository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(final);
        var invalidatedApproval = final.Approvals.Single(a => a.Id == approvalId);
        Assert.Equal(ApprovalDecision.Invalidated, invalidatedApproval.Decision);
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
