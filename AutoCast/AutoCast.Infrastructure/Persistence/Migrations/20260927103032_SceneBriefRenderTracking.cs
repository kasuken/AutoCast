using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCast.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SceneBriefRenderTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AttemptCount",
                table: "SceneBriefs",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CompletedAtUtc",
                table: "SceneBriefs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FailedAtUtc",
                table: "SceneBriefs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FailureReason",
                table: "SceneBriefs",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RemoteJobId",
                table: "SceneBriefs",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Status",
                table: "SceneBriefs",
                type: "integer",
                nullable: false,
                defaultValue: 1); // SceneRenderStatus.Pending: any pre-existing row backfills to "not yet submitted".

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SubmittedAtUtc",
                table: "SceneBriefs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SceneBriefs_RemoteJobId",
                table: "SceneBriefs",
                column: "RemoteJobId",
                unique: true,
                filter: "\"RemoteJobId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SceneBriefs_RemoteJobId",
                table: "SceneBriefs");

            migrationBuilder.DropColumn(
                name: "AttemptCount",
                table: "SceneBriefs");

            migrationBuilder.DropColumn(
                name: "CompletedAtUtc",
                table: "SceneBriefs");

            migrationBuilder.DropColumn(
                name: "FailedAtUtc",
                table: "SceneBriefs");

            migrationBuilder.DropColumn(
                name: "FailureReason",
                table: "SceneBriefs");

            migrationBuilder.DropColumn(
                name: "RemoteJobId",
                table: "SceneBriefs");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "SceneBriefs");

            migrationBuilder.DropColumn(
                name: "SubmittedAtUtc",
                table: "SceneBriefs");
        }
    }
}
