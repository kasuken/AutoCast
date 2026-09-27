using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Productions;

public sealed class ProductionAsset
{
    private ProductionAsset()
    {
        Uri = null!;
        MediaType = null!;
        Sha256Checksum = null!;
    }

    internal ProductionAsset(
        Guid productionId,
        ProductionAssetKind kind,
        string uri,
        string mediaType,
        long sizeBytes,
        string sha256Checksum,
        Guid? producingWorkflowStepId,
        int versionNumber,
        Guid? replacesAssetId,
        Guid? sceneId,
        DateTimeOffset createdAtUtc,
        int? durationSeconds = null)
    {
        Id = Guid.NewGuid();
        ProductionId = productionId;
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        Kind = kind;
        Uri = ValidateUri(uri);
        MediaType = ValidateMediaType(mediaType);
        SizeBytes = DomainGuard.Positive(sizeBytes, nameof(sizeBytes));
        Sha256Checksum = ValidateChecksum(sha256Checksum);
        ProducingWorkflowStepId = producingWorkflowStepId;
        VersionNumber = DomainGuard.Positive(versionNumber, nameof(versionNumber));
        if (replacesAssetId == Id)
        {
            throw new ArgumentException("An asset cannot replace itself.", nameof(replacesAssetId));
        }

        ReplacesAssetId = replacesAssetId;
        SceneId = sceneId;
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));
        if (durationSeconds is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(durationSeconds), durationSeconds, "The duration cannot be negative.");
        }

        DurationSeconds = durationSeconds;
    }

    public Guid Id { get; private set; }
    public Guid ProductionId { get; private set; }
    public ProductionAssetKind Kind { get; private set; }
    public string Uri { get; private set; }
    public string MediaType { get; private set; }
    public long SizeBytes { get; private set; }
    public string Sha256Checksum { get; private set; }
    public Guid? ProducingWorkflowStepId { get; private set; }
    public int VersionNumber { get; private set; }
    public Guid? ReplacesAssetId { get; private set; }
    public Guid? SceneId { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    /// <summary>
    /// The asset's playback duration in whole seconds, when it represents time-based media (e.g. a
    /// <see cref="ProductionAssetKind.Narration"/> or <see cref="ProductionAssetKind.FinalVideo"/>
    /// asset); <see langword="null"/> for a non-time-based asset or when not recorded. This is the
    /// authoritative source for downstream timing (e.g. TASK-META-06 caption generation uses a
    /// narration asset's recorded duration) rather than a pre-render estimate.
    /// </summary>
    public int? DurationSeconds { get; private set; }

    private static string ValidateUri(string uri)
    {
        var value = DomainGuard.RequiredText(uri, nameof(uri), 2048);
        if (value.Contains('?') || value.Contains('#') || value.Contains('\\'))
        {
            throw new ArgumentException("An asset URI cannot contain credentials, query parameters, or fragments.", nameof(uri));
        }

        if (System.Uri.TryCreate(value, UriKind.Absolute, out var absoluteUri))
        {
            if ((absoluteUri.Scheme != System.Uri.UriSchemeHttp &&
                 absoluteUri.Scheme != System.Uri.UriSchemeHttps) ||
                !string.IsNullOrEmpty(absoluteUri.UserInfo))
            {
                throw new ArgumentException("An absolute asset URI must use HTTP or HTTPS without user information.", nameof(uri));
            }

            return absoluteUri.AbsoluteUri;
        }

        if (value.StartsWith("../", StringComparison.Ordinal) || value.StartsWith("..\\", StringComparison.Ordinal))
        {
            throw new ArgumentException("An asset path cannot escape its canonical storage prefix.", nameof(uri));
        }

        return value;
    }

    private static string ValidateMediaType(string mediaType)
    {
        var value = DomainGuard.RequiredText(mediaType, nameof(mediaType), 128);
        var separator = value.IndexOf('/');
        if (separator <= 0 ||
            separator == value.Length - 1 ||
            value.IndexOf('/', separator + 1) >= 0 ||
            value.Any(char.IsWhiteSpace))
        {
            throw new ArgumentException("A valid type/subtype media type is required.", nameof(mediaType));
        }

        return value.ToLowerInvariant();
    }

    private static string ValidateChecksum(string checksum)
    {
        var value = DomainGuard.RequiredText(checksum, nameof(checksum), 64);
        if (value.Length != 64 || value.Any(character => !System.Uri.IsHexDigit(character)))
        {
            throw new ArgumentException("The asset checksum must be a 64-character SHA-256 hexadecimal value.", nameof(checksum));
        }

        return value.ToLowerInvariant();
    }
}
