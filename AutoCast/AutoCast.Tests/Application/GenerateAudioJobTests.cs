using AutoCast.Application.Content;
using AutoCast.Application.Media;
using AutoCast.Application.Workflow;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Storage;
using AutoCast.Providers.Common;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application;

public sealed class GenerateAudioJobTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "autocast-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task RunAsync_WhenScriptIsReady_SynthesizesAndPersistsNarrationAsset()
    {
        var (channelRepository, workflowRepository, production, script) = CreateFixture();
        var provider = new FakeVoiceProvider();
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        var job = CreateJob(channelRepository, workflowRepository, provider, storage);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        var asset = Assert.Single(production.Assets);
        Assert.Equal(ProductionAssetKind.Narration, asset.Kind);
        Assert.Equal(script.VersionNumber, asset.VersionNumber);
        Assert.Equal(outcome.Value!.OutputAssetId, asset.Id);
        Assert.True(asset.DurationSeconds is > 0);
    }

    [Fact]
    public async Task RunAsync_WhenNarrationAlreadyExistsForScriptVersion_SkipsProviderCall()
    {
        var (channelRepository, workflowRepository, production, script) = CreateFixture();
        production.AddAsset(
            ProductionAssetKind.Narration,
            "channels/x/productions/y/narration.mp3",
            "audio/mpeg",
            10,
            new string('a', 64),
            null,
            script.VersionNumber,
            null,
            null,
            DomainTestData.At(20));
        var provider = new FakeVoiceProvider();
        provider.Behavior.Mode = FakeProviderBehaviorMode.Fail; // would fail the test if actually called
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        var job = CreateJob(channelRepository, workflowRepository, provider, storage);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Single(production.Assets);
    }

    [Fact]
    public async Task RunAsync_WhenNoReadyScriptExists_FailsWithoutCallingProvider()
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));
        production.StartWorkflow(DomainTestData.At(4));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, MediaWorkflowStepKeys.GenerateAudio, DomainTestData.At(5), null);
        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        var provider = new FakeVoiceProvider();
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        var job = CreateJob(channelRepository, workflowRepository, provider, storage);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Empty(production.Assets);
    }

    [Fact]
    public async Task RunAsync_WhenProviderFails_ReturnsFailurePassthrough()
    {
        var (channelRepository, workflowRepository, production, _) = CreateFixture();
        var provider = new FakeVoiceProvider();
        provider.Behavior.Mode = FakeProviderBehaviorMode.Fail;
        provider.Behavior.FailureCategory = ProviderFailureCategory.Transient;
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        var job = CreateJob(channelRepository, workflowRepository, provider, storage);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.False(outcome.IsSuccess);
        Assert.Equal(ProviderFailureCategory.Transient, outcome.Failure!.Category);
        Assert.Empty(production.Assets);
    }

    [Fact]
    public async Task RunAsync_WhenChannelConfiguresACustomVoice_UsesThatVoice()
    {
        var (channelRepository, workflowRepository, production, _) = CreateFixture();
        var channel = (await channelRepository.FindAsync(production.ChannelId, CancellationToken.None))!;
        var configuration = channel.AddProviderConfiguration(ProviderKind.Voice, "AzureSpeech", DomainTestData.At(20));
        channel.SetProviderNonSecretSetting(configuration.Id, "VoiceId", "en-GB-SoniaNeural", DomainTestData.At(21));
        var provider = new FakeVoiceProvider();
        var storage = new LocalFileSystemAssetStorage(_storageRoot);
        NarrationRequestCapture? captured = null;
        var job = CreateJob(channelRepository, workflowRepository, new CapturingVoiceProvider(provider, request => captured = request), storage);

        var outcome = await job.RunAsync(DispatchMessage(production), CancellationToken.None);

        Assert.True(outcome.IsSuccess);
        Assert.Equal("en-GB-SoniaNeural", captured!.VoiceId);
    }

    private static (InMemoryChannelRepository ChannelRepository, InMemoryWorkflowExecutionRepository WorkflowRepository, Production Production, Script Script)
        CreateFixture()
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));

        var script = production.AddScript(
            "Hook sentence.",
            "Intro sentence.",
            [new ScriptSectionDraft(1, "Section", "Narration text.", "Visual direction.")],
            "Conclusion sentence.",
            "Subscribe.",
            DomainTestData.At(3));
        production.RecordScriptReview(script.Id, ReviewDisposition.Pass, "reviewer", [], DomainTestData.At(4));
        production.MarkScriptReady(script.Id, DomainTestData.At(5));

        production.StartWorkflow(DomainTestData.At(6));
        production.StartWorkflowStep(
            production.WorkflowExecutions.Single().Id, MediaWorkflowStepKeys.GenerateAudio, DomainTestData.At(7), null);

        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        return (channelRepository, workflowRepository, production, script);
    }

    private static WorkflowStepDispatchMessage DispatchMessage(Production production)
    {
        var execution = production.WorkflowExecutions.Single();
        var step = execution.Steps
            .Where(candidate => candidate.Key == MediaWorkflowStepKeys.GenerateAudio)
            .OrderByDescending(candidate => candidate.AttemptNumber)
            .First();
        return WorkflowStepDispatchMessage.Create(
            production.Id, execution.Id, step.Id, step.Key, step.AttemptNumber, null, DomainTestData.At(8));
    }

    private static GenerateAudioJob CreateJob(
        InMemoryChannelRepository channelRepository,
        InMemoryWorkflowExecutionRepository workflowRepository,
        AutoCast.Providers.Voice.IVoiceProvider provider,
        LocalFileSystemAssetStorage storage) =>
        new(
            workflowRepository,
            channelRepository,
            provider,
            storage,
            new MediaOptions(),
            new FakeTimeProvider(DomainTestData.At(10)),
            NullLogger<GenerateAudioJob>.Instance);

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }

    private sealed record NarrationRequestCapture(string ScriptText, string VoiceId);

    private sealed class CapturingVoiceProvider(
        AutoCast.Providers.Voice.IVoiceProvider inner, Action<NarrationRequestCapture> capture)
        : AutoCast.Providers.Voice.IVoiceProvider
    {
        public Task<ProviderOutcome<AutoCast.Providers.Voice.NarrationResult>> GenerateNarrationAsync(
            AutoCast.Providers.Voice.NarrationRequest request,
            ProviderCallOptions options,
            CancellationToken cancellationToken)
        {
            capture(new NarrationRequestCapture(request.ScriptText, request.VoiceId));
            return inner.GenerateNarrationAsync(request, options, cancellationToken);
        }
    }
}
