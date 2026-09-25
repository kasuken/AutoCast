using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Channels;

public sealed class AnalyticsSnapshot
{
    private AnalyticsSnapshot()
    {
        Title = null!;
        ContentType = null!;
    }

    internal AnalyticsSnapshot(
        Guid channelId,
        AnalyticsSnapshotKind kind,
        Guid? productionId,
        Guid? publicationId,
        long views,
        long watchTimeSeconds,
        decimal? averageViewDurationSeconds,
        decimal? clickThroughRatePercent,
        long likes,
        long comments,
        long subscribersGained,
        decimal? averageRetentionPercent,
        long impressions,
        string? title,
        Guid? thumbnailId,
        string? contentType,
        int? durationSeconds,
        DateTimeOffset? publishedAtUtc,
        DateTimeOffset capturedAtUtc)
    {
        Id = Guid.NewGuid();
        ChannelId = channelId;
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        Kind = kind;
        ProductionId = productionId;
        PublicationId = publicationId;
        Views = DomainGuard.NonNegative(views, nameof(views));
        WatchTimeSeconds = DomainGuard.NonNegative(watchTimeSeconds, nameof(watchTimeSeconds));
        AverageViewDurationSeconds = ValidatePercentOrDuration(
            averageViewDurationSeconds,
            nameof(averageViewDurationSeconds),
            upperBound: null);
        ClickThroughRatePercent = ValidatePercentOrDuration(
            clickThroughRatePercent,
            nameof(clickThroughRatePercent),
            upperBound: 100);
        Likes = DomainGuard.NonNegative(likes, nameof(likes));
        Comments = DomainGuard.NonNegative(comments, nameof(comments));
        SubscribersGained = DomainGuard.NonNegative(subscribersGained, nameof(subscribersGained));
        AverageRetentionPercent = ValidatePercentOrDuration(
            averageRetentionPercent,
            nameof(averageRetentionPercent),
            upperBound: 100);
        Impressions = DomainGuard.NonNegative(impressions, nameof(impressions));
        Title = DomainGuard.OptionalText(title, nameof(title), 100) ?? string.Empty;
        ThumbnailId = thumbnailId;
        ContentType = DomainGuard.OptionalText(contentType, nameof(contentType), 64) ?? string.Empty;
        DurationSeconds = durationSeconds is null
            ? null
            : DomainGuard.Positive(durationSeconds.Value, nameof(durationSeconds));
        PublishedAtUtc = publishedAtUtc is null
            ? null
            : DomainGuard.Utc(publishedAtUtc.Value, nameof(publishedAtUtc));
        CapturedAtUtc = DomainGuard.Utc(capturedAtUtc, nameof(capturedAtUtc));

        if (kind == AnalyticsSnapshotKind.Channel &&
            (productionId is not null || publicationId is not null || thumbnailId is not null))
        {
            throw new ArgumentException("Channel snapshots cannot reference a production, publication, or thumbnail.");
        }

        if (kind == AnalyticsSnapshotKind.Publication &&
            (productionId is null || publicationId is null || string.IsNullOrWhiteSpace(Title) ||
             string.IsNullOrWhiteSpace(ContentType) || DurationSeconds is null || PublishedAtUtc is null))
        {
            throw new ArgumentException(
                "Publication snapshots require production, publication, title, content type, duration, and publish time.");
        }
    }

    public Guid Id { get; private set; }
    public Guid ChannelId { get; private set; }
    public AnalyticsSnapshotKind Kind { get; private set; }
    public Guid? ProductionId { get; private set; }
    public Guid? PublicationId { get; private set; }
    public long Views { get; private set; }
    public long WatchTimeSeconds { get; private set; }
    public decimal? AverageViewDurationSeconds { get; private set; }
    public decimal? ClickThroughRatePercent { get; private set; }
    public long Likes { get; private set; }
    public long Comments { get; private set; }
    public long SubscribersGained { get; private set; }
    public decimal? AverageRetentionPercent { get; private set; }
    public long Impressions { get; private set; }
    public string Title { get; private set; }
    public Guid? ThumbnailId { get; private set; }
    public string ContentType { get; private set; }
    public int? DurationSeconds { get; private set; }
    public DateTimeOffset? PublishedAtUtc { get; private set; }
    public DateTimeOffset CapturedAtUtc { get; private set; }

    private static decimal? ValidatePercentOrDuration(decimal? value, string parameterName, decimal? upperBound)
    {
        if (value is null)
        {
            return null;
        }

        if (value < 0 || (upperBound is not null && value > upperBound))
        {
            throw new ArgumentOutOfRangeException(parameterName, "The analytics value is outside its valid range.");
        }

        return value;
    }
}
