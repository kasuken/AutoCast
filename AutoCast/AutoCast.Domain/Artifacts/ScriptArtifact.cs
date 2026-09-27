namespace AutoCast.Domain.Artifacts;

/// <summary>One narrated, one-based ordered section of a <see cref="ScriptArtifact"/>.</summary>
public sealed record ScriptSectionArtifact
{
    public required Guid Id { get; init; }

    public required int Order { get; init; }

    public required string Title { get; init; }

    public required string Narration { get; init; }

    public required string VisualDirection { get; init; }
}

/// <summary>
/// A versioned, structured narration script produced by an <c>ILLMProvider</c> from an approved topic
/// and its research. Sections must use consecutive, one-based ordering (FR-SCRIPT-02) so a later
/// scene-brief derivation (TASK-MEDIA-02) can rely on a gapless sequence.
/// </summary>
public sealed record ScriptArtifact : IArtifactDocument
{
    public required int SchemaVersion { get; init; }

    public required int VersionNumber { get; init; }

    public required string Hook { get; init; }

    public required string Intro { get; init; }

    public required IReadOnlyList<ScriptSectionArtifact> Sections { get; init; }

    public required string Conclusion { get; init; }

    public required string CallToAction { get; init; }

    public required DateTimeOffset GeneratedAtUtc { get; init; }

    /// <summary>
    /// Records how this script version was produced (TASK-CONTENT-08): the provider, model, and
    /// prompt version, so a later audit can trace a script artifact back to the exact call that
    /// generated it. <see langword="null"/> for scripts that predate this field or that were
    /// entered manually.
    /// </summary>
    public ArtifactProvenance? Provenance { get; init; }

    public static ScriptArtifact Create(
        int versionNumber,
        string hook,
        string intro,
        IReadOnlyList<ScriptSectionArtifact> sections,
        string conclusion,
        string callToAction,
        DateTimeOffset generatedAtUtc,
        ArtifactProvenance? provenance = null)
    {
        var artifact = new ScriptArtifact
        {
            SchemaVersion = 1,
            VersionNumber = versionNumber,
            Hook = hook,
            Intro = intro,
            Sections = sections,
            Conclusion = conclusion,
            CallToAction = callToAction,
            GeneratedAtUtc = generatedAtUtc,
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

        RequireText(Hook, "Hook", errors);
        RequireText(Intro, "Intro", errors);
        RequireText(Conclusion, "Conclusion", errors);
        RequireText(CallToAction, "CallToAction", errors);

        if (GeneratedAtUtc.Offset != TimeSpan.Zero)
        {
            errors.Add("GeneratedAtUtc must use the UTC offset (+00:00).");
        }

        if (Sections.Count == 0)
        {
            errors.Add("At least one script section is required.");
        }
        else
        {
            var expectedOrders = Enumerable.Range(1, Sections.Count);
            var actualOrders = Sections.Select(section => section.Order).OrderBy(order => order);
            if (!actualOrders.SequenceEqual(expectedOrders))
            {
                errors.Add("Script sections must use consecutive, one-based ordering.");
            }
        }

        Provenance?.Validate(errors, nameof(Provenance));

        if (errors.Count > 0)
        {
            throw new ArtifactContractException(errors);
        }
    }

    private static void RequireText(string value, string fieldName, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{fieldName} is required.");
        }
    }
}
