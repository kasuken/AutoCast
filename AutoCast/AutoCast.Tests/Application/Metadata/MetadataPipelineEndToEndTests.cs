using AutoCast.Application.Metadata;
using AutoCast.Application.Storage;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Artifacts;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Storage;
using AutoCast.Providers.Common;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application.Metadata;

/// <summary>
/// TASK-META-08: a full walk of the EPIC-META pipeline - thumbnail generation and selection,
/// structured metadata generation and title selection, chapter derivation from a validated video
/// duration, and caption generation from a narration duration - using only fake/local-filesystem
/// providers (no live network/credential usage), exercising every job introduced by this epic
/// together against one shared <see cref="Production"/>, and asserting that a retried/regenerated
/// stage always produces a new, additive version rather than mutating a prior one.
/// </summary>
public sealed class MetadataPipelineEndToEndTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "autocast-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task FullPipeline_FromReadyScriptThroughSelectedThumbnailTitleChaptersAndCaptions_CompletesEndToEnd()
    {
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        var artifactStorage = new ArtifactStorageService(storage);
        var thumbnailProvider = new FakeThumbnailProvider();
        var llmProvider = new FakeLlmProvider();
        var metadataOptions = new MetadataOptions { ThumbnailCandidateCount = 2, TitleCandidateCount = 2 };

        var clock = 0;
        var timeProvider = new FakeTimeProvider(DomainTestData.At(clock));
        DateTimeOffset Advance()
        {
            clock += 1;
            var now = DomainTestData.At(clock);
            timeProvider.SetUtcNow(now);
            return now;
        }

        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), Advance());
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, Advance());

        var script = production.AddScript(
            "A rainbow is not an object.",
            "Follow one beam of light.",
            [
                new ScriptSectionDraft(1, "Entering the droplet", "Light bends as it enters the water.", "Show refraction."),
                new ScriptSectionDraft(2, "Separating colors", "Different wavelengths spread apart nicely.", "Show dispersion.")
            ],
            "That is how rainbows form.",
            "Subscribe for more explainers.",
            Advance());
        production.RecordScriptReview(script.Id, ReviewDisposition.Pass, "reviewer", [], Advance());
        production.MarkScriptReady(script.Id, Advance());

        // Narration (authoritative duration for captions, TASK-META-06's dependency).
        production.AddAsset(
            ProductionAssetKind.Narration, "narration.mp3", "audio/mpeg", 5000, new string('a', 64),
            null, script.VersionNumber, null, null, Advance(), durationSeconds: 40);

        // A completed, validated render (authoritative duration for chapters, TASK-META-05's dependency).
        var render = production.AddVideoRender("RunPod-Wan2.2", Advance());
        foreach (var section in script.Sections.OrderBy(s => s.Order))
        {
            var scene = production.AddSceneBrief(render.Id, script.Id, section.Id, section.Order, 6, "Prompt", Advance());
            var clipAsset = production.AddAsset(
                ProductionAssetKind.SceneClip, $"scenes/{scene.Id:D}.mp4", "video/mp4", 10, new string('b', 64),
                null, render.VersionNumber, null, scene.Id, Advance());
            production.AttachSceneClip(render.Id, scene.Id, clipAsset.Id, Advance());
        }

        var finalVideoAsset = production.AddAsset(
            ProductionAssetKind.FinalVideo, "video.mp4", "video/mp4", 1000, new string('c', 64),
            null, render.VersionNumber, null, null, Advance());
        production.CompleteVideoRender(render.Id, finalVideoAsset.Id, Advance());
        production.RecordVideoValidation(render.Id, isValid: true, findings: [], Advance(), actualDurationSeconds: 40);

        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        production.StartWorkflow(Advance());
        var execution = production.WorkflowExecutions.Single();

        // --- Stage 1: thumbnails ---
        RunStep(production, execution, MetadataWorkflowStepKeys.GenerateThumbnails, Advance());
        var thumbnailsJob = new GenerateThumbnailsJob(
            workflowRepository, channelRepository, thumbnailProvider, storage, metadataOptions, timeProvider,
            NullLogger<GenerateThumbnailsJob>.Instance);
        var thumbnailsOutcome = await thumbnailsJob.RunAsync(LatestDispatch(production, MetadataWorkflowStepKeys.GenerateThumbnails), CancellationToken.None);
        Assert.True(thumbnailsOutcome.IsSuccess, thumbnailsOutcome.IsSuccess ? null : thumbnailsOutcome.Failure!.Message);
        var thumbnail = production.Thumbnails.Single();
        Assert.Equal(2, thumbnail.Candidates.Count);

        // --- Stage 2: select a thumbnail candidate ---
        Advance();
        var thumbnailSelectionService = new ThumbnailSelectionService(
            workflowRepository, channelRepository, storage, [thumbnailsJob], timeProvider, NullLogger<ThumbnailSelectionService>.Instance);
        var firstCandidate = thumbnail.Candidates.First();
        await thumbnailSelectionService.SelectCandidateAsync(production.Id, thumbnail.Id, firstCandidate.Id, channel.OwnerUserId, CancellationToken.None);
        Assert.Equal(firstCandidate.Id, thumbnail.SelectedCandidateId);

        // Regenerating produces a brand-new version without mutating the first.
        Advance();
        var regenerated = await thumbnailSelectionService.RegenerateThumbnailsAsync(production.Id, channel.OwnerUserId, CancellationToken.None);
        Assert.Equal(2, regenerated.VersionNumber);
        Assert.Equal(2, production.Thumbnails.Count);
        Assert.Equal(firstCandidate.Id, production.Thumbnails.Single(t => t.VersionNumber == 1).SelectedCandidateId);

        // --- Stage 3: structured publication metadata ---
        RunStep(production, execution, MetadataWorkflowStepKeys.GenerateMetadata, Advance());
        var metadataJob = new GenerateMetadataJob(
            workflowRepository, channelRepository, llmProvider, artifactStorage, new FakeApprovalGateEvaluator(),
            metadataOptions, timeProvider,
            NullLogger<GenerateMetadataJob>.Instance);
        var metadataOutcome = await metadataJob.RunAsync(LatestDispatch(production, MetadataWorkflowStepKeys.GenerateMetadata), CancellationToken.None);
        Assert.True(metadataOutcome.IsSuccess, metadataOutcome.IsSuccess ? null : metadataOutcome.Failure!.Message);
        var metadata = production.PublicationMetadataVersions.Single();
        Assert.Equal(2, metadata.TitleCandidates.Count);
        Assert.NotNull(metadata.SelectedTitleCandidateId);

        // --- Stage 4: chapters from validated video duration ---
        RunStep(production, execution, MetadataWorkflowStepKeys.GenerateChapters, Advance());
        var chaptersJob = new GenerateChaptersJob(workflowRepository, artifactStorage, timeProvider, NullLogger<GenerateChaptersJob>.Instance);
        var chaptersOutcome = await chaptersJob.RunAsync(LatestDispatch(production, MetadataWorkflowStepKeys.GenerateChapters), CancellationToken.None);
        Assert.True(chaptersOutcome.IsSuccess, chaptersOutcome.IsSuccess ? null : chaptersOutcome.Failure!.Message);
        Assert.Equal(2, metadata.Chapters.Count);
        Assert.All(metadata.Chapters, chapter => Assert.True(chapter.StartSeconds < 40));

        // --- Stage 5: captions from narration duration ---
        RunStep(production, execution, MetadataWorkflowStepKeys.GenerateCaptions, Advance());
        var captionsJob = new GenerateCaptionsJob(workflowRepository, storage, timeProvider, NullLogger<GenerateCaptionsJob>.Instance);
        var captionsOutcome = await captionsJob.RunAsync(LatestDispatch(production, MetadataWorkflowStepKeys.GenerateCaptions), CancellationToken.None);
        Assert.True(captionsOutcome.IsSuccess, captionsOutcome.IsSuccess ? null : captionsOutcome.Failure!.Message);
        var captionsAsset = Assert.Single(production.Assets, a => a.Kind == ProductionAssetKind.Captions);
        Assert.Equal(script.VersionNumber, captionsAsset.VersionNumber);

        // The canonical metadata.json written before chapters existed is never mutated in place;
        // the chapter-bearing revision lives at an additional, distinct asset version.
        var metadataAssets = production.Assets.Where(a => a.Kind == ProductionAssetKind.PublicationMetadata).OrderBy(a => a.VersionNumber).ToArray();
        Assert.Equal(2, metadataAssets.Length);
        var firstMetadataJson = await artifactStorage.ReadAsync<PublicationMetadataArtifact>(
            metadataAssets[0].Uri, metadataAssets[0].Sha256Checksum, ProviderCallOptions.Create(TimeSpan.FromSeconds(5)), CancellationToken.None);
        Assert.True(firstMetadataJson.IsSuccess);
        Assert.Empty(firstMetadataJson.Value!.Chapters);
        var secondMetadataJson = await artifactStorage.ReadAsync<PublicationMetadataArtifact>(
            metadataAssets[1].Uri, metadataAssets[1].Sha256Checksum, ProviderCallOptions.Create(TimeSpan.FromSeconds(5)), CancellationToken.None);
        Assert.True(secondMetadataJson.IsSuccess);
        Assert.Equal(2, secondMetadataJson.Value!.Chapters.Count);
    }

    private static void RunStep(Production production, WorkflowExecution execution, string stepKey, DateTimeOffset at) =>
        production.StartWorkflowStep(execution.Id, stepKey, at, null);

    private static WorkflowStepDispatchMessage LatestDispatch(Production production, string stepKey)
    {
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps
            .Where(candidate => candidate.Key == stepKey)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .First();
        return WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, null, DomainTestData.At(1000));
    }

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }
}
