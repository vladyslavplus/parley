using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parley.Campaigns.Migrations
{
    /// <inheritdoc />
    public partial class AddSuppressionWebhookAndNullableContact : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "contact_id",
                schema: "campaigns",
                table: "suppressions",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.CreateTable(
                name: "delivery_webhook_events",
                schema: "campaigns",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamptz", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    external_event_id = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    event_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    email_normalized = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    received_at = table.Column<DateTime>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_delivery_webhook_events", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "delivery_webhooks",
                schema: "campaigns",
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
                    last_received_at = table.Column<DateTime>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_delivery_webhooks", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_suppressions_organization_id_suppressed_at_id",
                schema: "campaigns",
                table: "suppressions",
                columns: new[] { "organization_id", "suppressed_at", "id" });

            migrationBuilder.CreateIndex(
                name: "ux_delivery_webhook_events_organization_id_external_event_id",
                schema: "campaigns",
                table: "delivery_webhook_events",
                columns: new[] { "organization_id", "external_event_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_delivery_webhooks_organization_id",
                schema: "campaigns",
                table: "delivery_webhooks",
                column: "organization_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "delivery_webhook_events",
                schema: "campaigns");

            migrationBuilder.DropTable(
                name: "delivery_webhooks",
                schema: "campaigns");

            migrationBuilder.DropIndex(
                name: "ix_suppressions_organization_id_suppressed_at_id",
                schema: "campaigns",
                table: "suppressions");

            migrationBuilder.AlterColumn<Guid>(
                name: "contact_id",
                schema: "campaigns",
                table: "suppressions",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
