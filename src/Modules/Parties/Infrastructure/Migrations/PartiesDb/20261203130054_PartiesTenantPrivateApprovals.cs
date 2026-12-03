using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Vitarish.Parties.Infrastructure.Migrations.PartiesDb
{
    /// <inheritdoc />
    public partial class PartiesTenantPrivateApprovals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PrivateApprovals",
                schema: "Parties",
                table: "Tenants",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PrivateApprovals",
                schema: "Parties",
                table: "Tenants");
        }
    }
}
