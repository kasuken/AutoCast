using AutoCast.Application.Abstractions;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Persistence;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AutoCast.Tests.Infrastructure;

/// <summary>
/// Real-Postgres integration tests proving <see cref="EfWorkflowExecutionRepository"/> reconstructs a
/// production's full workflow history after a simulated restart and enforces optimistic concurrency and
/// domain invariants at the persistence boundary (TASK-WF-03).
/// </summary>
[Collection(PostgreSqlCollection.Name)]
public sealed class EfWorkflowExecutionRepositoryTests(PostgreSqlFixture fixture)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task FindByProductionIdAsync_round_trips_executions_with_steps_across_statuses_and_attempts()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        Guid productionId;
        Guid executionAId;
        Guid executionBId;
        Guid completedAssetId;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var context = seedScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
            await context.Database.MigrateAsync();

            var user = new TestIdentityUserBuilder().Build();
            context.Users.Add(user);
            await context.SaveChangesAsync();

            var channel = DomainTestData.CreateChannel(user.Id);
            var seedProduction = CreateProduction(channel, DomainTestData.At(0));

            // Execution A: a step that fails on its first attempt (retryable) and is currently running
            // its second attempt - proves multiple attempts of the same step key round-trip correctly.
            var seedExecutionA = seedProduction.StartWorkflow(DomainTestData.At(1));
            var seedFailedAttempt = seedProduction.StartWorkflowStep(
                seedExecutionA.Id,
                "research-topic",
                DomainTestData.At(2),
                null);
            seedProduction.FailWorkflowStep(
                seedExecutionA.Id,
                seedFailedAttempt.Id,
                "The research provider timed out.",
                retryable: true,
                DomainTestData.At(3));
            seedProduction.RetryFailedWorkflowStep(seedExecutionA.Id, "research-topic", DomainTestData.At(4), null);

            // Execution B: a completed step producing an asset (partial output) plus a second step
            // currently waiting for approval - proves succeeded and waiting steps round-trip correctly.
            var seedCompletedAsset = seedProduction.AddAsset(
                ProductionAssetKind.Other,
                "https://cdn.example.com/topic.json",
                "application/json",
                1024,
                new string('a', 64),
                null,
                1,
                null,
                null,
                DomainTestData.At(5));

            var seedExecutionB = seedProduction.StartWorkflow(DomainTestData.At(6));
            var seedCompletedStep = seedProduction.StartWorkflowStep(
                seedExecutionB.Id,
                "generate-thumbnail",
                DomainTestData.At(7),
                null);
            var seedReviewStep = seedProduction.StartWorkflowStep(seedExecutionB.Id, "review-topic", DomainTestData.At(8), null);
            seedProduction.CompleteWorkflowStep(
                seedExecutionB.Id,
                seedCompletedStep.Id,
                seedCompletedAsset.Id,
                DomainTestData.At(9));

            var seedApproval = seedProduction.RequestApproval(ApprovalGate.Topic, 1, user.Id, DomainTestData.At(10));
            seedProduction.WaitWorkflowStepForApproval(
                seedExecutionB.Id,
                seedReviewStep.Id,
                seedApproval.Id,
                DomainTestData.At(11));

            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            productionId = seedProduction.Id;
            executionAId = seedExecutionA.Id;
            executionBId = seedExecutionB.Id;
            completedAssetId = seedCompletedAsset.Id;
        }

        await using var readScope = factory.Services.CreateAsyncScope();
        var repository = readScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();

        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);

        Assert.NotNull(production);
        Assert.Equal(2, production.WorkflowExecutions.Count);

        var executionA = production.GetWorkflow(executionAId);
        var researchAttempts = executionA.Steps
            .Where(step => step.Key == "research-topic")
            .OrderBy(step => step.AttemptNumber)
            .ToArray();
        Assert.Equal(2, researchAttempts.Length);
        Assert.Equal(1, researchAttempts[0].AttemptNumber);
        Assert.Equal(WorkflowStepStatus.Failed, researchAttempts[0].Status);
        Assert.Equal("The research provider timed out.", researchAttempts[0].FailureReason);
        Assert.True(researchAttempts[0].Retryable);
        Assert.Equal(2, researchAttempts[1].AttemptNumber);
        Assert.Equal(WorkflowStepStatus.Running, researchAttempts[1].Status);

        var executionB = production.GetWorkflow(executionBId);
        var completedStep = Assert.Single(executionB.Steps, step => step.Key == "generate-thumbnail");
        Assert.Equal(WorkflowStepStatus.Succeeded, completedStep.Status);
        Assert.Equal(completedAssetId, completedStep.OutputAssetId);

        var waitingStep = Assert.Single(executionB.Steps, step => step.Key == "review-topic");
        Assert.Equal(WorkflowStepStatus.WaitingForApproval, waitingStep.Status);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task FindByProductionIdAsync_round_trips_video_renders_thumbnails_and_metadata_after_a_simulated_restart()
    {
        // TASK-APPROVAL-04: the Approval Queue's gate context (video validation findings, title
        // candidates) reads these navigations through this same repository method, so they must
        // be loaded here exactly like every other collection this method already round-trips.
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        Guid productionId;
        int renderVersion;
        int thumbnailVersion;
        int metadataVersion;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var context = seedScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
            await context.Database.MigrateAsync();

            var user = new TestIdentityUserBuilder().Build();
            context.Users.Add(user);
            await context.SaveChangesAsync();

            var channel = DomainTestData.CreateChannel(user.Id);
            var seedProduction = CreateProduction(channel, DomainTestData.At(0));

            var script = seedProduction.AddScript(
                "Hook.", "Intro.", [new ScriptSectionDraft(1, "Section", "Narration.", "Visual.")],
                "Conclusion.", "Subscribe.", DomainTestData.At(1));
            var section = script.Sections.Single();

            var render = seedProduction.AddVideoRender("RunPod-Wan2.2", DomainTestData.At(2));
            var scene = seedProduction.AddSceneBrief(render.Id, script.Id, section.Id, 1, 6, "Prompt", DomainTestData.At(3));
            var clipAsset = seedProduction.AddAsset(
                ProductionAssetKind.SceneClip, $"scenes/{scene.Id:D}.mp4", "video/mp4", 10, new string('a', 64),
                null, render.VersionNumber, null, scene.Id, DomainTestData.At(4));
            seedProduction.AttachSceneClip(render.Id, scene.Id, clipAsset.Id, DomainTestData.At(5));
            var finalVideoAsset = seedProduction.AddAsset(
                ProductionAssetKind.FinalVideo, "video.mp4", "video/mp4", 100, new string('b', 64),
                null, render.VersionNumber, null, null, DomainTestData.At(6));
            seedProduction.CompleteVideoRender(render.Id, finalVideoAsset.Id, DomainTestData.At(7));
            seedProduction.RecordVideoValidation(
                render.Id, isValid: false,
                [new VideoValidationFindingDraft(VideoValidationFindingKind.NoAudio, "The final video has no audio track.", null)],
                DomainTestData.At(8));

            var thumbnail = seedProduction.AddThumbnail("A prompt.", DomainTestData.At(9));
            seedProduction.AddThumbnailCandidate(thumbnail.Id, "A candidate prompt.", DomainTestData.At(10));

            var metadata = seedProduction.AddPublicationMetadata(
                "Description", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(11));
            var titleCandidate = seedProduction.AddTitleCandidate(metadata.Id, "Title A", "curiosity", DomainTestData.At(12));
            seedProduction.SelectTitleCandidate(metadata.Id, titleCandidate.Id, DomainTestData.At(13));
            seedProduction.AddMetadataChapter(metadata.Id, 1, 0, "Intro", DomainTestData.At(14));

            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            productionId = seedProduction.Id;
            renderVersion = render.VersionNumber;
            thumbnailVersion = thumbnail.VersionNumber;
            metadataVersion = metadata.VersionNumber;
        }

        await using var readScope = factory.Services.CreateAsyncScope();
        var repository = readScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);

        Assert.NotNull(production);

        var reloadedRender = Assert.Single(production.VideoRenders, r => r.VersionNumber == renderVersion);
        Assert.Single(reloadedRender.Scenes);
        var validationFinding = Assert.Single(reloadedRender.ValidationFindings);
        Assert.Equal(VideoValidationFindingKind.NoAudio, validationFinding.Kind);

        var reloadedThumbnail = Assert.Single(production.Thumbnails, t => t.VersionNumber == thumbnailVersion);
        Assert.Single(reloadedThumbnail.Candidates);

        var reloadedMetadata = Assert.Single(production.PublicationMetadataVersions, m => m.VersionNumber == metadataVersion);
        Assert.Single(reloadedMetadata.TitleCandidates);
        Assert.NotNull(reloadedMetadata.SelectedTitleCandidateId);
        Assert.Single(reloadedMetadata.Chapters);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task FindByWorkflowExecutionIdAsync_resolves_the_owning_production_aggregate()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        Guid productionId;
        Guid executionId;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var context = seedScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
            await context.Database.MigrateAsync();

            var user = new TestIdentityUserBuilder().Build();
            context.Users.Add(user);
            await context.SaveChangesAsync();

            var channel = DomainTestData.CreateChannel(user.Id);
            var seedProduction = CreateProduction(channel, DomainTestData.At(0));
            var seedExecution = seedProduction.StartWorkflow(DomainTestData.At(1));

            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            productionId = seedProduction.Id;
            executionId = seedExecution.Id;
        }

        await using var readScope = factory.Services.CreateAsyncScope();
        var repository = readScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();

        var production = await repository.FindByWorkflowExecutionIdAsync(executionId, CancellationToken.None);

        Assert.NotNull(production);
        Assert.Equal(productionId, production.Id);
        Assert.NotNull(production.GetWorkflow(executionId));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task FindByWorkflowExecutionIdAsync_returns_null_for_an_unknown_execution() =>
        await AssertUnknownExecutionReturnsNullAsync(Guid.NewGuid());

    private async Task AssertUnknownExecutionReturnsNullAsync(Guid unknownExecutionId)
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
        await context.Database.MigrateAsync();

        var repository = scope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var production = await repository.FindByWorkflowExecutionIdAsync(unknownExecutionId, CancellationToken.None);

        Assert.Null(production);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Two_concurrent_workers_racing_to_start_the_same_step_key_only_one_wins()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        Guid productionId;
        Guid executionId;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var context = seedScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
            await context.Database.MigrateAsync();

            var user = new TestIdentityUserBuilder().Build();
            context.Users.Add(user);
            await context.SaveChangesAsync();

            var channel = DomainTestData.CreateChannel(user.Id);
            var production = CreateProduction(channel, DomainTestData.At(0));
            var execution = production.StartWorkflow(DomainTestData.At(1));

            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            productionId = production.Id;
            executionId = execution.Id;
        }

        // Two independent workers each load their own in-memory copy of the aggregate before either
        // commits, so the in-memory "already active" domain guard cannot fire for either of them - the
        // race is instead resolved at the database level: the second attempt's INSERT collides with the
        // unique index on (WorkflowExecutionId, Key, AttemptNumber). The repository maps this raw
        // DbUpdateException to the same ConcurrencyConflictException it uses for version-token
        // conflicts, since from the caller's perspective both mean "another worker already committed a
        // conflicting change to this aggregate" (see EfWorkflowExecutionRepository.SaveChangesAsync).
        await using var scopeOne = factory.Services.CreateAsyncScope();
        var repositoryOne = scopeOne.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var productionOne = await repositoryOne.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(productionOne);

        await using var scopeTwo = factory.Services.CreateAsyncScope();
        var repositoryTwo = scopeTwo.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var productionTwo = await repositoryTwo.FindByProductionIdAsync(productionId, CancellationToken.None);
        Assert.NotNull(productionTwo);

        productionOne.StartWorkflowStep(executionId, "render-video", DomainTestData.At(2), null);
        productionTwo.StartWorkflowStep(executionId, "render-video", DomainTestData.At(2), null);

        await repositoryOne.SaveChangesAsync(CancellationToken.None);
        await Assert.ThrowsAsync<ConcurrencyConflictException>(
            () => repositoryTwo.SaveChangesAsync(CancellationToken.None));

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyRepository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var reloaded = await verifyRepository.FindByProductionIdAsync(productionId, CancellationToken.None);

        Assert.NotNull(reloaded);
        var renderSteps = reloaded.GetWorkflow(executionId).Steps.Where(step => step.Key == "render-video").ToArray();
        var runningStep = Assert.Single(renderSteps);
        Assert.Equal(WorkflowStepStatus.Running, runningStep.Status);
        Assert.Equal(1, runningStep.AttemptNumber);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Completing_a_step_that_is_not_running_throws_and_does_not_corrupt_persisted_state()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);

        Guid productionId;
        Guid executionId;
        Guid stepId;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var context = seedScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
            await context.Database.MigrateAsync();

            var user = new TestIdentityUserBuilder().Build();
            context.Users.Add(user);
            await context.SaveChangesAsync();

            var channel = DomainTestData.CreateChannel(user.Id);
            var seedProduction = CreateProduction(channel, DomainTestData.At(0));
            var seedExecution = seedProduction.StartWorkflow(DomainTestData.At(1));
            var seedStep = seedProduction.StartWorkflowStep(seedExecution.Id, "research-topic", DomainTestData.At(2), null);
            seedProduction.CompleteWorkflowStep(seedExecution.Id, seedStep.Id, null, DomainTestData.At(3));

            context.Channels.Add(channel);
            await context.SaveChangesAsync();

            productionId = seedProduction.Id;
            executionId = seedExecution.Id;
            stepId = seedStep.Id;
        }

        await using (var updateScope = factory.Services.CreateAsyncScope())
        {
            var repository = updateScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
            var production = await repository.FindByProductionIdAsync(productionId, CancellationToken.None);
            Assert.NotNull(production);

            Assert.Throws<DomainRuleViolationException>(() =>
                production.CompleteWorkflowStep(executionId, stepId, null, DomainTestData.At(4)));

            // The guard is the first statement in the domain method, so nothing was mutated in-memory;
            // do not call SaveChangesAsync, mirroring how a real caller would abort the unit of work.
        }

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyRepository = verifyScope.ServiceProvider.GetRequiredService<IWorkflowExecutionRepository>();
        var reloaded = await verifyRepository.FindByProductionIdAsync(productionId, CancellationToken.None);

        Assert.NotNull(reloaded);
        var step = reloaded.GetWorkflow(executionId).Steps.Single(s => s.Id == stepId);
        Assert.Equal(WorkflowStepStatus.Succeeded, step.Status);
        Assert.Equal(1, step.AttemptNumber);
        Assert.Equal(DomainTestData.At(3), step.CompletedAtUtc);
    }

    private static Production CreateProduction(Channel channel, DateTimeOffset createdAtUtc)
    {
        var idea = channel.AddIdea(
            "Test topic",
            "Test angle",
            "Test rationale",
            "Test audience",
            600,
            ContentIdeaProvenance.Manual("test"),
            createdAtUtc);
        return channel.AcceptIdeaAndCreateProduction(idea.Id, createdAtUtc.AddMinutes(1));
    }
}
