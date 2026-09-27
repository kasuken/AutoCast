using AutoCast.Domain.Artifacts;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage; // ProductionAssetPathBuilder (referenced in XML docs below)

namespace AutoCast.Application.Storage;

/// <summary>The result of a successful <see cref="IArtifactStorage.PersistAsync{TArtifact}"/> call.</summary>
public sealed record ArtifactPersistResult
{
    /// <summary>Whether the artifact JSON was newly written or an identical version already existed (checksum-idempotent retry, TASK-STORAGE-03).</summary>
    public required AssetUploadOutcome Outcome { get; init; }

    /// <summary>The canonical path the artifact was written to.</summary>
    public required string CanonicalPath { get; init; }

    /// <summary>The SHA-256 checksum (lowercase hex) of the serialized artifact JSON.</summary>
    public required string Sha256Checksum { get; init; }

    /// <summary>The size, in bytes, of the serialized artifact JSON.</summary>
    public required long SizeBytes { get; init; }
}

/// <summary>
/// A small typed layer over <see cref="IAssetStorage"/> (TASK-STORAGE-01/03) and
/// <see cref="ArtifactJsonSerializer"/> that persists and reads back structured JSON artifacts
/// (topic, research, script, script review, publication metadata) at their canonical path
/// (TASK-STORAGE-04), per AGENTS.md's "structured data over prose" convention.
/// </summary>
/// <remarks>
/// This layer intentionally does not build canonical paths itself: the caller supplies one (built
/// with <see cref="ProductionAssetPathBuilder"/>), keeping path policy in a single place and this
/// layer purely about the JSON serialize/upload and download/deserialize round trip.
/// </remarks>
public interface IArtifactStorage
{
    /// <summary>
    /// Serializes <paramref name="artifact"/> to canonical JSON and uploads it to
    /// <paramref name="canonicalPath"/>. A retry that re-uploads byte-identical JSON reuses the
    /// existing blob (TASK-STORAGE-03); re-uploading a different artifact at a path that already
    /// holds different content fails explicitly rather than overwriting it - callers must write a
    /// new version to a different canonical path instead.
    /// </summary>
    /// <typeparam name="TArtifact">The artifact document type.</typeparam>
    /// <param name="canonicalPath">The canonical path to write to (see <see cref="ProductionAssetPathBuilder"/>).</param>
    /// <param name="artifact">The artifact to persist.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>A successful outcome describing the persisted artifact's checksum and size, or a failed outcome.</returns>
    Task<ProviderOutcome<ArtifactPersistResult>> PersistAsync<TArtifact>(
        string canonicalPath,
        TArtifact artifact,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
        where TArtifact : IArtifactDocument;

    /// <summary>
    /// Downloads the JSON at <paramref name="canonicalPath"/>, verifies it against
    /// <paramref name="expectedSha256Checksum"/>, and deserializes and validates it as
    /// <typeparamref name="TArtifact"/>.
    /// </summary>
    /// <typeparam name="TArtifact">The artifact document type expected at this path.</typeparam>
    /// <param name="canonicalPath">The canonical path to read from.</param>
    /// <param name="expectedSha256Checksum">The checksum recorded on the owning <c>ProductionAsset</c>.</param>
    /// <param name="options">The call timeout and correlation identifier.</param>
    /// <param name="cancellationToken">A token to cancel the call.</param>
    /// <returns>
    /// A successful outcome with the deserialized, validated artifact, or a failed outcome - which
    /// includes a checksum mismatch (content corruption) and a schema/business-rule violation
    /// raised by <see cref="ArtifactJsonSerializer.Deserialize{TArtifact}"/>
    /// (<see cref="ArtifactContractException"/>): both are surfaced explicitly rather than swallowed.
    /// </returns>
    Task<ProviderOutcome<TArtifact>> ReadAsync<TArtifact>(
        string canonicalPath,
        string expectedSha256Checksum,
        ProviderCallOptions options,
        CancellationToken cancellationToken)
        where TArtifact : class, IArtifactDocument;
}
