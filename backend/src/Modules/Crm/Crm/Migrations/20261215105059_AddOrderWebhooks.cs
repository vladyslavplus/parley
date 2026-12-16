using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parley.Crm.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderWebhooks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "order_webhooks",
                schema: "crm",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    signing_secret = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    secret_prefix = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    secret_rotated_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    last_received_at = table.Column<DateTime>(type: "timestamptz", nullable: true),
                    updated_by_user_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_order_webhooks", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ux_order_webhooks_organization_id",
                schema: "crm",
                table: "order_webhooks",
                column: "organization_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "order_webhooks",
                schema: "crm");
        }
    }
}
