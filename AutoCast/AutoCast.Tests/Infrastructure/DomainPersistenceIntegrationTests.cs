using AutoCast.Domain.Channels;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Persistence;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace AutoCast.Tests.Infrastructure;

[Collection(PostgreSqlCollection.Name)]
public sealed class DomainPersistenceIntegrationTests(PostgreSqlFixture fixture)
{
    [Fact]
    [Trait("Category", "Integration")]
    public async Task Channel_and_production_aggregate_graph_round_trips_through_postgres()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
        await context.Database.MigrateAsync();

        var user = new TestIdentityUserBuilder().Build();
        context.Users.Add(user);
        await context.SaveChangesAsync();

        var channel = DomainTestData.CreateChannel(user.Id);
        var idea = channel.AddIdea(
            "Rainbows",
            "Explain refraction through one raindrop",
            "A familiar optical effect",
            "Curious general audiences",
            600,
            ContentIdeaProvenance.Manual("editor"),
            DomainTestData.At(1));
        var (slot, production) = channel.ScheduleIdeaAndCreateProduction(
            idea.Id,
            DomainTestData.At(60),
            TimeZoneId.From("America/Los_Angeles"),
            user.Id,
            "Schedule initial production",
            DomainTestData.At(2));
        channel.RescheduleCalendarSlot(
            slot.Id,
            DomainTestData.At(120),
            TimeZoneId.From("Europe/Paris"),
            user.Id,
            "Avoid a conflict",
            DomainTestData.At(3));

        var provider = channel.AddProviderConfiguration(ProviderKind.Video, "RunPodWan", DomainTestData.At(4));
        channel.SetProviderNonSecretSetting(provider.Id, "resolution", "1280x720", DomainTestData.At(5));
        channel.SetProviderSecretReference(provider.Id, "apiKey", "runpodApiKey", DomainTestData.At(6));
        channel.AddMemory(
            ChannelMemoryKind.BrandGuideline,
            "Use simple visual explanations.",
            "editor",
            DomainTestData.At(7));

        var execution = production.StartWorkflow(DomainTestData.At(8));
        var workflowStep = production.StartWorkflowStep(execution.Id, "render-video", DomainTestData.At(9), null);

        var research = production.AddResearchDocument("Refraction separates sunlight into visible colors.", DomainTestData.At(10));
        var source = production.AddResearchSource(
            research.Id,
            "https://example.org/optics/rainbows",
            "Light and Rainbows",
            "Example Science Institute",
            new DateOnly(2025, 4, 18),
            "Research Desk",
            ["A primary rainbow forms after refraction and internal reflection in a droplet."],
            [],
            [],
            DomainTestData.At(11));
        production.AddResearchClaim(
            research.Id,
            "Water droplets disperse white sunlight into visible colors.",
            [source.Id],
            DomainTestData.At(12));
        production.AddResearchCounterargument(
            research.Id,
            "A rainbow is an optical effect and is not located at a fixed distance.",
            DomainTestData.At(13));
        production.MarkResearchReady(research.Id, DomainTestData.At(14));

        var script = production.AddScript(
            "A rainbow is not an object in the sky. Why does it appear?",
            "Follow one ray of light through a raindrop.",
            [
                new ScriptSectionDraft(
                    1,
                    "Entering the droplet",
                    "Light bends as it enters the droplet.",
                    "Show a white ray bending through a clear raindrop."),
                new ScriptSectionDraft(
                    2,
                    "Separating the colors",
                    "Different wavelengths bend by slightly different amounts.",
                    "Spread the exiting ray into a visible spectrum.")
            ],
            "Countless droplets send separated colors toward your eyes.",
            "Subscribe for more everyday science.",
            DomainTestData.At(15));
        var section = script.Sections.OrderBy(candidate => candidate.Order).First();
        production.RecordScriptReview(
            script.Id,
            ReviewDisposition.Pass,
            "reviewer",
            [
                new ReviewFindingDraft(
                    section.Id,
                    ReviewFindingSeverity.Medium,
                    ReviewFindingDisposition.Addressed,
                    "Clarified why the light bends.",
                    "Explain that light changes speed in water.")
            ],
            DomainTestData.At(16));
        production.MarkScriptReady(script.Id, DomainTestData.At(17));

