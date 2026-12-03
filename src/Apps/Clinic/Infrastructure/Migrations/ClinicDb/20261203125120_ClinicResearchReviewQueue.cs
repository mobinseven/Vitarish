using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vitarish.Clinic.Infrastructure.Migrations.ClinicDb
{
    /// <inheritdoc />
    public partial class ClinicResearchReviewQueue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ResearchReviewCases",
                schema: "Clinic",
                columns: table => new
                {
                    PracticeId = table.Column<string>(type: "text", nullable: false),
                    CaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    PatientId = table.Column<Guid>(type: "uuid", nullable: false),
                    DefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    DefinitionVersion = table.Column<int>(type: "integer", nullable: false),
                    PeriodStart = table.Column<DateOnly>(type: "date", nullable: false),
                    PeriodEndExclusive = table.Column<DateOnly>(type: "date", nullable: false),
                    HighestSequence = table.Column<long>(type: "bigint", nullable: false),
                    CommittedCount = table.Column<long>(type: "bigint", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    OutcomeCells = table.Column<string[]>(type: "text[]", nullable: false),
                    FinalChoice = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResearchReviewCases", x => new { x.PracticeId, x.CaseId });
                });

            migrationBuilder.CreateTable(
                name: "ResearchReviewDecisions",
                schema: "Clinic",
                columns: table => new
                {
                    PracticeId = table.Column<string>(type: "text", nullable: false),
                    CaseId = table.Column<Guid>(type: "uuid", nullable: false),
                    CommandId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExpectedVersion = table.Column<long>(type: "bigint", nullable: false),
                    ReviewerId = table.Column<string>(type: "text", nullable: false),
                    Choice = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<int>(type: "integer", nullable: false),
                    OutcomeCell = table.Column<string>(type: "text", nullable: true),
                    DecisionReference = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResearchReviewDecisions", x => new { x.PracticeId, x.CaseId, x.CommandId });
                    table.ForeignKey(
                        name: "FK_ResearchReviewDecisions_ResearchReviewCases_PracticeId_Case~",
                        columns: x => new { x.PracticeId, x.CaseId },
                        principalSchema: "Clinic",
                        principalTable: "ResearchReviewCases",
                        principalColumns: new[] { "PracticeId", "CaseId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "UX_ResearchReviewCases_EvidenceRevision",
                schema: "Clinic",
                table: "ResearchReviewCases",
                columns: new[] { "PracticeId", "PatientId", "DefinitionId", "DefinitionVersion", "PeriodStart", "PeriodEndExclusive", "HighestSequence", "CommittedCount" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ResearchReviewDecisions",
                schema: "Clinic");

            migrationBuilder.DropTable(
                name: "ResearchReviewCases",
                schema: "Clinic");
        }
    }
}
