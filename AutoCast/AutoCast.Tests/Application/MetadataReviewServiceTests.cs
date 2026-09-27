using AutoCast.Application.Abstractions;
using AutoCast.Application.Metadata;
using AutoCast.Application.Storage;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Storage;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AutoCast.Tests.Application;

public sealed class MetadataReviewServiceTests : IDisposable
{
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "autocast-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task GetReviewAsync_WhenNoMetadataExists_ReturnsNullMetadataAndNoCaptions()
    {
        var (channelRepository, workflowRepository, production, _) = CreateFixture();
        var service = CreateService(channelRepository, workflowRepository);

        var snapshot = await service.GetReviewAsync(production.Id, "test-user", CancellationToken.None);

        Assert.Null(snapshot.Metadata);
        Assert.False(snapshot.Captions.Exists);
    }

    [Fact]
    public async Task GetReviewAsync_WithMetadataAndCaptions_ReturnsPopulatedSnapshot()
    {
        var (channelRepository, workflowRepository, production, script) = CreateFixture();
        var metadata = production.AddPublicationMetadata(
            "Description", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(10));
        var titleA = production.AddTitleCandidate(metadata.Id, "Title A", "curiosity", DomainTestData.At(11));
        production.AddTitleCandidate(metadata.Id, "Title B", "how-to", DomainTestData.At(12));
        production.SelectTitleCandidate(metadata.Id, titleA.Id, DomainTestData.At(13));
        production.AddAsset(
            ProductionAssetKind.Captions, "captions.srt", "application/x-subrip", 10, new string('a', 64),
            null, script.VersionNumber, null, null, DomainTestData.At(14));

        var service = CreateService(channelRepository, workflowRepository);

        var snapshot = await service.GetReviewAsync(production.Id, "test-user", CancellationToken.None);

        Assert.NotNull(snapshot.Metadata);
        Assert.Equal(2, snapshot.Metadata!.TitleCandidates.Count);
        Assert.True(snapshot.Metadata.TitleCandidates.Single(c => c.Title == "Title A").IsSelected);
        Assert.False(snapshot.Metadata.TitleCandidates.Single(c => c.Title == "Title B").IsSelected);
        Assert.True(snapshot.Captions.Exists);
        Assert.NotNull(snapshot.Captions.DownloadUrl);
    }

    [Fact]
    public async Task GetReviewAsync_WhenActorDoesNotOwnProduction_ThrowsProductionNotFound()
    {
        var (channelRepository, workflowRepository, production, _) = CreateFixture();
        var service = CreateService(channelRepository, workflowRepository);

        await Assert.ThrowsAsync<ProductionNotFoundException>(
            () => service.GetReviewAsync(production.Id, "someone-else", CancellationToken.None));
    }

    [Fact]
    public async Task SelectTitleAsync_ChangesTheSelectedCandidateWithoutCreatingANewVersion()
    {
        var (channelRepository, workflowRepository, production, _) = CreateFixture();
        var metadata = production.AddPublicationMetadata(
            "Description", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(10));
        var titleA = production.AddTitleCandidate(metadata.Id, "Title A", "curiosity", DomainTestData.At(11));
        var titleB = production.AddTitleCandidate(metadata.Id, "Title B", "how-to", DomainTestData.At(12));
        production.SelectTitleCandidate(metadata.Id, titleA.Id, DomainTestData.At(13));
        var service = CreateService(channelRepository, workflowRepository);

        var snapshot = await service.SelectTitleAsync(production.Id, metadata.Id, titleB.Id, "test-user", CancellationToken.None);

        Assert.Single(production.PublicationMetadataVersions);
        Assert.True(snapshot.TitleCandidates.Single(c => c.Title == "Title B").IsSelected);
    }

