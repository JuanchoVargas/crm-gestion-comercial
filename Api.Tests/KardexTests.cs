using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Controllers.Admin;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Oct 2026 — Kardex: el filtro de presentación. La pantalla mandaba "presentationId" y el API lee
/// "productPresentationId" (id de ProductPresentation), así que el filtro no filtraba. Estos tests fijan
/// el contrato que usa el front: el nombre del parámetro (se llama con argumentos nombrados: si alguien lo
/// renombra, deja de compilar), que con el filtro el saldo inicial y el acumulado son solo de esa
/// presentación, y que el tipo sale como código (la pantalla lo traduce a español).
/// </summary>
public class KardexTests {
	private const string Tenant = "T-KDX";
	private static readonly DateTime From = new(2026, 9, 1, 5, 0, 0, DateTimeKind.Utc);
	private static readonly DateTime To = new(2026, 10, 1, 5, 0, 0, DateTimeKind.Utc);

	private static ApplicationDbContext CreateContext() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseInMemoryDatabase(Guid.NewGuid().ToString())
				.Options;
		return new ApplicationDbContext(options, new FakeTenantService(Tenant));
	}

	private static KardexController Controller(ApplicationDbContext ctx) {
		var c = new KardexController(ctx);
		var identity = new ClaimsIdentity(new[] { new Claim("tenant_id", Tenant) }, "Test");
		c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
		return c;
	}

	private sealed record Seeded(Guid Product, Guid Warehouse, Guid Galon, Guid Cuarto);

	/// <summary>
	/// VINILO en PRINCIPAL, dos presentaciones (GALON ×3,785 y CUARTO ×0,946).
	/// Antes de From: IN GALON 10 e IN CUARTO 4. En el rango: ADJUST GALON +2, OUT CUARTO 1 y OUT GALON 3.
	/// </summary>
	private static async Task<Seeded> SeedAsync(ApplicationDbContext ctx) {
		var brand = new Brand { TenantId = Tenant, Code = "CVV", Name = "COLORVIVO", IsActive = true };
		var product = new Product { TenantId = Tenant, BrandId = brand.Id, Code = "CV-1001", Name = "VINILO TIPO 1 BLANCO", IsActive = true };
		var warehouse = new Warehouse { TenantId = Tenant, Code = "PRI", Name = "BODEGA PRINCIPAL", IsActive = true };
		var bpGalon = new BrandPresentation { TenantId = Tenant, BrandId = brand.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 3.785m, DisplayName = "GALON 3,785 lt" };
		var bpCuarto = new BrandPresentation { TenantId = Tenant, BrandId = brand.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 0.946m, DisplayName = "CUARTO 0,946 lt" };
		var ppGalon = new ProductPresentation { TenantId = Tenant, ProductId = product.Id, BrandPresentationId = bpGalon.Id };
		var ppCuarto = new ProductPresentation { TenantId = Tenant, ProductId = product.Id, BrandPresentationId = bpCuarto.Id };
		ctx.AddRange(brand, product, warehouse, bpGalon, bpCuarto, ppGalon, ppCuarto);

		void Movimiento(DateTime date, InventoryMovementType type, ProductPresentation pp, decimal qty, decimal factor) {
			var m = new InventoryMovement { TenantId = Tenant, Date = date, CreatedAt = date, Type = type, WarehouseId = warehouse.Id, Reason = "prueba" };
			m.Lines.Add(new InventoryMovementLine { MovementId = m.Id, ProductId = product.Id, ProductPresentationId = pp.Id, Quantity = qty, ConversionFactor = factor });
			ctx.InventoryMovements.Add(m);
		}
		Movimiento(new DateTime(2026, 8, 20, 15, 0, 0, DateTimeKind.Utc), InventoryMovementType.IN, ppGalon, 10, 3.785m);
		Movimiento(new DateTime(2026, 8, 21, 15, 0, 0, DateTimeKind.Utc), InventoryMovementType.IN, ppCuarto, 4, 0.946m);
		Movimiento(new DateTime(2026, 9, 5, 15, 0, 0, DateTimeKind.Utc), InventoryMovementType.ADJUST, ppGalon, 2, 3.785m);
		Movimiento(new DateTime(2026, 9, 10, 15, 0, 0, DateTimeKind.Utc), InventoryMovementType.OUT, ppCuarto, 1, 0.946m);
		Movimiento(new DateTime(2026, 9, 15, 15, 0, 0, DateTimeKind.Utc), InventoryMovementType.OUT, ppGalon, 3, 3.785m);
		await ctx.SaveChangesAsync();
		return new Seeded(product.Id, warehouse.Id, ppGalon.Id, ppCuarto.Id);
	}

	private static KardexResponse Body(IActionResult result) =>
		Assert.IsType<KardexResponse>(Assert.IsType<OkObjectResult>(result).Value);

	[Fact]
	public async Task FiltroPresentacion_SaldoInicialYAcumulado_SoloDeEsaPresentacion() {
		await using var ctx = CreateContext();
		var s = await SeedAsync(ctx);

		var r = Body(await Controller(ctx).Get(productId: s.Product, warehouseId: s.Warehouse, from: From, to: To, productPresentationId: s.Galon));

		Assert.Equal(10m, r.InitialBalance);
		Assert.Equal(37.85m, r.InitialBalanceBase);
		Assert.Equal(2, r.Rows.Count);
		Assert.All(r.Rows, row => Assert.Equal("GALON 3,785 lt", row.PresentationName));
		Assert.Equal(9m, r.Rows.Last().Balance);
		Assert.Equal(34.065m, r.Rows.Last().BalanceBase);
	}

	[Fact]
	public async Task SinFiltroPresentacion_IncluyeTodas() {
		await using var ctx = CreateContext();
		var s = await SeedAsync(ctx);

		var r = Body(await Controller(ctx).Get(productId: s.Product, warehouseId: s.Warehouse, from: From, to: To));

		Assert.Equal(14m, r.InitialBalance);
		Assert.Equal(3, r.Rows.Count);
		Assert.Equal(12m, r.Rows.Last().Balance);
	}

	[Fact]
	public async Task TipoDeMovimiento_SaleComoCodigo_LaPantallaLoTraduce() {
		await using var ctx = CreateContext();
		var s = await SeedAsync(ctx);

		var r = Body(await Controller(ctx).Get(productId: s.Product, warehouseId: s.Warehouse, from: From, to: To, productPresentationId: s.Galon));

		Assert.Equal(new[] { "ADJUST", "OUT" }, r.Rows.Select(x => x.MovementType).ToArray());
	}

	[Theory]
	[InlineData("filtered", 0, -3)]
	[InlineData("real", 10, 9)]
	public async Task FiltroPresentacion_ConTipoSalida_RespetaElModoDeSaldo(string balanceMode, int saldoInicial, int saldoFinal) {
		await using var ctx = CreateContext();
		var s = await SeedAsync(ctx);

		var r = Body(await Controller(ctx).Get(productId: s.Product, warehouseId: s.Warehouse, from: From, to: To,
			productPresentationId: s.Galon, movementType: InventoryMovementType.OUT, balanceMode: balanceMode));

		Assert.Equal(saldoInicial, r.InitialBalance);
		var fila = Assert.Single(r.Rows);
		Assert.Equal("OUT", fila.MovementType);
		Assert.Equal(saldoFinal, fila.Balance);
	}

	[Fact]
	public async Task PresentacionGuidEmpty_NoDevuelveFilas() {
		await using var ctx = CreateContext();
		var s = await SeedAsync(ctx);

		var r = Body(await Controller(ctx).Get(productId: s.Product, warehouseId: s.Warehouse, from: From, to: To, productPresentationId: Guid.Empty));

		Assert.Equal(0m, r.InitialBalance);
		Assert.Empty(r.Rows);
	}
}
