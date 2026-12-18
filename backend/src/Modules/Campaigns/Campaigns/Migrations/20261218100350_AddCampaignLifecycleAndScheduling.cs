using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parley.Campaigns.Migrations
{
    /// <inheritdoc />
    public partial class AddCampaignLifecycleAndScheduling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "paused_at",
                schema: "campaigns",
                table: "campaigns",
                type: "timestamptz",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "scheduled_by",
                schema: "campaigns",
                table: "campaigns",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_campaigns_due_scheduled",
                schema: "campaigns",
                table: "campaigns",
                column: "scheduled_at",
                filter: "status = 'ready' AND scheduled_at IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_campaigns_due_scheduled",
                schema: "campaigns",
                table: "campaigns");

            migrationBuilder.DropColumn(
                name: "paused_at",
                schema: "campaigns",
                table: "campaigns");

            migrationBuilder.DropColumn(
                name: "scheduled_by",
                schema: "campaigns",
                table: "campaigns");
        }
    }
}
