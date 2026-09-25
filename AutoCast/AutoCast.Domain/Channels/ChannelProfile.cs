using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Channels;

public sealed record ChannelProfileSettings(
    string ChannelName,
    string Topic,
    string Audience,
    string Language,
    string Tone,
    int TargetDurationMinutes,
    int PublishingFrequencyPerWeek,
    TimeOnly PublishingTime,
    TimeZoneId PublishingTimeZone,
    IReadOnlyCollection<string> ContentTypes,
    string ThumbnailStyle,
    string CallToAction,
    IReadOnlyCollection<string> SourceRequirements,
    ApprovalMode ApprovalMode);

public sealed class ChannelProfile
{
    private ChannelProfile()
    {
        ChannelName = null!;
        Topic = null!;
        Audience = null!;
        Language = null!;
        Tone = null!;
        ThumbnailStyle = null!;
        CallToAction = null!;
    }

    internal ChannelProfile(Guid channelId, ChannelProfileSettings settings)
    {
        Id = Guid.NewGuid();
        ChannelId = channelId;
        Apply(settings);
    }

    public Guid Id { get; private set; }
    public Guid ChannelId { get; private set; }
    public string ChannelName { get; private set; } = null!;
    public string Topic { get; private set; } = null!;
    public string Audience { get; private set; } = null!;
    public string Language { get; private set; } = null!;
    public string Tone { get; private set; } = null!;
    public int TargetDurationMinutes { get; private set; }
    public int PublishingFrequencyPerWeek { get; private set; }
    public TimeOnly PublishingTime { get; private set; }
    public TimeZoneId PublishingTimeZone { get; private set; }
    public string ThumbnailStyle { get; private set; } = null!;
    public string CallToAction { get; private set; } = null!;
    public ApprovalMode ApprovalMode { get; private set; }

    private List<string> ContentTypes { get; set; } = [];
    private List<string> SourceRequirements { get; set; } = [];

    public IReadOnlyCollection<string> ContentTypeNames => ContentTypes.AsReadOnly();
    public IReadOnlyCollection<string> SourceRequirementTexts => SourceRequirements.AsReadOnly();

    internal void Update(ChannelProfileSettings settings)
    {
        Apply(settings);
    }

    private void Apply(ChannelProfileSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.TargetDurationMinutes is < 1 or > 240)
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings),
                "The target duration must be between 1 and 240 minutes.");
        }

        if (settings.PublishingFrequencyPerWeek is < 1 or > 7)
        {
            throw new ArgumentOutOfRangeException(
                nameof(settings),
                "Publishing frequency must be between 1 and 7 times per week.");
        }

        if (!Enum.IsDefined(settings.ApprovalMode))
        {
            throw new ArgumentOutOfRangeException(nameof(settings), "The approval mode is not supported.");
        }

        var channelName = DomainGuard.RequiredText(settings.ChannelName, nameof(settings.ChannelName), 128);
        var topic = DomainGuard.RequiredText(settings.Topic, nameof(settings.Topic), 256);
        var audience = DomainGuard.RequiredText(settings.Audience, nameof(settings.Audience), 512);
        var language = DomainGuard.RequiredText(settings.Language, nameof(settings.Language), 64);
        var tone = DomainGuard.RequiredText(settings.Tone, nameof(settings.Tone), 512);
        var publishingTimeZone = TimeZoneId.From(settings.PublishingTimeZone.Value);
        var thumbnailStyle = DomainGuard.RequiredText(settings.ThumbnailStyle, nameof(settings.ThumbnailStyle), 512);
        var callToAction = DomainGuard.RequiredText(settings.CallToAction, nameof(settings.CallToAction), 512);
        var contentTypes = DomainGuard.RequiredTexts(
            settings.ContentTypes,
            nameof(settings.ContentTypes),
            64).ToList();
        if (contentTypes.Count == 0)
        {
            throw new ArgumentException("At least one content type is required.", nameof(settings));
        }

        var sourceRequirements = DomainGuard.RequiredTexts(
            settings.SourceRequirements,
            nameof(settings.SourceRequirements),
            512).ToList();

        ChannelName = channelName;
        Topic = topic;
        Audience = audience;
        Language = language;
        Tone = tone;
        TargetDurationMinutes = settings.TargetDurationMinutes;
        PublishingFrequencyPerWeek = settings.PublishingFrequencyPerWeek;
        PublishingTime = settings.PublishingTime;
        PublishingTimeZone = publishingTimeZone;
        ThumbnailStyle = thumbnailStyle;
        CallToAction = callToAction;
        ApprovalMode = settings.ApprovalMode;
        ContentTypes = contentTypes;
        SourceRequirements = sourceRequirements;
    }
}
