namespace AutoCast.Domain.Artifacts;

/// <summary>
/// A versioned, structured JSON artifact (topic, research, script, review, or publication metadata)
/// produced by a provider and persisted as the canonical record of a pipeline stage (see AGENTS.md
/// "Structured data over prose"). Never a Markdown blob.
/// </summary>
public interface IArtifactDocument
{
    /// <summary>The artifact schema version. Only version 1 is currently supported.</summary>
    int SchemaVersion { get; }

    /// <summary>
    /// Validates the artifact's business rules (field lengths, cross-references, ordering).
    /// </summary>
    /// <exception cref="ArtifactContractException">The artifact violates one or more rules.</exception>
    void Validate();
}
