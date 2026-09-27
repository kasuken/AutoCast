using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCast.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChannelApprovalGateFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "MetadataApprovalGateEnabled",
                table: "ChannelProfiles",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "ScriptApprovalGateEnabled",
                table: "ChannelProfiles",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "TopicApprovalGateEnabled",
                table: "ChannelProfiles",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "VideoApprovalGateEnabled",
                table: "ChannelProfiles",
                type: "boolean",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MetadataApprovalGateEnabled",
                table: "ChannelProfiles");

            migrationBuilder.DropColumn(
                name: "ScriptApprovalGateEnabled",
                table: "ChannelProfiles");

            migrationBuilder.DropColumn(
                name: "TopicApprovalGateEnabled",
                table: "ChannelProfiles");

            migrationBuilder.DropColumn(
                name: "VideoApprovalGateEnabled",
                table: "ChannelProfiles");
        }
    }
}
