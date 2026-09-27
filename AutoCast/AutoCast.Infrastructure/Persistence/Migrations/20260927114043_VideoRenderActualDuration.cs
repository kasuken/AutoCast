using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCast.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VideoRenderActualDuration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ActualDurationSeconds",
                table: "VideoRenders",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ActualDurationSeconds",
                table: "VideoRenders");
        }
    }
}
