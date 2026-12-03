using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vitarish.Clinic.Infrastructure.Migrations.ClinicDb
{
    /// <inheritdoc />
    public partial class ClinicResearchBackfill : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "Clinic");

            migrationBuilder.CreateTable(
                name: "ResearchBackfillCheckpoints",
                schema: "Clinic",
                columns: table => new
                {
                    PracticeId = table.Column<string>(type: "text", nullable: false),
                    GenerationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    HighestSequence = table.Column<long>(type: "bigint", nullable: false),
                    CommittedCount = table.Column<long>(type: "bigint", nullable: false),
                    AfterId = table.Column<Guid>(type: "uuid", nullable: true),
                    Version = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResearchBackfillCheckpoints", x => new { x.PracticeId, x.GenerationId, x.Kind });
                });

            migrationBuilder.CreateTable(
                name: "ResearchBackfillSources",
                schema: "Clinic",
                columns: table => new
                {
                    PracticeId = table.Column<string>(type: "text", nullable: false),
                    GenerationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    SourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    PatientId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResearchBackfillSources", x => new { x.PracticeId, x.GenerationId, x.Kind, x.SourceId });
                    table.ForeignKey(
                        name: "FK_ResearchBackfillSources_ResearchBackfillCheckpoints_Practic~",
                        columns: x => new { x.PracticeId, x.GenerationId, x.Kind },
                        principalSchema: "Clinic",
                        principalTable: "ResearchBackfillCheckpoints",
                        principalColumns: new[] { "PracticeId", "GenerationId", "Kind" },
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ResearchBackfillSources",
                schema: "Clinic");

            migrationBuilder.DropTable(
                name: "ResearchBackfillCheckpoints",
                schema: "Clinic");
        }
    }
}
