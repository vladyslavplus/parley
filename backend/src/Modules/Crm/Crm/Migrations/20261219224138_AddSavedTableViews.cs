using System;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parley.Crm.Migrations
{
    /// <inheritdoc />
    public partial class AddSavedTableViews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "saved_table_views",
                schema: "crm",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    table_key = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    name_normalized = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    is_shared = table.Column<bool>(type: "boolean", nullable: false),
                    state = table.Column<JsonDocument>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_saved_table_views", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_saved_table_views_organization_id_table_key_user_id",
                schema: "crm",
                table: "saved_table_views",
                columns: new[] { "organization_id", "table_key", "user_id" });

            migrationBuilder.CreateIndex(
                name: "ux_saved_table_views_private_name",
                schema: "crm",
                table: "saved_table_views",
                columns: new[] { "organization_id", "user_id", "table_key", "name_normalized" },
                unique: true,
                filter: "\"is_shared\" = false");

            migrationBuilder.CreateIndex(
                name: "ux_saved_table_views_shared_name",
                schema: "crm",
                table: "saved_table_views",
                columns: new[] { "organization_id", "table_key", "name_normalized" },
                unique: true,
                filter: "\"is_shared\" = true");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "saved_table_views",
                schema: "crm");
        }
    }
}
