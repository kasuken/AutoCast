using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCast.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProductionAssetDuration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DurationSeconds",
                table: "ProductionAssets",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DurationSeconds",
                table: "ProductionAssets");
        }
    }
}
