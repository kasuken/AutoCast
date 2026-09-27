using AutoCast.Application.Metadata;
using AutoCast.Application.Storage;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Storage;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application;

public sealed class GenerateChaptersJobTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "autocast-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task RunAsync_WithValidatedDuration_ScalesSectionBoundariesProportionally()
    {
        // Hook="Hook one." (2) + Intro="Intro two." (2) = 4 pre-words; section1="One two three." (3);
        // section2="Four five." (2); conclusion="The end." (2) + cta="Subscribe now." (2) = 4 post-words.
        // total = 4+3+2+4 = 13. actualDuration=26 => scale=2.0 exactly (no rounding needed).
        var (workflowRepository, production, metadata) = await CreateFixtureAsync(
            hook: "Hook one.", intro: "Intro two.",
            sectionNarrations: ["One two three.", "Four five."],
            conclusion: "The end.", callToAction: "Subscribe now.",
            actualDurationSeconds: 26);
        var job = CreateJob(workflowRepository);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var chapters = metadata.Chapters.OrderBy(c => c.Order).ToArray();
        Assert.Equal(2, chapters.Length);
        Assert.Equal(8, chapters[0].StartSeconds); // 4 pre-words * 2.0
        Assert.Equal(14, chapters[1].StartSeconds); // (4+3) words * 2.0
    }

    [Fact]
    public async Task RunAsync_WhenRoundingCausesACollision_BumpsLaterChapterToStayStrictlyAscending()
    {
        // preWords=2 ("H." + "I."), sections each 1 word ("A.","B.","C."), postWords=2 ("X."+"Y.").
        // total=7, actualDuration=4 => scale=4/7. Expected starts after collision resolution: 1,2,3.
        var (workflowRepository, production, metadata) = await CreateFixtureAsync(
            hook: "H.", intro: "I.",
            sectionNarrations: ["A.", "B.", "C."],
            conclusion: "X.", callToAction: "Y.",
            actualDurationSeconds: 4);
        var job = CreateJob(workflowRepository);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var starts = metadata.Chapters.OrderBy(c => c.Order).Select(c => c.StartSeconds).ToArray();
        Assert.Equal([1, 2, 3], starts);
        Assert.True(starts.Zip(starts.Skip(1)).All(pair => pair.First < pair.Second));
    }

    [Fact]
    public async Task RunAsync_WhenNoValidatedRenderExists_FailsExplicitly()
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));
        var script = production.AddScript(
            "Hook.", "Intro.", [new ScriptSectionDraft(1, "Section", "Narration.", "Visual.")],
            "Conclusion.", "Subscribe.", DomainTestData.At(3));
        production.RecordScriptReview(script.Id, ReviewDisposition.Pass, "reviewer", [], DomainTestData.At(4));
        production.MarkScriptReady(script.Id, DomainTestData.At(5));
        production.AddPublicationMetadata("Description", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(6));

        production.StartWorkflow(DomainTestData.At(7));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, MetadataWorkflowStepKeys.GenerateChapters, DomainTestData.At(8), null);

        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        var job = CreateJob(workflowRepository);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
    }

    [Fact]
    public async Task RunAsync_WhenRunTwiceForTheSameMetadataVersion_IsIdempotent()
    {
        var (workflowRepository, production, metadata) = await CreateFixtureAsync(
            hook: "Hook one.", intro: "Intro two.",
            sectionNarrations: ["One two three.", "Four five."],
            conclusion: "The end.", callToAction: "Subscribe now.",
            actualDurationSeconds: 26);
        var job = CreateJob(workflowRepository);
        await job.RunAsync(DispatchMessage(production), CancellationToken.None);
        var chaptersAfterFirstRun = metadata.Chapters.Select(c => c.StartSeconds).ToArray();

        var second = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(second.IsSuccess);
        Assert.Equal(chaptersAfterFirstRun, metadata.Chapters.Select(c => c.StartSeconds).ToArray());
    }

    [Fact]
    public async Task RunAsync_WhenVideoDurationChangesBetweenAttempts_NewMetadataVersionGetsFreshChaptersWithoutMutatingThePrevious()
    {
        var (workflowRepository, production, firstMetadata) = await CreateFixtureAsync(
            hook: "Hook one.", intro: "Intro two.",
            sectionNarrations: ["One two three.", "Four five."],
            conclusion: "The end.", callToAction: "Subscribe now.",
            actualDurationSeconds: 26);
        var job = CreateJob(workflowRepository);
        await job.RunAsync(DispatchMessage(production), CancellationToken.None);
        var firstChapterStarts = firstMetadata.Chapters.OrderBy(c => c.Order).Select(c => c.StartSeconds).ToArray();

        // A later metadata regeneration (TASK-META-03) creates a new version, and the render is
        // re-validated with a different actual duration (e.g. the video was re-rendered longer).
        var secondMetadata = production.AddPublicationMetadata(
            "Description v2", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(210));
        var render = production.VideoRenders.Single();
        production.RecordVideoValidation(render.Id, isValid: true, findings: [], DomainTestData.At(211), actualDurationSeconds: 52);

        var secondJob = CreateJob(workflowRepository, DomainTestData.At(220));
        var secondOutcome = await secondJob.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(secondOutcome.IsSuccess);
        var secondChapterStarts = secondMetadata.Chapters.OrderBy(c => c.Order).Select(c => c.StartSeconds).ToArray();
        Assert.NotEqual(firstChapterStarts, secondChapterStarts);
        Assert.Equal(firstChapterStarts, firstMetadata.Chapters.OrderBy(c => c.Order).Select(c => c.StartSeconds).ToArray());
    }

    private async Task<(InMemoryWorkflowExecutionRepository WorkflowRepository, Production Production, PublicationMetadata Metadata)> CreateFixtureAsync(
        string hook, string intro, IReadOnlyList<string> sectionNarrations, string conclusion, string callToAction, int actualDurationSeconds)
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));

        var sections = sectionNarrations
            .Select((narration, index) => new ScriptSectionDraft(index + 1, $"Section {index + 1}", narration, "Visual."))
            .ToArray();
        var script = production.AddScript(hook, intro, sections, conclusion, callToAction, DomainTestData.At(3));
        production.RecordScriptReview(script.Id, ReviewDisposition.Pass, "reviewer", [], DomainTestData.At(4));
        production.MarkScriptReady(script.Id, DomainTestData.At(5));

        var render = production.AddVideoRender("RunPod-Wan2.2", DomainTestData.At(6));
        var timestamp = 7;
        foreach (var section in script.Sections.OrderBy(s => s.Order))
        {
            var scene = production.AddSceneBrief(render.Id, script.Id, section.Id, section.Order, 6, "Prompt", DomainTestData.At(timestamp++));
            var clipAsset = production.AddAsset(
                ProductionAssetKind.SceneClip, $"scenes/{scene.Id:D}.mp4", "video/mp4", 10, new string('a', 64),
                null, render.VersionNumber, null, scene.Id, DomainTestData.At(timestamp++));
            production.AttachSceneClip(render.Id, scene.Id, clipAsset.Id, DomainTestData.At(timestamp++));
        }

        var finalVideoAsset = production.AddAsset(
            ProductionAssetKind.FinalVideo, "video.mp4", "video/mp4", 100, new string('b', 64),
            null, render.VersionNumber, null, null, DomainTestData.At(timestamp++));
        production.CompleteVideoRender(render.Id, finalVideoAsset.Id, DomainTestData.At(timestamp++));
        production.RecordVideoValidation(render.Id, isValid: true, findings: [], DomainTestData.At(timestamp++), actualDurationSeconds: actualDurationSeconds);

        var metadata = production.AddPublicationMetadata(
            "Description", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(timestamp++));

        production.StartWorkflow(DomainTestData.At(timestamp++));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, MetadataWorkflowStepKeys.GenerateChapters, DomainTestData.At(timestamp++), null);

        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        await Task.CompletedTask;
        return (workflowRepository, production, metadata);
    }

    private static WorkflowStepDispatchMessage DispatchMessage(Production production)
    {
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps
            .Where(candidate => candidate.Key == MetadataWorkflowStepKeys.GenerateChapters)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .First();
        return WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, null, DomainTestData.At(100));
    }

    private GenerateChaptersJob CreateJob(InMemoryWorkflowExecutionRepository workflowRepository, DateTimeOffset? now = null) =>
        new(
            workflowRepository,
            new ArtifactStorageService(new LocalFileSystemAssetStorage(_storageRoot)),
            new FakeTimeProvider(now ?? DomainTestData.At(200)),
            NullLogger<GenerateChaptersJob>.Instance);

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }
}
