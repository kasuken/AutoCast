using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCast.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ApprovalRejectedStateTransitionConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ProductionStateTransitions_Approval",
                table: "ProductionStateTransitions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ProductionStateTransitions_Kind",
                table: "ProductionStateTransitions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ProductionStateTransitions_Reason",
                table: "ProductionStateTransitions");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProductionStateTransitions_Approval",
                table: "ProductionStateTransitions",
                sql: "(\"Kind\" IN (3, 4, 7) AND \"ApprovalId\" IS NOT NULL) OR (\"Kind\" NOT IN (3, 4, 7) AND \"ApprovalId\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProductionStateTransitions_Kind",
                table: "ProductionStateTransitions",
                sql: "\"Kind\" BETWEEN 1 AND 7");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProductionStateTransitions_Reason",
                table: "ProductionStateTransitions",
                sql: "(\"Kind\" NOT IN (2, 6, 7) OR \"Reason\" IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ProductionStateTransitions_Approval",
                table: "ProductionStateTransitions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ProductionStateTransitions_Kind",
                table: "ProductionStateTransitions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ProductionStateTransitions_Reason",
                table: "ProductionStateTransitions");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProductionStateTransitions_Approval",
                table: "ProductionStateTransitions",
                sql: "(\"Kind\" IN (3, 4) AND \"ApprovalId\" IS NOT NULL) OR (\"Kind\" NOT IN (3, 4) AND \"ApprovalId\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProductionStateTransitions_Kind",
                table: "ProductionStateTransitions",
                sql: "\"Kind\" BETWEEN 1 AND 6");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ProductionStateTransitions_Reason",
                table: "ProductionStateTransitions",
                sql: "(\"Kind\" NOT IN (2, 6) OR \"Reason\" IS NOT NULL)");
        }
    }
}
