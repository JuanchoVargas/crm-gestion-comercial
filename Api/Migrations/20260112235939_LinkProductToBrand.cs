using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nemedi.CRM.Api.Migrations
{
    /// <inheritdoc />
    public partial class LinkProductToBrand : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "BrandId",
                table: "Products",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Subscriptions",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440009"),
                columns: new[] { "CreatedAt", "EndDate", "StartDate" },
                values: new object[] { new DateTime(2026, 1, 12, 23, 59, 37, 55, DateTimeKind.Utc).AddTicks(5963), new DateTime(2126, 1, 12, 23, 59, 37, 55, DateTimeKind.Utc).AddTicks(5955), new DateTime(2026, 1, 12, 23, 59, 37, 55, DateTimeKind.Utc).AddTicks(5954) });

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Subscriptions",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440010"),
                columns: new[] { "CreatedAt", "EndDate", "StartDate" },
                values: new object[] { new DateTime(2026, 1, 12, 23, 59, 37, 55, DateTimeKind.Utc).AddTicks(6036), new DateTime(2027, 1, 12, 23, 59, 37, 55, DateTimeKind.Utc).AddTicks(6032), new DateTime(2026, 1, 12, 23, 59, 37, 55, DateTimeKind.Utc).AddTicks(6032) });

            migrationBuilder.UpdateData(
                table: "Tenants",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440000"),
                column: "CreatedAt",
                value: new DateTime(2026, 1, 12, 23, 59, 37, 55, DateTimeKind.Utc).AddTicks(7135));

            migrationBuilder.UpdateData(
                table: "Tenants",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440005"),
                column: "CreatedAt",
                value: new DateTime(2026, 1, 12, 23, 59, 37, 55, DateTimeKind.Utc).AddTicks(7145));

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Users",
                keyColumn: "Id",
                keyValue: "550e8400-e29b-41d4-a716-446655440001",
                columns: new[] { "ConcurrencyStamp", "CreatedAt", "SecurityStamp" },
                values: new object[] { "aa1745b9-d1db-499b-ba41-e26175893ef6", new DateTime(2026, 1, 12, 23, 59, 37, 56, DateTimeKind.Utc).AddTicks(320), "03d68e38-23cd-4299-87f3-a4602cdd8e7b" });

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Users",
                keyColumn: "Id",
                keyValue: "550e8400-e29b-41d4-a716-446655440006",
                columns: new[] { "ConcurrencyStamp", "CreatedAt", "SecurityStamp" },
                values: new object[] { "4a1e2f70-f29c-4f46-9617-8e221040579b", new DateTime(2026, 1, 12, 23, 59, 37, 56, DateTimeKind.Utc).AddTicks(327), "4af6a0b8-59fc-4104-81b7-482338908958" });

            migrationBuilder.CreateIndex(
                name: "IX_Products_BrandId",
                table: "Products",
                column: "BrandId");

            migrationBuilder.CreateIndex(
                name: "IX_Products_TenantId_BrandId",
                table: "Products",
                columns: new[] { "TenantId", "BrandId" });

            migrationBuilder.AddForeignKey(
                name: "FK_Products_Brands_BrandId",
                table: "Products",
                column: "BrandId",
                principalTable: "Brands",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Products_Brands_BrandId",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_BrandId",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_TenantId_BrandId",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "BrandId",
                table: "Products");

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Subscriptions",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440009"),
                columns: new[] { "CreatedAt", "EndDate", "StartDate" },
                values: new object[] { new DateTime(2026, 1, 12, 23, 42, 15, 603, DateTimeKind.Utc).AddTicks(7365), new DateTime(2126, 1, 12, 23, 42, 15, 603, DateTimeKind.Utc).AddTicks(7357), new DateTime(2026, 1, 12, 23, 42, 15, 603, DateTimeKind.Utc).AddTicks(7356) });

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Subscriptions",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440010"),
                columns: new[] { "CreatedAt", "EndDate", "StartDate" },
                values: new object[] { new DateTime(2026, 1, 12, 23, 42, 15, 603, DateTimeKind.Utc).AddTicks(7373), new DateTime(2027, 1, 12, 23, 42, 15, 603, DateTimeKind.Utc).AddTicks(7370), new DateTime(2026, 1, 12, 23, 42, 15, 603, DateTimeKind.Utc).AddTicks(7369) });

            migrationBuilder.UpdateData(
                table: "Tenants",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440000"),
                column: "CreatedAt",
                value: new DateTime(2026, 1, 12, 23, 42, 15, 603, DateTimeKind.Utc).AddTicks(8828));

            migrationBuilder.UpdateData(
                table: "Tenants",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440005"),
                column: "CreatedAt",
                value: new DateTime(2026, 1, 12, 23, 42, 15, 603, DateTimeKind.Utc).AddTicks(8845));

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Users",
                keyColumn: "Id",
                keyValue: "550e8400-e29b-41d4-a716-446655440001",
                columns: new[] { "ConcurrencyStamp", "CreatedAt", "SecurityStamp" },
                values: new object[] { "9029b0b3-cb18-48bf-bb7c-0a4b6b231c87", new DateTime(2026, 1, 12, 23, 42, 15, 604, DateTimeKind.Utc).AddTicks(2940), "14d422ee-72a2-4add-ae26-0ee824da74c3" });

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Users",
                keyColumn: "Id",
                keyValue: "550e8400-e29b-41d4-a716-446655440006",
                columns: new[] { "ConcurrencyStamp", "CreatedAt", "SecurityStamp" },
                values: new object[] { "e1a1c086-0e0d-4502-b49b-28ec3a8220b5", new DateTime(2026, 1, 12, 23, 42, 15, 604, DateTimeKind.Utc).AddTicks(2947), "9885a9f0-a2df-4bbe-aaf7-5edef04ccd94" });
        }
    }
}
