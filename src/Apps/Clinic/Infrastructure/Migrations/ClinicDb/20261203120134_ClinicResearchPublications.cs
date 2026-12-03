using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vitarish.Clinic.Infrastructure.Migrations.ClinicDb
{
    /// <inheritdoc />
    public partial class ClinicResearchPublications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ResearchPublications",
                schema: "Clinic",
                columns: table => new
                {
                    PracticeId = table.Column<string>(type: "text", nullable: false),
                    RevisionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    DefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    DefinitionVersion = table.Column<int>(type: "integer", nullable: false),
                    PeriodStart = table.Column<DateOnly>(type: "date", nullable: false),
                    PeriodEndExclusive = table.Column<DateOnly>(type: "date", nullable: false),
                    SourceCutoff = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    HighestSourceSequence = table.Column<long>(type: "bigint", nullable: false),
                    CommittedSourceChanges = table.Column<long>(type: "bigint", nullable: false),
                    DecisionReference = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResearchPublications", x => new { x.PracticeId, x.RevisionId });
                });

            migrationBuilder.CreateTable(
                name: "ResearchPublicationContributions",
                schema: "Clinic",
                columns: table => new
                {
                    PracticeId = table.Column<string>(type: "text", nullable: false),
                    RevisionId = table.Column<Guid>(type: "uuid", nullable: false),
                    UnitId = table.Column<Guid>(type: "uuid", nullable: false),
                    OutcomeCell = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResearchPublicationContributions", x => new { x.PracticeId, x.RevisionId, x.UnitId });
                    table.ForeignKey(
                        name: "FK_ResearchPublicationContributions_ResearchPublications_Pract~",
                        columns: x => new { x.PracticeId, x.RevisionId },
                        principalSchema: "Clinic",
                        principalTable: "ResearchPublications",
                        principalColumns: new[] { "PracticeId", "RevisionId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ResearchPublicationMeasures",
                schema: "Clinic",
                columns: table => new
                {
                    PracticeId = table.Column<string>(type: "text", nullable: false),
                    RevisionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    MeasureKey = table.Column<string>(type: "text", nullable: false),
                    Percentage = table.Column<decimal>(type: "numeric", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResearchPublicationMeasures", x => new { x.PracticeId, x.RevisionId, x.Position });
                    table.ForeignKey(
                        name: "FK_ResearchPublicationMeasures_ResearchPublications_PracticeId~",
                        columns: x => new { x.PracticeId, x.RevisionId },
                        principalSchema: "Clinic",
                        principalTable: "ResearchPublications",
                        principalColumns: new[] { "PracticeId", "RevisionId" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "UX_ResearchPublications_Practice_Sequence",
                schema: "Clinic",
                table: "ResearchPublications",
                columns: new[] { "PracticeId", "Sequence" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ResearchPublicationContributions",
                schema: "Clinic");

            migrationBuilder.DropTable(
                name: "ResearchPublicationMeasures",
                schema: "Clinic");

            migrationBuilder.DropTable(
                name: "ResearchPublications",
                schema: "Clinic");
        }
    }
}
