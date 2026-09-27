using AutoCast.Application.Abstractions;
using AutoCast.Application.Media;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;

namespace AutoCast.Tests.Application.Media;

public sealed class ProductionRenderStatusServiceTests
{
    private const string OwnerUserId = "owner-user";
    private const string OtherUserId = "other-user";

    [Fact]
    public async Task GetRenderStatusAsync_WhenNoVideoRenderExists_ReturnsExplicitEmptyStateNotAnError()
    {
        var (service, channel, production) = CreateFixture();

        var status = await service.GetRenderStatusAsync(production.Id, channel.OwnerUserId, CancellationToken.None);

        Assert.Null(status.VideoRenderId);
        Assert.Empty(status.Scenes);
        Assert.Empty(status.ValidationFindings);
    }

    [Fact]
    public async Task GetRenderStatusAsync_ForAnUnknownProduction_IsIndistinguishableFromUnauthorized()
    {
        var (service, channel, _) = CreateFixture();

        await Assert.ThrowsAsync<ProductionNotFoundException>(() =>
            service.GetRenderStatusAsync(Guid.NewGuid(), channel.OwnerUserId, CancellationToken.None));
    }

    [Fact]
    public async Task GetRenderStatusAsync_ForAProductionOwnedByAnotherUser_FailsTheSameWayAsNotFound()
    {
        var (service, _, production) = CreateFixture();

        var exception = await Assert.ThrowsAsync<ProductionNotFoundException>(() =>
            service.GetRenderStatusAsync(production.Id, OtherUserId, CancellationToken.None));
        Assert.Equal("The production was not found.", exception.Message);
    }

    [Fact]
    public async Task GetRenderStatusAsync_ReportsEachSceneWithDistinguishableStatusAndDiagnostics()
    {
        var (service, channel, production, render) = CreateFixtureWithRender(sceneCount: 3);
        var scenes = render.Scenes.OrderBy(s => s.Order).ToArray();

        // Scene 1: pending (never submitted).
        // Scene 2: submitted then failed, with a diagnostic reason.
        production.SubmitSceneRender(render.Id, scenes[1].Id, "job-2", DomainTestData.At(20));
        production.MarkSceneRenderFailed(render.Id, scenes[1].Id, "RunPod reported an out-of-memory error.", DomainTestData.At(21));

        // Scene 3: submitted, running, completed with a clip.
        production.SubmitSceneRender(render.Id, scenes[2].Id, "job-3", DomainTestData.At(22));
        production.MarkSceneRenderRunning(render.Id, scenes[2].Id, DomainTestData.At(23));
        var clipAsset = production.AddAsset(
            ProductionAssetKind.SceneClip, $"scenes/{scenes[2].Id:D}.mp4", "video/mp4", 10, new string('a', 64),
            null, render.VersionNumber, null, scenes[2].Id, DomainTestData.At(24));
        production.AttachSceneClip(render.Id, scenes[2].Id, clipAsset.Id, DomainTestData.At(25));
        production.MarkSceneRenderCompleted(render.Id, scenes[2].Id, DomainTestData.At(26));

        var status = await service.GetRenderStatusAsync(production.Id, channel.OwnerUserId, CancellationToken.None);

        Assert.Equal(3, status.Scenes.Count);
        var scene1 = status.Scenes.Single(s => s.Order == 1);
        var scene2 = status.Scenes.Single(s => s.Order == 2);
        var scene3 = status.Scenes.Single(s => s.Order == 3);

        Assert.Equal(SceneRenderStatus.Pending, scene1.Status);
        Assert.Null(scene1.ClipPreviewUrl);

        Assert.Equal(SceneRenderStatus.Failed, scene2.Status);
        Assert.Equal("RunPod reported an out-of-memory error.", scene2.FailureReason);
        Assert.Equal(1, scene2.AttemptCount);

        Assert.Equal(SceneRenderStatus.Completed, scene3.Status);
        Assert.Equal($"/api/assets/{production.Id}/{clipAsset.Id}/download", scene3.ClipPreviewUrl);
    }

    [Fact]
    public async Task GetRenderStatusAsync_ReportsValidationFindingsAndFinalVideoPreviewUrl()
    {
        var (service, channel, production, render) = CreateFixtureWithRender(sceneCount: 1);
        var scene = render.Scenes.Single();
        var clipAsset = production.AddAsset(
            ProductionAssetKind.SceneClip, $"scenes/{scene.Id:D}.mp4", "video/mp4", 10, new string('a', 64),
            null, render.VersionNumber, null, scene.Id, DomainTestData.At(20));
        production.AttachSceneClip(render.Id, scene.Id, clipAsset.Id, DomainTestData.At(21));
        var finalVideoAsset = production.AddAsset(
            ProductionAssetKind.FinalVideo, "video.mp4", "video/mp4", 100, new string('b', 64),
            null, render.VersionNumber, null, null, DomainTestData.At(22));
        production.CompleteVideoRender(render.Id, finalVideoAsset.Id, DomainTestData.At(23));
        production.RecordVideoValidation(
            render.Id,
            isValid: false,
            [new VideoValidationFindingDraft(VideoValidationFindingKind.NoAudio, "The assembled video has no audio track.", null)],
            DomainTestData.At(24));

        var status = await service.GetRenderStatusAsync(production.Id, channel.OwnerUserId, CancellationToken.None);

        Assert.Equal(false, status.LastValidationPassed);
        var finding = Assert.Single(status.ValidationFindings);
        Assert.Equal(VideoValidationFindingKind.NoAudio, finding.Kind);
        Assert.Equal($"/api/assets/{production.Id}/{finalVideoAsset.Id}/download", status.FinalVideoPreviewUrl);
    }

    private static (IProductionRenderStatusService Service, Channel Channel, Production Production) CreateFixture()
    {
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        var idea = channel.AddIdea(
            "Topic", "Angle", "Rationale", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));

        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowExecutionRepository = new InMemoryWorkflowExecutionRepository(production);

        var service = new ProductionRenderStatusService(workflowExecutionRepository, channelRepository);
        return (service, channel, production);
    }

    private static (IProductionRenderStatusService Service, Channel Channel, Production Production, VideoRender Render)
        CreateFixtureWithRender(int sceneCount)
    {
        var (service, channel, production) = CreateFixture();

        var sections = Enumerable.Range(1, sceneCount)
            .Select(order => new ScriptSectionDraft(order, $"Section {order}", $"Narration {order}", $"Visual {order}"))
            .ToArray();
        var script = production.AddScript("Hook.", "Intro.", sections, "Conclusion.", "Subscribe.", DomainTestData.At(3));
        production.RecordScriptReview(script.Id, ReviewDisposition.Pass, "reviewer", [], DomainTestData.At(4));
        production.MarkScriptReady(script.Id, DomainTestData.At(5));

        var render = production.AddVideoRender("RunPod-Wan2.2", DomainTestData.At(6));
        for (var order = 1; order <= sceneCount; order++)
        {
            var section = script.Sections.Single(s => s.Order == order);
            production.AddSceneBrief(render.Id, script.Id, section.Id, order, 6, $"Prompt {order}", DomainTestData.At(7));
        }

        return (service, channel, production, render);
    }
}
