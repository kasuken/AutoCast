using AutoCast.Domain.Common;

namespace AutoCast.Domain.Channels;

public sealed record ChannelStrategySettings(
    IReadOnlyCollection<string> AllowedTopics,
    IReadOnlyCollection<string> ExcludedTopics,
    IReadOnlyCollection<string> EditorialConstraints,
    IReadOnlyCollection<string> TrustedSources,
    IReadOnlyCollection<string> ContentGoals,
    string StyleGuidance);

public sealed class ChannelStrategy
{
    private ChannelStrategy()
    {
        StyleGuidance = null!;
    }

    internal ChannelStrategy(Guid channelId, ChannelStrategySettings settings)
    {
        Id = Guid.NewGuid();
        ChannelId = channelId;
        Apply(settings);
    }

    public Guid Id { get; private set; }
    public Guid ChannelId { get; private set; }
    public string StyleGuidance { get; private set; } = null!;

    private List<string> AllowedTopics { get; set; } = [];
    private List<string> ExcludedTopics { get; set; } = [];
    private List<string> EditorialConstraints { get; set; } = [];
    private List<string> TrustedSources { get; set; } = [];
    private List<string> ContentGoals { get; set; } = [];

    public IReadOnlyCollection<string> AllowedTopicNames => AllowedTopics.AsReadOnly();
    public IReadOnlyCollection<string> ExcludedTopicNames => ExcludedTopics.AsReadOnly();
    public IReadOnlyCollection<string> EditorialConstraintTexts => EditorialConstraints.AsReadOnly();
    public IReadOnlyCollection<string> TrustedSourceNames => TrustedSources.AsReadOnly();
    public IReadOnlyCollection<string> ContentGoalNames => ContentGoals.AsReadOnly();

    internal void Update(ChannelStrategySettings settings)
    {
        Apply(settings);
    }

    private void Apply(ChannelStrategySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var allowedTopics = DomainGuard.RequiredTexts(settings.AllowedTopics, nameof(settings.AllowedTopics), 256).ToList();
        if (allowedTopics.Count == 0)
        {
            throw new ArgumentException("At least one allowed topic is required.", nameof(settings));
        }

        var excludedTopics = DomainGuard.RequiredTexts(settings.ExcludedTopics, nameof(settings.ExcludedTopics), 256).ToList();
        var editorialConstraints = DomainGuard.RequiredTexts(
            settings.EditorialConstraints,
            nameof(settings.EditorialConstraints),
            512).ToList();
        var trustedSources = DomainGuard.RequiredTexts(settings.TrustedSources, nameof(settings.TrustedSources), 2048).ToList();
        var contentGoals = DomainGuard.RequiredTexts(settings.ContentGoals, nameof(settings.ContentGoals), 256).ToList();
        var styleGuidance = DomainGuard.RequiredText(settings.StyleGuidance, nameof(settings.StyleGuidance), 4096);
        AllowedTopics = allowedTopics;
        ExcludedTopics = excludedTopics;
        EditorialConstraints = editorialConstraints;
        TrustedSources = trustedSources;
        ContentGoals = contentGoals;
        StyleGuidance = styleGuidance;
    }
}
