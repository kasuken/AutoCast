using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;
using AutoCast.Domain.Productions;

namespace AutoCast.Domain.Channels;

public sealed class Channel
{
    private Channel()
    {
        OwnerUserId = null!;
        Profile = null!;
        Strategy = null!;
        Calendar = null!;
    }

    private Channel(
        string ownerUserId,
        ChannelProfileSettings profileSettings,
        ChannelStrategySettings strategySettings,
        DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        OwnerUserId = DomainGuard.RequiredText(ownerUserId, nameof(ownerUserId), 450);
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));
        UpdatedAtUtc = CreatedAtUtc;
        Version = 1;
        Profile = new ChannelProfile(Id, profileSettings);
        Strategy = new ChannelStrategy(Id, strategySettings);
        Calendar = new ContentCalendar(Id, Profile.PublishingTimeZone);
    }

    public Guid Id { get; private set; }
    public string OwnerUserId { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public long Version { get; private set; }
    public ChannelProfile Profile { get; private set; }
    public ChannelStrategy Strategy { get; private set; }
    public ContentCalendar Calendar { get; private set; }

    private List<ContentIdea> IdeaEntries { get; set; } = [];
    private List<Production> ProductionEntries { get; set; } = [];
    private List<ProviderConfiguration> ProviderConfigurationEntries { get; set; } = [];
    private List<AnalyticsSnapshot> AnalyticsSnapshotEntries { get; set; } = [];
    private List<ChannelMemory> MemoryEntries { get; set; } = [];

    public IReadOnlyCollection<ContentIdea> Ideas => IdeaEntries.AsReadOnly();
    public IReadOnlyCollection<Production> Productions => ProductionEntries.AsReadOnly();
    public IReadOnlyCollection<ProviderConfiguration> ProviderConfigurations => ProviderConfigurationEntries.AsReadOnly();
    public IReadOnlyCollection<AnalyticsSnapshot> AnalyticsSnapshots => AnalyticsSnapshotEntries.AsReadOnly();
    public IReadOnlyCollection<ChannelMemory> Memory => MemoryEntries.AsReadOnly();

    public static Channel Create(
        string ownerUserId,
        ChannelProfileSettings profileSettings,
        ChannelStrategySettings strategySettings,
        DateTimeOffset createdAtUtc)
    {
        ArgumentNullException.ThrowIfNull(profileSettings);
        ArgumentNullException.ThrowIfNull(strategySettings);
        return new Channel(ownerUserId, profileSettings, strategySettings, createdAtUtc);
    }

    public void UpdateProfile(ChannelProfileSettings profileSettings, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        Profile.Update(profileSettings);
        Calendar.UpdateDefaultTimeZone(Profile.PublishingTimeZone);
        Touch(timestamp);
    }

    public void UpdateStrategy(ChannelStrategySettings strategySettings, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        Strategy.Update(strategySettings);
        Touch(timestamp);
    }

    /// <summary>
    /// Individually toggles one approval gate's on/off value for this channel (TASK-APPROVAL-01,
    /// DISC-03). Every gate remains togglable independent of <see cref="ChannelProfile.ApprovalMode"/>.
    /// </summary>
    public void SetApprovalGateEnabled(ApprovalGate gate, bool enabled, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        Profile.SetGateEnabled(gate, enabled);
        Touch(timestamp);
    }

    public ContentIdea AddIdea(
        string topic,
        string angle,
        string rationale,
        string targetAudience,
        int expectedDurationSeconds,
        ContentIdeaProvenance provenance,
        DateTimeOffset createdAtUtc)
    {
        var timestamp = EnsureTouchable(createdAtUtc);
        var idea = new ContentIdea(
            Id,
            topic,
            angle,
            rationale,
            targetAudience,
            expectedDurationSeconds,
            provenance,
            timestamp);
        IdeaEntries.Add(idea);
        Touch(timestamp);
        return idea;
    }

    public void EditIdea(
        Guid ideaId,
        string topic,
        string angle,
        string rationale,
        string targetAudience,
        int expectedDurationSeconds,
        DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        GetIdea(ideaId).UpdateDetails(
            topic,
            angle,
            rationale,
            targetAudience,
            expectedDurationSeconds,
            timestamp);
        Touch(timestamp);
    }

    public void RejectIdea(Guid ideaId, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        GetIdea(ideaId).Reject(timestamp);
        Touch(timestamp);
    }

    public CalendarSlot AddCalendarSlot(DateTimeOffset scheduledAtUtc, DateTimeOffset createdAtUtc)
    {
        var timestamp = EnsureTouchable(createdAtUtc);
        var slot = Calendar.AddPlaceholderSlot(scheduledAtUtc, timestamp);
        Touch(timestamp);
        return slot;
    }

    public (CalendarSlot Slot, Production Production) ScheduleIdeaAndCreateProduction(
        Guid ideaId,
        DateTimeOffset scheduledAtUtc,
        TimeZoneId timeZoneId,
        string actorUserId,
        string rescheduleReason,
        DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        var idea = GetIdea(ideaId);
        var slot = Calendar.FindSlotForIdea(ideaId);
        if (slot is null)
        {
            slot = Calendar.ScheduleIdea(idea, scheduledAtUtc, timeZoneId, timestamp);
        }
        else
        {
            if (slot.Status != CalendarSlotStatus.Planned)
            {
                throw new DomainRuleViolationException("Only planned slots can be used to schedule a production.");
            }

            Calendar.RescheduleSlot(
                slot.Id,
                scheduledAtUtc,
                timeZoneId,
                actorUserId,
                rescheduleReason,
                timestamp);
        }

        var production = CreateProductionForIdea(idea, timestamp);
        Touch(timestamp);
        return (slot, production);
    }

    public Production AcceptIdeaAndCreateProduction(Guid ideaId, DateTimeOffset acceptedAtUtc)
    {
        var timestamp = EnsureTouchable(acceptedAtUtc);
        var idea = GetIdea(ideaId);
        var existingProduction = ProductionEntries.SingleOrDefault(
            production => production.ContentIdeaId == idea.Id);
        if (existingProduction is not null)
        {
            return existingProduction;
        }

        idea.Accept(timestamp);
        var production = CreateProductionForIdea(idea, timestamp);
        Touch(timestamp);
        return production;
    }

    public void RescheduleCalendarSlot(
        Guid slotId,
        DateTimeOffset scheduledAtUtc,
        TimeZoneId timeZoneId,
        string actorUserId,
        string reason,
        DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        Calendar.RescheduleSlot(
            slotId,
            scheduledAtUtc,
            timeZoneId,
            actorUserId,
            reason,
            timestamp);
        Touch(timestamp);
    }

    public void CancelCalendarSlot(Guid slotId, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        Calendar.GetSlot(slotId).Cancel();
        Touch(timestamp);
    }

    public void CompleteCalendarSlot(Guid slotId, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        Calendar.GetSlot(slotId).Complete();
        Touch(timestamp);
    }

    public ProviderConfiguration AddProviderConfiguration(
        ProviderKind kind,
        string providerName,
        DateTimeOffset createdAtUtc)
    {
        var timestamp = EnsureTouchable(createdAtUtc);
        if (ProviderConfigurationEntries.Any(configuration => configuration.Kind == kind))
        {
            throw new DomainRuleViolationException("A channel can have only one configuration per provider type.");
        }

        var configuration = new ProviderConfiguration(Id, kind, providerName, timestamp);
        ProviderConfigurationEntries.Add(configuration);
        Touch(timestamp);
        return configuration;
    }

    public void SetProviderNonSecretSetting(
        Guid configurationId,
        string key,
        string value,
        DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        GetProviderConfiguration(configurationId).SetNonSecretSetting(key, value, timestamp);
        Touch(timestamp);
    }

    public void SetProviderSecretReference(
        Guid configurationId,
        string key,
        string secretName,
        DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        GetProviderConfiguration(configurationId).SetKeyVaultSecretReference(key, secretName, timestamp);
        Touch(timestamp);
    }

    public void SetProviderEnabled(Guid configurationId, bool isEnabled, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        GetProviderConfiguration(configurationId).SetEnabled(isEnabled, timestamp);
        Touch(timestamp);
    }

    public ChannelMemory AddMemory(
        ChannelMemoryKind kind,
        string content,
        string? sourceReference,
        DateTimeOffset createdAtUtc)
    {
        var timestamp = EnsureTouchable(createdAtUtc);
        var memory = new ChannelMemory(Id, kind, content, sourceReference, timestamp);
        MemoryEntries.Add(memory);
        Touch(timestamp);
        return memory;
    }

    public AnalyticsSnapshot AddAnalyticsSnapshot(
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
        var timestamp = EnsureTouchable(capturedAtUtc);
        if (productionId is { } productionKey &&
            ProductionEntries.All(production => production.Id != productionKey))
        {
            throw new DomainRuleViolationException("An analytics snapshot must reference a production owned by this channel.");
        }

        if (publicationId is not null &&
            (productionId is null ||
             ProductionEntries.Single(production => production.Id == productionId).Publication?.Id != publicationId))
        {
            throw new DomainRuleViolationException("A publication snapshot must reference a publication owned by this channel.");
        }

        if (thumbnailId is { } thumbnailKey &&
            (productionId is null ||
             ProductionEntries.Single(production => production.Id == productionId)
                 .Thumbnails.All(thumbnail => thumbnail.Id != thumbnailKey)))
        {
            throw new DomainRuleViolationException("An analytics thumbnail must belong to the referenced production.");
        }

        var snapshot = new AnalyticsSnapshot(
            Id,
            kind,
            productionId,
            publicationId,
            views,
            watchTimeSeconds,
            averageViewDurationSeconds,
            clickThroughRatePercent,
            likes,
            comments,
            subscribersGained,
            averageRetentionPercent,
            impressions,
            title,
            thumbnailId,
            contentType,
            durationSeconds,
            publishedAtUtc,
            timestamp);
        AnalyticsSnapshotEntries.Add(snapshot);
        Touch(timestamp);
        return snapshot;
    }

    public ContentIdea GetIdea(Guid ideaId) =>
        IdeaEntries.SingleOrDefault(idea => idea.Id == ideaId)
        ?? throw new DomainRuleViolationException("The content idea does not belong to this channel.");

    public Production GetProduction(Guid productionId) =>
        ProductionEntries.SingleOrDefault(production => production.Id == productionId)
        ?? throw new DomainRuleViolationException("The production does not belong to this channel.");

    public ProviderConfiguration GetProviderConfiguration(Guid configurationId) =>
        ProviderConfigurationEntries.SingleOrDefault(configuration => configuration.Id == configurationId)
        ?? throw new DomainRuleViolationException("The provider configuration does not belong to this channel.");

    private Production CreateProductionForIdea(ContentIdea idea, DateTimeOffset createdAtUtc)
    {
        var existingProduction = ProductionEntries.SingleOrDefault(
            production => production.ContentIdeaId == idea.Id);
        if (existingProduction is not null)
        {
            return existingProduction;
        }

        if (idea.ChannelId != Id)
        {
            throw new DomainRuleViolationException("A channel cannot create a production from another channel's idea.");
        }

        var production = Production.Create(Id, idea, createdAtUtc);
        idea.MarkInProduction(createdAtUtc);
        ProductionEntries.Add(production);
        return production;
    }

    private void Touch(DateTimeOffset changedAtUtc)
    {
        UpdatedAtUtc = EnsureTouchable(changedAtUtc);
        Version = checked(Version + 1);
    }

    private DateTimeOffset EnsureTouchable(DateTimeOffset changedAtUtc)
    {
        var timestamp = DomainGuard.Utc(changedAtUtc, nameof(changedAtUtc));
        if (timestamp < UpdatedAtUtc)
        {
            throw new ArgumentException("The update timestamp cannot precede the previous update.", nameof(changedAtUtc));
        }

        if (Version == long.MaxValue)
        {
            throw new DomainRuleViolationException("The channel concurrency version is exhausted.");
        }

        return timestamp;
    }
}
