using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Productions;

public sealed class ResearchDocument
{
    private ResearchDocument()
    {
        Summary = null!;
    }

    internal ResearchDocument(Guid productionId, int versionNumber, string summary, DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        ProductionId = productionId;
        VersionNumber = DomainGuard.Positive(versionNumber, nameof(versionNumber));
        Summary = DomainGuard.RequiredText(summary, nameof(summary), 16_384);
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));
        Status = ResearchDocumentStatus.Draft;
    }

    public Guid Id { get; private set; }
    public Guid ProductionId { get; private set; }
    public int VersionNumber { get; private set; }
    public string Summary { get; private set; }
    public ResearchDocumentStatus Status { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    private List<ResearchSource> SourceEntries { get; set; } = [];
    private List<ResearchClaim> ClaimEntries { get; set; } = [];
    private List<string> Counterarguments { get; set; } = [];

    public IReadOnlyCollection<ResearchSource> Sources => SourceEntries.AsReadOnly();
    public IReadOnlyCollection<ResearchClaim> Claims => ClaimEntries.AsReadOnly();
    public IReadOnlyCollection<string> CounterargumentTexts => Counterarguments.AsReadOnly();

    internal void AddSource(ResearchSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.ResearchDocumentId != Id)
        {
            throw new DomainRuleViolationException("A research source must belong to this research document.");
        }

        if (SourceEntries.Any(existing => existing.Id == source.Id))
        {
            throw new DomainRuleViolationException("A research source cannot be added more than once.");
        }

        EnsureDraft();
        SourceEntries.Add(source);
    }

    internal void AddClaim(ResearchClaim claim)
    {
        ArgumentNullException.ThrowIfNull(claim);
        if (claim.ResearchDocumentId != Id)
        {
            throw new DomainRuleViolationException("A research claim must belong to this research document.");
        }

        if (ClaimEntries.Any(existing => existing.Id == claim.Id))
        {
            throw new DomainRuleViolationException("A research claim cannot be added more than once.");
        }

        EnsureDraft();
        if (claim.ReferencedSourceIds.Any(sourceId => SourceEntries.All(source => source.Id != sourceId)))
        {
            throw new DomainRuleViolationException("Every research claim source must belong to this document.");
        }

        ClaimEntries.Add(claim);
    }

    internal void AddCounterargument(string counterargument)
    {
        EnsureDraft();
        Counterarguments.Add(DomainGuard.RequiredText(counterargument, nameof(counterargument), 4096));
    }

    internal void MarkReady()
    {
        EnsureDraft();
        if (SourceEntries.Count == 0 || ClaimEntries.Count == 0 || Counterarguments.Count == 0)
        {
            throw new DomainRuleViolationException(
                "Ready research requires sources, sourced claims, and counterarguments.");
        }

        var sourceIds = SourceEntries.Select(source => source.Id).ToHashSet();
        if (ClaimEntries.Any(claim =>
                claim.ReferencedSourceIds.Count == 0 ||
                claim.ReferencedSourceIds.Any(sourceId => !sourceIds.Contains(sourceId))))
        {
            throw new DomainRuleViolationException("Research claims must reference sources in this document.");
        }

        if (SourceEntries.Any(source => source.FactTexts.Count == 0 &&
                                        source.StatisticalClaims.Count == 0 &&
                                        source.QuoteTexts.Count == 0))
        {
            throw new DomainRuleViolationException("Every research source must include at least one fact, statistic, or quote.");
        }

        Status = ResearchDocumentStatus.Ready;
    }

    private void EnsureDraft()
    {
        if (Status != ResearchDocumentStatus.Draft)
        {
            throw new DomainRuleViolationException("A ready research document is immutable.");
        }
    }
}
