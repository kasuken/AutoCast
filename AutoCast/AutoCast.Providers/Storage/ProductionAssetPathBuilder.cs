using AutoCast.Domain.Enums;

namespace AutoCast.Providers.Storage;

/// <summary>
/// Builds canonical, validated Blob Storage keys for Production assets under
/// <c>channels/{channelId}/productions/{productionId}/</c> (AGENTS.md "Asset storage"), pure and
/// side-effect free so it can be unit tested without any storage dependency.
/// </summary>
/// <remarks>
/// <para>
/// <b>Filenames.</b> AGENTS.md names exact canonical filenames (<c>topic.json</c>,
/// <c>research.json</c>, <c>script.json</c>, <c>narration.mp3</c>, <c>video.mp4</c>,
/// <c>thumbnail.png</c>, <c>captions.srt</c>, <c>metadata.json</c>); <see cref="ProductionAssetKind.SceneClip"/>
/// uses the <c>scenes/{sceneId}.mp4</c> convention this task calls out as an example.
/// </para>
/// <para>
/// <b>Versioning (DISC-04).</b> DISC-04 requires that a superseded artifact version is written to
/// an <i>additional</i> key, never overwriting an earlier one in place. Rather than overwrite the
/// bare canonical filename when a new version is accepted, only the first version
/// (<c>versionNumber == 1</c>) is written at the bare canonical filename; every later version is
/// written under a sibling <c>versions/</c> path with the version number embedded in the filename
/// (e.g. <c>versions/script.v2.json</c>, <c>versions/scenes/{sceneId}.v2.mp4</c>). Because every
/// version therefore has its own distinct key, TASK-STORAGE-03's checksum-idempotent upload can
/// never confuse one version's content for another's, and "which version is current" stays purely a
/// domain-layer fact (<c>ProductionAsset.VersionNumber</c> / <c>ReplacesAssetId</c>) that a retention
/// sweep (a later epic) reads rather than infers from path shape.
/// </para>
/// <para>
/// <b>Path shape.</b> Returned keys never start with <c>/</c>: Azure Blob Storage blob names are
/// conventionally written without a leading slash (AGENTS.md's <c>/channels/{channelId}/...</c> is
/// the logical prefix shown for readability, not a literal blob-name requirement). Every returned
/// key is built only from fixed literal segments and <see cref="Guid"/> values formatted as
/// lowercase, dash-separated hex via <see cref="Guid.ToString(string?)"/> with the <c>"D"</c> format
/// - which can never contain <c>..</c>, <c>?</c>, <c>#</c>, backslashes, or credential-bearing user
/// info - so every key this class returns always satisfies <c>ProductionAsset</c>'s URI validation
/// and can never escape its channel/production prefix (path traversal, and therefore cross-channel
/// access via a crafted path, is structurally impossible rather than merely filtered).
/// </para>
/// </remarks>
public static class ProductionAssetPathBuilder
{
    /// <summary>
    /// Builds the canonical key for <paramref name="kind"/>'s <paramref name="versionNumber"/> under
    /// the given channel and production.
    /// </summary>
    /// <param name="channelId">The owning channel; must not be <see cref="Guid.Empty"/>.</param>
    /// <param name="productionId">The owning production; must not be <see cref="Guid.Empty"/>.</param>
    /// <param name="kind">
    /// The asset kind. <see cref="ProductionAssetKind.Other"/> is not supported here: it has no
    /// fixed canonical filename, so callers use <see cref="BuildOtherPath"/> instead.
    /// </param>
    /// <param name="versionNumber">The 1-based version number; must be positive.</param>
    /// <param name="sceneId">
    /// The scene identifier; required (and only valid) when <paramref name="kind"/> is
    /// <see cref="ProductionAssetKind.SceneClip"/>, mirroring <c>Production.AddAsset</c>'s invariant.
    /// </param>
    /// <returns>A canonical, traversal-safe storage key.</returns>
    public static string Build(
        Guid channelId,
        Guid productionId,
        ProductionAssetKind kind,
        int versionNumber = 1,
        Guid? sceneId = null)
    {
        var prefix = ValidatedPrefix(channelId, productionId);
        ValidateVersion(versionNumber);
        var fileName = CanonicalFileName(kind, sceneId);

        return versionNumber == 1
            ? $"{prefix}/{fileName}"
            : $"{prefix}/versions/{VersionedFileName(fileName, versionNumber)}";
    }

