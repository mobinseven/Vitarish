using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vitarish.Clinic.Infrastructure.Migrations.ClinicDb
{
    /// <inheritdoc />
    public partial class ClinicResearchPublicationApprovals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ReviewApprovalsJson",
                schema: "Clinic",
                table: "ResearchPublications",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ReviewApprovalsJson",
                schema: "Clinic",
                table: "ResearchPublications");
        }
    }
}
