using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parley.Insights.Migrations
{
    /// <inheritdoc />
    public partial class AddClvRefitAndOrgModels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "organization_id",
                schema: "insights",
                table: "model_versions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "clv_refit_runs",
                schema: "insights",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    started_by = table.Column<Guid>(type: "uuid", nullable: true),
                    model_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    customers_used = table.Column<int>(type: "integer", nullable: false),
                    repeat_customers_used = table.Column<int>(type: "integer", nullable: false),
                    error_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    started_at = table.Column<DateTime>(type: "timestamptz", nullable: true),
                    completed_at = table.Column<DateTime>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_clv_refit_runs", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_model_versions_org_name_available",
                schema: "insights",
                table: "model_versions",
                columns: new[] { "organization_id", "model_name", "is_available" });

            migrationBuilder.CreateIndex(
                name: "ix_clv_refit_runs_organization_id_created_at",
                schema: "insights",
                table: "clv_refit_runs",
                columns: new[] { "organization_id", "created_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ux_clv_refit_runs_active_org",
                schema: "insights",
                table: "clv_refit_runs",
                column: "organization_id",
                unique: true,
                filter: "status IN ('queued', 'running')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "clv_refit_runs",
                schema: "insights");

            migrationBuilder.DropIndex(
                name: "ix_model_versions_org_name_available",
                schema: "insights",
                table: "model_versions");

            migrationBuilder.DropColumn(
                name: "organization_id",
                schema: "insights",
                table: "model_versions");
        }
    }
}