    /// <summary>
    /// Builds the canonical key for a <see cref="ProductionAssetKind.Other"/> asset, whose file name
    /// has no fixed canonical form and must be supplied by the caller.
    /// </summary>
    /// <param name="channelId">The owning channel; must not be <see cref="Guid.Empty"/>.</param>
    /// <param name="productionId">The owning production; must not be <see cref="Guid.Empty"/>.</param>
    /// <param name="fileName">
    /// A single path segment (no <c>/</c>, no <c>..</c>) naming the file, e.g. <c>notes.txt</c>.
    /// </param>
    /// <param name="versionNumber">The 1-based version number; must be positive.</param>
    /// <returns>A canonical, traversal-safe storage key.</returns>
    public static string BuildOtherPath(Guid channelId, Guid productionId, string fileName, int versionNumber = 1)
    {
        var prefix = ValidatedPrefix(channelId, productionId);
        ValidateVersion(versionNumber);
        var safeFileName = ValidateFileNameSegment(fileName);

        return versionNumber == 1
            ? $"{prefix}/{safeFileName}"
            : $"{prefix}/versions/{VersionedFileName(safeFileName, versionNumber)}";
    }

    private static string ValidatedPrefix(Guid channelId, Guid productionId)
    {
        if (channelId == Guid.Empty)
        {
            throw new ArgumentException("A channel identifier is required to build a canonical asset path.", nameof(channelId));
        }

        if (productionId == Guid.Empty)
        {
            throw new ArgumentException("A production identifier is required to build a canonical asset path.", nameof(productionId));
        }

        return $"channels/{channelId:D}/productions/{productionId:D}";
    }

    private static void ValidateVersion(int versionNumber)
    {
        if (versionNumber <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(versionNumber), versionNumber, "The version number must be greater than zero.");
        }
    }

    private static string CanonicalFileName(ProductionAssetKind kind, Guid? sceneId)
    {
        if (kind == ProductionAssetKind.SceneClip)
        {
            if (sceneId is not { } id || id == Guid.Empty)
            {
                throw new ArgumentException(
                    "A non-empty scene identifier is required to build a scene-clip asset path.", nameof(sceneId));
            }

            return $"scenes/{id:D}.mp4";
        }

        if (sceneId is not null)
        {
            throw new ArgumentException(
                "Only scene-clip assets can be linked to a scene.", nameof(sceneId));
        }

        return kind switch
        {
            ProductionAssetKind.Topic => "topic.json",
            ProductionAssetKind.Research => "research.json",
            ProductionAssetKind.Script => "script.json",
            ProductionAssetKind.Narration => "narration.mp3",
            ProductionAssetKind.FinalVideo => "video.mp4",
            ProductionAssetKind.Thumbnail => "thumbnail.png",
            ProductionAssetKind.Captions => "captions.srt",
            ProductionAssetKind.PublicationMetadata => "metadata.json",
            ProductionAssetKind.Other => throw new ArgumentException(
                $"{nameof(ProductionAssetKind.Other)} has no fixed canonical filename; use {nameof(BuildOtherPath)} instead.",
                nameof(kind)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported production asset kind.")
        };
    }

    private static string VersionedFileName(string fileName, int versionNumber)
    {
        var separator = fileName.LastIndexOf('/');
        var directory = separator >= 0 ? fileName[..(separator + 1)] : string.Empty;
        var leaf = separator >= 0 ? fileName[(separator + 1)..] : fileName;

        var extensionIndex = leaf.LastIndexOf('.');
        return extensionIndex > 0
            ? $"{directory}{leaf[..extensionIndex]}.v{versionNumber}{leaf[extensionIndex..]}"
            : $"{directory}{leaf}.v{versionNumber}";
    }

    private static string ValidateFileNameSegment(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException("A file name is required.", nameof(fileName));
        }

        var trimmed = fileName.Trim();
        if (trimmed.Contains('/', StringComparison.Ordinal) ||
            trimmed.Contains('\\', StringComparison.Ordinal) ||
            trimmed.Contains("..", StringComparison.Ordinal) ||
            trimmed.Contains('?', StringComparison.Ordinal) ||
            trimmed.Contains('#', StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "The file name must be a single path segment without traversal or reserved URI characters.", nameof(fileName));
        }

        return trimmed;
    }
}
