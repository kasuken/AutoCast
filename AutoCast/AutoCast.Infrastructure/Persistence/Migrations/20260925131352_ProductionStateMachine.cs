using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AutoCast.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProductionStateMachine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ApprovalWaitResumeState",
                table: "Productions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CancellationReason",
                table: "Productions",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CancelledAtUtc",
                table: "Productions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CancelledFromState",
                table: "Productions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FailedAtUtc",
                table: "Productions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FailedStage",
                table: "Productions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FailedWorkflowStepId",
                table: "Productions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FailureReason",
                table: "Productions",
                type: "character varying(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LastSuccessfulState",
                table: "Productions",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<Guid>(
                name: "PendingApprovalId",
                table: "Productions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PendingApprovalWorkflowStepId",
                table: "Productions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Retryable",
                table: "Productions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Approvals_ProductionId_Id",
                table: "Approvals",
                columns: new[] { "ProductionId", "Id" });

            migrationBuilder.CreateTable(
                name: "ProductionStateTransitions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProductionId = table.Column<Guid>(type: "uuid", nullable: false),
                    FromState = table.Column<int>(type: "integer", nullable: false),
                    ToState = table.Column<int>(type: "integer", nullable: false),
                    LastSuccessfulState = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    OriginatingWorkflowStepId = table.Column<Guid>(type: "uuid", nullable: false),
                    RelatedWorkflowStepId = table.Column<Guid>(type: "uuid", nullable: true),
                    ApprovalId = table.Column<Guid>(type: "uuid", nullable: true),
                    Reason = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    Retryable = table.Column<bool>(type: "boolean", nullable: false),
                    ChangedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AggregateVersion = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductionStateTransitions", x => x.Id);
                    table.CheckConstraint("CK_ProductionStateTransitions_AggregateVersion", "\"AggregateVersion\" > 0");
                    table.CheckConstraint("CK_ProductionStateTransitions_Approval", "(\"Kind\" IN (3, 4) AND \"ApprovalId\" IS NOT NULL) OR (\"Kind\" NOT IN (3, 4) AND \"ApprovalId\" IS NULL)");
                    table.CheckConstraint("CK_ProductionStateTransitions_Kind", "\"Kind\" BETWEEN 1 AND 6");
                    table.CheckConstraint("CK_ProductionStateTransitions_Reason", "(\"Kind\" NOT IN (2, 6) OR \"Reason\" IS NOT NULL)");
                    table.CheckConstraint("CK_ProductionStateTransitions_Retry", "(\"Kind\" = 5 AND \"RelatedWorkflowStepId\" IS NOT NULL) OR (\"Kind\" <> 5 AND \"RelatedWorkflowStepId\" IS NULL)");
                    table.CheckConstraint("CK_ProductionStateTransitions_Retryable", "(NOT \"Retryable\" OR \"Kind\" = 2)");
                    table.CheckConstraint("CK_ProductionStateTransitions_StateChange", "\"FromState\" <> \"ToState\" AND \"FromState\" BETWEEN 1 AND 14 AND \"ToState\" BETWEEN 1 AND 14 AND \"LastSuccessfulState\" BETWEEN 1 AND 11");
                    table.ForeignKey(
                        name: "FK_ProductionStateTransitions_Approvals_ProductionId_ApprovalId",
                        columns: x => new { x.ProductionId, x.ApprovalId },
                        principalTable: "Approvals",
                        principalColumns: new[] { "ProductionId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProductionStateTransitions_Productions_ProductionId",
                        column: x => x.ProductionId,
                        principalTable: "Productions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProductionStateTransitions_WorkflowSteps_ProductionId_Origi~",
                        columns: x => new { x.ProductionId, x.OriginatingWorkflowStepId },
                        principalTable: "WorkflowSteps",
                        principalColumns: new[] { "ProductionId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProductionStateTransitions_WorkflowSteps_ProductionId_Relat~",
                        columns: x => new { x.ProductionId, x.RelatedWorkflowStepId },
                        principalTable: "WorkflowSteps",
                        principalColumns: new[] { "ProductionId", "Id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Productions_ApprovalWaitContext",
                table: "Productions",
                sql: "(\"State\" = 13 AND \"ApprovalWaitResumeState\" IS NOT NULL AND \"ApprovalWaitResumeState\" BETWEEN 1 AND 10 AND \"PendingApprovalId\" IS NOT NULL AND \"PendingApprovalWorkflowStepId\" IS NOT NULL) OR (\"State\" <> 13 AND \"ApprovalWaitResumeState\" IS NULL AND \"PendingApprovalId\" IS NULL AND \"PendingApprovalWorkflowStepId\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Productions_CancellationContext",
                table: "Productions",
                sql: "(\"State\" = 14 AND \"CancelledFromState\" IS NOT NULL AND (\"CancelledFromState\" BETWEEN 1 AND 10 OR \"CancelledFromState\" IN (12, 13)) AND \"CancelledAtUtc\" IS NOT NULL AND \"CancellationReason\" IS NOT NULL) OR (\"State\" <> 14 AND \"CancelledFromState\" IS NULL AND \"CancelledAtUtc\" IS NULL AND \"CancellationReason\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Productions_FailureContext",
                table: "Productions",
                sql: "(\"State\" <> 12 OR (\"FailedStage\" IS NOT NULL AND \"FailedStage\" BETWEEN 1 AND 10 AND \"FailedWorkflowStepId\" IS NOT NULL AND \"FailureReason\" IS NOT NULL AND \"FailedAtUtc\" IS NOT NULL)) AND (NOT \"Retryable\" OR \"State\" = 12)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Productions_LastSuccessfulState",
                table: "Productions",
                sql: "\"LastSuccessfulState\" BETWEEN 1 AND 11");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Productions_State",
                table: "Productions",
                sql: "\"State\" BETWEEN 1 AND 14");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionStateTransitions_ProductionId_AggregateVersion",
                table: "ProductionStateTransitions",
                columns: new[] { "ProductionId", "AggregateVersion" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductionStateTransitions_ProductionId_ApprovalId",
                table: "ProductionStateTransitions",
                columns: new[] { "ProductionId", "ApprovalId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductionStateTransitions_ProductionId_ChangedAtUtc",
                table: "ProductionStateTransitions",
                columns: new[] { "ProductionId", "ChangedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductionStateTransitions_ProductionId_OriginatingWorkflow~",
                table: "ProductionStateTransitions",
                columns: new[] { "ProductionId", "OriginatingWorkflowStepId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductionStateTransitions_ProductionId_RelatedWorkflowStep~",
                table: "ProductionStateTransitions",
                columns: new[] { "ProductionId", "RelatedWorkflowStepId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProductionStateTransitions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Productions_ApprovalWaitContext",
                table: "Productions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Productions_CancellationContext",
                table: "Productions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Productions_FailureContext",
                table: "Productions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Productions_LastSuccessfulState",
                table: "Productions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Productions_State",
                table: "Productions");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Approvals_ProductionId_Id",
                table: "Approvals");

            migrationBuilder.DropColumn(
                name: "ApprovalWaitResumeState",
                table: "Productions");

            migrationBuilder.DropColumn(
                name: "CancellationReason",
                table: "Productions");

            migrationBuilder.DropColumn(
                name: "CancelledAtUtc",
                table: "Productions");

            migrationBuilder.DropColumn(
                name: "CancelledFromState",
                table: "Productions");

            migrationBuilder.DropColumn(
                name: "FailedAtUtc",
                table: "Productions");

            migrationBuilder.DropColumn(
                name: "FailedStage",
                table: "Productions");

            migrationBuilder.DropColumn(
                name: "FailedWorkflowStepId",
                table: "Productions");

            migrationBuilder.DropColumn(
                name: "FailureReason",
                table: "Productions");

            migrationBuilder.DropColumn(
                name: "LastSuccessfulState",
                table: "Productions");

            migrationBuilder.DropColumn(
                name: "PendingApprovalId",
                table: "Productions");

            migrationBuilder.DropColumn(
                name: "PendingApprovalWorkflowStepId",
                table: "Productions");

            migrationBuilder.DropColumn(
                name: "Retryable",
                table: "Productions");
        }
    }
}