        var render = production.AddVideoRender("RunPodWan", DomainTestData.At(18));
        var scene = production.AddSceneBrief(render.Id, script.Id, section.Id, 1, 12, "A ray enters the droplet.", DomainTestData.At(19));
        var sceneClip = production.AddAsset(
            ProductionAssetKind.SceneClip,
            $"channels/{channel.Id}/productions/{production.Id}/scenes/1.mp4",
            "video/mp4",
            2048,
            new string('a', 64),
            workflowStep.Id,
            1,
            null,
            scene.Id,
            DomainTestData.At(20));
        production.AttachSceneClip(render.Id, scene.Id, sceneClip.Id, DomainTestData.At(21));
        var finalVideo = production.AddAsset(
            ProductionAssetKind.FinalVideo,
            $"channels/{channel.Id}/productions/{production.Id}/video.mp4",
            "video/mp4",
            4096,
            new string('b', 64),
            workflowStep.Id,
            1,
            null,
            null,
            DomainTestData.At(22));
        production.CompleteWorkflowStep(execution.Id, workflowStep.Id, finalVideo.Id, DomainTestData.At(23));
        production.SubmitVideoRender(render.Id, "wan-render-job-123", DomainTestData.At(24));
        production.MarkVideoRenderRunning(render.Id, DomainTestData.At(25));
        production.CompleteVideoRender(render.Id, finalVideo.Id, DomainTestData.At(26));

        var thumbnail = production.AddThumbnail("Raindrop dispersing sunlight", DomainTestData.At(27));
        var candidate = production.AddThumbnailCandidate(thumbnail.Id, "Bright spectrum on dark blue", DomainTestData.At(28));
        var thumbnailAsset = production.AddAsset(
            ProductionAssetKind.Thumbnail,
            $"channels/{channel.Id}/productions/{production.Id}/thumbnail.png",
            "image/png",
            512,
            new string('c', 64),
            workflowStep.Id,
            1,
            null,
            null,
            DomainTestData.At(29));
        production.MarkThumbnailCandidateReady(thumbnail.Id, candidate.Id, thumbnailAsset.Id, DomainTestData.At(30));
        production.SelectThumbnailCandidate(thumbnail.Id, candidate.Id, DomainTestData.At(31));

        var metadata = production.AddPublicationMetadata(
            "How refraction and internal reflection form a rainbow.",
            ["rainbow", "optics"],
            ["#science"],
            "A single droplet splitting sunlight into a spectrum.",
            "Everyday Science",
            "Which everyday phenomenon should we explain next?",
            "A simple explanation of rainbow formation.",
            "The science of rainbows, explained one droplet at a time.",
            DomainTestData.At(32));
        var title = production.AddTitleCandidate(metadata.Id, "How Rainbows Really Form", "curiosity", DomainTestData.At(33));
        production.SelectTitleCandidate(metadata.Id, title.Id, DomainTestData.At(34));
        production.AddMetadataChapter(metadata.Id, 1, 0, "Entering the droplet", DomainTestData.At(35));
        production.AddMetadataChapter(metadata.Id, 2, 240, "Separating the colors", DomainTestData.At(36));
        production.MarkMetadataReady(metadata.Id, DomainTestData.At(37));

        var publication = production.CreatePublication(PublicationPrivacy.Unlisted, DomainTestData.At(38));
        production.RecordPublicationUploadIdentifiers("youtube-video-123", "upload-session-123", DomainTestData.At(39));
        var approval = production.RequestApproval(ApprovalGate.Script, script.VersionNumber, user.Id, DomainTestData.At(62));
        production.DecideApproval(approval.Id, ApprovalDecision.Approved, user.Id, "Reviewed", DomainTestData.At(63));

        var minute = 70;
        while (production.State != ProductionState.Uploading)
        {
            var stageStep = CompleteWorkflowStep(production, $"complete-{production.State}", minute);
            production.AdvanceState(stageStep.Id, DomainTestData.At(minute + 3));
            minute += 4;
        }

