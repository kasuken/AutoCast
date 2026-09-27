using AutoCast.Domain.Channels;
using AutoCast.Domain.Common;
using AutoCast.Domain.Productions;
using AutoCast.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AutoCast.Infrastructure.Persistence;

internal static class DomainChannelModelConfiguration
{
    private static readonly ValueConverter<TimeZoneId, string> TimeZoneIdConverter = new(
        timeZoneId => timeZoneId.Value,
        value => TimeZoneId.From(value));

    public static void Configure(ModelBuilder modelBuilder)
    {
        ConfigureChannel(modelBuilder);
        ConfigureChannelProfile(modelBuilder);
        ConfigureChannelStrategy(modelBuilder);
        ConfigureContentIdea(modelBuilder);
        ConfigureContentCalendar(modelBuilder);
        ConfigureCalendarSlot(modelBuilder);
        ConfigureCalendarReschedule(modelBuilder);
        ConfigureProviderConfiguration(modelBuilder);
        ConfigureProviderSetting(modelBuilder);
        ConfigureSecretReference(modelBuilder);
        ConfigureChannelMemory(modelBuilder);
        ConfigureAnalyticsSnapshot(modelBuilder);
    }

    private static void ConfigureChannel(ModelBuilder modelBuilder)
    {
        var channel = modelBuilder.Entity<Channel>();
        channel.ToTable("Channels");
        channel.HasKey(entity => entity.Id);
        channel.Property(entity => entity.OwnerUserId).HasMaxLength(450).IsRequired();
        channel.Property(entity => entity.Version).IsConcurrencyToken();
        channel.HasIndex(entity => entity.OwnerUserId).IsUnique();
        channel.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(entity => entity.OwnerUserId)
            .OnDelete(DeleteBehavior.Cascade);
        channel.HasOne(entity => entity.Profile)
            .WithOne()
            .HasForeignKey<ChannelProfile>(profile => profile.ChannelId)
            .OnDelete(DeleteBehavior.Cascade);
        channel.HasOne(entity => entity.Strategy)
            .WithOne()
            .HasForeignKey<ChannelStrategy>(strategy => strategy.ChannelId)
            .OnDelete(DeleteBehavior.Cascade);
        channel.HasOne(entity => entity.Calendar)
            .WithOne()
            .HasForeignKey<ContentCalendar>(calendar => calendar.ChannelId)
            .OnDelete(DeleteBehavior.Cascade);

        channel.HasMany<ContentIdea>("IdeaEntries")
            .WithOne()
            .HasForeignKey(idea => idea.ChannelId)
            .OnDelete(DeleteBehavior.Cascade);
        channel.Navigation("IdeaEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        channel.Ignore(entity => entity.Ideas);

        channel.HasMany<Production>("ProductionEntries")
            .WithOne()
            .HasForeignKey(production => production.ChannelId)
            .OnDelete(DeleteBehavior.Cascade);
        channel.Navigation("ProductionEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        channel.Ignore(entity => entity.Productions);

        channel.HasMany<ProviderConfiguration>("ProviderConfigurationEntries")
            .WithOne()
            .HasForeignKey(configuration => configuration.ChannelId)
            .OnDelete(DeleteBehavior.Cascade);
        channel.Navigation("ProviderConfigurationEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        channel.Ignore(entity => entity.ProviderConfigurations);

        channel.HasMany<AnalyticsSnapshot>("AnalyticsSnapshotEntries")
            .WithOne()
            .HasForeignKey(snapshot => snapshot.ChannelId)
            .OnDelete(DeleteBehavior.Cascade);
        channel.Navigation("AnalyticsSnapshotEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        channel.Ignore(entity => entity.AnalyticsSnapshots);

        channel.HasMany<ChannelMemory>("MemoryEntries")
            .WithOne()
            .HasForeignKey(memory => memory.ChannelId)
            .OnDelete(DeleteBehavior.Cascade);
        channel.Navigation("MemoryEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        channel.Ignore(entity => entity.Memory);
    }

    private static void ConfigureChannelProfile(ModelBuilder modelBuilder)
    {
        var profile = modelBuilder.Entity<ChannelProfile>();
        profile.ToTable("ChannelProfiles");
        profile.HasKey(entity => entity.Id);
        profile.HasIndex(entity => entity.ChannelId).IsUnique();
        profile.Property(entity => entity.ChannelName).HasMaxLength(128).IsRequired();
        profile.Property(entity => entity.Topic).HasMaxLength(256).IsRequired();
        profile.Property(entity => entity.Audience).HasMaxLength(512).IsRequired();
        profile.Property(entity => entity.Language).HasMaxLength(64).IsRequired();
        profile.Property(entity => entity.Tone).HasMaxLength(512).IsRequired();
        profile.Property(entity => entity.ThumbnailStyle).HasMaxLength(512).IsRequired();
        profile.Property(entity => entity.CallToAction).HasMaxLength(512).IsRequired();
        profile.Property(entity => entity.PublishingTimeZone)
            .HasConversion(TimeZoneIdConverter)
            .HasMaxLength(128)
            .IsRequired();
        profile.Property<List<string>>("ContentTypes").HasColumnType("text[]").IsRequired();
        profile.Property<List<string>>("SourceRequirements").HasColumnType("text[]").IsRequired();
        profile.Ignore(entity => entity.ContentTypeNames);
        profile.Ignore(entity => entity.SourceRequirementTexts);

        // DISC-03 per-gate defaults for a newly created channel; column defaults additionally
        // backfill any channel row created before these columns existed (DISC-03 "Migration").
        profile.Property(entity => entity.TopicApprovalGateEnabled).IsRequired().HasDefaultValue(false);
        profile.Property(entity => entity.ScriptApprovalGateEnabled).IsRequired().HasDefaultValue(true);
        profile.Property(entity => entity.VideoApprovalGateEnabled).IsRequired().HasDefaultValue(true);
        profile.Property(entity => entity.MetadataApprovalGateEnabled).IsRequired().HasDefaultValue(false);
    }

    private static void ConfigureChannelStrategy(ModelBuilder modelBuilder)
    {
        var strategy = modelBuilder.Entity<ChannelStrategy>();
        strategy.ToTable("ChannelStrategies");
        strategy.HasKey(entity => entity.Id);
        strategy.HasIndex(entity => entity.ChannelId).IsUnique();
        strategy.Property(entity => entity.StyleGuidance).HasMaxLength(4096).IsRequired();
        strategy.Property<List<string>>("AllowedTopics").HasColumnType("text[]").IsRequired();
        strategy.Property<List<string>>("ExcludedTopics").HasColumnType("text[]").IsRequired();
        strategy.Property<List<string>>("EditorialConstraints").HasColumnType("text[]").IsRequired();
        strategy.Property<List<string>>("TrustedSources").HasColumnType("text[]").IsRequired();
        strategy.Property<List<string>>("ContentGoals").HasColumnType("text[]").IsRequired();
        strategy.Ignore(entity => entity.AllowedTopicNames);
        strategy.Ignore(entity => entity.ExcludedTopicNames);
        strategy.Ignore(entity => entity.EditorialConstraintTexts);
        strategy.Ignore(entity => entity.TrustedSourceNames);
        strategy.Ignore(entity => entity.ContentGoalNames);
    }

    private static void ConfigureContentIdea(ModelBuilder modelBuilder)
    {
        var idea = modelBuilder.Entity<ContentIdea>();
        idea.ToTable("ContentIdeas");
        idea.HasKey(entity => entity.Id);
        idea.HasAlternateKey(entity => new { entity.ChannelId, entity.Id });
        idea.Property(entity => entity.Topic).HasMaxLength(512).IsRequired();
        idea.Property(entity => entity.Angle).HasMaxLength(1024).IsRequired();
        idea.Property(entity => entity.Rationale).HasMaxLength(4096).IsRequired();
        idea.Property(entity => entity.TargetAudience).HasMaxLength(512).IsRequired();
        idea.Property(entity => entity.Status).IsRequired();
        idea.HasIndex(entity => new { entity.ChannelId, entity.CreatedAtUtc });
        idea.OwnsOne(entity => entity.Provenance, provenance =>
        {
            provenance.Property(value => value.Source).HasMaxLength(512);
            provenance.Property(value => value.ProviderName).HasMaxLength(128);
            provenance.Property(value => value.Model).HasMaxLength(128);
            provenance.Property(value => value.PromptVersion).HasMaxLength(128);
        });
        idea.Navigation(entity => entity.Provenance).IsRequired();
    }

    private static void ConfigureContentCalendar(ModelBuilder modelBuilder)
    {
        var calendar = modelBuilder.Entity<ContentCalendar>();
        calendar.ToTable("ContentCalendars");
        calendar.HasKey(entity => entity.Id);
        calendar.HasAlternateKey(entity => new { entity.ChannelId, entity.Id });
        calendar.HasIndex(entity => entity.ChannelId).IsUnique();
        calendar.Property(entity => entity.DefaultTimeZoneId)
            .HasConversion(TimeZoneIdConverter)
            .HasMaxLength(128)
            .IsRequired();
        calendar.HasMany<CalendarSlot>("SlotEntries")
            .WithOne()
            .HasForeignKey(slot => new { slot.ChannelId, slot.CalendarId })
            .HasPrincipalKey(entity => new { entity.ChannelId, entity.Id })
            .OnDelete(DeleteBehavior.Cascade);
        calendar.Navigation("SlotEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        calendar.Ignore(entity => entity.Slots);
    }

    private static void ConfigureCalendarSlot(ModelBuilder modelBuilder)
    {
        var slot = modelBuilder.Entity<CalendarSlot>();
        slot.ToTable("CalendarSlots");
        slot.HasKey(entity => entity.Id);
        slot.HasAlternateKey(entity => new { entity.ChannelId, entity.Id });
        slot.Property(entity => entity.TimeZoneId)
            .HasConversion(TimeZoneIdConverter)
            .HasMaxLength(128)
            .IsRequired();
        slot.Property(entity => entity.Status).IsRequired();
        slot.HasOne(entity => entity.Idea)
            .WithMany()
            .HasForeignKey(entity => new { entity.ChannelId, entity.ContentIdeaId })
            .HasPrincipalKey(idea => new { idea.ChannelId, idea.Id })
            .OnDelete(DeleteBehavior.Restrict);
        slot.HasIndex(entity => new { entity.CalendarId, entity.ScheduledAtUtc })
            .IsUnique()
            .HasFilter("\"Status\" = 1");
        slot.HasIndex(entity => new { entity.CalendarId, entity.ContentIdeaId })
            .IsUnique()
            .HasFilter("\"ContentIdeaId\" IS NOT NULL");
        slot.HasMany<CalendarReschedule>("RescheduleEntries")
            .WithOne()
            .HasForeignKey("CalendarSlotId")
            .OnDelete(DeleteBehavior.Cascade);
        slot.Navigation("RescheduleEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        slot.Ignore(entity => entity.RescheduleHistory);
    }

    private static void ConfigureCalendarReschedule(ModelBuilder modelBuilder)
    {
        var reschedule = modelBuilder.Entity<CalendarReschedule>();
        reschedule.ToTable("CalendarReschedules");
        reschedule.HasKey(entity => entity.Id);
        reschedule.Property(entity => entity.PreviousTimeZoneId)
            .HasConversion(TimeZoneIdConverter)
            .HasMaxLength(128)
            .IsRequired();
        reschedule.Property(entity => entity.TimeZoneId)
            .HasConversion(TimeZoneIdConverter)
            .HasMaxLength(128)
            .IsRequired();
        reschedule.Property(entity => entity.ChangedByUserId).HasMaxLength(450).IsRequired();
        reschedule.Property(entity => entity.Reason).HasMaxLength(1024).IsRequired();
        reschedule.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(entity => entity.ChangedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureProviderConfiguration(ModelBuilder modelBuilder)
    {
        var configuration = modelBuilder.Entity<ProviderConfiguration>();
        configuration.ToTable("ProviderConfigurations");
        configuration.HasKey(entity => entity.Id);
        configuration.Property(entity => entity.ProviderName).HasMaxLength(128).IsRequired();
        configuration.Property(entity => entity.Kind).IsRequired();
        configuration.HasIndex(entity => new { entity.ChannelId, entity.Kind }).IsUnique();
        configuration.HasMany<NonSecretProviderSetting>("SettingEntries")
            .WithOne()
            .HasForeignKey(setting => setting.ProviderConfigurationId)
            .OnDelete(DeleteBehavior.Cascade);
        configuration.Navigation("SettingEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        configuration.Ignore(entity => entity.NonSecretSettings);
        configuration.HasMany<KeyVaultSecretReference>("SecretReferenceEntries")
            .WithOne()
            .HasForeignKey(reference => reference.ProviderConfigurationId)
            .OnDelete(DeleteBehavior.Cascade);
        configuration.Navigation("SecretReferenceEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        configuration.Ignore(entity => entity.KeyVaultSecretReferences);
    }

    private static void ConfigureProviderSetting(ModelBuilder modelBuilder)
    {
        var setting = modelBuilder.Entity<NonSecretProviderSetting>();
        setting.ToTable("NonSecretProviderSettings");
        setting.HasKey(entity => entity.Id);
        setting.Property(entity => entity.Key).HasMaxLength(128).IsRequired();
        setting.Property(entity => entity.Value).HasMaxLength(2048).IsRequired();
        setting.HasIndex(entity => new { entity.ProviderConfigurationId, entity.Key }).IsUnique();
    }

    private static void ConfigureSecretReference(ModelBuilder modelBuilder)
    {
        var reference = modelBuilder.Entity<KeyVaultSecretReference>();
        reference.ToTable("KeyVaultSecretReferences");
        reference.HasKey(entity => entity.Id);
        reference.Property(entity => entity.Key).HasMaxLength(128).IsRequired();
        reference.Property(entity => entity.SecretName).HasMaxLength(128).IsRequired();
        reference.HasIndex(entity => new { entity.ProviderConfigurationId, entity.Key }).IsUnique();
    }

    private static void ConfigureChannelMemory(ModelBuilder modelBuilder)
    {
        var memory = modelBuilder.Entity<ChannelMemory>();
        memory.ToTable("ChannelMemories");
        memory.HasKey(entity => entity.Id);
        memory.Property(entity => entity.Content).HasMaxLength(4096).IsRequired();
        memory.Property(entity => entity.SourceReference).HasMaxLength(512);
        memory.Property(entity => entity.Kind).IsRequired();
        memory.HasIndex(entity => new { entity.ChannelId, entity.Kind, entity.CreatedAtUtc });
    }

    private static void ConfigureAnalyticsSnapshot(ModelBuilder modelBuilder)
    {
        var snapshot = modelBuilder.Entity<AnalyticsSnapshot>();
        snapshot.ToTable("AnalyticsSnapshots");
        snapshot.HasKey(entity => entity.Id);
        snapshot.Property(entity => entity.Kind).IsRequired();
        snapshot.Property(entity => entity.AverageViewDurationSeconds).HasPrecision(12, 3);
        snapshot.Property(entity => entity.ClickThroughRatePercent).HasPrecision(6, 3);
        snapshot.Property(entity => entity.AverageRetentionPercent).HasPrecision(6, 3);
        snapshot.Property(entity => entity.Title).HasMaxLength(100).IsRequired();
        snapshot.Property(entity => entity.ContentType).HasMaxLength(64).IsRequired();
        snapshot.HasOne<Production>()
            .WithMany()
            .HasForeignKey(entity => new { entity.ChannelId, entity.ProductionId })
            .HasPrincipalKey(production => new { production.ChannelId, production.Id })
            .OnDelete(DeleteBehavior.Restrict);
        snapshot.HasOne<Publication>()
            .WithMany()
            .HasForeignKey(entity => new { entity.ProductionId, entity.PublicationId })
            .HasPrincipalKey(publication => new { publication.ProductionId, publication.Id })
            .OnDelete(DeleteBehavior.Restrict);
        snapshot.HasOne<Thumbnail>()
            .WithMany()
            .HasForeignKey(entity => new { entity.ProductionId, entity.ThumbnailId })
            .HasPrincipalKey(thumbnail => new { thumbnail.ProductionId, thumbnail.Id })
            .OnDelete(DeleteBehavior.Restrict);
        snapshot.HasIndex(entity => new { entity.ChannelId, entity.CapturedAtUtc });
    }
}
