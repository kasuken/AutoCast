using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Artifacts;

/// <summary>
/// Records how an artifact came to exist: either <see cref="ContentIdeaProvenanceKind.Generated"/> by
/// a named provider/model/prompt version, or <see cref="ContentIdeaProvenanceKind.Manual"/> from an
/// operator-supplied source.
/// </summary>
/// <remarks>
/// <para>
/// <b>Prompt/version compatibility (TASK-CONTENT-08).</b> <see cref="PromptVersion"/> is an opaque,
/// per-artifact-kind string (e.g. <c>AzureOpenAiLlmProvider.TopicPromptVersion</c> = <c>"topic-v1"</c>,
/// <c>"script-v1"</c>, <c>"review-v1"</c>; <c>AzureOpenAiResearchProvider.ResearchPromptVersion</c> =
/// <c>"research-v1"</c>) that a provider adapter stamps on every artifact it produces, independent of
/// <see cref="IArtifactDocument.SchemaVersion"/> (which versions the JSON *shape*).
/// </para>
/// <para>
/// The two evolve independently and mean different things to a consumer: a <see cref="SchemaVersion"/>
/// bump is a breaking shape change every reader must handle (<c>ArtifactJsonSerializer</c> already
/// rejects an unsupported one outright). A <see cref="PromptVersion"/> bump means the *instructions*
/// given to the model changed - a narrower, backward-compatible change in practice, since the output
/// shape a version's prompt asks for stays fixed by the artifact's schema regardless of prompt
/// wording. Bump the prompt-version constant whenever a prompt's instructions change in a way that
/// could shift the distribution of outputs enough to matter for comparison across versions (for
/// example, changing what counts as a "high" severity finding, or asking for a different narration
/// pace) - not for a purely cosmetic wording tweak. Never reuse an old prompt-version string for
/// different instructions: it is the join key later analytics (AGENTS.md "quality over volume",
/// "all generated title candidates are persisted") use to compare a change's effect on output quality
/// over time, and a reused string would corrupt that comparison silently.
/// </para>
/// </remarks>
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
