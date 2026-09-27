using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCast.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VideoValidationFindings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastValidatedAtUtc",
                table: "VideoRenders",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "LastValidationPassed",
                table: "VideoRenders",
                type: "boolean",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "VideoValidationFindings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    VideoRenderId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Message = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    SceneId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VideoValidationFindings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_VideoValidationFindings_SceneBriefs_SceneId",
                        column: x => x.SceneId,
                        principalTable: "SceneBriefs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_VideoValidationFindings_VideoRenders_VideoRenderId",
                        column: x => x.VideoRenderId,
                        principalTable: "VideoRenders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VideoValidationFindings_SceneId",
                table: "VideoValidationFindings",
                column: "SceneId");

            migrationBuilder.CreateIndex(
                name: "IX_VideoValidationFindings_VideoRenderId",
                table: "VideoValidationFindings",
                column: "VideoRenderId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VideoValidationFindings");

            migrationBuilder.DropColumn(
                name: "LastValidatedAtUtc",
                table: "VideoRenders");

            migrationBuilder.DropColumn(
                name: "LastValidationPassed",
                table: "VideoRenders");
        }
    }
}