        var uploadStep = CompleteWorkflowStep(production, "schedule-publication", minute + 1);
        production.SchedulePublication(uploadStep.Id, DomainTestData.At(120), DomainTestData.At(minute + 4));
        var publishStep = CompleteWorkflowStep(production, "confirm-publication", minute + 7);
        production.MarkPublished(publishStep.Id, DomainTestData.At(121));

        channel.AddAnalyticsSnapshot(
            AnalyticsSnapshotKind.Publication,
            production.Id,
            publication.Id,
            1200,
            8400,
            42.5m,
            5.4m,
            72,
            8,
            4,
            48.2m,
            10_000,
            "How Rainbows Really Form",
            thumbnail.Id,
            "Explainer",
            600,
            DomainTestData.At(121),
            DomainTestData.At(130));
        var expectedChannelVersion = channel.Version;
        context.Channels.Add(channel);
        await context.SaveChangesAsync();
        var channelId = channel.Id;
        var productionId = production.Id;
        var ideaId = idea.Id;
        var researchId = research.Id;
        var scriptId = script.Id;
        var assetId = finalVideo.Id;
        var thumbnailId = thumbnail.Id;

        context.ChangeTracker.Clear();

        var persistedChannel = await context.Channels
            .Include(entity => entity.Profile)
            .Include(entity => entity.Strategy)
            .Include(entity => entity.Calendar)
            .SingleAsync(entity => entity.Id == channelId);
        await context.Entry(persistedChannel).Collection("IdeaEntries").LoadAsync();
        await context.Entry(persistedChannel).Collection("ProviderConfigurationEntries").LoadAsync();
        await context.Entry(persistedChannel).Collection("MemoryEntries").LoadAsync();
        await context.Entry(persistedChannel).Collection("AnalyticsSnapshotEntries").LoadAsync();
        await context.Entry(persistedChannel.Calendar).Collection("SlotEntries").LoadAsync();
        var persistedSlot = Assert.Single(persistedChannel.Calendar.Slots);
        await context.Entry(persistedSlot).Collection("RescheduleEntries").LoadAsync();
        var persistedProvider = Assert.Single(persistedChannel.ProviderConfigurations);
        await context.Entry(persistedProvider).Collection("SettingEntries").LoadAsync();
        await context.Entry(persistedProvider).Collection("SecretReferenceEntries").LoadAsync();

        var persistedProduction = await context.Productions
            .Include(entity => entity.ContentIdea)
            .Include(entity => entity.Publication)
            .SingleAsync(entity => entity.Id == productionId);
        await LoadProductionGraphAsync(context, persistedProduction);

        Assert.Equal("Science Explained", persistedChannel.Profile.ChannelName);
        Assert.Equal(TimeZoneId.From("America/Los_Angeles"), persistedChannel.Profile.PublishingTimeZone);
        Assert.Equal(expectedChannelVersion, persistedChannel.Version);
        Assert.Equal(ideaId, Assert.Single(persistedChannel.Ideas).Id);
        Assert.Equal(ContentIdeaStatus.InProduction, persistedChannel.GetIdea(ideaId).Status);
        Assert.Equal("editor", persistedChannel.GetIdea(ideaId).Provenance.Source);
        Assert.Equal(TimeZoneId.From("Europe/Paris"), persistedSlot.RescheduleHistory.Single().TimeZoneId);
        Assert.Equal("runpodApiKey", Assert.Single(persistedProvider.KeyVaultSecretReferences).SecretName);
        Assert.Equal("1280x720", Assert.Single(persistedProvider.NonSecretSettings).Value);
        Assert.Equal("Use simple visual explanations.", Assert.Single(persistedChannel.Memory).Content);
        Assert.Equal(1200, Assert.Single(persistedChannel.AnalyticsSnapshots).Views);

