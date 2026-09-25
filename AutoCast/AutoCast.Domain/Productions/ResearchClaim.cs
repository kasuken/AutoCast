using AutoCast.Domain.Common;

namespace AutoCast.Domain.Productions;

public sealed class ResearchClaim
{
    private ResearchClaim()
    {
        Text = null!;
    }

    internal ResearchClaim(Guid researchDocumentId, string text, IEnumerable<Guid> sourceIds)
    {
        Id = Guid.NewGuid();
        ResearchDocumentId = researchDocumentId;
        Text = DomainGuard.RequiredText(text, nameof(text), 4096);
        SourceIds = sourceIds?.ToList()
            ?? throw new ArgumentNullException(nameof(sourceIds));
        if (SourceIds.Count == 0 || SourceIds.Any(sourceId => sourceId == Guid.Empty))
        {
            throw new ArgumentException("A research claim must reference at least one valid source.", nameof(sourceIds));
        }

        if (SourceIds.Distinct().Count() != SourceIds.Count)
        {
            throw new ArgumentException("A research claim cannot reference the same source more than once.", nameof(sourceIds));
        }
    }

    public Guid Id { get; private set; }
    public Guid ResearchDocumentId { get; private set; }
    public string Text { get; private set; }
    private List<Guid> SourceIds { get; set; } = [];

    public IReadOnlyCollection<Guid> ReferencedSourceIds => SourceIds.AsReadOnly();
}
