using AutoCast.Application.Abstractions;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Infrastructure.Persistence;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support;
using AutoCast.Tests.Support.Fakes;
using AutoCast.Web.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace AutoCast.Tests.Infrastructure;

/// <summary>
/// Real-Postgres integration tests proving that <see cref="ProductionService"/>'s workflow
/// step-history projection reflects durable, persisted state - not live/in-memory state - and
/// that its retry/approval-decision action wrappers surface clean, user-facing
/// <see cref="AutoCast.Web.Models.WorkflowStepActionResult"/>s instead of throwing for the
/// expected rejection paths (EPIC-WF TASK-WF-09, exercising the UI-facing wiring for
/// TASK-WF-07/TASK-WF-08).
/// </summary>
[Collection(PostgreSqlCollection.Name)]
public sealed class ProductionServiceWorkflowIntegrationTests(PostgreSqlFixture fixture)
{
    private const string OtherUserId = "someone-else-entirely";

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetWorkflowStepHistoryAsync_returns_an_empty_list_when_the_production_has_no_workflow()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, ownerUserId) = await SeedProductionWithNoWorkflowAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IProductionService>();
        var history = await service.GetWorkflowStepHistoryAsync(productionId, ownerUserId, CancellationToken.None);

        Assert.Empty(history);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetWorkflowStepHistoryAsync_reflects_a_running_step_after_a_simulated_restart()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, _, stepId, ownerUserId) = await SeedRunningStepAsync(factory);

        // A fresh scope means a fresh DbContext: this simulates an app restart or page refresh
        // reading only what was persisted by the seeding scope above, never any in-memory state.
        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IProductionService>();
        var history = await service.GetWorkflowStepHistoryAsync(productionId, ownerUserId, CancellationToken.None);

        var step = Assert.Single(history);
        Assert.Equal(stepId, step.StepId);
        Assert.Equal("Running", step.Status);
        Assert.Equal(1, step.AttemptNumber);
        Assert.NotNull(step.StartedAtUtc);
        Assert.Null(step.CompletedAtUtc);
        Assert.False(step.Retryable);
        Assert.Null(step.OutputAssetReference);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetWorkflowStepHistoryAsync_reflects_a_failed_retryable_step_with_its_reason()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, ownerUserId) = await SeedRunningStepAsync(factory);
        await using (var failScope = factory.Services.CreateAsyncScope())
        {
            var repository = failScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
            var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
            production!.FailWorkflowStep(executionId, stepId, "The provider timed out.", retryable: true, DomainTestData.At(5));
            await repository.SaveChangesAsync(CancellationToken.None);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IProductionService>();
        var history = await service.GetWorkflowStepHistoryAsync(productionId, ownerUserId, CancellationToken.None);

        var step = Assert.Single(history);
        Assert.Equal("Failed", step.Status);
        Assert.True(step.Retryable);
        Assert.Equal("The provider timed out.", step.ErrorMessage);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetWorkflowStepHistoryAsync_reflects_a_step_waiting_for_approval()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, ownerUserId) = await SeedRunningStepAsync(factory);
        await RequestApprovalAsync(factory, executionId, stepId, ownerUserId);

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IProductionService>();
        var history = await service.GetWorkflowStepHistoryAsync(productionId, ownerUserId, CancellationToken.None);

        var step = Assert.Single(history);
        Assert.Equal(stepId, step.StepId);
        Assert.Equal("WaitingForApproval", step.Status);
        Assert.False(step.Retryable);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetWorkflowStepHistoryAsync_includes_the_output_asset_reference_for_a_completed_step()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, ownerUserId) = await SeedRunningStepAsync(factory);
        await using (var completeScope = factory.Services.CreateAsyncScope())
        {
            var repository = completeScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
            var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
            var asset = production!.AddAsset(
                ProductionAssetKind.Thumbnail,
                "https://assets.autocast.test/productions/thumbnail.png",
                "image/png",
                1024,
                new string('a', 64),
                stepId,
                versionNumber: 1,
                replacesAssetId: null,
                sceneId: null,
                DomainTestData.At(5));
            production.CompleteWorkflowStep(executionId, stepId, asset.Id, DomainTestData.At(6));
            await repository.SaveChangesAsync(CancellationToken.None);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IProductionService>();
        var history = await service.GetWorkflowStepHistoryAsync(productionId, ownerUserId, CancellationToken.None);

        var step = Assert.Single(history);
        Assert.Equal("Succeeded", step.Status);
        Assert.NotNull(step.CompletedAtUtc);
        Assert.Equal("https://assets.autocast.test/productions/thumbnail.png", step.OutputAssetReference);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task GetWorkflowStepHistoryAsync_rejects_a_user_who_does_not_own_the_channel()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, _, _, _) = await SeedRunningStepAsync(factory);

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IProductionService>();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.GetWorkflowStepHistoryAsync(productionId, OtherUserId, CancellationToken.None));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RetryWorkflowStepAsync_reports_success_for_a_failed_retryable_step()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, ownerUserId) = await SeedRunningStepAsync(factory);
        await using (var failScope = factory.Services.CreateAsyncScope())
        {
            var repository = failScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
            var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
            production!.FailWorkflowStep(executionId, stepId, "Transient failure.", retryable: true, DomainTestData.At(5));
            await repository.SaveChangesAsync(CancellationToken.None);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IProductionService>();
        var result = await service.RetryWorkflowStepAsync(productionId, executionId, stepId, ownerUserId, CancellationToken.None);

        Assert.True(result.Success);
        Assert.NotEmpty(result.Message);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RetryWorkflowStepAsync_reports_a_clean_failure_without_throwing_for_a_non_retryable_step()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, ownerUserId) = await SeedRunningStepAsync(factory);
        await using (var failScope = factory.Services.CreateAsyncScope())
        {
            var repository = failScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
            var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
            production!.FailWorkflowStep(executionId, stepId, "Permanent failure.", retryable: false, DomainTestData.At(5));
            await repository.SaveChangesAsync(CancellationToken.None);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IProductionService>();
        var result = await service.RetryWorkflowStepAsync(productionId, executionId, stepId, ownerUserId, CancellationToken.None);

        Assert.False(result.Success);
        Assert.NotEmpty(result.Message);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RetryWorkflowStepAsync_reports_a_clean_failure_without_throwing_for_an_unauthorized_actor()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, _) = await SeedRunningStepAsync(factory);
        await using (var failScope = factory.Services.CreateAsyncScope())
        {
            var repository = failScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
            var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
            production!.FailWorkflowStep(executionId, stepId, "Transient failure.", retryable: true, DomainTestData.At(5));
            await repository.SaveChangesAsync(CancellationToken.None);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IProductionService>();
        var result = await service.RetryWorkflowStepAsync(productionId, executionId, stepId, OtherUserId, CancellationToken.None);

        Assert.False(result.Success);
        Assert.NotEmpty(result.Message);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task DecideWorkflowApprovalAsync_reports_success_for_an_approval_decision()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (_, executionId, stepId, ownerUserId) = await SeedRunningStepAsync(factory);
        await RequestApprovalAsync(factory, executionId, stepId, ownerUserId);

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IProductionService>();
        var result = await service.DecideWorkflowApprovalAsync(
            executionId, stepId, approved: true, ownerUserId, reason: null, CancellationToken.None);

        Assert.True(result.Success);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task DecideWorkflowApprovalAsync_reports_success_for_a_rejection_decision()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (_, executionId, stepId, ownerUserId) = await SeedRunningStepAsync(factory);
        await RequestApprovalAsync(factory, executionId, stepId, ownerUserId);

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IProductionService>();
        var result = await service.DecideWorkflowApprovalAsync(
            executionId, stepId, approved: false, ownerUserId, reason: "Not aligned with brand.", CancellationToken.None);

        Assert.True(result.Success);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task DecideWorkflowApprovalAsync_reports_success_for_a_regeneration_request()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (productionId, executionId, stepId, ownerUserId) = await SeedRunningStepAsync(factory);
        await RequestApprovalAsync(factory, executionId, stepId, ownerUserId);

        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IProductionService>();
        var result = await service.DecideWorkflowApprovalAsync(
            executionId, stepId, approved: false, ownerUserId, reason: "Pacing drags in section two.",
            CancellationToken.None, isRegenerationRequest: true);

        Assert.True(result.Success);

        // The recorded reason is distinguishable from a plain rejection (TASK-APPROVAL-02): the
        // prior (terminal) decision remains queryable/auditable, tagged as a regeneration request.
        await using var verifyScope = factory.Services.CreateAsyncScope();
        var repository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(production);
        var approval = Assert.Single(production.Approvals);
        Assert.Equal(ApprovalDecision.Rejected, approval.Decision);
        Assert.True(RegenerationRequest.IsRegenerationReason(approval.Reason));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task DecideWorkflowApprovalAsync_reports_a_clean_failure_for_an_unauthorized_actor_indistinguishable_from_not_found()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (_, executionId, stepId, ownerUserId) = await SeedRunningStepAsync(factory);
        await RequestApprovalAsync(factory, executionId, stepId, ownerUserId);

        await using var unauthorizedScope = factory.Services.CreateAsyncScope();
        var unauthorizedService = unauthorizedScope.ServiceProvider.GetRequiredService<IProductionService>();
        var unauthorized = await unauthorizedService.DecideWorkflowApprovalAsync(
            executionId, stepId, approved: true, OtherUserId, reason: null, CancellationToken.None);

        await using var notFoundScope = factory.Services.CreateAsyncScope();
        var notFoundService = notFoundScope.ServiceProvider.GetRequiredService<IProductionService>();
        var notFound = await notFoundService.DecideWorkflowApprovalAsync(
            Guid.NewGuid(), Guid.NewGuid(), approved: true, ownerUserId, reason: null, CancellationToken.None);

        Assert.False(unauthorized.Success);
        Assert.False(notFound.Success);
        Assert.Equal(notFound.Message, unauthorized.Message);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task DecideWorkflowApprovalAsync_reports_a_clean_no_op_for_a_duplicate_decision()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        var (_, executionId, stepId, ownerUserId) = await SeedRunningStepAsync(factory);
        await RequestApprovalAsync(factory, executionId, stepId, ownerUserId);

        await using (var firstScope = factory.Services.CreateAsyncScope())
        {
            var service = firstScope.ServiceProvider.GetRequiredService<IProductionService>();
            var first = await service.DecideWorkflowApprovalAsync(
                executionId, stepId, approved: true, ownerUserId, reason: null, CancellationToken.None);
            Assert.True(first.Success);
        }

        await using var secondScope = factory.Services.CreateAsyncScope();
        var secondService = secondScope.ServiceProvider.GetRequiredService<IProductionService>();
        var second = await secondService.DecideWorkflowApprovalAsync(
            executionId, stepId, approved: true, ownerUserId, reason: null, CancellationToken.None);

        Assert.False(second.Success);
        Assert.NotEmpty(second.Message);
    }

    private static async Task RequestApprovalAsync(
        AutoCastWebApplicationFactory factory, Guid executionId, Guid stepId, string ownerUserId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var service = new ApprovalGateService(
            scope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>(),
            scope.ServiceProvider.GetRequiredService<IChannelRepository>(),
            new FakeWorkflowStepDispatcher(),
            TimeProvider.System,
            NullLogger<ApprovalGateService>.Instance);
        await service.RequestApprovalAsync(
            executionId, stepId, ApprovalGate.Topic, artifactVersion: 1, ownerUserId, CancellationToken.None);
    }

    private static async Task<(Guid ProductionId, string OwnerUserId)> SeedProductionWithNoWorkflowAsync(
        AutoCastWebApplicationFactory factory)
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
                "Test topic",
                "Test angle",
                "Test rationale",
                "Test audience",
                600,
                ContentIdeaProvenance.Manual("test"),
                DomainTestData.At(0));
            var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(1));

            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            productionId = production.Id;
            ownerUserId = user.Id;
        }

        return (productionId, ownerUserId);
    }

    private static async Task<(Guid ProductionId, Guid ExecutionId, Guid StepId, string OwnerUserId)> SeedRunningStepAsync(
        AutoCastWebApplicationFactory factory)
    {
        Guid productionId;
        Guid executionId;
        Guid stepId;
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
                "Test topic",
                "Test angle",
                "Test rationale",
                "Test audience",
                600,
                ContentIdeaProvenance.Manual("test"),
                DomainTestData.At(0));
            var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(1));
            var execution = production.StartWorkflow(DomainTestData.At(2));
            var step = production.StartWorkflowStep(execution.Id, "generate-thumbnail", DomainTestData.At(3), null);

            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            productionId = production.Id;
            executionId = execution.Id;
            stepId = step.Id;
            ownerUserId = user.Id;
        }

        return (productionId, executionId, stepId, ownerUserId);
    }
}
