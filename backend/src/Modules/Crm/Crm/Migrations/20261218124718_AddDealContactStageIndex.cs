using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parley.Crm.Migrations
{
    /// <inheritdoc />
    public partial class AddDealContactStageIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_deals_organization_id_contact_id_stage_id",
                schema: "crm",
                table: "deals",
                columns: new[] { "organization_id", "contact_id", "stage_id" },
                filter: "\"deleted_at\" IS NULL AND \"contact_id\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_deals_organization_id_contact_id_stage_id",
                schema: "crm",
                table: "deals");
        }
    }
}
