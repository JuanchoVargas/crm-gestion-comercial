using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nemedi.CRM.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddBrandModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Brands",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Code = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Brands", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "HolidaysCaches",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Country = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: false),
                    Year = table.Column<int>(type: "int", nullable: false),
                    HolidayDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IsNational = table.Column<bool>(type: "bit", nullable: false),
                    CachedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HolidaysCaches", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BrandBudgets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    BrandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Year = table.Column<int>(type: "int", nullable: false),
                    AnnualAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    MonthlyDistribution = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    GrowthRate = table.Column<decimal>(type: "decimal(10,5)", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrandBudgets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BrandBudgets_Brands_BrandId",
                        column: x => x.BrandId,
                        principalTable: "Brands",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SellerTargets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    SellerId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    BrandId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Month = table.Column<int>(type: "int", nullable: false),
                    Year = table.Column<int>(type: "int", nullable: false),
                    TargetAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    WorkingDays = table.Column<int>(type: "int", nullable: false),
                    DailyTarget = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    ActualSales = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    CompletionPercentage = table.Column<decimal>(type: "decimal(5,2)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    UpdatedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SellerTargets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SellerTargets_Brands_BrandId",
                        column: x => x.BrandId,
                        principalTable: "Brands",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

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

            migrationBuilder.CreateIndex(
                name: "IX_BrandBudgets_BrandId",
                table: "BrandBudgets",
                column: "BrandId");

            migrationBuilder.CreateIndex(
                name: "IX_BrandBudgets_TenantId_BrandId_Year",
                table: "BrandBudgets",
                columns: new[] { "TenantId", "BrandId", "Year" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Brands_TenantId_Code",
                table: "Brands",
                columns: new[] { "TenantId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HolidaysCaches_Country_Year",
                table: "HolidaysCaches",
                columns: new[] { "Country", "Year" });

            migrationBuilder.CreateIndex(
                name: "IX_HolidaysCaches_Country_Year_HolidayDate",
                table: "HolidaysCaches",
                columns: new[] { "Country", "Year", "HolidayDate" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SellerTargets_BrandId",
                table: "SellerTargets",
                column: "BrandId");

            migrationBuilder.CreateIndex(
                name: "IX_SellerTargets_TenantId_BrandId_Year_Month",
                table: "SellerTargets",
                columns: new[] { "TenantId", "BrandId", "Year", "Month" });

            migrationBuilder.CreateIndex(
                name: "IX_SellerTargets_TenantId_SellerId_Year_Month",
                table: "SellerTargets",
                columns: new[] { "TenantId", "SellerId", "Year", "Month" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BrandBudgets");

            migrationBuilder.DropTable(
                name: "HolidaysCaches");

            migrationBuilder.DropTable(
                name: "SellerTargets");

            migrationBuilder.DropTable(
                name: "Brands");

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Subscriptions",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440009"),
                columns: new[] { "CreatedAt", "EndDate", "StartDate" },
                values: new object[] { new DateTime(2026, 1, 11, 19, 36, 15, 700, DateTimeKind.Utc).AddTicks(9729), new DateTime(2126, 1, 11, 19, 36, 15, 700, DateTimeKind.Utc).AddTicks(9723), new DateTime(2026, 1, 11, 19, 36, 15, 700, DateTimeKind.Utc).AddTicks(9722) });

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Subscriptions",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440010"),
                columns: new[] { "CreatedAt", "EndDate", "StartDate" },
                values: new object[] { new DateTime(2026, 1, 11, 19, 36, 15, 700, DateTimeKind.Utc).AddTicks(9739), new DateTime(2027, 1, 11, 19, 36, 15, 700, DateTimeKind.Utc).AddTicks(9735), new DateTime(2026, 1, 11, 19, 36, 15, 700, DateTimeKind.Utc).AddTicks(9735) });

            migrationBuilder.UpdateData(
                table: "Tenants",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440000"),
                column: "CreatedAt",
                value: new DateTime(2026, 1, 11, 19, 36, 15, 701, DateTimeKind.Utc).AddTicks(822));

            migrationBuilder.UpdateData(
                table: "Tenants",
                keyColumn: "Id",
                keyValue: new Guid("550e8400-e29b-41d4-a716-446655440005"),
                column: "CreatedAt",
                value: new DateTime(2026, 1, 11, 19, 36, 15, 701, DateTimeKind.Utc).AddTicks(832));

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Users",
                keyColumn: "Id",
                keyValue: "550e8400-e29b-41d4-a716-446655440001",
                columns: new[] { "ConcurrencyStamp", "CreatedAt", "SecurityStamp" },
                values: new object[] { "b4c4b4a7-3711-4232-ae40-44d714b1d7c9", new DateTime(2026, 1, 11, 19, 36, 15, 701, DateTimeKind.Utc).AddTicks(4020), "26116724-ef7c-4f41-aab0-96bfe480b406" });

            migrationBuilder.UpdateData(
                schema: "dbo",
                table: "Users",
                keyColumn: "Id",
                keyValue: "550e8400-e29b-41d4-a716-446655440006",
                columns: new[] { "ConcurrencyStamp", "CreatedAt", "SecurityStamp" },
                values: new object[] { "61376da8-0596-4b24-8109-2b89761f824a", new DateTime(2026, 1, 11, 19, 36, 15, 701, DateTimeKind.Utc).AddTicks(4046), "bcd700f5-2825-4a56-acd5-d6427ca432e5" });
        }
    }
}
