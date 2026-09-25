using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Productions;

public sealed class ThumbnailCandidate
{
    private ThumbnailCandidate()
    {
        Prompt = null!;
    }

    internal ThumbnailCandidate(Guid thumbnailId, Guid productionId, string prompt, DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        ThumbnailId = thumbnailId;
        ProductionId = productionId;
        Prompt = DomainGuard.RequiredText(prompt, nameof(prompt), 4096);
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));
        Status = ThumbnailCandidateStatus.Generating;
    }

    public Guid Id { get; private set; }
    public Guid ThumbnailId { get; private set; }
    public Guid ProductionId { get; private set; }
    public string Prompt { get; private set; }
    public Guid? AssetId { get; private set; }
    public ThumbnailCandidateStatus Status { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    internal void MarkReady(ProductionAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (asset.ProductionId != ProductionId || asset.Kind != ProductionAssetKind.Thumbnail)
        {
            throw new DomainRuleViolationException("A thumbnail candidate must reference a thumbnail asset for its production.");
        }

        if (Status != ThumbnailCandidateStatus.Generating)
        {
            throw new DomainRuleViolationException("Only a generating thumbnail candidate can become ready.");
        }

        AssetId = asset.Id;
        Status = ThumbnailCandidateStatus.Ready;
    }

    internal void MarkSelected()
    {
        if (Status != ThumbnailCandidateStatus.Ready)
        {
            throw new DomainRuleViolationException("Only a ready thumbnail candidate can be selected.");
        }

        Status = ThumbnailCandidateStatus.Selected;
    }

    internal void Unselect()
    {
        if (Status == ThumbnailCandidateStatus.Selected)
        {
            Status = ThumbnailCandidateStatus.Ready;
        }
    }

    internal void MarkFailed()
    {
        if (Status != ThumbnailCandidateStatus.Generating)
        {
            throw new DomainRuleViolationException("Only a generating thumbnail candidate can fail.");
        }

        Status = ThumbnailCandidateStatus.Failed;
    }
}
