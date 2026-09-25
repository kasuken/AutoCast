using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Productions;

public sealed class Publication
{
    private Publication()
    {
    }

    internal Publication(
        Guid productionId,
        PublicationPrivacy privacy,
        DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        ProductionId = productionId;
        if (!Enum.IsDefined(privacy))
        {
            throw new ArgumentOutOfRangeException(nameof(privacy));
        }

        Privacy = privacy;
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));
        UpdatedAtUtc = CreatedAtUtc;
        Status = PublicationStatus.Created;
    }

    public Guid Id { get; private set; }
    public Guid ProductionId { get; private set; }
    public string? YouTubeVideoId { get; private set; }
    public string? UploadSessionId { get; private set; }
    public PublicationStatus Status { get; private set; }
    public PublicationPrivacy Privacy { get; private set; }
    public DateTimeOffset? ScheduledAtUtc { get; private set; }
    public DateTimeOffset? PublishedAtUtc { get; private set; }
    public string? LastFailureReason { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    internal void RecordUploadIdentifiers(string? youTubeVideoId, string? uploadSessionId, DateTimeOffset changedAtUtc)
    {
        if (Status is PublicationStatus.Published or PublicationStatus.Cancelled)
        {
            throw new DomainRuleViolationException("A published or cancelled publication cannot be changed.");
        }

        var videoId = SetOnce(YouTubeVideoId, youTubeVideoId, nameof(youTubeVideoId));
        var sessionId = SetOnce(UploadSessionId, uploadSessionId, nameof(uploadSessionId));
        var timestamp = ValidateUpdateTimestamp(changedAtUtc);
        YouTubeVideoId = videoId;
        UploadSessionId = sessionId;
        Status = videoId is null ? PublicationStatus.Uploading : PublicationStatus.Uploaded;
        LastFailureReason = null;
        UpdatedAtUtc = timestamp;
    }

    internal void MarkPartialFailure(string reason, DateTimeOffset changedAtUtc)
    {
        if (YouTubeVideoId is null && UploadSessionId is null)
        {
            throw new DomainRuleViolationException("A partial failure requires a persisted remote upload identifier.");
        }

        var failureReason = DomainGuard.RequiredText(reason, nameof(reason), 2048);
        var timestamp = ValidateUpdateTimestamp(changedAtUtc);
        LastFailureReason = failureReason;
        Status = PublicationStatus.PartialFailure;
        UpdatedAtUtc = timestamp;
    }

    internal void MarkFailed(string reason, DateTimeOffset changedAtUtc)
    {
        if (Status is PublicationStatus.Published or PublicationStatus.Cancelled)
        {
            throw new DomainRuleViolationException("A published or cancelled publication cannot fail.");
        }

        var failureReason = DomainGuard.RequiredText(reason, nameof(reason), 2048);
        var timestamp = ValidateUpdateTimestamp(changedAtUtc);
        LastFailureReason = failureReason;
        Status = PublicationStatus.Failed;
        UpdatedAtUtc = timestamp;
    }

    internal void Schedule(DateTimeOffset scheduledAtUtc, DateTimeOffset changedAtUtc)
    {
        if (YouTubeVideoId is null ||
            Status is not (PublicationStatus.Uploaded or PublicationStatus.PartialFailure or PublicationStatus.Scheduled))
        {
            throw new DomainRuleViolationException("A remote video must exist before publication can be scheduled.");
        }

        var schedule = DomainGuard.Utc(scheduledAtUtc, nameof(scheduledAtUtc));
        var timestamp = ValidateUpdateTimestamp(changedAtUtc);
        ScheduledAtUtc = schedule;
        Status = PublicationStatus.Scheduled;
        LastFailureReason = null;
        UpdatedAtUtc = timestamp;
    }

    internal void MarkPublished(DateTimeOffset publishedAtUtc)
    {
        if (YouTubeVideoId is null ||
            Status is not (PublicationStatus.Uploaded or PublicationStatus.Scheduled or PublicationStatus.PartialFailure))
        {
            throw new DomainRuleViolationException("A remote video must exist before publication can be marked published.");
        }

        var publishedAt = DomainGuard.Utc(publishedAtUtc, nameof(publishedAtUtc));
        if (publishedAt < CreatedAtUtc)
        {
            throw new ArgumentException("The publication timestamp cannot precede creation.", nameof(publishedAtUtc));
        }

        var timestamp = ValidateUpdateTimestamp(publishedAt);
        PublishedAtUtc = publishedAt;
        Status = PublicationStatus.Published;
        LastFailureReason = null;
        UpdatedAtUtc = timestamp;
    }

    internal void ChangePrivacy(PublicationPrivacy privacy, DateTimeOffset changedAtUtc)
    {
        if (!Enum.IsDefined(privacy))
        {
            throw new ArgumentOutOfRangeException(nameof(privacy));
        }

        if (Status is PublicationStatus.Published or PublicationStatus.Cancelled)
        {
            throw new DomainRuleViolationException("The privacy of a published or cancelled item cannot be changed here.");
        }

        var timestamp = ValidateUpdateTimestamp(changedAtUtc);
        Privacy = privacy;
        UpdatedAtUtc = timestamp;
    }

    private DateTimeOffset ValidateUpdateTimestamp(DateTimeOffset changedAtUtc)
    {
        var changedAt = DomainGuard.Utc(changedAtUtc, nameof(changedAtUtc));
        if (changedAt < UpdatedAtUtc)
        {
            throw new ArgumentException("The update timestamp cannot precede the previous update.", nameof(changedAtUtc));
        }

        return changedAt;
    }

    private static string? SetOnce(string? current, string? next, string parameterName)
    {
        var value = DomainGuard.OptionalText(next, parameterName, 512);
        if (current is not null && value is not null && current != value)
        {
            throw new DomainRuleViolationException("A persisted YouTube upload identifier cannot be replaced.");
        }

        return current ?? value;
    }
}
