using AutoCast.Domain.Artifacts;
using AutoCast.Domain.Productions;

namespace AutoCast.Application.Metadata;

/// <summary>
/// Reconstructs the canonical <see cref="PublicationMetadataArtifact"/> view of an already-persisted
/// <see cref="PublicationMetadata"/> domain version, mirroring
/// <c>AutoCast.Application.Content.ArtifactReconstruction</c>'s pattern for topic/research/script.
/// Used both to write the canonical <c>metadata.json</c> (with domain-assigned identifiers, not the
/// provider's ephemeral ones) and to re-derive it after a later stage (e.g. TASK-META-05's chapters)
/// adds to the same version.
/// </summary>
internal static class MetadataArtifactReconstruction
{
    /// <summary>Rebuilds the <see cref="PublicationMetadataArtifact"/> view of an already-persisted <see cref="PublicationMetadata"/> version.</summary>
    public static PublicationMetadataArtifact ToArtifact(this PublicationMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        return new PublicationMetadataArtifact
        {
            SchemaVersion = 1,
            VersionNumber = metadata.VersionNumber,
            TitleCandidates = metadata.TitleCandidates
                .Select(candidate => new TitleCandidateArtifact
                {
                    Id = candidate.Id,
                    Title = candidate.Title,
                    Style = candidate.Style
                })
                .ToArray(),
            SelectedTitleCandidateId = metadata.SelectedTitleCandidateId ?? Guid.Empty,
            Description = metadata.Description,
            Tags = metadata.TagNames.ToArray(),
            Hashtags = metadata.HashtagNames.ToArray(),
            ThumbnailPrompt = metadata.ThumbnailPrompt,
            PlaylistRecommendation = metadata.PlaylistRecommendation,
            PinnedCommentDraft = metadata.PinnedCommentDraft,
            ShortDescription = metadata.ShortDescription ?? string.Empty,
            SocialPromotionText = metadata.SocialPromotionText,
            Chapters = metadata.Chapters
                .OrderBy(chapter => chapter.Order)
                .Select(chapter => new MetadataChapterArtifact
                {
                    Order = chapter.Order,
                    StartSeconds = chapter.StartSeconds,
                    Title = chapter.Title
                })
                .ToArray(),
            GeneratedAtUtc = metadata.CreatedAtUtc
        };
    }
}
