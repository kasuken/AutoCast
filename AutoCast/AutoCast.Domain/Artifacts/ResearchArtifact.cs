namespace AutoCast.Domain.Artifacts;

/// <summary>A single research source backing one or more <see cref="ResearchClaimArtifact"/> claims.</summary>
public sealed record ResearchSourceArtifact
{
    public required Guid Id { get; init; }

    public required string Url { get; init; }

    public required string Title { get; init; }

    public required string Publisher { get; init; }

    public DateOnly? PublishedOn { get; init; }

    public string? Author { get; init; }

    public required DateTimeOffset RetrievedAtUtc { get; init; }

    public required IReadOnlyList<string> Facts { get; init; }

    public IReadOnlyList<string> Statistics { get; init; } = [];

    public IReadOnlyList<string> Quotes { get; init; } = [];
}

/// <summary>A factual claim grounded in one or more <see cref="ResearchSourceArtifact"/> sources.</summary>
public sealed record ResearchClaimArtifact
{
    public required Guid Id { get; init; }

    public required string Text { get; init; }

    public required IReadOnlyList<Guid> SourceIds { get; init; }
}

/// <summary>
/// A versioned, structured research document produced by an <c>IResearchProvider</c>. Every claim
/// must be traceable to at least one source in the same document (FR-RESEARCH-02) so hallucinated or
/// unsupported claims fail validation rather than reaching the script writer.
/// </summary>
public sealed record ResearchArtifact : IArtifactDocument
{
    public required int SchemaVersion { get; init; }

    public required int VersionNumber { get; init; }

    public required string Summary { get; init; }

    public required DateTimeOffset GeneratedAtUtc { get; init; }

    public required IReadOnlyList<ResearchSourceArtifact> Sources { get; init; }

    public required IReadOnlyList<ResearchClaimArtifact> Claims { get; init; }

    public IReadOnlyList<string> Counterarguments { get; init; } = [];

    /// <summary>
    /// Records how this research document was produced (TASK-CONTENT-08): the provider, model, and
    /// prompt version, so a later audit can trace a research artifact back to the exact call that
    /// generated it. <see langword="null"/> for research documents that predate this field or that
    /// were entered manually.
    /// </summary>
    public ArtifactProvenance? Provenance { get; init; }

    public static ResearchArtifact Create(
        int versionNumber,
        string summary,
        DateTimeOffset generatedAtUtc,
        IReadOnlyList<ResearchSourceArtifact> sources,
        IReadOnlyList<ResearchClaimArtifact> claims,
        IReadOnlyList<string>? counterarguments = null,
        ArtifactProvenance? provenance = null)
    {
        var artifact = new ResearchArtifact
        {
            SchemaVersion = 1,
            VersionNumber = versionNumber,
            Summary = summary,
            GeneratedAtUtc = generatedAtUtc,
            Sources = sources,
            Claims = claims,
            Counterarguments = counterarguments ?? [],
            Provenance = provenance
        };
        artifact.Validate();
        return artifact;
    }

    public void Validate()
    {
        var errors = new List<string>();

        if (VersionNumber <= 0)
        {
            errors.Add("VersionNumber must be greater than zero.");
        }

        if (string.IsNullOrWhiteSpace(Summary))
        {
            errors.Add("Summary is required.");
        }
        else if (Summary.Length > 4096)
        {
            errors.Add("Summary cannot exceed 4096 characters.");
        }

        if (GeneratedAtUtc.Offset != TimeSpan.Zero)
        {
            errors.Add("GeneratedAtUtc must use the UTC offset (+00:00).");
        }

        if (Sources.Count == 0)
        {
            errors.Add("At least one source is required.");
        }

        var sourceIds = new HashSet<Guid>();
        foreach (var source in Sources)
        {
            if (!sourceIds.Add(source.Id))
            {
                errors.Add($"Source {source.Id} is duplicated.");
            }
        }

        if (Claims.Count == 0)
        {
            errors.Add("At least one claim is required.");
        }

        foreach (var claim in Claims)
        {
            if (claim.SourceIds.Count == 0 || !claim.SourceIds.All(sourceIds.Contains))
            {
                errors.Add(
                    $"Claim {claim.Id} sourceIds must reference one or more sources that exist in this research document.");
            }
        }

        Provenance?.Validate(errors, nameof(Provenance));

        if (errors.Count > 0)
        {
            throw new ArtifactContractException(errors);
        }
    }
}
