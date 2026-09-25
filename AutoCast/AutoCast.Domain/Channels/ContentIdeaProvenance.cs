using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Channels;

public sealed class ContentIdeaProvenance
{
    private ContentIdeaProvenance()
    {
    }

    private ContentIdeaProvenance(
        ContentIdeaProvenanceKind kind,
        string? source,
        string? providerName,
        string? model,
        string? promptVersion,
        DateTimeOffset? generatedAtUtc)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        Kind = kind;
        Source = DomainGuard.OptionalText(source, nameof(source), 512);
        ProviderName = DomainGuard.OptionalText(providerName, nameof(providerName), 128);
        Model = DomainGuard.OptionalText(model, nameof(model), 128);
        PromptVersion = DomainGuard.OptionalText(promptVersion, nameof(promptVersion), 128);
        GeneratedAtUtc = generatedAtUtc is null
            ? null
            : DomainGuard.Utc(generatedAtUtc.Value, nameof(generatedAtUtc));

        if (kind == ContentIdeaProvenanceKind.Generated &&
            (ProviderName is null || Model is null || PromptVersion is null || GeneratedAtUtc is null))
        {
            throw new ArgumentException(
                "Generated ideas require provider, model, prompt version, and UTC generation time.");
        }
    }

    public ContentIdeaProvenanceKind Kind { get; private set; }
    public string? Source { get; private set; }
    public string? ProviderName { get; private set; }
    public string? Model { get; private set; }
    public string? PromptVersion { get; private set; }
    public DateTimeOffset? GeneratedAtUtc { get; private set; }

    public static ContentIdeaProvenance Manual(string source) =>
        new(ContentIdeaProvenanceKind.Manual, source, null, null, null, null);

    public static ContentIdeaProvenance Generated(
        string providerName,
        string model,
        string promptVersion,
        DateTimeOffset generatedAtUtc) =>
        new(
            ContentIdeaProvenanceKind.Generated,
            null,
            providerName,
            model,
            promptVersion,
            generatedAtUtc);
}
