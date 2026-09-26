using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Artifacts;

/// <summary>
/// Records how an artifact came to exist: either <see cref="ContentIdeaProvenanceKind.Generated"/> by
/// a named provider/model/prompt version, or <see cref="ContentIdeaProvenanceKind.Manual"/> from an
/// operator-supplied source.
/// </summary>
public sealed record ArtifactProvenance
{
    public required ContentIdeaProvenanceKind Kind { get; init; }

    /// <summary>The operator-supplied origin; required when <see cref="Kind"/> is <c>Manual</c>.</summary>
    public string? Source { get; init; }

    /// <summary>The generating provider's name; required when <see cref="Kind"/> is <c>Generated</c>.</summary>
    public string? ProviderName { get; init; }

    /// <summary>The generating model identifier; required when <see cref="Kind"/> is <c>Generated</c>.</summary>
    public string? Model { get; init; }

    /// <summary>The prompt version used; required when <see cref="Kind"/> is <c>Generated</c>.</summary>
    public string? PromptVersion { get; init; }

    internal void Validate(List<string> errors, string parameterName)
    {
        switch (Kind)
        {
            case ContentIdeaProvenanceKind.Generated:
                if (string.IsNullOrWhiteSpace(ProviderName))
                {
                    errors.Add($"{parameterName}.ProviderName is required when Kind is Generated.");
                }

                if (string.IsNullOrWhiteSpace(Model))
                {
                    errors.Add($"{parameterName}.Model is required when Kind is Generated.");
                }

                if (string.IsNullOrWhiteSpace(PromptVersion))
                {
                    errors.Add($"{parameterName}.PromptVersion is required when Kind is Generated.");
                }

                break;

            case ContentIdeaProvenanceKind.Manual:
                if (string.IsNullOrWhiteSpace(Source))
                {
                    errors.Add($"{parameterName}.Source is required when Kind is Manual.");
                }

                break;
        }
    }
}
