using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Nemedi.CRM.Api.Controllers.Admin;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Infrastructure.Data.Services;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Sprint 3 — Bloque 3: compras y entradas adaptadas a la spec (§5.5/§5.6):
/// OC por marca, estado CERRADA, y recepción con verificación de costo real
/// (nueva versión de costo vía ICostResolutionService, PVP intacto + stale,
/// movimiento IN, novedades por documento).
/// </summary>
public class Sprint3PurchasingTests {
	private const string Tenant = "T-S3P";
	private const string UserEmail = "vendedor@demo.example.com";

	private sealed class FakeEnv : IWebHostEnvironment {
		public string ApplicationName { get; set; } = "Api.Tests";
		public string ContentRootPath { get; set; } = ".";
		public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
		public string EnvironmentName { get; set; } = "Development";
		public string WebRootPath { get; set; } = ".";
		public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
	}

	private static ApplicationDbContext CreateContext() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseInMemoryDatabase(Guid.NewGuid().ToString())
				.Options;
		return new ApplicationDbContext(options, new FakeTenantService(Tenant));
	}

	private static T WithUser<T>(T controller) where T : ControllerBase {
		var identity = new ClaimsIdentity(new[] {
			new Claim("tenant_id", Tenant),
			new Claim(ClaimTypes.Email, UserEmail),
			new Claim(ClaimTypes.GivenName, "Vendedor"),
			new Claim(ClaimTypes.Surname, "Demo")
		}, "Test");
		controller.ControllerContext = new ControllerContext {
			HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
		};
		return controller;
	}

	private static PurchaseOrdersController CreateController(ApplicationDbContext ctx) =>
		WithUser(new PurchaseOrdersController(
			ctx,
			new InventoryMovementService(ctx, NullLogger<InventoryMovementService>.Instance),
			new CostResolutionService(ctx),
			NullLogger<PurchaseOrdersController>.Instance,
			new FakeEnv()));

	private static JsonElement Body(IActionResult result) {
		var obj = Assert.IsAssignableFrom<ObjectResult>(result);
		return JsonSerializer.SerializeToElement(obj.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
	}

	private sealed record Seeded(Brand Brand, Product Product, ProductPresentation Pp, Warehouse Warehouse, Supplier Supplier, PurchaseOrder Po, PurchaseOrderLine Line);

	/// <summary>OC APROBADA (ISSUED) de la marca, 10 unidades a costo 100.000,
	/// con costo vigente 100.000 y PVP fabricante 140.000 (DERIVED).</summary>
	private static async Task<Seeded> SeedIssuedPoAsync(ApplicationDbContext ctx, string pvpSource = PvpSources.Derived) {
		var brand = new Brand { TenantId = Tenant, Code = "TON", Name = "TONNER" };
		var product = new Product { TenantId = Tenant, Code = "P-1", Name = "VINILO TONNER", BrandId = brand.Id };
		var bp = new BrandPresentation {
			TenantId = Tenant, BrandId = brand.Id, PresentationId = Guid.NewGuid(),
			UnitOfMeasureId = Guid.NewGuid(), Content = 1, DisplayName = "Galón 3,785 lt"
		};
		var pp = new ProductPresentation { TenantId = Tenant, ProductId = product.Id, BrandPresentationId = bp.Id };
		var wh = new Warehouse { TenantId = Tenant, Code = "PPAL", Name = "PRINCIPAL" };
		var sup = new Supplier { TenantId = Tenant, Code = "PROV1", Name = "PROVEEDOR TONNER" };
		var po = new PurchaseOrder {
			TenantId = Tenant, SupplierId = sup.Id, BrandId = brand.Id, WarehouseId = wh.Id,
			Status = PurchaseOrderStatus.ISSUED, DocNumber = "PO-2026-000001", CreatedBy = "test"
		};
		var line = new PurchaseOrderLine {
			PurchaseOrderId = po.Id, ProductId = product.Id, ProductPresentationId = pp.Id,
			OrderedQuantity = 10, ReceivedQuantity = 0, UnitCost = 100_000
		};
		ctx.AddRange(brand, product, bp, pp, wh, sup, po, line);
		// In-memory exige RowVersion (concurrency token): pre-sembrar el ítem de
		// stock que el movimiento IN va a actualizar (en SQL Server lo genera la BD)
		ctx.Add(new InventoryItem {
			TenantId = Tenant, WarehouseId = wh.Id, ProductId = product.Id,
			ProductPresentationId = pp.Id, Quantity = 0, RowVersion = new byte[8], CreatedBy = "test"
		});
		ctx.Add(new ProductCost {
			TenantId = Tenant, ProductId = product.Id, ProductPresentationId = pp.Id,
			StandardCost = 100_000, SuggestedRetailPrice = 140_000, PvpSource = pvpSource, IsCurrent = true
		});
		await ctx.SaveChangesAsync();
		return new Seeded(brand, product, pp, wh, sup, po, line);
	}

	// ─────────────────────────────────────────────
	// 3b — RegisterPurchaseCostAsync (punto único del costo de recepción)
	// ─────────────────────────────────────────────

	[Fact]
	public async Task RegisterPurchaseCost_CostoDistinto_NuevaVersion_PvpIntactoYStale() {
		using var ctx = CreateContext();
		var s = await SeedIssuedPoAsync(ctx);
		var svc = new CostResolutionService(ctx);

		var (current, changed) = await svc.RegisterPurchaseCostAsync(Tenant, s.Product.Id, s.Pp.Id, 110_000, DateTime.UtcNow, "test");
		await ctx.SaveChangesAsync();

		Assert.True(changed);
		Assert.Equal(2, await ctx.ProductCosts.CountAsync());               // historial intacto
		Assert.Equal(110_000m, current.StandardCost);
		Assert.Equal(140_000m, current.SuggestedRetailPrice);               // PVP NO se pisa
		Assert.True(current.PvpStale);                                      // queda desactualizado
		Assert.Equal(110_000m, current.LastPurchaseCost);
		var old = await ctx.ProductCosts.SingleAsync(c => !c.IsCurrent);
		Assert.Equal(100_000m, old.StandardCost);                           // la versión anterior queda histórica
	}

	[Fact]
	public async Task RegisterPurchaseCost_PvpManual_JamasSePisa() {
		using var ctx = CreateContext();
		var s = await SeedIssuedPoAsync(ctx, pvpSource: PvpSources.Manual);
		var svc = new CostResolutionService(ctx);

		var (current, _) = await svc.RegisterPurchaseCostAsync(Tenant, s.Product.Id, s.Pp.Id, 120_000, DateTime.UtcNow, "test");
		await ctx.SaveChangesAsync();

		Assert.Equal(140_000m, current.SuggestedRetailPrice);
		Assert.Equal(PvpSources.Manual, current.PvpSource);                 // sigue MANUAL
		Assert.True(current.PvpStale);
	}

	[Fact]
	public async Task RegisterPurchaseCost_MismoCosto_NoVersiona_SoloUltimaCompra() {
		using var ctx = CreateContext();
		var s = await SeedIssuedPoAsync(ctx);
		var svc = new CostResolutionService(ctx);

		var fecha = DateTime.UtcNow;
		var (current, changed) = await svc.RegisterPurchaseCostAsync(Tenant, s.Product.Id, s.Pp.Id, 100_000, fecha, "test");
		await ctx.SaveChangesAsync();

		Assert.False(changed);
		Assert.Equal(1, await ctx.ProductCosts.CountAsync());
		Assert.Equal(100_000m, current.LastPurchaseCost);
		Assert.False(current.PvpStale);
	}

	// ─────────────────────────────────────────────
	// 3b — Recepción: costo real, movimiento IN y novedades
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Receive_ConCostoRealDistinto_VersionaCosto_MueveInventario_YReportaNovedades() {
		using var ctx = CreateContext();
		var s = await SeedIssuedPoAsync(ctx);
		var controller = CreateController(ctx);

		var res = await controller.Receive(s.Po.Id, new PurchaseOrdersController.ReceiveRequest(
			null, null, new List<PurchaseOrdersController.ReceiveLineRequest> {
				new(s.Line.Id, QuantityReceivedNow: 6, UnitCostActual: 112_000)
			}, InvoiceNumber: "FAC-1001"));
		var body = Body(res);

		// Estado: recepción parcial (6 de 10)
		Assert.Equal("PARTIAL", (await ctx.PurchaseOrders.SingleAsync()).Status.ToString());

		// Costo versionado por el punto único
		var current = await ctx.ProductCosts.SingleAsync(c => c.IsCurrent);
		Assert.Equal(112_000m, current.StandardCost);
		Assert.True(current.PvpStale);
		Assert.Equal(2, await ctx.ProductCosts.CountAsync());

		// Movimiento IN con el costo REAL y stock actualizado
		var mov = await ctx.InventoryMovements.SingleAsync();
		Assert.Equal(InventoryMovementType.IN, mov.Type);
		var movLine = await ctx.InventoryMovementLines.SingleAsync();
		Assert.Equal(112_000m, movLine.UnitCost);
		var stock = await ctx.InventoryItems.SingleAsync();
		Assert.Equal(6m, stock.Quantity);

		// Novedades del documento: faltante 4 + cambio de costo
		var novedades = body.GetProperty("novedades").EnumerateArray().ToList();
		Assert.Single(novedades);
		Assert.Equal(4, novedades[0].GetProperty("faltante").GetDecimal());
		Assert.Equal(100_000m, novedades[0].GetProperty("costoOC").GetDecimal());
		Assert.Equal(112_000m, novedades[0].GetProperty("costoReal").GetDecimal());
		Assert.True(novedades[0].GetProperty("costoActualizado").GetBoolean());
		Assert.True(novedades[0].GetProperty("pvpMarcadoDesactualizado").GetBoolean());
	}

	[Fact]
	public async Task Receive_SinCostoReal_UsaElDeLaOC_SinNovedadDeCosto() {
		using var ctx = CreateContext();
		var s = await SeedIssuedPoAsync(ctx);
		var controller = CreateController(ctx);

		var res = await controller.Receive(s.Po.Id, new PurchaseOrdersController.ReceiveRequest(
			null, null, new List<PurchaseOrdersController.ReceiveLineRequest> {
				new(s.Line.Id, QuantityReceivedNow: 10)
			}, InvoiceNumber: "FAC-1002"));
		var body = Body(res);

		Assert.Equal("RECEIVED", (await ctx.PurchaseOrders.SingleAsync()).Status.ToString());
		Assert.Equal(1, await ctx.ProductCosts.CountAsync());               // costo igual → sin versión nueva
		Assert.False((await ctx.ProductCosts.SingleAsync()).PvpStale);
		Assert.Equal(0, body.GetProperty("novedades").GetArrayLength());    // sin faltantes ni cambios
	}

	// ─────────────────────────────────────────────
	// 3a — OC por marca y estado CERRADA
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Create_ConMarca_RechazaProductosDeOtraMarca() {
		using var ctx = CreateContext();
		var s = await SeedIssuedPoAsync(ctx);
		var otra = new Brand { TenantId = Tenant, Code = "PHI", Name = "PHILAAC" };
		ctx.Add(otra);
		await ctx.SaveChangesAsync();
		var controller = CreateController(ctx);

		var res = await controller.Create(new PurchaseOrdersController.CreatePurchaseOrderRequest(
			DateTime.UtcNow, s.Supplier.Id, s.Warehouse.Id, null, null,
			new List<PurchaseOrdersController.PurchaseOrderLineRequest> {
				new(s.Product.Id, s.Pp.Id, 5, 100_000)
			},
			BrandId: otra.Id));

		Assert.IsType<BadRequestObjectResult>(res);
		Assert.Contains("PHILAAC", Body(res).GetProperty("error").GetString());

		var ok = await controller.Create(new PurchaseOrdersController.CreatePurchaseOrderRequest(
			DateTime.UtcNow, s.Supplier.Id, s.Warehouse.Id, null, null,
			new List<PurchaseOrdersController.PurchaseOrderLineRequest> {
				new(s.Product.Id, s.Pp.Id, 5, 100_000)
			},
			BrandId: s.Brand.Id));
		Assert.IsType<CreatedAtActionResult>(ok);
		Assert.Equal(s.Brand.Id, (await ctx.PurchaseOrders.OrderBy(p => p.CreatedAt).LastAsync()).BrandId);
	}

	[Fact]
	public async Task Close_SoloDesdeRecibida_YAnularNoTocaCerradas() {
		using var ctx = CreateContext();
		var s = await SeedIssuedPoAsync(ctx);
		var controller = CreateController(ctx);

		// ISSUED no se puede cerrar
		Assert.IsType<BadRequestObjectResult>(await controller.Close(s.Po.Id));

		// Recibir completo → RECEIVED → cerrar OK
		await controller.Receive(s.Po.Id, new PurchaseOrdersController.ReceiveRequest(
			null, null, new List<PurchaseOrdersController.ReceiveLineRequest> { new(s.Line.Id, 10) }, InvoiceNumber: "FAC-1003"));
		var closed = await controller.Close(s.Po.Id);
		Assert.IsType<OkObjectResult>(closed);
		Assert.Equal(PurchaseOrderStatus.CLOSED, (await ctx.PurchaseOrders.SingleAsync()).Status);

		// Una CERRADA no se puede anular
		Assert.IsType<BadRequestObjectResult>(await controller.Cancel(s.Po.Id));
	}
}
