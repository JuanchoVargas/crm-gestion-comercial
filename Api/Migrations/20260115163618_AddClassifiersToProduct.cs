using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nemedi.CRM.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddClassifiersToProduct : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "GroupClassifierId",
                table: "Products",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SubgroupClassifierId",
                table: "Products",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "UnitOfMeasureClassifierId",
                table: "Products",
                type: "int",
                nullable: true);

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Subscriptions",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440009"),
                columns: new[] { "CreatedAt", "EndDate", "StartDate" },
                values: new object[] { new DateTime(2026, 1, 15, 16, 36, 16, 111, DateTimeKind.Utc).AddTicks(5729), new DateTime(2126, 1, 15, 16, 36, 16, 111, DateTimeKind.Utc).AddTicks(5721), new DateTime(2026, 1, 15, 16, 36, 16, 111, DateTimeKind.Utc).AddTicks(5720) });

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Subscriptions",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440010"),
                columns: new[] { "CreatedAt", "EndDate", "StartDate" },
                values: new object[] { new DateTime(2026, 1, 15, 16, 36, 16, 111, DateTimeKind.Utc).AddTicks(5739), new DateTime(2027, 1, 15, 16, 36, 16, 111, DateTimeKind.Utc).AddTicks(5735), new DateTime(2026, 1, 15, 16, 36, 16, 111, DateTimeKind.Utc).AddTicks(5735) });

            migrationBuilder.UpdateData(
                table: "Tenants",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440000"),
                column: "CreatedAt",
                value: new DateTime(2026, 1, 15, 16, 36, 16, 111, DateTimeKind.Utc).AddTicks(7054));

            migrationBuilder.UpdateData(
                table: "Tenants",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440005"),
                column: "CreatedAt",
                value: new DateTime(2026, 1, 15, 16, 36, 16, 111, DateTimeKind.Utc).AddTicks(7066));

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Users",
                keyColumn: "Id",
                keyValue: "550e8400-e29b-41d4-a716-446655440001",
                columns: new[] { "ConcurrencyStamp", "CreatedAt", "SecurityStamp" },
                values: new object[] { "2c4241eb-c2ac-4d06-8101-0f5033c9b45b", new DateTime(2026, 1, 15, 16, 36, 16, 112, DateTimeKind.Utc).AddTicks(822), "7f430623-cda1-4014-b65a-47befdf152f3" });

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Users",
                keyColumn: "Id",
                keyValue: "550e8400-e29b-41d4-a716-446655440006",
                columns: new[] { "ConcurrencyStamp", "CreatedAt", "SecurityStamp" },
                values: new object[] { "6d046547-4cde-46ef-b76a-76e008782de3", new DateTime(2026, 1, 15, 16, 36, 16, 112, DateTimeKind.Utc).AddTicks(837), "0b8a3f93-2976-4bdd-83ea-daaba3c2662b" });

            migrationBuilder.CreateIndex(
                name: "IX_Products_GroupClassifierId",
                table: "Products",
                column: "GroupClassifierId");

            migrationBuilder.CreateIndex(
                name: "IX_Products_SubgroupClassifierId",
                table: "Products",
                column: "SubgroupClassifierId");

            migrationBuilder.CreateIndex(
                name: "IX_Products_UnitOfMeasureClassifierId",
                table: "Products",
                column: "UnitOfMeasureClassifierId");

            migrationBuilder.AddForeignKey(
                name: "FK_Products_Classifiers_GroupClassifierId",
                table: "Products",
                column: "GroupClassifierId",
                principalSchema: "dbo",
                principalTable: "Classifiers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Products_Classifiers_SubgroupClassifierId",
                table: "Products",
                column: "SubgroupClassifierId",
                principalSchema: "dbo",
                principalTable: "Classifiers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Products_Classifiers_UnitOfMeasureClassifierId",
                table: "Products",
                column: "UnitOfMeasureClassifierId",
                principalSchema: "dbo",
                principalTable: "Classifiers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Products_Classifiers_GroupClassifierId",
                table: "Products");

            migrationBuilder.DropForeignKey(
                name: "FK_Products_Classifiers_SubgroupClassifierId",
                table: "Products");

            migrationBuilder.DropForeignKey(
                name: "FK_Products_Classifiers_UnitOfMeasureClassifierId",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_GroupClassifierId",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_SubgroupClassifierId",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_UnitOfMeasureClassifierId",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "GroupClassifierId",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "SubgroupClassifierId",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "UnitOfMeasureClassifierId",
                table: "Products");

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Subscriptions",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440009"),
                columns: new[] { "CreatedAt", "EndDate", "StartDate" },
                values: new object[] { new DateTime(2026, 1, 13, 18, 52, 2, 973, DateTimeKind.Utc).AddTicks(6638), new DateTime(2126, 1, 13, 18, 52, 2, 973, DateTimeKind.Utc).AddTicks(6630), new DateTime(2026, 1, 13, 18, 52, 2, 973, DateTimeKind.Utc).AddTicks(6630) });

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Subscriptions",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440010"),
                columns: new[] { "CreatedAt", "EndDate", "StartDate" },
                values: new object[] { new DateTime(2026, 1, 13, 18, 52, 2, 973, DateTimeKind.Utc).AddTicks(6658), new DateTime(2027, 1, 13, 18, 52, 2, 973, DateTimeKind.Utc).AddTicks(6655), new DateTime(2026, 1, 13, 18, 52, 2, 973, DateTimeKind.Utc).AddTicks(6655) });

            migrationBuilder.UpdateData(
                table: "Tenants",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440000"),
                column: "CreatedAt",
                value: new DateTime(2026, 1, 13, 18, 52, 2, 973, DateTimeKind.Utc).AddTicks(7615));

            migrationBuilder.UpdateData(
                table: "Tenants",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440005"),
                column: "CreatedAt",
                value: new DateTime(2026, 1, 13, 18, 52, 2, 973, DateTimeKind.Utc).AddTicks(7623));

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Users",
                keyColumn: "Id",
                keyValue: "550e8400-e29b-41d4-a716-446655440001",
                columns: new[] { "ConcurrencyStamp", "CreatedAt", "SecurityStamp" },
                values: new object[] { "b0caef12-43be-4cf1-8138-c21322e96428", new DateTime(2026, 1, 13, 18, 52, 2, 974, DateTimeKind.Utc).AddTicks(64), "b7a1965f-9a39-4fba-b83b-2a552875c5ca" });

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Users",
                keyColumn: "Id",
                keyValue: "550e8400-e29b-41d4-a716-446655440006",
                columns: new[] { "ConcurrencyStamp", "CreatedAt", "SecurityStamp" },
                values: new object[] { "e16cdbeb-b01d-4ad2-ae34-7e21029500b3", new DateTime(2026, 1, 13, 18, 52, 2, 974, DateTimeKind.Utc).AddTicks(78), "e2faac07-a888-4ed1-b987-6df4e303af81" });
        }
    }
}
