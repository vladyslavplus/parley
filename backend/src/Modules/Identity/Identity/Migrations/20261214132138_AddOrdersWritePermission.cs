using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Parley.Identity.Migrations
{
    /// <inheritdoc />
    public partial class AddOrdersWritePermission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                schema: "identity",
                table: "role_permissions",
                columns: new[] { "permission", "role_id", "scope" },
                values: new object[,]
                {
                    { "orders.write", new Guid("0192f5a0-7b1c-7000-8000-000000000001"), "org" },
                    { "orders.write", new Guid("0192f5a0-7b1c-7000-8000-000000000002"), "team" },
                    { "orders.write", new Guid("0192f5a0-7b1c-7000-8000-000000000003"), "own" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                schema: "identity",
                table: "role_permissions",
                keyColumns: new[] { "permission", "role_id" },
                keyValues: new object[] { "orders.write", new Guid("0192f5a0-7b1c-7000-8000-000000000001") });

            migrationBuilder.DeleteData(
                schema: "identity",
                table: "role_permissions",
                keyColumns: new[] { "permission", "role_id" },
                keyValues: new object[] { "orders.write", new Guid("0192f5a0-7b1c-7000-8000-000000000002") });

            migrationBuilder.DeleteData(
                schema: "identity",
                table: "role_permissions",
                keyColumns: new[] { "permission", "role_id" },
                keyValues: new object[] { "orders.write", new Guid("0192f5a0-7b1c-7000-8000-000000000003") });
        }
    }
}
