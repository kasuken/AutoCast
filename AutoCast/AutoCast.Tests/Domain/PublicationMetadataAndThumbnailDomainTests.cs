using AutoCast.Domain.Channels;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;

namespace AutoCast.Tests.Domain;

/// <summary>
/// TASK-META-08: consolidated domain-level coverage for the <c>Thumbnail</c>/<c>ThumbnailCandidate</c>
/// and <c>PublicationMetadata</c>/<c>TitleCandidate</c>/<c>MetadataChapter</c> aggregates' own
/// invariants - selection/versioning/ordering rules enforced independently of any job or application
/// service, complementing the job-level tests in <c>AutoCast.Tests.Application</c>.
/// </summary>
public sealed class PublicationMetadataAndThumbnailDomainTests
{
    [Fact]
    public void SelectThumbnailCandidate_WhenCandidateIsNotReady_Throws()
    {
        var production = CreateProduction();
        var thumbnail = production.AddThumbnail("A thumbnail prompt.", DomainTestData.At(10));
        var candidate = production.AddThumbnailCandidate(thumbnail.Id, "A thumbnail prompt.", DomainTestData.At(11));

        Assert.Throws<DomainRuleViolationException>(
            () => production.SelectThumbnailCandidate(thumbnail.Id, candidate.Id, DomainTestData.At(12)));
    }

    [Fact]
    public void SelectThumbnailCandidate_WhenAnotherCandidateWasPreviouslySelected_UnselectsIt()
    {
        var production = CreateProduction();
        var thumbnail = production.AddThumbnail("A thumbnail prompt.", DomainTestData.At(10));
        var candidateA = production.AddThumbnailCandidate(thumbnail.Id, "A thumbnail prompt.", DomainTestData.At(11));
        var candidateB = production.AddThumbnailCandidate(thumbnail.Id, "A thumbnail prompt.", DomainTestData.At(12));
        var asset = MakeThumbnailAsset(production, 1, DomainTestData.At(13));
        production.MarkThumbnailCandidateReady(thumbnail.Id, candidateA.Id, asset.Id, DomainTestData.At(14));
        var assetB = MakeThumbnailAsset(production, 2, DomainTestData.At(15));
        production.MarkThumbnailCandidateReady(thumbnail.Id, candidateB.Id, assetB.Id, DomainTestData.At(16));
        production.SelectThumbnailCandidate(thumbnail.Id, candidateA.Id, DomainTestData.At(17));

        production.SelectThumbnailCandidate(thumbnail.Id, candidateB.Id, DomainTestData.At(18));

        Assert.Equal(ThumbnailCandidateStatus.Ready, thumbnail.Candidates.Single(c => c.Id == candidateA.Id).Status);
        Assert.Equal(ThumbnailCandidateStatus.Selected, thumbnail.Candidates.Single(c => c.Id == candidateB.Id).Status);
        Assert.Equal(candidateB.Id, thumbnail.SelectedCandidateId);
    }

    [Fact]
    public void FailThumbnailCandidate_ThenMarkReady_Throws()
    {
        var production = CreateProduction();
        var thumbnail = production.AddThumbnail("A thumbnail prompt.", DomainTestData.At(10));
        var candidate = production.AddThumbnailCandidate(thumbnail.Id, "A thumbnail prompt.", DomainTestData.At(11));
        production.FailThumbnailCandidate(thumbnail.Id, candidate.Id, DomainTestData.At(12));
        var asset = MakeThumbnailAsset(production, 1, DomainTestData.At(13));

        Assert.Throws<DomainRuleViolationException>(
            () => production.MarkThumbnailCandidateReady(thumbnail.Id, candidate.Id, asset.Id, DomainTestData.At(14)));
    }

    [Fact]
    public void AddTitleCandidate_WithDuplicateTitleInSameVersion_ThrowsRegardlessOfCase()
    {
        var production = CreateProduction();
        var metadata = production.AddPublicationMetadata(
            "Description", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(10));
        production.AddTitleCandidate(metadata.Id, "How Rainbows Form", "curiosity", DomainTestData.At(11));

        Assert.Throws<DomainRuleViolationException>(
            () => production.AddTitleCandidate(metadata.Id, "how rainbows form", "how-to", DomainTestData.At(12)));
    }

