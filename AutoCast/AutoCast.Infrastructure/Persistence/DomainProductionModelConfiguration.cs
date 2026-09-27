using AutoCast.Domain.Productions;
using AutoCast.Domain.Enums;
using AutoCast.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace AutoCast.Infrastructure.Persistence;

internal static class DomainProductionModelConfiguration
{
    public static void Configure(ModelBuilder modelBuilder)
    {
        ConfigureProduction(modelBuilder);
        ConfigureResearchDocument(modelBuilder);
        ConfigureResearchSource(modelBuilder);
        ConfigureResearchClaim(modelBuilder);
        ConfigureScript(modelBuilder);
        ConfigureScriptSection(modelBuilder);
        ConfigureScriptReview(modelBuilder);
        ConfigureReviewFinding(modelBuilder);
        ConfigureProductionAsset(modelBuilder);
        ConfigureVideoRender(modelBuilder);
        ConfigureSceneBrief(modelBuilder);
        ConfigureVideoValidationFinding(modelBuilder);
        ConfigureThumbnail(modelBuilder);
        ConfigureThumbnailCandidate(modelBuilder);
        ConfigurePublicationMetadata(modelBuilder);
        ConfigureTitleCandidate(modelBuilder);
        ConfigureMetadataChapter(modelBuilder);
        ConfigurePublication(modelBuilder);
        ConfigureApproval(modelBuilder);
        ConfigureWorkflowExecution(modelBuilder);
        ConfigureWorkflowStep(modelBuilder);
        ConfigureProductionStateTransition(modelBuilder);
    }