    [Fact]
    public async Task SelectTitleAsync_WhenActorDoesNotOwnProduction_ThrowsUnauthorized()
    {
        var (channelRepository, workflowRepository, production, _) = CreateFixture();
        var metadata = production.AddPublicationMetadata(
            "Description", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(10));
        var titleA = production.AddTitleCandidate(metadata.Id, "Title A", "curiosity", DomainTestData.At(11));
        var service = CreateService(channelRepository, workflowRepository);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.SelectTitleAsync(production.Id, metadata.Id, titleA.Id, "someone-else", CancellationToken.None));
    }

    [Fact]
    public async Task UpdateMetadataAsync_CreatesANewVersionCarryingForwardTitlesAndSelectionWithoutChapters()
    {
        var (channelRepository, workflowRepository, production, _) = CreateFixture();
        var metadata = production.AddPublicationMetadata(
            "Old description", ["old"], ["#old"], "prompt", null, null, "old short", null, DomainTestData.At(10));
        var titleA = production.AddTitleCandidate(metadata.Id, "Title A", "curiosity", DomainTestData.At(11));
        production.AddTitleCandidate(metadata.Id, "Title B", "how-to", DomainTestData.At(12));
        production.SelectTitleCandidate(metadata.Id, titleA.Id, DomainTestData.At(13));
        production.AddMetadataChapter(metadata.Id, 1, 0, "Intro", DomainTestData.At(14));
        var service = CreateService(channelRepository, workflowRepository);

        var updated = await service.UpdateMetadataAsync(
            production.Id, metadata.Id, "New description", ["new"], ["#new"], "new short", "social text",
            "test-user", CancellationToken.None);

        Assert.Equal(2, production.PublicationMetadataVersions.Count);
        Assert.Equal(2, updated.VersionNumber);
        Assert.Equal("New description", updated.Description);
        Assert.Equal(["new"], updated.Tags);
        Assert.Equal(2, updated.TitleCandidates.Count);
        Assert.True(updated.TitleCandidates.Single(c => c.Title == "Title A").IsSelected);
        Assert.False(updated.TitleCandidates.Single(c => c.Title == "Title B").IsSelected);
        Assert.Empty(updated.Chapters);
        Assert.Single(production.Assets.Where(a => a.Kind == ProductionAssetKind.PublicationMetadata), a => a.VersionNumber == 2);

        // The previous version remains exactly as it was.
        var previous = production.PublicationMetadataVersions.Single(m => m.VersionNumber == 1);
        Assert.Equal("Old description", previous.Description);
        Assert.Single(previous.Chapters);
    }

    [Fact]
    public async Task UpdateMetadataAsync_InvalidatesAPriorApprovalOnTheSupersededVersion()
    {
        // TASK-APPROVAL-03: editing metadata creates a new version, so an approval already granted
        // (or still pending) for the version it replaces must not be able to unblock this new one -
        // while remaining queryable/auditable rather than disappearing.
        var (channelRepository, workflowRepository, production, _) = CreateFixture();
        var metadata = production.AddPublicationMetadata(
            "Old description", ["old"], ["#old"], "prompt", null, null, "old short", null, DomainTestData.At(10));
        var titleA = production.AddTitleCandidate(metadata.Id, "Title A", "curiosity", DomainTestData.At(11));
        production.SelectTitleCandidate(metadata.Id, titleA.Id, DomainTestData.At(12));
        production.MarkMetadataReady(metadata.Id, DomainTestData.At(13));

        var approval = production.RequestApproval(ApprovalGate.Metadata, metadata.VersionNumber, "owner", DomainTestData.At(14));
        production.DecideApproval(approval.Id, ApprovalDecision.Approved, "owner", null, DomainTestData.At(15));

        var service = CreateService(channelRepository, workflowRepository);
        var updated = await service.UpdateMetadataAsync(
            production.Id, metadata.Id, "New description", ["new"], ["#new"], "new short", null,
            "test-user", CancellationToken.None);

        var reloadedApproval = production.Approvals.Single(a => a.Id == approval.Id);
        Assert.Equal(ApprovalDecision.Invalidated, reloadedApproval.Decision);
        Assert.NotEqual(metadata.VersionNumber, updated.VersionNumber);
        Assert.DoesNotContain(production.Approvals, a => a.ArtifactVersion == updated.VersionNumber);
    }

    [Fact]
    public async Task UpdateMetadataAsync_WhenTargetingAnOlderVersion_ThrowsInvalidOperation()
    {
        var (channelRepository, workflowRepository, production, _) = CreateFixture();
        var firstMetadata = production.AddPublicationMetadata(
            "v1", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(10));
        production.AddTitleCandidate(firstMetadata.Id, "Title A", "curiosity", DomainTestData.At(11));
        production.SelectTitleCandidate(firstMetadata.Id, firstMetadata.TitleCandidates.Single().Id, DomainTestData.At(12));
        production.AddPublicationMetadata("v2", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(13));
        var service = CreateService(channelRepository, workflowRepository);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.UpdateMetadataAsync(
                production.Id, firstMetadata.Id, "edited", ["tag"], ["#tag"], "short", null, "test-user", CancellationToken.None));
    }

    private (InMemoryChannelRepository ChannelRepository, InMemoryWorkflowExecutionRepository WorkflowRepository, Production Production, Script Script) CreateFixture()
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

        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowRepository = new InMemoryWorkflowExecutionRepository(production);
        return (channelRepository, workflowRepository, production, script);
    }

    private MetadataReviewService CreateService(InMemoryChannelRepository channelRepository, InMemoryWorkflowExecutionRepository workflowRepository) =>
        new(
            workflowRepository,
            channelRepository,
            new ArtifactStorageService(new LocalFileSystemAssetStorage(_storageRoot)),
            new FakeTimeProvider(DomainTestData.At(20)),
            NullLogger<MetadataReviewService>.Instance);

    public void Dispose()
    {
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }
}
