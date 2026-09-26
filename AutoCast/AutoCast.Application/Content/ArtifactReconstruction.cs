using AutoCast.Domain.Artifacts;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;

namespace AutoCast.Application.Content;

/// <summary>
/// Reconstructs the ephemeral provider-facing <see cref="IArtifactDocument"/> shapes
/// (<see cref="TopicArtifact"/>, <see cref="ResearchArtifact"/>) from the persisted, normalized
/// domain entities (<see cref="ContentIdea"/>, <see cref="ResearchDocument"/>) that a content job
/// loads from the <c>Production</c>/<c>Channel</c> aggregates. Provider request DTOs
/// (<c>ScriptGenerationRequest</c>, <c>ScriptReviewRequest</c>) are defined against the artifact
/// contracts, not the relational entities, so a job feeding an already-persisted idea or research
/// document back into a later provider call needs to rebuild the artifact view first.
/// </summary>
internal static class ArtifactReconstruction
{
    /// <summary>Rebuilds the <see cref="TopicArtifact"/> view of an already-persisted <see cref="ContentIdea"/>.</summary>
    public static TopicArtifact ToArtifact(this ContentIdea idea)
    {
        ArgumentNullException.ThrowIfNull(idea);
        return TopicArtifact.Create(
            idea.Topic,
            idea.Angle,
            idea.TargetAudience,
            idea.Rationale,
            idea.ExpectedDurationSeconds,
            idea.CreatedAtUtc,
            idea.Provenance.ToArtifactProvenance(),
            artifactVersion: 1);
    }

    /// <summary>Rebuilds the <see cref="ResearchArtifact"/> view of an already-persisted, ready <see cref="ResearchDocument"/>.</summary>
    public static ResearchArtifact ToArtifact(this ResearchDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var sourceIdBySource = document.Sources.ToDictionary(source => source, source => source.Id);
        return ResearchArtifact.Create(
            document.VersionNumber,
            document.Summary,
            document.CreatedAtUtc,
            document.Sources
                .Select(source => new ResearchSourceArtifact
                {
                    Id = source.Id,
                    Url = source.Url,
                    Title = source.Title,
                    Publisher = source.Publisher,
                    PublishedOn = source.PublishedOn,
                    Author = source.Author,
                    RetrievedAtUtc = source.RetrievedAtUtc,
                    Facts = source.FactTexts.ToArray(),
                    Statistics = source.StatisticalClaims.ToArray(),
                    Quotes = source.QuoteTexts.ToArray()
                })
                .ToArray(),
            document.Claims
                .Select(claim => new ResearchClaimArtifact
                {
                    Id = claim.Id,
                    Text = claim.Text,
                    SourceIds = claim.ReferencedSourceIds.ToArray()
                })
                .ToArray(),
            document.CounterargumentTexts.ToArray());
    }

    /// <summary>Rebuilds the <see cref="ScriptArtifact"/> view of an already-persisted <see cref="Script"/> version.</summary>
    public static ScriptArtifact ToArtifact(this Script script)
    {
        ArgumentNullException.ThrowIfNull(script);
        return ScriptArtifact.Create(
            script.VersionNumber,
            script.Hook,
            script.Intro,
            script.Sections
                .OrderBy(section => section.Order)
                .Select(section => new ScriptSectionArtifact
                {
                    Id = section.Id,
                    Order = section.Order,
                    Title = section.Title,
                    Narration = section.Narration,
                    VisualDirection = section.VisualDirection
                })
                .ToArray(),
            script.Conclusion,
            script.CallToAction,
            script.CreatedAtUtc);
    }

    private static ArtifactProvenance ToArtifactProvenance(this ContentIdeaProvenance provenance) =>
        provenance.Kind switch
        {
            ContentIdeaProvenanceKind.Generated => new ArtifactProvenance
            {
                Kind = ContentIdeaProvenanceKind.Generated,
                ProviderName = provenance.ProviderName,
                Model = provenance.Model,
                PromptVersion = provenance.PromptVersion
            },
            _ => new ArtifactProvenance
            {
                Kind = ContentIdeaProvenanceKind.Manual,
                Source = provenance.Source ?? "manual"
            }
        };
}