    private static void ConfigureProduction(ModelBuilder modelBuilder)
    {
        var production = modelBuilder.Entity<Production>();
        production.ToTable("Productions", table =>
        {
            table.HasCheckConstraint("CK_Productions_State", "\"State\" BETWEEN 1 AND 14");
            table.HasCheckConstraint(
                "CK_Productions_LastSuccessfulState",
                "\"LastSuccessfulState\" BETWEEN 1 AND 11");
            table.HasCheckConstraint(
                "CK_Productions_FailureContext",
                "(\"State\" <> 12 OR (\"FailedStage\" IS NOT NULL AND \"FailedStage\" BETWEEN 1 AND 10 AND \"FailedWorkflowStepId\" IS NOT NULL AND \"FailureReason\" IS NOT NULL AND \"FailedAtUtc\" IS NOT NULL)) AND (NOT \"Retryable\" OR \"State\" = 12)");
            table.HasCheckConstraint(
                "CK_Productions_ApprovalWaitContext",
                "(\"State\" = 13 AND \"ApprovalWaitResumeState\" IS NOT NULL AND \"ApprovalWaitResumeState\" BETWEEN 1 AND 10 AND \"PendingApprovalId\" IS NOT NULL AND \"PendingApprovalWorkflowStepId\" IS NOT NULL) OR (\"State\" <> 13 AND \"ApprovalWaitResumeState\" IS NULL AND \"PendingApprovalId\" IS NULL AND \"PendingApprovalWorkflowStepId\" IS NULL)");
            table.HasCheckConstraint(
                "CK_Productions_CancellationContext",
                "(\"State\" = 14 AND \"CancelledFromState\" IS NOT NULL AND (\"CancelledFromState\" BETWEEN 1 AND 10 OR \"CancelledFromState\" IN (12, 13)) AND \"CancelledAtUtc\" IS NOT NULL AND \"CancellationReason\" IS NOT NULL) OR (\"State\" <> 14 AND \"CancelledFromState\" IS NULL AND \"CancelledAtUtc\" IS NULL AND \"CancellationReason\" IS NULL)");
        });
        production.HasKey(entity => entity.Id);
        production.HasAlternateKey(entity => new { entity.ChannelId, entity.Id });
        production.Property(entity => entity.State).IsRequired();
        production.Property(entity => entity.LastSuccessfulState)
            .IsRequired()
            .HasDefaultValue(ProductionState.Idea)
            .HasSentinel(ProductionState.Idea);
        production.Property(entity => entity.AiDisclosure).IsRequired();
        production.Property(entity => entity.Version).IsConcurrencyToken();
        production.Property(entity => entity.FailureReason).HasMaxLength(2048);
        production.Property(entity => entity.CancellationReason).HasMaxLength(2048);
        production.HasIndex(entity => new { entity.ChannelId, entity.ContentIdeaId }).IsUnique();
        production.HasOne(entity => entity.ContentIdea)
            .WithMany()
            .HasForeignKey(entity => new { entity.ChannelId, entity.ContentIdeaId })
            .HasPrincipalKey(idea => new { idea.ChannelId, idea.Id })
            .OnDelete(DeleteBehavior.Cascade);

        production.HasMany<ResearchDocument>("ResearchEntries")
            .WithOne()
            .HasForeignKey(entity => entity.ProductionId)
            .OnDelete(DeleteBehavior.Cascade);
        production.Navigation("ResearchEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        production.Ignore(entity => entity.ResearchDocuments);

        production.HasMany<Script>("ScriptEntries")
            .WithOne()
            .HasForeignKey(entity => entity.ProductionId)
            .OnDelete(DeleteBehavior.Cascade);
        production.Navigation("ScriptEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        production.Ignore(entity => entity.Scripts);

        production.HasMany<ProductionAsset>("AssetEntries")
            .WithOne()
            .HasForeignKey(entity => entity.ProductionId)
            .OnDelete(DeleteBehavior.Cascade);
        production.Navigation("AssetEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        production.Ignore(entity => entity.Assets);

        production.HasMany<VideoRender>("VideoRenderEntries")
            .WithOne()
            .HasForeignKey(entity => entity.ProductionId)
            .OnDelete(DeleteBehavior.Cascade);
        production.Navigation("VideoRenderEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        production.Ignore(entity => entity.VideoRenders);

        production.HasMany<Thumbnail>("ThumbnailEntries")
            .WithOne()
            .HasForeignKey(entity => entity.ProductionId)
            .OnDelete(DeleteBehavior.Cascade);
        production.Navigation("ThumbnailEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        production.Ignore(entity => entity.Thumbnails);

        production.HasMany<PublicationMetadata>("MetadataEntries")
            .WithOne()
            .HasForeignKey(entity => entity.ProductionId)
            .OnDelete(DeleteBehavior.Cascade);
        production.Navigation("MetadataEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        production.Ignore(entity => entity.PublicationMetadataVersions);

        production.HasMany<Approval>("ApprovalEntries")
            .WithOne()
            .HasForeignKey(entity => entity.ProductionId)
            .OnDelete(DeleteBehavior.Cascade);
        production.Navigation("ApprovalEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        production.Ignore(entity => entity.Approvals);

        production.HasMany<ProductionStateTransition>("StateTransitionEntries")
            .WithOne()
            .HasForeignKey(entity => entity.ProductionId)
            .OnDelete(DeleteBehavior.Cascade);
        production.Navigation("StateTransitionEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        production.Ignore(entity => entity.StateTransitions);

        production.HasMany<WorkflowExecution>("WorkflowEntries")
            .WithOne()
            .HasForeignKey(entity => entity.ProductionId)
            .OnDelete(DeleteBehavior.Cascade);
        production.Navigation("WorkflowEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        production.Ignore(entity => entity.WorkflowExecutions);

        production.HasOne(entity => entity.Publication)
            .WithOne()
            .HasForeignKey<Publication>(entity => entity.ProductionId)
            .OnDelete(DeleteBehavior.Cascade);
    }

    private static void ConfigureResearchDocument(ModelBuilder modelBuilder)
    {
        var document = modelBuilder.Entity<ResearchDocument>();
        document.ToTable("ResearchDocuments");
        document.HasKey(entity => entity.Id);
        document.Property(entity => entity.Summary).HasMaxLength(16_384).IsRequired();
        document.Property(entity => entity.Status).IsRequired();
        document.Property<List<string>>("Counterarguments").HasColumnType("text[]").IsRequired();
        document.HasIndex(entity => new { entity.ProductionId, entity.VersionNumber }).IsUnique();
        document.HasMany<ResearchSource>("SourceEntries")
            .WithOne()
            .HasForeignKey(entity => entity.ResearchDocumentId)
            .OnDelete(DeleteBehavior.Cascade);
        document.Navigation("SourceEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        document.Ignore(entity => entity.Sources);
        document.HasMany<ResearchClaim>("ClaimEntries")
            .WithOne()
            .HasForeignKey(entity => entity.ResearchDocumentId)
            .OnDelete(DeleteBehavior.Cascade);
        document.Navigation("ClaimEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        document.Ignore(entity => entity.Claims);
        document.Ignore(entity => entity.CounterargumentTexts);
    }

    private static void ConfigureResearchSource(ModelBuilder modelBuilder)
    {
        var source = modelBuilder.Entity<ResearchSource>();
        source.ToTable("ResearchSources");
        source.HasKey(entity => entity.Id);
        source.Property(entity => entity.Url).HasMaxLength(2048).IsRequired();
        source.Property(entity => entity.Title).HasMaxLength(512).IsRequired();
        source.Property(entity => entity.Publisher).HasMaxLength(256).IsRequired();
        source.Property(entity => entity.Author).HasMaxLength(256);
        source.Property<List<string>>("Facts").HasColumnType("text[]").IsRequired();
        source.Property<List<string>>("Statistics").HasColumnType("text[]").IsRequired();
        source.Property<List<string>>("Quotes").HasColumnType("text[]").IsRequired();
        source.HasIndex(entity => new { entity.ResearchDocumentId, entity.Url });
        source.Ignore(entity => entity.FactTexts);
        source.Ignore(entity => entity.StatisticalClaims);
        source.Ignore(entity => entity.QuoteTexts);
    }

    private static void ConfigureResearchClaim(ModelBuilder modelBuilder)
    {
        var claim = modelBuilder.Entity<ResearchClaim>();
        claim.ToTable("ResearchClaims");
        claim.HasKey(entity => entity.Id);
        claim.Property(entity => entity.Text).HasMaxLength(4096).IsRequired();
        claim.Property<List<Guid>>("SourceIds").HasColumnType("uuid[]").IsRequired();
        claim.Ignore(entity => entity.ReferencedSourceIds);
    }

    private static void ConfigureScript(ModelBuilder modelBuilder)
    {
        var script = modelBuilder.Entity<Script>();
        script.ToTable("Scripts");
        script.HasKey(entity => entity.Id);
        script.HasAlternateKey(entity => new { entity.ProductionId, entity.Id });
        script.Property(entity => entity.Hook).HasMaxLength(4096).IsRequired();
        script.Property(entity => entity.Intro).HasMaxLength(8192).IsRequired();
        script.Property(entity => entity.Conclusion).HasMaxLength(8192).IsRequired();
        script.Property(entity => entity.CallToAction).HasMaxLength(2048).IsRequired();
        script.Property(entity => entity.Status).IsRequired();
        script.HasIndex(entity => new { entity.ProductionId, entity.VersionNumber }).IsUnique();
        script.HasMany<ScriptSection>("SectionEntries")
            .WithOne()
            .HasForeignKey(entity => entity.ScriptId)
            .OnDelete(DeleteBehavior.Cascade);
        script.Navigation("SectionEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        script.Ignore(entity => entity.Sections);
        script.HasMany<ScriptReview>("ReviewEntries")
            .WithOne()
            .HasForeignKey(entity => entity.ScriptId)
            .OnDelete(DeleteBehavior.Cascade);
        script.Navigation("ReviewEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        script.Ignore(entity => entity.Reviews);
    }

    private static void ConfigureScriptSection(ModelBuilder modelBuilder)
    {
        var section = modelBuilder.Entity<ScriptSection>();
        section.ToTable("ScriptSections");
        section.HasKey(entity => entity.Id);
        section.HasAlternateKey(entity => new { entity.ScriptId, entity.Id });
        section.Property(entity => entity.Title).HasMaxLength(256).IsRequired();
        section.Property(entity => entity.Narration).HasMaxLength(16_384).IsRequired();
        section.Property(entity => entity.VisualDirection).HasMaxLength(4096).IsRequired();
        section.HasIndex(entity => new { entity.ScriptId, entity.Order }).IsUnique();
    }

    private static void ConfigureScriptReview(ModelBuilder modelBuilder)
    {
        var review = modelBuilder.Entity<ScriptReview>();
        review.ToTable("ScriptReviews");
        review.HasKey(entity => entity.Id);
        review.HasAlternateKey(entity => new { entity.ScriptId, entity.Id });
        review.Property(entity => entity.Reviewer).HasMaxLength(256).IsRequired();
        review.Property(entity => entity.Disposition).IsRequired();
        review.HasIndex(entity => new { entity.ScriptId, entity.ReviewNumber }).IsUnique();
        review.HasMany<ReviewFinding>("Findings")
            .WithOne()
            .HasForeignKey(entity => new { entity.ScriptId, entity.ScriptReviewId })
            .HasPrincipalKey(entity => new { entity.ScriptId, entity.Id })
            .OnDelete(DeleteBehavior.Cascade);
        review.Navigation("Findings").UsePropertyAccessMode(PropertyAccessMode.Property);
        review.Ignore(entity => entity.FindingEntries);
    }

    private static void ConfigureReviewFinding(ModelBuilder modelBuilder)
    {
        var finding = modelBuilder.Entity<ReviewFinding>();
        finding.ToTable("ReviewFindings");
        finding.HasKey(entity => entity.Id);
        finding.Property(entity => entity.Description).HasMaxLength(4096).IsRequired();
        finding.Property(entity => entity.RecommendedCorrection).HasMaxLength(4096);
        finding.Property(entity => entity.Severity).IsRequired();
        finding.Property(entity => entity.Disposition).IsRequired();
        finding.HasOne<ScriptSection>()
            .WithMany()
            .HasForeignKey(entity => new { entity.ScriptId, entity.ScriptSectionId })
            .HasPrincipalKey(entity => new { entity.ScriptId, entity.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureProductionAsset(ModelBuilder modelBuilder)
    {
        var asset = modelBuilder.Entity<ProductionAsset>();
        asset.ToTable("ProductionAssets");
        asset.HasKey(entity => entity.Id);
        asset.HasAlternateKey(entity => new { entity.ProductionId, entity.Id });
        asset.Property(entity => entity.Kind).IsRequired();
        asset.Property(entity => entity.Uri).HasMaxLength(2048).IsRequired();
        asset.Property(entity => entity.MediaType).HasMaxLength(128).IsRequired();
        asset.Property(entity => entity.Sha256Checksum).HasMaxLength(64).IsRequired();
        asset.Property(entity => entity.SizeBytes).IsRequired();
        asset.HasIndex(entity => new { entity.ProductionId, entity.Kind, entity.VersionNumber, entity.SceneId })
            .IsUnique()
            .HasFilter("\"SceneId\" IS NOT NULL");
        asset.HasIndex(entity => new { entity.ProductionId, entity.Kind, entity.VersionNumber })
            .IsUnique()
            .HasFilter("\"SceneId\" IS NULL");
        asset.HasOne<ProductionAsset>()
            .WithMany()
            .HasForeignKey(entity => new { entity.ProductionId, entity.ReplacesAssetId })
            .HasPrincipalKey(entity => new { entity.ProductionId, entity.Id })
            .OnDelete(DeleteBehavior.Restrict);
        asset.HasOne<SceneBrief>()
            .WithMany()
            .HasForeignKey(entity => new { entity.ProductionId, entity.SceneId })
            .HasPrincipalKey(entity => new { entity.ProductionId, entity.Id })
            .OnDelete(DeleteBehavior.Restrict);
        asset.HasOne<WorkflowStep>()
            .WithMany()
            .HasForeignKey(entity => new { entity.ProductionId, entity.ProducingWorkflowStepId })
            .HasPrincipalKey(entity => new { entity.ProductionId, entity.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureVideoRender(ModelBuilder modelBuilder)
    {
        var render = modelBuilder.Entity<VideoRender>();
        render.ToTable("VideoRenders");
        render.HasKey(entity => entity.Id);
        render.HasAlternateKey(entity => new { entity.ProductionId, entity.Id });
        render.Property(entity => entity.ProviderName).HasMaxLength(128).IsRequired();
        render.Property(entity => entity.RemoteJobId).HasMaxLength(512);
        render.Property(entity => entity.FailureReason).HasMaxLength(2048);
        render.Property(entity => entity.Status).IsRequired();
        render.HasIndex(entity => new { entity.ProductionId, entity.VersionNumber }).IsUnique();
        render.HasIndex(entity => new { entity.ProviderName, entity.RemoteJobId })
            .IsUnique()
            .HasFilter("\"RemoteJobId\" IS NOT NULL");
        render.HasOne<ProductionAsset>()
            .WithMany()
            .HasForeignKey(entity => new { entity.ProductionId, entity.OutputAssetId })
            .HasPrincipalKey(entity => new { entity.ProductionId, entity.Id })
            .OnDelete(DeleteBehavior.Restrict);
        render.HasMany<SceneBrief>("SceneEntries")
            .WithOne()
            .HasForeignKey(entity => new { entity.ProductionId, entity.VideoRenderId })
            .HasPrincipalKey(entity => new { entity.ProductionId, entity.Id })
            .OnDelete(DeleteBehavior.Cascade);
        render.Navigation("SceneEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        render.Ignore(entity => entity.Scenes);
        render.HasMany<VideoValidationFinding>("ValidationFindingEntries")
            .WithOne()
            .HasForeignKey(entity => entity.VideoRenderId)
            .OnDelete(DeleteBehavior.Cascade);
        render.Navigation("ValidationFindingEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        render.Ignore(entity => entity.ValidationFindings);
    }

    private static void ConfigureVideoValidationFinding(ModelBuilder modelBuilder)
    {
        var finding = modelBuilder.Entity<VideoValidationFinding>();
        finding.ToTable("VideoValidationFindings");
        finding.HasKey(entity => entity.Id);
        finding.Property(entity => entity.Kind).IsRequired();
        finding.Property(entity => entity.Message).HasMaxLength(2048).IsRequired();
        finding.HasIndex(entity => entity.VideoRenderId);
        finding.HasOne<SceneBrief>()
            .WithMany()
            .HasForeignKey(entity => entity.SceneId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureSceneBrief(ModelBuilder modelBuilder)
    {
        var scene = modelBuilder.Entity<SceneBrief>();
        scene.ToTable("SceneBriefs");
        scene.HasKey(entity => entity.Id);
        scene.HasAlternateKey(entity => new { entity.ProductionId, entity.Id });
        scene.Property(entity => entity.Prompt).HasMaxLength(4096).IsRequired();
        scene.Property(entity => entity.RemoteJobId).HasMaxLength(512);
        scene.Property(entity => entity.Status).IsRequired();
        scene.Property(entity => entity.FailureReason).HasMaxLength(2048);
        scene.Property(entity => entity.AttemptCount).IsRequired();
        scene.HasIndex(entity => new { entity.VideoRenderId, entity.Order }).IsUnique();
        scene.HasIndex(entity => new { entity.VideoRenderId, entity.ScriptSectionId }).IsUnique();
        scene.HasIndex(entity => entity.RemoteJobId).IsUnique().HasFilter("\"RemoteJobId\" IS NOT NULL");
        scene.HasOne<Script>()
            .WithMany()
            .HasForeignKey(entity => new { entity.ProductionId, entity.ScriptId })
            .HasPrincipalKey(entity => new { entity.ProductionId, entity.Id })
            .OnDelete(DeleteBehavior.Restrict);
        scene.HasOne<ScriptSection>()
            .WithMany()
            .HasForeignKey(entity => new { entity.ScriptId, entity.ScriptSectionId })
            .HasPrincipalKey(entity => new { entity.ScriptId, entity.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureThumbnail(ModelBuilder modelBuilder)
    {
        var thumbnail = modelBuilder.Entity<Thumbnail>();
        thumbnail.ToTable("Thumbnails");
        thumbnail.HasKey(entity => entity.Id);
        thumbnail.HasAlternateKey(entity => new { entity.ProductionId, entity.Id });
        thumbnail.Property(entity => entity.Prompt).HasMaxLength(4096).IsRequired();
        thumbnail.HasIndex(entity => new { entity.ProductionId, entity.VersionNumber }).IsUnique();
        thumbnail.HasMany<ThumbnailCandidate>("CandidateEntries")
            .WithOne()
            .HasForeignKey(entity => new { entity.ProductionId, entity.ThumbnailId })
            .HasPrincipalKey(entity => new { entity.ProductionId, entity.Id })
            .OnDelete(DeleteBehavior.Cascade);
        thumbnail.Navigation("CandidateEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        thumbnail.Ignore(entity => entity.Candidates);
    }

    private static void ConfigureThumbnailCandidate(ModelBuilder modelBuilder)
    {
        var candidate = modelBuilder.Entity<ThumbnailCandidate>();
        candidate.ToTable("ThumbnailCandidates");
        candidate.HasKey(entity => entity.Id);
        candidate.HasAlternateKey(entity => new { entity.ThumbnailId, entity.Id });
        candidate.Property(entity => entity.Prompt).HasMaxLength(4096).IsRequired();
        candidate.Property(entity => entity.Status).IsRequired();
        candidate.HasIndex(entity => new { entity.ThumbnailId, entity.Status });
        candidate.HasOne<ProductionAsset>()
            .WithMany()
            .HasForeignKey(entity => new { entity.ProductionId, entity.AssetId })
            .HasPrincipalKey(entity => new { entity.ProductionId, entity.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigurePublicationMetadata(ModelBuilder modelBuilder)
    {
        var metadata = modelBuilder.Entity<PublicationMetadata>();
        metadata.ToTable("PublicationMetadataVersions");
        metadata.HasKey(entity => entity.Id);
        metadata.HasAlternateKey(entity => new { entity.ProductionId, entity.Id });
        metadata.Property(entity => entity.Description).HasMaxLength(5000).IsRequired();
        metadata.Property(entity => entity.ThumbnailPrompt).HasMaxLength(4096).IsRequired();
        metadata.Property(entity => entity.PlaylistRecommendation).HasMaxLength(256);
        metadata.Property(entity => entity.PinnedCommentDraft).HasMaxLength(2000);
        metadata.Property(entity => entity.ShortDescription).HasMaxLength(1000);
        metadata.Property(entity => entity.SocialPromotionText).HasMaxLength(2000);
        metadata.Property<List<string>>("Tags").HasColumnType("text[]").IsRequired();
        metadata.Property<List<string>>("Hashtags").HasColumnType("text[]").IsRequired();
        metadata.HasIndex(entity => new { entity.ProductionId, entity.VersionNumber }).IsUnique();
        metadata.HasMany<TitleCandidate>("TitleEntries")
            .WithOne()
            .HasForeignKey(entity => entity.PublicationMetadataId)
            .OnDelete(DeleteBehavior.Cascade);
        metadata.Navigation("TitleEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        metadata.Ignore(entity => entity.TitleCandidates);
        metadata.HasMany<MetadataChapter>("ChapterEntries")
            .WithOne()
            .HasForeignKey(entity => entity.PublicationMetadataId)
            .OnDelete(DeleteBehavior.Cascade);
        metadata.Navigation("ChapterEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        metadata.Ignore(entity => entity.Chapters);
        metadata.Ignore(entity => entity.TagNames);
        metadata.Ignore(entity => entity.HashtagNames);
    }

    private static void ConfigureTitleCandidate(ModelBuilder modelBuilder)
    {
        var title = modelBuilder.Entity<TitleCandidate>();
        title.ToTable("TitleCandidates");
        title.HasKey(entity => entity.Id);
        title.HasAlternateKey(entity => new { entity.PublicationMetadataId, entity.Id });
        title.Property(entity => entity.Title).HasMaxLength(100).IsRequired();
        title.Property(entity => entity.Style).HasMaxLength(128).IsRequired();
        title.HasIndex(entity => new { entity.PublicationMetadataId, entity.Title }).IsUnique();
    }

    private static void ConfigureMetadataChapter(ModelBuilder modelBuilder)
    {
        var chapter = modelBuilder.Entity<MetadataChapter>();
        chapter.ToTable("MetadataChapters");
        chapter.HasKey(entity => entity.Id);
        chapter.Property(entity => entity.Title).HasMaxLength(256).IsRequired();
        chapter.HasIndex(entity => new { entity.PublicationMetadataId, entity.Order }).IsUnique();
        chapter.HasIndex(entity => new { entity.PublicationMetadataId, entity.StartSeconds }).IsUnique();
    }

    private static void ConfigurePublication(ModelBuilder modelBuilder)
    {
        var publication = modelBuilder.Entity<Publication>();
        publication.ToTable("Publications");
        publication.HasKey(entity => entity.Id);
        publication.HasAlternateKey(entity => new { entity.ProductionId, entity.Id });
        publication.Property(entity => entity.YouTubeVideoId).HasMaxLength(512);
        publication.Property(entity => entity.UploadSessionId).HasMaxLength(512);
        publication.Property(entity => entity.LastFailureReason).HasMaxLength(2048);
        publication.Property(entity => entity.Status).IsRequired();
        publication.Property(entity => entity.Privacy).IsRequired();
        publication.HasIndex(entity => entity.YouTubeVideoId)
            .IsUnique()
            .HasFilter("\"YouTubeVideoId\" IS NOT NULL");
        publication.HasIndex(entity => entity.UploadSessionId)
            .IsUnique()
            .HasFilter("\"UploadSessionId\" IS NOT NULL");
    }

    private static void ConfigureApproval(ModelBuilder modelBuilder)
    {
        var approval = modelBuilder.Entity<Approval>();
        approval.ToTable("Approvals");
        approval.HasKey(entity => entity.Id);
        approval.HasAlternateKey(entity => new { entity.ProductionId, entity.Id });
        approval.Property(entity => entity.Gate).IsRequired();
        approval.Property(entity => entity.Decision).IsRequired();
        approval.Property(entity => entity.RequestedByUserId).HasMaxLength(450).IsRequired();
        approval.Property(entity => entity.DecidedByUserId).HasMaxLength(450);
        approval.Property(entity => entity.Reason).HasMaxLength(2048);
        approval.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(entity => entity.RequestedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
        approval.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(entity => entity.DecidedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
        approval.HasIndex(entity => new { entity.ProductionId, entity.Gate, entity.ArtifactVersion })
            .IsUnique()
            .HasFilter("\"Decision\" = 1");
    }

    private static void ConfigureWorkflowExecution(ModelBuilder modelBuilder)
    {
        var execution = modelBuilder.Entity<WorkflowExecution>();
        execution.ToTable("WorkflowExecutions");
        execution.HasKey(entity => entity.Id);
        execution.HasAlternateKey(entity => new { entity.ProductionId, entity.Id });
        execution.Property(entity => entity.Status).IsRequired();
        execution.Property(entity => entity.FailureReason).HasMaxLength(2048);
        execution.Property(entity => entity.Version).IsConcurrencyToken();
        execution.HasMany<WorkflowStep>("StepEntries")
            .WithOne()
            .HasForeignKey(entity => new { entity.ProductionId, entity.WorkflowExecutionId })
            .HasPrincipalKey(entity => new { entity.ProductionId, entity.Id })
            .OnDelete(DeleteBehavior.Cascade);
        execution.Navigation("StepEntries").UsePropertyAccessMode(PropertyAccessMode.Property);
        execution.Ignore(entity => entity.Steps);
    }

    private static void ConfigureWorkflowStep(ModelBuilder modelBuilder)
    {
        var step = modelBuilder.Entity<WorkflowStep>();
        step.ToTable("WorkflowSteps");
        step.HasKey(entity => entity.Id);
        step.HasAlternateKey(entity => new { entity.ProductionId, entity.Id });
        step.Property(entity => entity.Key).HasMaxLength(128).IsRequired();
        step.Property(entity => entity.Status).IsRequired();
        step.Property(entity => entity.FailureReason).HasMaxLength(2048);
        step.HasIndex(entity => new { entity.WorkflowExecutionId, entity.Key, entity.AttemptNumber }).IsUnique();
        step.HasOne<ProductionAsset>()
            .WithMany()
            .HasForeignKey(entity => new { entity.ProductionId, entity.InputAssetId })
            .HasPrincipalKey(entity => new { entity.ProductionId, entity.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureProductionStateTransition(ModelBuilder modelBuilder)
    {
        var transition = modelBuilder.Entity<ProductionStateTransition>();
        transition.ToTable("ProductionStateTransitions", table =>
        {
            table.HasCheckConstraint(
                "CK_ProductionStateTransitions_StateChange",
                "\"FromState\" <> \"ToState\" AND \"FromState\" BETWEEN 1 AND 14 AND \"ToState\" BETWEEN 1 AND 14 AND \"LastSuccessfulState\" BETWEEN 1 AND 11");
            // Kind 7 (ApprovalRejected, EPIC-WF TASK-WF-08) always carries both a Reason and the
            // rejected ApprovalId (see Production.FailWorkflowStepAfterApprovalRejection), so it is
            // included alongside the pre-existing kinds in the Kind/Reason/Approval constraints below.
            table.HasCheckConstraint("CK_ProductionStateTransitions_Kind", "\"Kind\" BETWEEN 1 AND 7");
            table.HasCheckConstraint("CK_ProductionStateTransitions_AggregateVersion", "\"AggregateVersion\" > 0");
            table.HasCheckConstraint("CK_ProductionStateTransitions_Retryable", "(NOT \"Retryable\" OR \"Kind\" = 2)");
            table.HasCheckConstraint(
                "CK_ProductionStateTransitions_Reason",
                "(\"Kind\" NOT IN (2, 6, 7) OR \"Reason\" IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_ProductionStateTransitions_Approval",
                "(\"Kind\" IN (3, 4, 7) AND \"ApprovalId\" IS NOT NULL) OR (\"Kind\" NOT IN (3, 4, 7) AND \"ApprovalId\" IS NULL)");
            table.HasCheckConstraint(
                "CK_ProductionStateTransitions_Retry",
                "(\"Kind\" = 5 AND \"RelatedWorkflowStepId\" IS NOT NULL) OR (\"Kind\" <> 5 AND \"RelatedWorkflowStepId\" IS NULL)");
        });
        transition.HasKey(entity => entity.Id);
        transition.Property(entity => entity.FromState).IsRequired();
        transition.Property(entity => entity.ToState).IsRequired();
        transition.Property(entity => entity.LastSuccessfulState).IsRequired();
        transition.Property(entity => entity.Kind).IsRequired();
        transition.Property(entity => entity.Reason).HasMaxLength(2048);
        transition.Property(entity => entity.AggregateVersion).IsRequired();
        transition.HasIndex(entity => new { entity.ProductionId, entity.AggregateVersion });
        transition.HasIndex(entity => new { entity.ProductionId, entity.ChangedAtUtc });
        transition.HasOne<WorkflowStep>()
            .WithMany()
            .HasForeignKey(entity => new { entity.ProductionId, entity.OriginatingWorkflowStepId })
            .HasPrincipalKey(entity => new { entity.ProductionId, entity.Id })
            .OnDelete(DeleteBehavior.Cascade);
        transition.HasOne<WorkflowStep>()
            .WithMany()
            .HasForeignKey(entity => new { entity.ProductionId, entity.RelatedWorkflowStepId })
            .HasPrincipalKey(entity => new { entity.ProductionId, entity.Id })
            .OnDelete(DeleteBehavior.Cascade);
        transition.HasOne<Approval>()
            .WithMany()
            .HasForeignKey(entity => new { entity.ProductionId, entity.ApprovalId })
            .HasPrincipalKey(entity => new { entity.ProductionId, entity.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}