    [Fact]
    public void SelectTitleCandidate_WithIdFromAnotherVersion_Throws()
    {
        var production = CreateProduction();
        var metadataV1 = production.AddPublicationMetadata(
            "Description v1", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(10));
        var titleV1 = production.AddTitleCandidate(metadataV1.Id, "Title V1", "curiosity", DomainTestData.At(11));
        var metadataV2 = production.AddPublicationMetadata(
            "Description v2", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(12));

        Assert.Throws<DomainRuleViolationException>(
            () => production.SelectTitleCandidate(metadataV2.Id, titleV1.Id, DomainTestData.At(13)));
    }

    [Fact]
    public void AddMetadataChapter_WithNonAscendingStartSeconds_Throws()
    {
        var production = CreateProduction();
        var metadata = production.AddPublicationMetadata(
            "Description", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(10));
        production.AddMetadataChapter(metadata.Id, 1, 10, "Intro", DomainTestData.At(11));

        Assert.Throws<DomainRuleViolationException>(
            () => production.AddMetadataChapter(metadata.Id, 2, 5, "Earlier than the first chapter", DomainTestData.At(12)));
    }

    [Fact]
    public void AddMetadataChapter_WithDuplicateOrder_Throws()
    {
        var production = CreateProduction();
        var metadata = production.AddPublicationMetadata(
            "Description", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(10));
        production.AddMetadataChapter(metadata.Id, 1, 0, "Intro", DomainTestData.At(11));

        Assert.Throws<DomainRuleViolationException>(
            () => production.AddMetadataChapter(metadata.Id, 1, 20, "Duplicate order", DomainTestData.At(12)));
    }

    [Fact]
    public void MarkMetadataReady_WithoutASelectedTitle_Throws()
    {
        var production = CreateProduction();
        var metadata = production.AddPublicationMetadata(
            "Description", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(10));
        production.AddTitleCandidate(metadata.Id, "A Title", "curiosity", DomainTestData.At(11));

        Assert.Throws<DomainRuleViolationException>(() => production.MarkMetadataReady(metadata.Id, DomainTestData.At(12)));
    }

    [Fact]
    public void MarkMetadataReady_WithASelectedTitleAndNoChapters_Succeeds()
    {
        var production = CreateProduction();
        var metadata = production.AddPublicationMetadata(
            "Description", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(10));
        var title = production.AddTitleCandidate(metadata.Id, "A Title", "curiosity", DomainTestData.At(11));
        production.SelectTitleCandidate(metadata.Id, title.Id, DomainTestData.At(12));

        var exception = Record.Exception(() => production.MarkMetadataReady(metadata.Id, DomainTestData.At(13)));

        Assert.Null(exception);
    }

    [Fact]
    public void AddPublicationMetadata_EachCallCreatesANewAdditiveVersion()
    {
        var production = CreateProduction();
        var first = production.AddPublicationMetadata(
            "v1", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(10));
        var second = production.AddPublicationMetadata(
            "v2", ["tag"], ["#tag"], "prompt", null, null, "short", null, DomainTestData.At(11));

        Assert.Equal(1, first.VersionNumber);
        Assert.Equal(2, second.VersionNumber);
        Assert.Equal(2, production.PublicationMetadataVersions.Count);
        Assert.Equal("v1", production.PublicationMetadataVersions.Single(m => m.VersionNumber == 1).Description);
    }

    private static Production CreateProduction()
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows", "Explain refraction", "A familiar optical effect", "General audience", 600,
            ContentIdeaProvenance.Manual("editor"), DomainTestData.At(1));
        return channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));
    }

    private static ProductionAsset MakeThumbnailAsset(Production production, int versionNumber, DateTimeOffset at) =>
        production.AddAsset(
            ProductionAssetKind.Thumbnail, $"thumbnail-{versionNumber}.png", "image/png", 10, new string('a', 64),
            null, versionNumber, null, null, at);
}
