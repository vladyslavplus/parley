using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parley.Insights.Migrations
{
    /// <inheritdoc />
    public partial class AddMlEconomicsAndPriorityValue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "clv_segment",
                schema: "insights",
                table: "priority_items",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "clv_value",
                schema: "insights",
                table: "priority_items",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "expected_value",
                schema: "insights",
                table: "priority_items",
                type: "numeric(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "contact_cost",
                schema: "insights",
                table: "ml_settings",
                type: "numeric(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "default_conversion_value",
                schema: "insights",
                table: "ml_settings",
                type: "numeric(18,2)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "clv_segment",
                schema: "insights",
                table: "priority_items");

            migrationBuilder.DropColumn(
                name: "clv_value",
                schema: "insights",
                table: "priority_items");

            migrationBuilder.DropColumn(
                name: "expected_value",
                schema: "insights",
                table: "priority_items");

            migrationBuilder.DropColumn(
                name: "contact_cost",
                schema: "insights",
                table: "ml_settings");

            migrationBuilder.DropColumn(
                name: "default_conversion_value",
                schema: "insights",
                table: "ml_settings");
        }
    }
}
