using AutoCast.Domain.Channels;
using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Tests.Domain;

public sealed class ChannelDomainTests
{
    [Fact]
    public void Profile_rejects_invalid_duration_and_timezone_values()
    {
        var channel = DomainTestData.CreateChannel();
        var invalidDuration = DomainTestData.CreateProfileSettings() with
        {
            TargetDurationMinutes = 0
        };
        var invalidTimeZone = DomainTestData.CreateProfileSettings() with
        {
            PublishingTimeZone = default
        };

        Assert.Throws<ArgumentOutOfRangeException>(
            () => channel.UpdateProfile(invalidDuration, DomainTestData.At(1)));
        Assert.ThrowsAny<ArgumentException>(
            () => channel.UpdateProfile(invalidTimeZone, DomainTestData.At(1)));
        Assert.Equal("Science Explained", channel.Profile.ChannelName);
        Assert.Equal(1, channel.Version);
    }

    [Fact]
    public void A_new_channel_gets_DISC03_default_approval_gate_flags()
    {
        var channel = DomainTestData.CreateChannel();

        Assert.False(channel.Profile.IsGateEnabled(ApprovalGate.Topic));
        Assert.True(channel.Profile.IsGateEnabled(ApprovalGate.Script));
        Assert.True(channel.Profile.IsGateEnabled(ApprovalGate.Video));
        Assert.False(channel.Profile.IsGateEnabled(ApprovalGate.Metadata));
    }

    [Fact]
    public void SetApprovalGateEnabled_toggles_only_the_targeted_gate()
    {
        var channel = DomainTestData.CreateChannel();

        channel.SetApprovalGateEnabled(ApprovalGate.Topic, true, DomainTestData.At(1));
        channel.SetApprovalGateEnabled(ApprovalGate.Script, false, DomainTestData.At(2));

        Assert.True(channel.Profile.IsGateEnabled(ApprovalGate.Topic));
        Assert.False(channel.Profile.IsGateEnabled(ApprovalGate.Script));
        // Untouched gates keep their DISC-03 defaults.
        Assert.True(channel.Profile.IsGateEnabled(ApprovalGate.Video));
        Assert.False(channel.Profile.IsGateEnabled(ApprovalGate.Metadata));
    }

    [Fact]
    public void Calendar_rescheduling_keeps_timezone_and_audit_history()
    {
        var channel = DomainTestData.CreateChannel();
        var slot = channel.AddCalendarSlot(DomainTestData.At(60), DomainTestData.At(1));

        channel.RescheduleCalendarSlot(
            slot.Id,
            DomainTestData.At(120),
            TimeZoneId.From("Europe/Paris"),
            "user-1",
            "Avoid a conflicting event",
            DomainTestData.At(2));

        var history = Assert.Single(slot.RescheduleHistory);
        Assert.Equal(DomainTestData.At(60), history.PreviousScheduledAtUtc);
        Assert.Equal(TimeZoneId.From("America/Los_Angeles"), history.PreviousTimeZoneId);
        Assert.Equal(DomainTestData.At(120), history.ScheduledAtUtc);
        Assert.Equal(TimeZoneId.From("Europe/Paris"), history.TimeZoneId);
        Assert.Equal("user-1", history.ChangedByUserId);
    }

    [Fact]
    public void Channel_cannot_schedule_another_channels_idea()
    {
        var source = DomainTestData.CreateChannel("user-1");
        var other = DomainTestData.CreateChannel("user-2");
        var idea = source.AddIdea(
            "Rainbows",
            "Explain refraction",
            "A familiar optical effect",
            "General audience",
            600,
            ContentIdeaProvenance.Manual("editor"),
            DomainTestData.At(1));

        Assert.Throws<DomainRuleViolationException>(() => other.ScheduleIdeaAndCreateProduction(
            idea.Id,
            DomainTestData.At(60),
            TimeZoneId.From("America/Los_Angeles"),
            "user-2",
            "Schedule",
            DomainTestData.At(2)));
        Assert.Empty(other.Productions);
    }

    [Fact]
    public void Provider_settings_reject_secret_keys_and_store_only_secret_references()
    {
        var channel = DomainTestData.CreateChannel();
        var provider = channel.AddProviderConfiguration(ProviderKind.Video, "RunPod", DomainTestData.At(1));

        Assert.Throws<ArgumentException>(() => channel.SetProviderNonSecretSetting(
            provider.Id,
            "API Key",
            "do-not-store",
            DomainTestData.At(2)));

        Assert.Empty(provider.NonSecretSettings);
        channel.SetProviderNonSecretSetting(provider.Id, "resolution", "1280x720", DomainTestData.At(2));
        channel.SetProviderSecretReference(provider.Id, "apiKey", "runpodApiKey", DomainTestData.At(3));

        Assert.Equal("1280x720", Assert.Single(provider.NonSecretSettings).Value);
        Assert.Equal("runpodApiKey", Assert.Single(provider.KeyVaultSecretReferences).SecretName);
        Assert.Throws<DomainRuleViolationException>(() => channel.AddProviderConfiguration(
            ProviderKind.Video,
            "AnotherVideoProvider",
            DomainTestData.At(4)));
    }

    [Fact]
    public void Channel_analytics_cannot_claim_production_or_publication_ownership()
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Rainbows",
            "Explain refraction",
            "A familiar optical effect",
            "General audience",
            600,
            ContentIdeaProvenance.Manual("editor"),
            DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));

        Assert.Throws<ArgumentException>(() => channel.AddAnalyticsSnapshot(
            AnalyticsSnapshotKind.Channel,
            production.Id,
            null,
            0,
            0,
            null,
            null,
            0,
            0,
            0,
            null,
            0,
            null,
            null,
            null,
            null,
            null,
            DomainTestData.At(3)));
    }
}
