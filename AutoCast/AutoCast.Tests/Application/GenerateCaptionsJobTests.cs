using AutoCast.Application.Metadata;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Storage;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application;

public sealed class GenerateCaptionsJobTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "autocast-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task RunAsync_WithExactProportions_ProducesContiguousNonOverlappingCuesInBounds()
    {
        // Hook="Hook one."(2) Intro="Intro two."(2) Section1="One two three."(3) Section2="Four five."(2)
        // Conclusion="The end."(2) CTA="Subscribe now."(2). total=13, narration=26s => scale=2.0 exact.
        var (workflowRepository, production, storage) = await CreateFixtureAsync(
            hook: "Hook one.", intro: "Intro two.",
            sectionNarrations: ["One two three.", "Four five."],
            conclusion: "The end.", callToAction: "Subscribe now.",
            narrationDurationSeconds: 26);
        var job = CreateJob(workflowRepository, storage);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var asset = Assert.Single(production.Assets, a => a.Kind == ProductionAssetKind.Captions);
        Assert.Equal(26, asset.DurationSeconds);

        var srt = await ReadContentAsync(storage, asset);
        Assert.Contains("00:00:00,000 --> 00:00:04,000", srt, StringComparison.Ordinal);
        Assert.Contains("Hook one.", srt, StringComparison.Ordinal);
        Assert.Contains("00:00:22,000 --> 00:00:26,000", srt, StringComparison.Ordinal);
        Assert.Contains("Subscribe now.", srt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunAsync_WithUnevenRounding_KeepsCuesStrictlyAscendingWithNoGapsOrOverlap()
    {
        // Hook/Intro/each section/Conclusion/CTA all one "silent" word each (7 segments), total=7
        // words scaled against a non-integer-multiple duration (8s => scale 8/7), so several
        // boundaries round non-uniformly; cues must still be contiguous, strictly ascending, and in bounds.
        var (workflowRepository, production, storage) = await CreateFixtureAsync(
            hook: "H.", intro: "I.",
            sectionNarrations: ["A.", "B.", "C."],
            conclusion: "X.", callToAction: "Y.",
            narrationDurationSeconds: 8);
        var job = CreateJob(workflowRepository, storage);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var asset = Assert.Single(production.Assets, a => a.Kind == ProductionAssetKind.Captions);
        var srt = await ReadContentAsync(storage, asset);
        var timestampLines = srt.Split('\n').Where(line => line.Contains("-->", StringComparison.Ordinal)).ToArray();
        Assert.Equal(7, timestampLines.Length); // hook, intro, 3 sections, conclusion, cta

        var boundaries = timestampLines
            .Select(line => line.Split(" --> "))
            .SelectMany(parts => new[] { ParseSeconds(parts[0]), ParseSeconds(parts[1]) })
            .ToArray();
        for (var index = 0; index < timestampLines.Length; index++)
        {
            var start = boundaries[index * 2];
            var end = boundaries[(index * 2) + 1];
            Assert.True(start < end, $"Cue {index} must have a positive duration.");
            if (index > 0)
            {
                var previousEnd = boundaries[((index - 1) * 2) + 1];
                Assert.Equal(previousEnd, start); // contiguous: no gap, no overlap
            }
        }

        Assert.Equal(0, boundaries[0]);
        Assert.Equal(8, boundaries[^1]);
    }

    [Fact]
    public async Task RunAsync_WhenNarrationDurationIsTooShort_FailsExplicitly()
    {
        var (workflowRepository, production, storage) = await CreateFixtureAsync(
            hook: "Hook one.", intro: "Intro two.",
            sectionNarrations: ["One two three.", "Four five."],
            conclusion: "The end.", callToAction: "Subscribe now.",
            narrationDurationSeconds: 3); // 6 segments but only 3 seconds of narration
        var job = CreateJob(workflowRepository, storage);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.DoesNotContain(production.Assets, a => a.Kind == ProductionAssetKind.Captions);
    }

    [Fact]
    public async Task RunAsync_WhenCaptionsAlreadyExistForScriptVersion_SkipsRegeneration()
    {
        var (workflowRepository, production, storage) = await CreateFixtureAsync(
            hook: "Hook one.", intro: "Intro two.",
            sectionNarrations: ["One two three.", "Four five."],
            conclusion: "The end.", callToAction: "Subscribe now.",
            narrationDurationSeconds: 26);
        var job = CreateJob(workflowRepository, storage);
        await job.RunAsync(DispatchMessage(production), CancellationToken.None);
        Assert.Single(production.Assets, a => a.Kind == ProductionAssetKind.Captions);

        var second = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(second.IsSuccess);
        Assert.Single(production.Assets, a => a.Kind == ProductionAssetKind.Captions);
    }

    [Fact]
    public async Task RunAsync_WhenNoNarrationAssetExists_FailsExplicitly()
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
        production.StartWorkflow(DomainTestData.At(6));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, MetadataWorkflowStepKeys.GenerateCaptions, DomainTestData.At(7), null);

        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        var job = CreateJob(workflowRepository, storage);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
    }

    private static int ParseSeconds(string timestamp) => TimeSpan.Parse(timestamp.Replace(',', '.').Trim()).Seconds
        + (TimeSpan.Parse(timestamp.Replace(',', '.').Trim()).Minutes * 60);

    private async Task<string> ReadContentAsync(LocalFileSystemAssetStorage storage, ProductionAsset asset)
    {
        var downloadOutcome = await storage.DownloadAsync(
            asset.Uri, asset.Sha256Checksum, ProviderCallOptions.Create(TimeSpan.FromSeconds(5)), CancellationToken.None);
        Assert.True(downloadOutcome.IsSuccess);
        await using var download = downloadOutcome.Value!;
        using var reader = new StreamReader(download.Content);
        return await reader.ReadToEndAsync();
    }

    private async Task<(InMemoryWorkflowExecutionRepository WorkflowRepository, Production Production, LocalFileSystemAssetStorage Storage)> CreateFixtureAsync(
        string hook, string intro, IReadOnlyList<string> sectionNarrations, string conclusion, string callToAction, int narrationDurationSeconds)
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

        production.AddAsset(
            ProductionAssetKind.Narration, "narration.mp3", "audio/mpeg", 1000, new string('a', 64),
            null, script.VersionNumber, null, null, DomainTestData.At(6), narrationDurationSeconds);

        production.StartWorkflow(DomainTestData.At(7));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, MetadataWorkflowStepKeys.GenerateCaptions, DomainTestData.At(8), null);

        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        await Task.CompletedTask;
        return (workflowRepository, production, storage);
    }

    private static WorkflowStepDispatchMessage DispatchMessage(Production production)
    {
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps
            .Where(candidate => candidate.Key == MetadataWorkflowStepKeys.GenerateCaptions)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .First();
        return WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, null, DomainTestData.At(9));
    }

    private static GenerateCaptionsJob CreateJob(InMemoryWorkflowExecutionRepository workflowRepository, LocalFileSystemAssetStorage storage) =>
        new(workflowRepository, storage, new FakeTimeProvider(DomainTestData.At(20)), NullLogger<GenerateCaptionsJob>.Instance);

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }
}
