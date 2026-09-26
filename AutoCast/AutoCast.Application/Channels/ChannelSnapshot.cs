using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;

namespace AutoCast.Application.Channels;

/// <summary>
/// A read-only, persistence-technology-agnostic projection of a <see cref="Channel"/>'s profile
/// and strategy, safe to return across the application/Web boundary.
/// </summary>
public sealed record ChannelSnapshot
{
    public required Guid Id { get; init; }
    public required string OwnerUserId { get; init; }
    public required string ChannelName { get; init; }
    public required string Topic { get; init; }
    public required string Audience { get; init; }
    public required string Language { get; init; }
    public required string Tone { get; init; }
    public required int TargetDurationMinutes { get; init; }
    public required int PublishingFrequencyPerWeek { get; init; }
    public required TimeOnly PublishingTime { get; init; }
    public required string PublishingTimeZoneId { get; init; }
    public required IReadOnlyCollection<string> ContentTypes { get; init; }
    public required string ThumbnailStyle { get; init; }
    public required string CallToAction { get; init; }
    public required IReadOnlyCollection<string> SourceRequirements { get; init; }
    public required ApprovalMode ApprovalMode { get; init; }
    public required IReadOnlyCollection<string> AllowedTopics { get; init; }
    public required IReadOnlyCollection<string> ExcludedTopics { get; init; }
    public required IReadOnlyCollection<string> EditorialConstraints { get; init; }
    public required IReadOnlyCollection<string> TrustedSources { get; init; }
    public required IReadOnlyCollection<string> ContentGoals { get; init; }
    public required string StyleGuidance { get; init; }
    public required long Version { get; init; }
    public required DateTimeOffset UpdatedAtUtc { get; init; }

    internal static ChannelSnapshot FromChannel(Channel channel) =>
        new()
        {
            Id = channel.Id,
            OwnerUserId = channel.OwnerUserId,
            ChannelName = channel.Profile.ChannelName,
            Topic = channel.Profile.Topic,
            Audience = channel.Profile.Audience,
            Language = channel.Profile.Language,
            Tone = channel.Profile.Tone,
            TargetDurationMinutes = channel.Profile.TargetDurationMinutes,
            PublishingFrequencyPerWeek = channel.Profile.PublishingFrequencyPerWeek,
            PublishingTime = channel.Profile.PublishingTime,
            PublishingTimeZoneId = channel.Profile.PublishingTimeZone.Value,
            ContentTypes = channel.Profile.ContentTypeNames,
            ThumbnailStyle = channel.Profile.ThumbnailStyle,
            CallToAction = channel.Profile.CallToAction,
            SourceRequirements = channel.Profile.SourceRequirementTexts,
            ApprovalMode = channel.Profile.ApprovalMode,
            AllowedTopics = channel.Strategy.AllowedTopicNames,
            ExcludedTopics = channel.Strategy.ExcludedTopicNames,
            EditorialConstraints = channel.Strategy.EditorialConstraintTexts,
            TrustedSources = channel.Strategy.TrustedSourceNames,
            ContentGoals = channel.Strategy.ContentGoalNames,
            StyleGuidance = channel.Strategy.StyleGuidance,
            Version = channel.Version,
            UpdatedAtUtc = channel.UpdatedAtUtc
        };
}