        Assert.Equal(ideaId, persistedProduction.ContentIdeaId);
        var persistedResearch = Assert.Single(persistedProduction.ResearchDocuments);
        Assert.Equal(researchId, persistedResearch.Id);
        Assert.Equal(ResearchDocumentStatus.Ready, persistedResearch.Status);
        Assert.Single(persistedResearch.Sources);
        Assert.Equal(scriptId, Assert.Single(persistedProduction.Scripts).Id);
        Assert.Equal(ScriptStatus.Ready, Assert.Single(persistedProduction.Scripts).Status);
        Assert.Equal("wan-render-job-123", Assert.Single(persistedProduction.VideoRenders).RemoteJobId);
        Assert.Equal(VideoRenderStatus.Completed, Assert.Single(persistedProduction.VideoRenders).Status);
        Assert.Equal(
            assetId,
            Assert.Single(persistedProduction.Assets, asset => asset.Kind == ProductionAssetKind.FinalVideo).Id);
        Assert.Equal(thumbnailId, Assert.Single(persistedProduction.Thumbnails).Id);
        Assert.Equal(ThumbnailCandidateStatus.Selected, Assert.Single(persistedProduction.Thumbnails.Single().Candidates).Status);
        Assert.Equal("How Rainbows Really Form", Assert.Single(persistedProduction.PublicationMetadataVersions.Single().TitleCandidates).Title);
        Assert.Equal("youtube-video-123", persistedProduction.Publication!.YouTubeVideoId);
        Assert.Equal(PublicationStatus.Published, persistedProduction.Publication.Status);
        Assert.Equal(ProductionState.Published, persistedProduction.State);
        Assert.Equal(ProductionState.Published, persistedProduction.LastSuccessfulState);
        Assert.Equal(10, persistedProduction.StateTransitions.Count);
        Assert.All(
            persistedProduction.StateTransitions,
            transition => Assert.Contains(
                persistedProduction.WorkflowExecutions.SelectMany(execution => execution.Steps),
                step => step.Id == transition.OriginatingWorkflowStepId));
        Assert.All(persistedProduction.WorkflowExecutions, execution =>
            Assert.Equal(WorkflowExecutionStatus.Completed, execution.Status));
        Assert.Equal(ApprovalDecision.Approved, Assert.Single(persistedProduction.Approvals).Decision);
        Assert.True(persistedProduction.Version > 1);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Channel_version_is_an_optimistic_concurrency_token()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var seedFactory = new AutoCastWebApplicationFactory(database.ConnectionString);
        await using var seedScope = seedFactory.Services.CreateAsyncScope();
        var seedContext = seedScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
        await seedContext.Database.MigrateAsync();
        var user = new TestIdentityUserBuilder().Build();
        seedContext.Users.Add(user);
        await seedContext.SaveChangesAsync();

        var channel = DomainTestData.CreateChannel(user.Id);
        seedContext.Channels.Add(channel);
        await seedContext.SaveChangesAsync();

        using var firstFactory = new AutoCastWebApplicationFactory(database.ConnectionString);
        using var secondFactory = new AutoCastWebApplicationFactory(database.ConnectionString);
        await using var firstScope = firstFactory.Services.CreateAsyncScope();
        await using var secondScope = secondFactory.Services.CreateAsyncScope();
        var firstContext = firstScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
        var secondContext = secondScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
        var firstChannel = await LoadChannelForUpdateAsync(firstContext, channel.Id);
        var secondChannel = await LoadChannelForUpdateAsync(secondContext, channel.Id);

