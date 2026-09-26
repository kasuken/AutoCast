namespace AutoCast.Domain.Artifacts;

/// <summary>
/// A versioned, structured content idea produced by an <c>ILLMProvider</c> (or entered manually) that
/// becomes a <c>ContentIdea</c> once accepted.
/// </summary>
public sealed record TopicArtifact : IArtifactDocument
{
    public required int SchemaVersion { get; init; }

    public required int ArtifactVersion { get; init; }

    public required string Topic { get; init; }

    public required string Angle { get; init; }

    public required string TargetAudience { get; init; }

    public required string Rationale { get; init; }

    public required int ExpectedDurationSeconds { get; init; }

    public required DateTimeOffset CreatedAtUtc { get; init; }

    public required ArtifactProvenance Provenance { get; init; }

    public static TopicArtifact Create(
        string topic,
        string angle,
        string targetAudience,
        string rationale,
        int expectedDurationSeconds,
        DateTimeOffset createdAtUtc,
        ArtifactProvenance provenance,
        int artifactVersion = 1)
    {
        var artifact = new TopicArtifact
        {
            SchemaVersion = 1,
            ArtifactVersion = artifactVersion,
            Topic = topic,
            Angle = angle,
            TargetAudience = targetAudience,
            Rationale = rationale,
            ExpectedDurationSeconds = expectedDurationSeconds,
            CreatedAtUtc = createdAtUtc,
            Provenance = provenance
        };
        artifact.Validate();
        return artifact;
    }

    public void Validate()
    {
        var errors = new List<string>();

        if (ArtifactVersion <= 0)
        {
            errors.Add("ArtifactVersion must be greater than zero.");
        }

        ValidateText(Topic, "Topic", 512, errors);
        ValidateText(Angle, "Angle", 1024, errors);
        ValidateText(TargetAudience, "TargetAudience", 512, errors);
        ValidateText(Rationale, "Rationale", 1024, errors);

        if (ExpectedDurationSeconds <= 0)
        {
            errors.Add("ExpectedDurationSeconds must be greater than zero.");
        }

        if (CreatedAtUtc.Offset != TimeSpan.Zero)
        {
            errors.Add("CreatedAtUtc must use the UTC offset (+00:00).");
        }

        Provenance.Validate(errors, nameof(Provenance));

        if (errors.Count > 0)
        {
            throw new ArtifactContractException(errors);
        }
    }

    private static void ValidateText(string value, string fieldName, int maximumLength, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{fieldName} is required.");
            return;
        }

        if (value.Length > maximumLength)
        {
            errors.Add($"{fieldName} cannot exceed {maximumLength} characters.");
        }
    }
}
