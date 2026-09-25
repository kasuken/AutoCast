using AutoCast.Domain.Common;

namespace AutoCast.Domain.Productions;

public sealed class Thumbnail
{
    private Thumbnail()
    {
        Prompt = null!;
    }

    internal Thumbnail(Guid productionId, int versionNumber, string prompt, DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        ProductionId = productionId;
        VersionNumber = DomainGuard.Positive(versionNumber, nameof(versionNumber));
        Prompt = DomainGuard.RequiredText(prompt, nameof(prompt), 4096);
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));
    }

    public Guid Id { get; private set; }
    public Guid ProductionId { get; private set; }
    public int VersionNumber { get; private set; }
    public string Prompt { get; private set; }
    public Guid? SelectedCandidateId { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    private List<ThumbnailCandidate> CandidateEntries { get; set; } = [];

    public IReadOnlyCollection<ThumbnailCandidate> Candidates => CandidateEntries.AsReadOnly();

    internal ThumbnailCandidate AddCandidate(string prompt, DateTimeOffset createdAtUtc)
    {
        var candidate = new ThumbnailCandidate(Id, ProductionId, prompt, createdAtUtc);
        CandidateEntries.Add(candidate);
        return candidate;
    }

    internal ThumbnailCandidate GetCandidate(Guid candidateId) =>
        CandidateEntries.SingleOrDefault(candidate => candidate.Id == candidateId)
        ?? throw new DomainRuleViolationException("The thumbnail candidate does not belong to this thumbnail.");

    internal void SelectCandidate(Guid candidateId)
    {
        var candidate = GetCandidate(candidateId);
        if (candidate.Status != Enums.ThumbnailCandidateStatus.Ready)
        {
            throw new DomainRuleViolationException("Only a ready thumbnail candidate can be selected.");
        }

        foreach (var current in CandidateEntries)
        {
            current.Unselect();
        }

        candidate.MarkSelected();
        SelectedCandidateId = candidate.Id;
    }
}
