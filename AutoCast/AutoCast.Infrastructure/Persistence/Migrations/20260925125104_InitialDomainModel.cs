using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCast.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialDomainModel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Channels",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Channels", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Channels_AspNetUsers_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ChannelMemories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Content = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    SourceReference = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChannelMemories", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChannelMemories_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalTable: "Channels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ChannelProfiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Topic = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Audience = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Language = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Tone = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    TargetDurationMinutes = table.Column<int>(type: "integer", nullable: false),
                    PublishingFrequencyPerWeek = table.Column<int>(type: "integer", nullable: false),
                    PublishingTime = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    PublishingTimeZone = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ThumbnailStyle = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    CallToAction = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    ApprovalMode = table.Column<int>(type: "integer", nullable: false),
                    ContentTypes = table.Column<List<string>>(type: "text[]", nullable: false),
                    SourceRequirements = table.Column<List<string>>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChannelProfiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChannelProfiles_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalTable: "Channels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ChannelStrategies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    StyleGuidance = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    AllowedTopics = table.Column<List<string>>(type: "text[]", nullable: false),
                    ExcludedTopics = table.Column<List<string>>(type: "text[]", nullable: false),
                    EditorialConstraints = table.Column<List<string>>(type: "text[]", nullable: false),
                    TrustedSources = table.Column<List<string>>(type: "text[]", nullable: false),
                    ContentGoals = table.Column<List<string>>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChannelStrategies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChannelStrategies_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalTable: "Channels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ContentCalendars",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    DefaultTimeZoneId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContentCalendars", x => x.Id);
                    table.UniqueConstraint("AK_ContentCalendars_ChannelId_Id", x => new { x.ChannelId, x.Id });
                    table.ForeignKey(
                        name: "FK_ContentCalendars_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalTable: "Channels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ContentIdeas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    Topic = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Angle = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    Rationale = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    TargetAudience = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    ExpectedDurationSeconds = table.Column<int>(type: "integer", nullable: false),
                    Provenance_Kind = table.Column<int>(type: "integer", nullable: false),
                    Provenance_Source = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    Provenance_ProviderName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Provenance_Model = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Provenance_PromptVersion = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Provenance_GeneratedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContentIdeas", x => x.Id);
                    table.UniqueConstraint("AK_ContentIdeas_ChannelId_Id", x => new { x.ChannelId, x.Id });
                    table.ForeignKey(
                        name: "FK_ContentIdeas_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalTable: "Channels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProviderConfigurations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    ProviderName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProviderConfigurations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProviderConfigurations_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalTable: "Channels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CalendarSlots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    CalendarId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentIdeaId = table.Column<Guid>(type: "uuid", nullable: true),
                    ScheduledAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    TimeZoneId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CalendarSlots", x => x.Id);
                    table.UniqueConstraint("AK_CalendarSlots_ChannelId_Id", x => new { x.ChannelId, x.Id });
                    table.ForeignKey(
                        name: "FK_CalendarSlots_ContentCalendars_ChannelId_CalendarId",
                        columns: x => new { x.ChannelId, x.CalendarId },
                        principalTable: "ContentCalendars",
                        principalColumns: new[] { "ChannelId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CalendarSlots_ContentIdeas_ChannelId_ContentIdeaId",
                        columns: x => new { x.ChannelId, x.ContentIdeaId },
                        principalTable: "ContentIdeas",
                        principalColumns: new[] { "ChannelId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Productions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentIdeaId = table.Column<Guid>(type: "uuid", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    AiDisclosure = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Productions", x => x.Id);
                    table.UniqueConstraint("AK_Productions_ChannelId_Id", x => new { x.ChannelId, x.Id });
                    table.ForeignKey(
                        name: "FK_Productions_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalTable: "Channels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Productions_ContentIdeas_ChannelId_ContentIdeaId",
                        columns: x => new { x.ChannelId, x.ContentIdeaId },
                        principalTable: "ContentIdeas",
                        principalColumns: new[] { "ChannelId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KeyVaultSecretReferences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderConfigurationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    SecretName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KeyVaultSecretReferences", x => x.Id);
                    table.ForeignKey(
                        name: "FK_KeyVaultSecretReferences_ProviderConfigurations_ProviderCon~",
                        column: x => x.ProviderConfigurationId,
                        principalTable: "ProviderConfigurations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "NonSecretProviderSettings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderConfigurationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Value = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NonSecretProviderSettings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NonSecretProviderSettings_ProviderConfigurations_ProviderCo~",
                        column: x => x.ProviderConfigurationId,
                        principalTable: "ProviderConfigurations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CalendarReschedules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PreviousScheduledAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    PreviousTimeZoneId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ScheduledAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    TimeZoneId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ChangedByUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    Reason = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    ChangedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CalendarSlotId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CalendarReschedules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CalendarReschedules_AspNetUsers_ChangedByUserId",
                        column: x => x.ChangedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CalendarReschedules_CalendarSlots_CalendarSlotId",
                        column: x => x.CalendarSlotId,
                        principalTable: "CalendarSlots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Approvals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Gate = table.Column<int>(type: "integer", nullable: false),
                    ArtifactVersion = table.Column<int>(type: "integer", nullable: false),
                    Decision = table.Column<int>(type: "integer", nullable: false),
                    RequestedByUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: false),
                    DecidedByUserId = table.Column<string>(type: "character varying(450)", maxLength: 450, nullable: true),
                    Reason = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    RequestedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DecidedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Approvals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Approvals_AspNetUsers_DecidedByUserId",
                        column: x => x.DecidedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Approvals_AspNetUsers_RequestedByUserId",
                        column: x => x.RequestedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Approvals_Productions_ProductionId",
                        column: x => x.ProductionId,
                        principalTable: "Productions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PublicationMetadataVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductionId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    SelectedTitleCandidateId = table.Column<Guid>(type: "uuid", nullable: true),
                    Description = table.Column<string>(type: "character varying(5000)", maxLength: 5000, nullable: false),
                    ThumbnailPrompt = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    PlaylistRecommendation = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    PinnedCommentDraft = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ShortDescription = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    SocialPromotionText = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Tags = table.Column<List<string>>(type: "text[]", nullable: false),
                    Hashtags = table.Column<List<string>>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PublicationMetadataVersions", x => x.Id);
                    table.UniqueConstraint("AK_PublicationMetadataVersions_ProductionId_Id", x => new { x.ProductionId, x.Id });
                    table.ForeignKey(
                        name: "FK_PublicationMetadataVersions_Productions_ProductionId",
                        column: x => x.ProductionId,
                        principalTable: "Productions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Publications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductionId = table.Column<Guid>(type: "uuid", nullable: false),
                    YouTubeVideoId = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    UploadSessionId = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Privacy = table.Column<int>(type: "integer", nullable: false),
                    ScheduledAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    PublishedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastFailureReason = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Publications", x => x.Id);
                    table.UniqueConstraint("AK_Publications_ProductionId_Id", x => new { x.ProductionId, x.Id });
                    table.ForeignKey(
                        name: "FK_Publications_Productions_ProductionId",
                        column: x => x.ProductionId,
                        principalTable: "Productions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ResearchDocuments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductionId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    Summary = table.Column<string>(type: "character varying(16384)", maxLength: 16384, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Counterarguments = table.Column<List<string>>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResearchDocuments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ResearchDocuments_Productions_ProductionId",
                        column: x => x.ProductionId,
                        principalTable: "Productions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Scripts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductionId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    Hook = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    Intro = table.Column<string>(type: "character varying(8192)", maxLength: 8192, nullable: false),
                    Conclusion = table.Column<string>(type: "character varying(8192)", maxLength: 8192, nullable: false),
                    CallToAction = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Scripts", x => x.Id);
                    table.UniqueConstraint("AK_Scripts_ProductionId_Id", x => new { x.ProductionId, x.Id });
                    table.ForeignKey(
                        name: "FK_Scripts_Productions_ProductionId",
                        column: x => x.ProductionId,
                        principalTable: "Productions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Thumbnails",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductionId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    Prompt = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    SelectedCandidateId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Thumbnails", x => x.Id);
                    table.UniqueConstraint("AK_Thumbnails_ProductionId_Id", x => new { x.ProductionId, x.Id });
                    table.ForeignKey(
                        name: "FK_Thumbnails_Productions_ProductionId",
                        column: x => x.ProductionId,
                        principalTable: "Productions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WorkflowExecutions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FailureReason = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowExecutions", x => x.Id);
                    table.UniqueConstraint("AK_WorkflowExecutions_ProductionId_Id", x => new { x.ProductionId, x.Id });
                    table.ForeignKey(
                        name: "FK_WorkflowExecutions_Productions_ProductionId",
                        column: x => x.ProductionId,
                        principalTable: "Productions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MetadataChapters",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PublicationMetadataId = table.Column<Guid>(type: "uuid", nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    StartSeconds = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MetadataChapters", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MetadataChapters_PublicationMetadataVersions_PublicationMet~",
                        column: x => x.PublicationMetadataId,
                        principalTable: "PublicationMetadataVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TitleCandidates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PublicationMetadataId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Style = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TitleCandidates", x => x.Id);
                    table.UniqueConstraint("AK_TitleCandidates_PublicationMetadataId_Id", x => new { x.PublicationMetadataId, x.Id });
                    table.ForeignKey(
                        name: "FK_TitleCandidates_PublicationMetadataVersions_PublicationMeta~",
                        column: x => x.PublicationMetadataId,
                        principalTable: "PublicationMetadataVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ResearchClaims",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ResearchDocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Text = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    SourceIds = table.Column<List<Guid>>(type: "uuid[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResearchClaims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ResearchClaims_ResearchDocuments_ResearchDocumentId",
                        column: x => x.ResearchDocumentId,
                        principalTable: "ResearchDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ResearchSources",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ResearchDocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    Title = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    Publisher = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    PublishedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Author = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    RetrievedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Facts = table.Column<List<string>>(type: "text[]", nullable: false),
                    Statistics = table.Column<List<string>>(type: "text[]", nullable: false),
                    Quotes = table.Column<List<string>>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResearchSources", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ResearchSources_ResearchDocuments_ResearchDocumentId",
                        column: x => x.ResearchDocumentId,
                        principalTable: "ResearchDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ScriptReviews",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ScriptId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReviewNumber = table.Column<int>(type: "integer", nullable: false),
                    ArtifactVersion = table.Column<int>(type: "integer", nullable: false),
                    Disposition = table.Column<int>(type: "integer", nullable: false),
                    Reviewer = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ReviewedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScriptReviews", x => x.Id);
                    table.UniqueConstraint("AK_ScriptReviews_ScriptId_Id", x => new { x.ScriptId, x.Id });
                    table.ForeignKey(
                        name: "FK_ScriptReviews_Scripts_ScriptId",
                        column: x => x.ScriptId,
                        principalTable: "Scripts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ScriptSections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ScriptId = table.Column<Guid>(type: "uuid", nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Narration = table.Column<string>(type: "character varying(16384)", maxLength: 16384, nullable: false),
                    VisualDirection = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScriptSections", x => x.Id);
                    table.UniqueConstraint("AK_ScriptSections_ScriptId_Id", x => new { x.ScriptId, x.Id });
                    table.ForeignKey(
                        name: "FK_ScriptSections_Scripts_ScriptId",
                        column: x => x.ScriptId,
                        principalTable: "Scripts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AnalyticsSnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChannelId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    ProductionId = table.Column<Guid>(type: "uuid", nullable: true),
                    PublicationId = table.Column<Guid>(type: "uuid", nullable: true),
                    Views = table.Column<long>(type: "bigint", nullable: false),
                    WatchTimeSeconds = table.Column<long>(type: "bigint", nullable: false),
                    AverageViewDurationSeconds = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: true),
                    ClickThroughRatePercent = table.Column<decimal>(type: "numeric(6,3)", precision: 6, scale: 3, nullable: true),
                    Likes = table.Column<long>(type: "bigint", nullable: false),
                    Comments = table.Column<long>(type: "bigint", nullable: false),
                    SubscribersGained = table.Column<long>(type: "bigint", nullable: false),
                    AverageRetentionPercent = table.Column<decimal>(type: "numeric(6,3)", precision: 6, scale: 3, nullable: true),
                    Impressions = table.Column<long>(type: "bigint", nullable: false),
                    Title = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ThumbnailId = table.Column<Guid>(type: "uuid", nullable: true),
                    ContentType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DurationSeconds = table.Column<int>(type: "integer", nullable: true),
                    PublishedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CapturedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnalyticsSnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AnalyticsSnapshots_Channels_ChannelId",
                        column: x => x.ChannelId,
                        principalTable: "Channels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AnalyticsSnapshots_Productions_ChannelId_ProductionId",
                        columns: x => new { x.ChannelId, x.ProductionId },
                        principalTable: "Productions",
                        principalColumns: new[] { "ChannelId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AnalyticsSnapshots_Publications_ProductionId_PublicationId",
                        columns: x => new { x.ProductionId, x.PublicationId },
                        principalTable: "Publications",
                        principalColumns: new[] { "ProductionId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AnalyticsSnapshots_Thumbnails_ProductionId_ThumbnailId",
                        columns: x => new { x.ProductionId, x.ThumbnailId },
                        principalTable: "Thumbnails",
                        principalColumns: new[] { "ProductionId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReviewFindings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ScriptId = table.Column<Guid>(type: "uuid", nullable: false),
                    ScriptReviewId = table.Column<Guid>(type: "uuid", nullable: false),
                    ScriptSectionId = table.Column<Guid>(type: "uuid", nullable: true),
                    ArtifactVersion = table.Column<int>(type: "integer", nullable: false),
                    Severity = table.Column<int>(type: "integer", nullable: false),
                    Disposition = table.Column<int>(type: "integer", nullable: false),
                    Description = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    RecommendedCorrection = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReviewFindings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReviewFindings_ScriptReviews_ScriptId_ScriptReviewId",
                        columns: x => new { x.ScriptId, x.ScriptReviewId },
                        principalTable: "ScriptReviews",
                        principalColumns: new[] { "ScriptId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ReviewFindings_ScriptSections_ScriptId_ScriptSectionId",
                        columns: x => new { x.ScriptId, x.ScriptSectionId },
                        principalTable: "ScriptSections",
                        principalColumns: new[] { "ScriptId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProductionAssets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Uri = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    MediaType = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: false),
                    Sha256Checksum = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ProducingWorkflowStepId = table.Column<Guid>(type: "uuid", nullable: true),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    ReplacesAssetId = table.Column<Guid>(type: "uuid", nullable: true),
                    SceneId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductionAssets", x => x.Id);
                    table.UniqueConstraint("AK_ProductionAssets_ProductionId_Id", x => new { x.ProductionId, x.Id });
                    table.ForeignKey(
                        name: "FK_ProductionAssets_ProductionAssets_ProductionId_ReplacesAsse~",
                        columns: x => new { x.ProductionId, x.ReplacesAssetId },
                        principalTable: "ProductionAssets",
                        principalColumns: new[] { "ProductionId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProductionAssets_Productions_ProductionId",
                        column: x => x.ProductionId,
                        principalTable: "Productions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ThumbnailCandidates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ThumbnailId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Prompt = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    AssetId = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ThumbnailCandidates", x => x.Id);
                    table.UniqueConstraint("AK_ThumbnailCandidates_ThumbnailId_Id", x => new { x.ThumbnailId, x.Id });
                    table.ForeignKey(
                        name: "FK_ThumbnailCandidates_ProductionAssets_ProductionId_AssetId",
                        columns: x => new { x.ProductionId, x.AssetId },
                        principalTable: "ProductionAssets",
                        principalColumns: new[] { "ProductionId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ThumbnailCandidates_Thumbnails_ProductionId_ThumbnailId",
                        columns: x => new { x.ProductionId, x.ThumbnailId },
                        principalTable: "Thumbnails",
                        principalColumns: new[] { "ProductionId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VideoRenders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductionId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    ProviderName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    RemoteJobId = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    FailureReason = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    SubmittedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FailedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancelledAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    OutputAssetId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VideoRenders", x => x.Id);
                    table.UniqueConstraint("AK_VideoRenders_ProductionId_Id", x => new { x.ProductionId, x.Id });
                    table.ForeignKey(
                        name: "FK_VideoRenders_ProductionAssets_ProductionId_OutputAssetId",
                        columns: x => new { x.ProductionId, x.OutputAssetId },
                        principalTable: "ProductionAssets",
                        principalColumns: new[] { "ProductionId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VideoRenders_Productions_ProductionId",
                        column: x => x.ProductionId,
                        principalTable: "Productions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WorkflowSteps",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductionId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkflowExecutionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    AttemptNumber = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    InputAssetId = table.Column<Guid>(type: "uuid", nullable: true),
                    OutputAssetId = table.Column<Guid>(type: "uuid", nullable: true),
                    FailureReason = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    Retryable = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkflowSteps", x => x.Id);
                    table.UniqueConstraint("AK_WorkflowSteps_ProductionId_Id", x => new { x.ProductionId, x.Id });
                    table.ForeignKey(
                        name: "FK_WorkflowSteps_ProductionAssets_ProductionId_InputAssetId",
                        columns: x => new { x.ProductionId, x.InputAssetId },
                        principalTable: "ProductionAssets",
                        principalColumns: new[] { "ProductionId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkflowSteps_WorkflowExecutions_ProductionId_WorkflowExecu~",
                        columns: x => new { x.ProductionId, x.WorkflowExecutionId },
                        principalTable: "WorkflowExecutions",
                        principalColumns: new[] { "ProductionId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SceneBriefs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductionId = table.Column<Guid>(type: "uuid", nullable: false),
                    VideoRenderId = table.Column<Guid>(type: "uuid", nullable: false),
                    ScriptId = table.Column<Guid>(type: "uuid", nullable: false),
                    ScriptSectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Order = table.Column<int>(type: "integer", nullable: false),
                    DurationSeconds = table.Column<int>(type: "integer", nullable: false),
                    Prompt = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    ClipAssetId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SceneBriefs", x => x.Id);
                    table.UniqueConstraint("AK_SceneBriefs_ProductionId_Id", x => new { x.ProductionId, x.Id });
                    table.ForeignKey(
                        name: "FK_SceneBriefs_ScriptSections_ScriptId_ScriptSectionId",
                        columns: x => new { x.ScriptId, x.ScriptSectionId },
                        principalTable: "ScriptSections",
                        principalColumns: new[] { "ScriptId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SceneBriefs_Scripts_ProductionId_ScriptId",
                        columns: x => new { x.ProductionId, x.ScriptId },
                        principalTable: "Scripts",
                        principalColumns: new[] { "ProductionId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SceneBriefs_VideoRenders_ProductionId_VideoRenderId",
                        columns: x => new { x.ProductionId, x.VideoRenderId },
                        principalTable: "VideoRenders",
                        principalColumns: new[] { "ProductionId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AnalyticsSnapshots_ChannelId_CapturedAtUtc",
                table: "AnalyticsSnapshots",
                columns: new[] { "ChannelId", "CapturedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AnalyticsSnapshots_ChannelId_ProductionId",
                table: "AnalyticsSnapshots",
                columns: new[] { "ChannelId", "ProductionId" });

            migrationBuilder.CreateIndex(
                name: "IX_AnalyticsSnapshots_ProductionId_PublicationId",
                table: "AnalyticsSnapshots",
                columns: new[] { "ProductionId", "PublicationId" });

            migrationBuilder.CreateIndex(
                name: "IX_AnalyticsSnapshots_ProductionId_ThumbnailId",
                table: "AnalyticsSnapshots",
                columns: new[] { "ProductionId", "ThumbnailId" });

            migrationBuilder.CreateIndex(
                name: "IX_Approvals_DecidedByUserId",
                table: "Approvals",
                column: "DecidedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Approvals_ProductionId_Gate_ArtifactVersion",
                table: "Approvals",
                columns: new[] { "ProductionId", "Gate", "ArtifactVersion" },
                unique: true,
                filter: "\"Decision\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_Approvals_RequestedByUserId",
                table: "Approvals",
                column: "RequestedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CalendarReschedules_CalendarSlotId",
                table: "CalendarReschedules",
                column: "CalendarSlotId");

            migrationBuilder.CreateIndex(
                name: "IX_CalendarReschedules_ChangedByUserId",
                table: "CalendarReschedules",
                column: "ChangedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_CalendarSlots_CalendarId_ContentIdeaId",
                table: "CalendarSlots",
                columns: new[] { "CalendarId", "ContentIdeaId" },
                unique: true,
                filter: "\"ContentIdeaId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CalendarSlots_CalendarId_ScheduledAtUtc",
                table: "CalendarSlots",
                columns: new[] { "CalendarId", "ScheduledAtUtc" },
                unique: true,
                filter: "\"Status\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_CalendarSlots_ChannelId_CalendarId",
                table: "CalendarSlots",
                columns: new[] { "ChannelId", "CalendarId" });

            migrationBuilder.CreateIndex(
                name: "IX_CalendarSlots_ChannelId_ContentIdeaId",
                table: "CalendarSlots",
                columns: new[] { "ChannelId", "ContentIdeaId" });

            migrationBuilder.CreateIndex(
                name: "IX_ChannelMemories_ChannelId_Kind_CreatedAtUtc",
                table: "ChannelMemories",
                columns: new[] { "ChannelId", "Kind", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ChannelProfiles_ChannelId",
                table: "ChannelProfiles",
                column: "ChannelId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Channels_OwnerUserId",
                table: "Channels",
                column: "OwnerUserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ChannelStrategies_ChannelId",
                table: "ChannelStrategies",
                column: "ChannelId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ContentCalendars_ChannelId",
                table: "ContentCalendars",
                column: "ChannelId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ContentIdeas_ChannelId_CreatedAtUtc",
                table: "ContentIdeas",
                columns: new[] { "ChannelId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_KeyVaultSecretReferences_ProviderConfigurationId_Key",
                table: "KeyVaultSecretReferences",
                columns: new[] { "ProviderConfigurationId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MetadataChapters_PublicationMetadataId_Order",
                table: "MetadataChapters",
                columns: new[] { "PublicationMetadataId", "Order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MetadataChapters_PublicationMetadataId_StartSeconds",
                table: "MetadataChapters",
                columns: new[] { "PublicationMetadataId", "StartSeconds" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_NonSecretProviderSettings_ProviderConfigurationId_Key",
                table: "NonSecretProviderSettings",
                columns: new[] { "ProviderConfigurationId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProductionAssets_ProductionId_Kind_VersionNumber",
                table: "ProductionAssets",
                columns: new[] { "ProductionId", "Kind", "VersionNumber" },
                unique: true,
                filter: "\"SceneId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionAssets_ProductionId_Kind_VersionNumber_SceneId",
                table: "ProductionAssets",
                columns: new[] { "ProductionId", "Kind", "VersionNumber", "SceneId" },
                unique: true,
                filter: "\"SceneId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionAssets_ProductionId_ProducingWorkflowStepId",
                table: "ProductionAssets",
                columns: new[] { "ProductionId", "ProducingWorkflowStepId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductionAssets_ProductionId_ReplacesAssetId",
                table: "ProductionAssets",
                columns: new[] { "ProductionId", "ReplacesAssetId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductionAssets_ProductionId_SceneId",
                table: "ProductionAssets",
                columns: new[] { "ProductionId", "SceneId" });

            migrationBuilder.CreateIndex(
                name: "IX_Productions_ChannelId_ContentIdeaId",
                table: "Productions",
                columns: new[] { "ChannelId", "ContentIdeaId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProviderConfigurations_ChannelId_Kind",
                table: "ProviderConfigurations",
                columns: new[] { "ChannelId", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PublicationMetadataVersions_ProductionId_VersionNumber",
                table: "PublicationMetadataVersions",
                columns: new[] { "ProductionId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Publications_ProductionId",
                table: "Publications",
                column: "ProductionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Publications_UploadSessionId",
                table: "Publications",
                column: "UploadSessionId",
                unique: true,
                filter: "\"UploadSessionId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Publications_YouTubeVideoId",
                table: "Publications",
                column: "YouTubeVideoId",
                unique: true,
                filter: "\"YouTubeVideoId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ResearchClaims_ResearchDocumentId",
                table: "ResearchClaims",
                column: "ResearchDocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_ResearchDocuments_ProductionId_VersionNumber",
                table: "ResearchDocuments",
                columns: new[] { "ProductionId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ResearchSources_ResearchDocumentId_Url",
                table: "ResearchSources",
                columns: new[] { "ResearchDocumentId", "Url" });

            migrationBuilder.CreateIndex(
                name: "IX_ReviewFindings_ScriptId_ScriptReviewId",
                table: "ReviewFindings",
                columns: new[] { "ScriptId", "ScriptReviewId" });

            migrationBuilder.CreateIndex(
                name: "IX_ReviewFindings_ScriptId_ScriptSectionId",
                table: "ReviewFindings",
                columns: new[] { "ScriptId", "ScriptSectionId" });

            migrationBuilder.CreateIndex(
                name: "IX_SceneBriefs_ProductionId_ScriptId",
                table: "SceneBriefs",
                columns: new[] { "ProductionId", "ScriptId" });

            migrationBuilder.CreateIndex(
                name: "IX_SceneBriefs_ProductionId_VideoRenderId",
                table: "SceneBriefs",
                columns: new[] { "ProductionId", "VideoRenderId" });

            migrationBuilder.CreateIndex(
                name: "IX_SceneBriefs_ScriptId_ScriptSectionId",
                table: "SceneBriefs",
                columns: new[] { "ScriptId", "ScriptSectionId" });

            migrationBuilder.CreateIndex(
                name: "IX_SceneBriefs_VideoRenderId_Order",
                table: "SceneBriefs",
                columns: new[] { "VideoRenderId", "Order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SceneBriefs_VideoRenderId_ScriptSectionId",
                table: "SceneBriefs",
                columns: new[] { "VideoRenderId", "ScriptSectionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ScriptReviews_ScriptId_ReviewNumber",
                table: "ScriptReviews",
                columns: new[] { "ScriptId", "ReviewNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Scripts_ProductionId_VersionNumber",
                table: "Scripts",
                columns: new[] { "ProductionId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ScriptSections_ScriptId_Order",
                table: "ScriptSections",
                columns: new[] { "ScriptId", "Order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ThumbnailCandidates_ProductionId_AssetId",
                table: "ThumbnailCandidates",
                columns: new[] { "ProductionId", "AssetId" });

            migrationBuilder.CreateIndex(
                name: "IX_ThumbnailCandidates_ProductionId_ThumbnailId",
                table: "ThumbnailCandidates",
                columns: new[] { "ProductionId", "ThumbnailId" });

            migrationBuilder.CreateIndex(
                name: "IX_ThumbnailCandidates_ThumbnailId_Status",
                table: "ThumbnailCandidates",
                columns: new[] { "ThumbnailId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Thumbnails_ProductionId_VersionNumber",
                table: "Thumbnails",
                columns: new[] { "ProductionId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TitleCandidates_PublicationMetadataId_Title",
                table: "TitleCandidates",
                columns: new[] { "PublicationMetadataId", "Title" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VideoRenders_ProductionId_OutputAssetId",
                table: "VideoRenders",
                columns: new[] { "ProductionId", "OutputAssetId" });

            migrationBuilder.CreateIndex(
                name: "IX_VideoRenders_ProductionId_VersionNumber",
                table: "VideoRenders",
                columns: new[] { "ProductionId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_VideoRenders_ProviderName_RemoteJobId",
                table: "VideoRenders",
                columns: new[] { "ProviderName", "RemoteJobId" },
                unique: true,
                filter: "\"RemoteJobId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowSteps_ProductionId_InputAssetId",
                table: "WorkflowSteps",
                columns: new[] { "ProductionId", "InputAssetId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowSteps_ProductionId_WorkflowExecutionId",
                table: "WorkflowSteps",
                columns: new[] { "ProductionId", "WorkflowExecutionId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowSteps_WorkflowExecutionId_Key_AttemptNumber",
                table: "WorkflowSteps",
                columns: new[] { "WorkflowExecutionId", "Key", "AttemptNumber" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_ProductionAssets_SceneBriefs_ProductionId_SceneId",
                table: "ProductionAssets",
                columns: new[] { "ProductionId", "SceneId" },
                principalTable: "SceneBriefs",
                principalColumns: new[] { "ProductionId", "Id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProductionAssets_WorkflowSteps_ProductionId_ProducingWorkfl~",
                table: "ProductionAssets",
                columns: new[] { "ProductionId", "ProducingWorkflowStepId" },
                principalTable: "WorkflowSteps",
                principalColumns: new[] { "ProductionId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ContentIdeas_Channels_ChannelId",
                table: "ContentIdeas");

            migrationBuilder.DropForeignKey(
                name: "FK_Productions_Channels_ChannelId",
                table: "Productions");

            migrationBuilder.DropForeignKey(
                name: "FK_ProductionAssets_Productions_ProductionId",
                table: "ProductionAssets");

            migrationBuilder.DropForeignKey(
                name: "FK_Scripts_Productions_ProductionId",
                table: "Scripts");

            migrationBuilder.DropForeignKey(
                name: "FK_VideoRenders_Productions_ProductionId",
                table: "VideoRenders");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkflowExecutions_Productions_ProductionId",
                table: "WorkflowExecutions");

            migrationBuilder.DropForeignKey(
                name: "FK_ProductionAssets_SceneBriefs_ProductionId_SceneId",
                table: "ProductionAssets");

            migrationBuilder.DropForeignKey(
                name: "FK_ProductionAssets_WorkflowSteps_ProductionId_ProducingWorkfl~",
                table: "ProductionAssets");

            migrationBuilder.DropTable(
                name: "AnalyticsSnapshots");

            migrationBuilder.DropTable(
                name: "Approvals");

            migrationBuilder.DropTable(
                name: "CalendarReschedules");

            migrationBuilder.DropTable(
                name: "ChannelMemories");

            migrationBuilder.DropTable(
                name: "ChannelProfiles");

            migrationBuilder.DropTable(
                name: "ChannelStrategies");

            migrationBuilder.DropTable(
                name: "KeyVaultSecretReferences");

            migrationBuilder.DropTable(
                name: "MetadataChapters");

            migrationBuilder.DropTable(
                name: "NonSecretProviderSettings");

            migrationBuilder.DropTable(
                name: "ResearchClaims");

            migrationBuilder.DropTable(
                name: "ResearchSources");

            migrationBuilder.DropTable(
                name: "ReviewFindings");

            migrationBuilder.DropTable(
                name: "ThumbnailCandidates");

            migrationBuilder.DropTable(
                name: "TitleCandidates");

            migrationBuilder.DropTable(
                name: "Publications");

            migrationBuilder.DropTable(
                name: "CalendarSlots");

            migrationBuilder.DropTable(
                name: "ProviderConfigurations");

            migrationBuilder.DropTable(
                name: "ResearchDocuments");

            migrationBuilder.DropTable(
                name: "ScriptReviews");

            migrationBuilder.DropTable(
                name: "Thumbnails");

            migrationBuilder.DropTable(
                name: "PublicationMetadataVersions");

            migrationBuilder.DropTable(
                name: "ContentCalendars");

            migrationBuilder.DropTable(
                name: "Channels");

            migrationBuilder.DropTable(
                name: "Productions");

            migrationBuilder.DropTable(
                name: "ContentIdeas");

            migrationBuilder.DropTable(
                name: "SceneBriefs");

            migrationBuilder.DropTable(
                name: "ScriptSections");

            migrationBuilder.DropTable(
                name: "VideoRenders");

            migrationBuilder.DropTable(
                name: "Scripts");

            migrationBuilder.DropTable(
                name: "WorkflowSteps");

            migrationBuilder.DropTable(
                name: "ProductionAssets");

            migrationBuilder.DropTable(
                name: "WorkflowExecutions");
        }
    }
}
