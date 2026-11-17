using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nemedi.CRM.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddKardexModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "InventoryMovements",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Date = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Type = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WarehouseToId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ReferenceType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ReferenceId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    WasNegative = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryMovements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InventoryMovements_Warehouses_WarehouseId",
                        column: x => x.WarehouseId,
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryMovements_Warehouses_WarehouseToId",
                        column: x => x.WarehouseToId,
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StockAlerts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Type = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    WarehouseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TriggeredAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReferenceType = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ReferenceId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Message = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    IsResolved = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockAlerts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_StockAlerts_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StockAlerts_Warehouses_WarehouseId",
                        column: x => x.WarehouseId,
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InventoryMovementLines",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MovementId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PresentationId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Quantity = table.Column<decimal>(type: "decimal(18,3)", nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,2)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InventoryMovementLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InventoryMovementLines_InventoryMovements_MovementId",
                        column: x => x.MovementId,
                        principalTable: "InventoryMovements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_InventoryMovementLines_Presentations_PresentationId",
                        column: x => x.PresentationId,
                        principalTable: "Presentations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_InventoryMovementLines_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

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

            migrationBuilder.CreateIndex(
                name: "IX_InventoryMovementLine_ProductId_MovementId",
                table: "InventoryMovementLines",
                columns: new[] { "ProductId", "MovementId" });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryMovementLines_MovementId",
                table: "InventoryMovementLines",
                column: "MovementId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryMovementLines_PresentationId",
                table: "InventoryMovementLines",
                column: "PresentationId");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryMovement_ReferenceType",
                table: "InventoryMovements",
                column: "ReferenceType");

            migrationBuilder.CreateIndex(
                name: "IX_InventoryMovement_TenantId_Date",
                table: "InventoryMovements",
                columns: new[] { "TenantId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryMovement_WarehouseId_Date",
                table: "InventoryMovements",
                columns: new[] { "WarehouseId", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_InventoryMovements_WarehouseToId",
                table: "InventoryMovements",
                column: "WarehouseToId");

            migrationBuilder.CreateIndex(
                name: "IX_StockAlert_TenantId_WarehouseId_ProductId",
                table: "StockAlerts",
                columns: new[] { "TenantId", "WarehouseId", "ProductId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockAlert_TriggeredAt_IsResolved",
                table: "StockAlerts",
                columns: new[] { "TriggeredAt", "IsResolved" });

            migrationBuilder.CreateIndex(
                name: "IX_StockAlerts_ProductId",
                table: "StockAlerts",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_StockAlerts_WarehouseId",
                table: "StockAlerts",
                column: "WarehouseId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "InventoryMovementLines");

            migrationBuilder.DropTable(
                name: "StockAlerts");

            migrationBuilder.DropTable(
                name: "InventoryMovements");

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
        }
    }
}
