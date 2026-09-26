namespace AutoCast.Domain.Artifacts;

/// <summary>
/// Thrown when an artifact document fails structural or business-rule validation: malformed JSON,
/// an unsupported <see cref="IArtifactDocument.SchemaVersion"/>, or a violated invariant such as a
/// dangling cross-reference. Every failure is explicit rather than silently accepted or corrected.
/// </summary>
public sealed class ArtifactContractException : Exception
{
    public ArtifactContractException(IReadOnlyList<string> errors)
        : base(FormatMessage(errors))
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Count == 0)
        {
            throw new ArgumentException("At least one validation error must be provided.", nameof(errors));
        }

        Errors = errors;
    }

    /// <summary>The individual, human-readable validation errors.</summary>
    public IReadOnlyList<string> Errors { get; }

    private static string FormatMessage(IReadOnlyList<string> errors) =>
        errors is { Count: > 0 } ? string.Join(" ", errors) : "The artifact failed contract validation.";
}
