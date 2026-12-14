using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Parley.Crm.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderCancellations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "cancelled_order_id",
                schema: "crm",
                table: "orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_orders_cancelled_order_id",
                schema: "crm",
                table: "orders",
                column: "cancelled_order_id",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_orders_orders_cancelled_order_id",
                schema: "crm",
                table: "orders",
                column: "cancelled_order_id",
                principalSchema: "crm",
                principalTable: "orders",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_orders_orders_cancelled_order_id",
                schema: "crm",
                table: "orders");

            migrationBuilder.DropIndex(
                name: "ux_orders_cancelled_order_id",
                schema: "crm",
                table: "orders");

            migrationBuilder.DropColumn(
                name: "cancelled_order_id",
                schema: "crm",
                table: "orders");
        }
    }
}
