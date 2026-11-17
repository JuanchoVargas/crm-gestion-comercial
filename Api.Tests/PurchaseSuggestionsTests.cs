using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Nemedi.CRM.Api.Controllers.Admin;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Bloque 5/6 — Sugerido de compra: conexión punta a punta con el stock mínimo.
/// Un item por debajo de su mínimo EFECTIVO aparece agrupado por proveedor (vía
/// la marca del producto) con su cantidad sugerida; sin mínimo, no se sugiere.
/// </summary>
public class PurchaseSuggestionsTests {
	private const string Tenant = "T-SUG";

	private static ApplicationDbContext CreateContext() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
			.UseInMemoryDatabase(Guid.NewGuid().ToString())
			.Options;
		return new ApplicationDbContext(options, new FakeTenantService(Tenant));
	}

	private static PurchaseSuggestionsController CreateController(ApplicationDbContext ctx) {
		var c = new PurchaseSuggestionsController(ctx, NullLogger<PurchaseSuggestionsController>.Instance);
		var identity = new ClaimsIdentity(new[] {
			new Claim("tenant_id", Tenant),
			new Claim(ClaimTypes.Email, "test@demo.example.com"),
		}, "Test");
		c.ControllerContext = new ControllerContext {
			HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
		};
		return c;
	}

	private static JsonElement Body(IActionResult result) {
		var obj = Assert.IsAssignableFrom<ObjectResult>(result);
		return JsonSerializer.SerializeToElement(obj.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
	}

	private sealed record Seeded(Brand Brand, Product Product, ProductPresentation Pp, Warehouse Warehouse, Supplier Supplier);

	/// <summary>Marca + producto + presentación + bodega + proveedor. El vínculo
	/// proveedor↔marca y el item de stock se configuran en cada test.</summary>
	private static SuppliersAdminController CreateSuppliersController(ApplicationDbContext ctx) {
		var c = new SuppliersAdminController(ctx, NullLogger<SuppliersAdminController>.Instance);
		var identity = new ClaimsIdentity(new[] { new Claim("tenant_id", Tenant), new Claim(ClaimTypes.Email, "test@demo.example.com") }, "Test");
		c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
		return c;
	}

	private static async Task<Seeded> SeedCatalogAsync(ApplicationDbContext ctx, bool linkSupplierBrand = true, decimal minStock = 5, decimal quantity = 2, bool secondSupplier = false, bool primaryFirst = false) {
		var brand = new Brand { TenantId = Tenant, Code = "TON", Name = "TONNER" };
		var product = new Product { TenantId = Tenant, Code = "P-1", Name = "VINILO TONNER", BrandId = brand.Id };
		var bp = new BrandPresentation {
			TenantId = Tenant, BrandId = brand.Id, PresentationId = Guid.NewGuid(),
			UnitOfMeasureId = Guid.NewGuid(), Content = 1, DisplayName = "Galón"
		};
		var pp = new ProductPresentation { TenantId = Tenant, ProductId = product.Id, BrandPresentationId = bp.Id, SupplierCode = "SC-9" };
		var wh = new Warehouse { TenantId = Tenant, Code = "PPAL", Name = "PRINCIPAL", DefaultMinStock = 0, DefaultMaxStock = 0 };
		var sup = new Supplier { TenantId = Tenant, Code = "PRV-000001", Name = "PROVEEDOR TONNER" };
		ctx.AddRange(brand, product, bp, pp, wh, sup);
		if (linkSupplierBrand)
			ctx.Add(new SupplierBrand { TenantId = Tenant, SupplierId = sup.Id, BrandId = brand.Id, IsPrimary = primaryFirst ? true : (bool?)null, CreatedBy = "test" });
		if (secondSupplier) {
			var sup2 = new Supplier { TenantId = Tenant, Code = "PRV-000002", Name = "PROVEEDOR B" };
			ctx.Add(sup2);
			ctx.Add(new SupplierBrand { TenantId = Tenant, SupplierId = sup2.Id, BrandId = brand.Id, CreatedBy = "test" });
		}
		ctx.Add(new InventoryItem {
			TenantId = Tenant, WarehouseId = wh.Id, ProductId = product.Id, ProductPresentationId = pp.Id,
			Quantity = quantity, MinStock = minStock, MaxStock = 0, RowVersion = new byte[8], CreatedBy = "test"
		});
		ctx.Add(new ProductCost {
			TenantId = Tenant, ProductId = product.Id, ProductPresentationId = pp.Id,
			StandardCost = 100_000, IsCurrent = true
		});
		await ctx.SaveChangesAsync();
		return new Seeded(brand, product, pp, wh, sup);
	}

	[Fact]
	public async Task StockBajoElMinimo_ApareceEnSugerido_AgrupadoPorProveedor_ConCantidad() {
		using var ctx = CreateContext();
		var s = await SeedCatalogAsync(ctx, minStock: 5, quantity: 2);
		var controller = CreateController(ctx);

		var body = Body(await controller.Get(null));

		Assert.Equal(0, body.GetProperty("skippedNoMinStock").GetInt32());
		var groups = body.GetProperty("groups").EnumerateArray().ToList();
		Assert.Single(groups);
		Assert.Equal("PROVEEDOR TONNER", groups[0].GetProperty("supplierName").GetString());

		var lines = groups[0].GetProperty("lines").EnumerateArray().ToList();
		Assert.Single(lines);
		Assert.Equal(3m, lines[0].GetProperty("suggestedQty").GetDecimal());   // 5 - 2
		Assert.Equal(100_000m, lines[0].GetProperty("unitCost").GetDecimal());  // costo vigente prefill
		Assert.Equal("SC-9", lines[0].GetProperty("supplierCode").GetString());
		Assert.Equal("VINILO TONNER", lines[0].GetProperty("productName").GetString());
		// #1 — la presentación debe venir en el sugerido (antes salía vacía)
		Assert.Equal("Galón", lines[0].GetProperty("presentationName").GetString());
	}

	[Fact]
	public async Task MarcaConVariosProveedores_VaAElegirProveedor_ConCandidatos() {
		using var ctx = CreateContext();
		await SeedCatalogAsync(ctx, minStock: 5, quantity: 2, secondSupplier: true);
		var controller = CreateController(ctx);

		var body = Body(await controller.Get(null));

		Assert.Empty(body.GetProperty("groups").EnumerateArray());  // ninguno resuelto (2 candidatos)
		var choose = body.GetProperty("chooseSupplier").GetProperty("lines").EnumerateArray().ToList();
		Assert.Single(choose);
		Assert.Equal(2, choose[0].GetProperty("candidateSuppliers").GetArrayLength());
	}

	[Fact]
	public async Task MarcaConPrincipal_SugeridoAgrupaEnElPrincipal_SinPasarPorElegir() {
		using var ctx = CreateContext();
		// 2 candidatos, el primero (PROVEEDOR TONNER) marcado como principal.
		await SeedCatalogAsync(ctx, minStock: 5, quantity: 2, secondSupplier: true, primaryFirst: true);
		var controller = CreateController(ctx);

		var body = Body(await controller.Get(null));

		var groups = body.GetProperty("groups").EnumerateArray().ToList();
		Assert.Single(groups);
		Assert.Equal("PROVEEDOR TONNER", groups[0].GetProperty("supplierName").GetString());
		Assert.Empty(body.GetProperty("chooseSupplier").GetProperty("lines").EnumerateArray());
	}

	[Fact]
	public async Task SetBrands_SegundoProveedorPrincipalMismaMarca_Rechazado() {
		using var ctx = CreateContext();
		var s = await SeedCatalogAsync(ctx, secondSupplier: true); // dos proveedores, ninguno principal
		var supB = await ctx.Suppliers.FirstAsync(x => x.Id != s.Supplier.Id);
		var ctrl = CreateSuppliersController(ctx);

		var r1 = await ctrl.SetBrands(s.Supplier.Id,
			new SuppliersAdminController.SetSupplierBrandsRequest(new() { s.Brand.Id }, new() { s.Brand.Id }));
		Assert.IsType<OkObjectResult>(r1);

		// Segundo proveedor intenta ser principal de la MISMA marca → rechazado
		var r2 = await ctrl.SetBrands(supB.Id,
			new SuppliersAdminController.SetSupplierBrandsRequest(new() { s.Brand.Id }, new() { s.Brand.Id }));
		Assert.IsType<ConflictObjectResult>(r2);
	}

	[Fact]
	public async Task GenerarDosVeces_MismoProveedorProducto_SinForce_409_ConForce_OK() {
		using var ctx = CreateContext();
		var s = await SeedCatalogAsync(ctx);
		var controller = CreateController(ctx);
		var grp = new PurchaseSuggestionsController.GenerateGroup(
			s.Supplier.Id, s.Warehouse.Id, null,
			new List<PurchaseSuggestionsController.GenerateLine> { new(s.Product.Id, s.Pp.Id, 3, 100_000) });

		var r1 = await controller.Generate(new PurchaseSuggestionsController.GenerateRequest(new() { grp }));
		Assert.IsType<OkObjectResult>(r1);

		// Segunda vez SIN force → 409 (solapamiento con OC borrador)
		var r2 = await controller.Generate(new PurchaseSuggestionsController.GenerateRequest(new() { grp }));
		Assert.IsType<ConflictObjectResult>(r2);

		// Con force → genera igual
		var r3 = await controller.Generate(new PurchaseSuggestionsController.GenerateRequest(new() { grp }, Force: true));
		Assert.IsType<OkObjectResult>(r3);
		Assert.Equal(2, await ctx.PurchaseOrders.CountAsync());
	}

	[Fact]
	public async Task SinStockMinimo_NoSeSugiere_YCuentaLosOmitidos() {
		using var ctx = CreateContext();
		await SeedCatalogAsync(ctx, minStock: 0, quantity: 2);   // sin mínimo (ni default de bodega)
		var controller = CreateController(ctx);

		var body = Body(await controller.Get(null));

		Assert.Empty(body.GetProperty("groups").EnumerateArray());
		Assert.Empty(body.GetProperty("unassigned").GetProperty("lines").EnumerateArray());
		Assert.True(body.GetProperty("skippedNoMinStock").GetInt32() >= 1);
	}

	[Fact]
	public async Task FaltanteSinProveedorVinculado_VaAGrupoSinAsignar() {
		using var ctx = CreateContext();
		await SeedCatalogAsync(ctx, linkSupplierBrand: false, minStock: 5, quantity: 2);
		var controller = CreateController(ctx);

		var body = Body(await controller.Get(null));

		Assert.Empty(body.GetProperty("groups").EnumerateArray());     // sin proveedor → no hay grupo
		var sinAsignar = body.GetProperty("unassigned").GetProperty("lines").EnumerateArray().ToList();
		Assert.Single(sinAsignar);
		Assert.Equal(3m, sinAsignar[0].GetProperty("suggestedQty").GetDecimal());
	}
}