        firstChannel.UpdateProfile(DomainTestData.CreateProfileSettings("First writer"), DomainTestData.At(1));
        secondChannel.UpdateProfile(DomainTestData.CreateProfileSettings("Stale writer"), DomainTestData.At(1));
        await firstContext.SaveChangesAsync();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => secondContext.SaveChangesAsync());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Concurrent_production_transitions_reject_the_stale_writer()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var seedFactory = new AutoCastWebApplicationFactory(database.ConnectionString);
        await using var seedScope = seedFactory.Services.CreateAsyncScope();
        var seedContext = seedScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
        await seedContext.Database.MigrateAsync();
        var user = new TestIdentityUserBuilder().Build();
        seedContext.Users.Add(user);
        await seedContext.SaveChangesAsync();

        var channel = DomainTestData.CreateChannel(user.Id);
        var production = CreateProduction(channel, DomainTestData.At(1));
        seedContext.Channels.Add(channel);
        await seedContext.SaveChangesAsync();

        using var firstFactory = new AutoCastWebApplicationFactory(database.ConnectionString);
        using var secondFactory = new AutoCastWebApplicationFactory(database.ConnectionString);
        await using var firstScope = firstFactory.Services.CreateAsyncScope();
        await using var secondScope = secondFactory.Services.CreateAsyncScope();
        var firstContext = firstScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
        var secondContext = secondScope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
        var firstProduction = await LoadProductionForStateUpdateAsync(firstContext, production.Id);
        var secondProduction = await LoadProductionForStateUpdateAsync(secondContext, production.Id);

        var firstStep = CompleteWorkflowStep(firstProduction, "advance-from-idea", 3);
        var secondStep = CompleteWorkflowStep(secondProduction, "advance-from-idea", 3);
        firstProduction.AdvanceState(firstStep.Id, DomainTestData.At(6));
        secondProduction.AdvanceState(secondStep.Id, DomainTestData.At(6));
        await firstContext.SaveChangesAsync();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => secondContext.SaveChangesAsync());

        seedContext.ChangeTracker.Clear();
        var persistedProduction = await seedContext.Productions
            .Include(entity => entity.ContentIdea)
            .SingleAsync(entity => entity.Id == production.Id);
        await seedContext.Entry(persistedProduction).Collection("StateTransitionEntries").LoadAsync();
        Assert.Equal(ProductionState.Researching, persistedProduction.State);
        Assert.Single(persistedProduction.StateTransitions);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Failure_retry_and_approval_transitions_round_trip_through_postgres()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
        await context.Database.MigrateAsync();
        var user = new TestIdentityUserBuilder().Build();
        context.Users.Add(user);
        await context.SaveChangesAsync();

        var channel = DomainTestData.CreateChannel(user.Id);
        var production = CreateProduction(channel, DomainTestData.At(1));
        context.Channels.Add(channel);
        await context.SaveChangesAsync();
        var productionId = production.Id;

        context.ChangeTracker.Clear();
        var reloadedProduction = await LoadProductionForStateUpdateAsync(context, productionId);
        var researchExecution = reloadedProduction.StartWorkflow(DomainTestData.At(3));
        var failedAttempt = reloadedProduction.StartWorkflowStep(
            researchExecution.Id,
            "research-topic",
            DomainTestData.At(4),
            null);
        reloadedProduction.FailWorkflowStep(
            researchExecution.Id,
            failedAttempt.Id,
            "The research provider timed out.",
            true,
            DomainTestData.At(5));
        await context.SaveChangesAsync();

        context.ChangeTracker.Clear();
        reloadedProduction = await LoadProductionForStateUpdateAsync(context, productionId);
        var retry = reloadedProduction.RetryFailedWorkflowStep(
            researchExecution.Id,
            "research-topic",
            DomainTestData.At(6),
            null);
        reloadedProduction.CompleteWorkflowStep(researchExecution.Id, retry.Id, null, DomainTestData.At(7));
        reloadedProduction.AdvanceState(retry.Id, DomainTestData.At(8));

        var reviewExecution = reloadedProduction.StartWorkflow(DomainTestData.At(9));
        var reviewStep = reloadedProduction.StartWorkflowStep(
            reviewExecution.Id,
            "review-topic",
            DomainTestData.At(10),
            null);
        var approval = reloadedProduction.RequestApproval(
            ApprovalGate.Topic,
            1,
            user.Id,
            DomainTestData.At(11));
        reloadedProduction.WaitWorkflowStepForApproval(
            reviewExecution.Id,
            reviewStep.Id,
            approval.Id,
            DomainTestData.At(12));
        reloadedProduction.DecideApproval(
            approval.Id,
            ApprovalDecision.Approved,
            user.Id,
            "Approved.",
            DomainTestData.At(13));
        await context.SaveChangesAsync();

        context.ChangeTracker.Clear();
        reloadedProduction = await context.Productions
            .Include(entity => entity.ContentIdea)
            .SingleAsync(entity => entity.Id == productionId);
        await LoadProductionGraphAsync(context, reloadedProduction);
        var transitions = reloadedProduction.StateTransitions
            .OrderBy(transition => transition.AggregateVersion)
            .ToArray();

        Assert.Equal(ProductionState.Researching, reloadedProduction.State);
        Assert.Equal(ProductionState.Idea, reloadedProduction.LastSuccessfulState);
        Assert.Null(reloadedProduction.FailureReason);
        Assert.Collection(
            transitions,
            failure =>
            {
                Assert.Equal(ProductionStateTransitionKind.Failed, failure.Kind);
                Assert.Equal("The research provider timed out.", failure.Reason);
                Assert.True(failure.Retryable);
                Assert.Equal(failedAttempt.Id, failure.OriginatingWorkflowStepId);
            },
            retryTransition =>
            {
                Assert.Equal(ProductionStateTransitionKind.Retried, retryTransition.Kind);
                Assert.Equal(failedAttempt.Id, retryTransition.RelatedWorkflowStepId);
                Assert.Equal(retry.Id, retryTransition.OriginatingWorkflowStepId);
            },
            advance =>
            {
                Assert.Equal(ProductionStateTransitionKind.Advanced, advance.Kind);
                Assert.Equal(ProductionState.Researching, advance.ToState);
            },
            pause =>
            {
                Assert.Equal(ProductionStateTransitionKind.ApprovalPaused, pause.Kind);
                Assert.Equal(approval.Id, pause.ApprovalId);
            },
            resume =>
            {
                Assert.Equal(ProductionStateTransitionKind.ApprovalResumed, resume.Kind);
                Assert.Equal(approval.Id, resume.ApprovalId);
            });
        Assert.Equal(WorkflowStepStatus.Failed, reloadedProduction.GetWorkflow(researchExecution.Id)
            .Steps.Single(step => step.Id == failedAttempt.Id).Status);
        Assert.Equal(WorkflowStepStatus.Succeeded, reloadedProduction.GetWorkflow(researchExecution.Id)
            .Steps.Single(step => step.Id == retry.Id).Status);
        Assert.Equal(WorkflowExecutionStatus.Running, reloadedProduction.GetWorkflow(reviewExecution.Id).Status);
        Assert.Equal(WorkflowStepStatus.Running, reloadedProduction.GetWorkflow(reviewExecution.Id)
            .Steps.Single(step => step.Id == reviewStep.Id).Status);
        Assert.Equal(ApprovalDecision.Approved, Assert.Single(reloadedProduction.Approvals).Decision);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgreSql_prevents_multiple_channels_for_one_owner()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
        await context.Database.MigrateAsync();
        var user = new TestIdentityUserBuilder().Build();
        context.Users.Add(user);
        await context.SaveChangesAsync();

        context.Channels.Add(DomainTestData.CreateChannel(user.Id));
        context.Channels.Add(DomainTestData.CreateChannel(user.Id));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgreSql_rejects_duplicate_workflow_attempts_and_cross_production_asset_steps()
    {
        await using var database = await fixture.CreateIsolatedDatabaseAsync();
        using var factory = new AutoCastWebApplicationFactory(database.ConnectionString);
        await using var scope = factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AutoCastDbContext>();
        await context.Database.MigrateAsync();

        var userA = new TestIdentityUserBuilder().Build();
        var userB = new TestIdentityUserBuilder().Build();
        context.Users.AddRange(userA, userB);
        await context.SaveChangesAsync();

        var channelA = DomainTestData.CreateChannel(userA.Id);
        var productionA = CreateProduction(channelA, DomainTestData.At(1));
        var executionA = productionA.StartWorkflow(DomainTestData.At(3));
        var stepA = productionA.StartWorkflowStep(executionA.Id, "generate-asset", DomainTestData.At(4), null);
        productionA.AddAsset(
            ProductionAssetKind.Other,
            $"channels/{channelA.Id}/productions/{productionA.Id}/asset.bin",
            "application/octet-stream",
            1,
            new string('d', 64),
            stepA.Id,
            1,
            null,
            null,
            DomainTestData.At(5));

        var channelB = DomainTestData.CreateChannel(userB.Id);
        var productionB = CreateProduction(channelB, DomainTestData.At(1));
        context.Channels.AddRange(channelA, channelB);
        await context.SaveChangesAsync();

        await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "WorkflowSteps"
                    ("Id", "ProductionId", "WorkflowExecutionId", "Key", "AttemptNumber", "Status",
                     "CreatedAtUtc", "StartedAtUtc", "CompletedAtUtc", "InputAssetId", "OutputAssetId",
                     "FailureReason", "Retryable")
                VALUES
                    ({Guid.NewGuid()}, {productionA.Id}, {executionA.Id}, {stepA.Key}, {stepA.AttemptNumber},
                     {(int)WorkflowStepStatus.Running}, {stepA.CreatedAtUtc}, {stepA.StartedAtUtc},
                     NULL, NULL, NULL, NULL, FALSE)
                """);
        });

        await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await context.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "ProductionAssets"
                    ("Id", "ProductionId", "Kind", "Uri", "MediaType", "SizeBytes", "Sha256Checksum",
                     "ProducingWorkflowStepId", "VersionNumber", "ReplacesAssetId", "SceneId", "CreatedAtUtc")
                VALUES
                    ({Guid.NewGuid()}, {productionB.Id}, {(int)ProductionAssetKind.Other},
                     {"channels/foreign/asset.bin"}, {"application/octet-stream"}, {1L},
                     {new string('e', 64)}, {stepA.Id}, {1}, NULL, NULL, {DomainTestData.At(6)})
                """);
        });
    }

    private static async Task<Channel> LoadChannelForUpdateAsync(AutoCastDbContext context, Guid channelId) =>
        await context.Channels
            .Include(entity => entity.Profile)
            .Include(entity => entity.Strategy)
            .Include(entity => entity.Calendar)
            .SingleAsync(entity => entity.Id == channelId);

    private static async Task LoadProductionGraphAsync(AutoCastDbContext context, Production production)
    {
        await context.Entry(production).Collection("ResearchEntries").LoadAsync();
        await context.Entry(production).Collection("ScriptEntries").LoadAsync();
        await context.Entry(production).Collection("AssetEntries").LoadAsync();
        await context.Entry(production).Collection("VideoRenderEntries").LoadAsync();
        await context.Entry(production).Collection("ThumbnailEntries").LoadAsync();
        await context.Entry(production).Collection("MetadataEntries").LoadAsync();
        await context.Entry(production).Collection("ApprovalEntries").LoadAsync();
        await context.Entry(production).Collection("StateTransitionEntries").LoadAsync();
        await context.Entry(production).Collection("WorkflowEntries").LoadAsync();

        foreach (var research in production.ResearchDocuments)
        {
            await context.Entry(research).Collection("SourceEntries").LoadAsync();
            await context.Entry(research).Collection("ClaimEntries").LoadAsync();
        }

        foreach (var script in production.Scripts)
        {
            await context.Entry(script).Collection("SectionEntries").LoadAsync();
            await context.Entry(script).Collection("ReviewEntries").LoadAsync();
            foreach (var review in script.Reviews)
            {
                await context.Entry(review).Collection("Findings").LoadAsync();
            }
        }

        foreach (var render in production.VideoRenders)
        {
            await context.Entry(render).Collection("SceneEntries").LoadAsync();
        }

        foreach (var thumbnail in production.Thumbnails)
        {
            await context.Entry(thumbnail).Collection("CandidateEntries").LoadAsync();
        }

        foreach (var metadata in production.PublicationMetadataVersions)
        {
            await context.Entry(metadata).Collection("TitleEntries").LoadAsync();
            await context.Entry(metadata).Collection("ChapterEntries").LoadAsync();
        }

        foreach (var execution in production.WorkflowExecutions)
        {
            await context.Entry(execution).Collection("StepEntries").LoadAsync();
        }
    }

    private static async Task<Production> LoadProductionForStateUpdateAsync(
        AutoCastDbContext context,
        Guid productionId)
    {
        var production = await context.Productions
            .Include(entity => entity.ContentIdea)
            .SingleAsync(entity => entity.Id == productionId);
        await context.Entry(production).Collection("WorkflowEntries").LoadAsync();
        foreach (var execution in production.WorkflowExecutions)
        {
            await context.Entry(execution).Collection("StepEntries").LoadAsync();
        }

        return production;
    }

    private static WorkflowStep CompleteWorkflowStep(Production production, string key, int minute)
    {
        var execution = production.StartWorkflow(DomainTestData.At(minute));
        var step = production.StartWorkflowStep(execution.Id, key, DomainTestData.At(minute + 1), null);
        production.CompleteWorkflowStep(execution.Id, step.Id, null, DomainTestData.At(minute + 2));
        return step;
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
