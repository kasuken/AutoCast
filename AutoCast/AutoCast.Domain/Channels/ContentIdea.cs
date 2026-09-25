using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Channels;

public sealed class ContentIdea
{
    private ContentIdea()
    {
        Topic = null!;
        Angle = null!;
        Rationale = null!;
        TargetAudience = null!;
        Provenance = null!;
    }

    internal ContentIdea(
        Guid channelId,
        string topic,
        string angle,
        string rationale,
        string targetAudience,
        int expectedDurationSeconds,
        ContentIdeaProvenance provenance,
        DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        ChannelId = channelId;
        Topic = DomainGuard.RequiredText(topic, nameof(topic), 512);
        Angle = DomainGuard.RequiredText(angle, nameof(angle), 1024);
        Rationale = DomainGuard.RequiredText(rationale, nameof(rationale), 4096);
        TargetAudience = DomainGuard.RequiredText(targetAudience, nameof(targetAudience), 512);
        ExpectedDurationSeconds = DomainGuard.Positive(expectedDurationSeconds, nameof(expectedDurationSeconds));
        Provenance = provenance ?? throw new ArgumentNullException(nameof(provenance));
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));
        UpdatedAtUtc = CreatedAtUtc;
        Status = ContentIdeaStatus.Draft;
    }

    public Guid Id { get; private set; }
    public Guid ChannelId { get; private set; }
    public string Topic { get; private set; }
    public string Angle { get; private set; }
    public string Rationale { get; private set; }
    public string TargetAudience { get; private set; }
    public int ExpectedDurationSeconds { get; private set; }
    public ContentIdeaProvenance Provenance { get; private set; }
    public ContentIdeaStatus Status { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    internal void Schedule(DateTimeOffset changedAtUtc)
    {
        if (Status is not (ContentIdeaStatus.Draft or ContentIdeaStatus.Accepted or ContentIdeaStatus.Scheduled))
        {
            throw new DomainRuleViolationException("Only draft or accepted ideas can be scheduled.");
        }

        var changedAt = ValidateUpdateTimestamp(changedAtUtc);
        Status = ContentIdeaStatus.Scheduled;
        UpdatedAtUtc = changedAt;
    }

    internal void Accept(DateTimeOffset changedAtUtc)
    {
        if (Status is not (ContentIdeaStatus.Draft or ContentIdeaStatus.Scheduled or ContentIdeaStatus.Accepted))
        {
            throw new DomainRuleViolationException("Only draft or scheduled ideas can be accepted.");
        }

        var changedAt = ValidateUpdateTimestamp(changedAtUtc);
        Status = ContentIdeaStatus.Accepted;
        UpdatedAtUtc = changedAt;
    }

    internal void Reject(DateTimeOffset changedAtUtc)
    {
        if (Status is ContentIdeaStatus.InProduction or ContentIdeaStatus.Rejected)
        {
            throw new DomainRuleViolationException("An idea already in production or rejected cannot be rejected again.");
        }

        var changedAt = ValidateUpdateTimestamp(changedAtUtc);
        Status = ContentIdeaStatus.Rejected;
        UpdatedAtUtc = changedAt;
    }

    internal void MarkInProduction(DateTimeOffset changedAtUtc)
    {
        if (Status is not (ContentIdeaStatus.Accepted or ContentIdeaStatus.Scheduled))
        {
            throw new DomainRuleViolationException("Only accepted or scheduled ideas can enter production.");
        }

        var changedAt = ValidateUpdateTimestamp(changedAtUtc);
        Status = ContentIdeaStatus.InProduction;
        UpdatedAtUtc = changedAt;
    }

    internal void UpdateDetails(
        string topic,
        string angle,
        string rationale,
        string targetAudience,
        int expectedDurationSeconds,
        DateTimeOffset changedAtUtc)
    {
        if (Status is ContentIdeaStatus.InProduction or ContentIdeaStatus.Rejected)
        {
            throw new DomainRuleViolationException("Ideas in production or rejected cannot be edited.");
        }

        var updatedTopic = DomainGuard.RequiredText(topic, nameof(topic), 512);
        var updatedAngle = DomainGuard.RequiredText(angle, nameof(angle), 1024);
        var updatedRationale = DomainGuard.RequiredText(rationale, nameof(rationale), 4096);
        var updatedTargetAudience = DomainGuard.RequiredText(targetAudience, nameof(targetAudience), 512);
        var updatedDuration = DomainGuard.Positive(expectedDurationSeconds, nameof(expectedDurationSeconds));
        var timestamp = ValidateUpdateTimestamp(changedAtUtc);
        Topic = updatedTopic;
        Angle = updatedAngle;
        Rationale = updatedRationale;
        TargetAudience = updatedTargetAudience;
        ExpectedDurationSeconds = updatedDuration;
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
}
