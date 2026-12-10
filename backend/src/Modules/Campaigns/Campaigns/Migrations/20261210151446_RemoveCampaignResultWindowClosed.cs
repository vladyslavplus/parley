using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parley.Campaigns.Migrations
{
    /// <inheritdoc />
    public partial class RemoveCampaignResultWindowClosed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "window_closed",
                schema: "campaigns",
                table: "campaign_results");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "window_closed",
                schema: "campaigns",
                table: "campaign_results",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }
    }
}
