using System;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Controllers.Admin;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Infrastructure.Data.Services;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Bloque 3 (sep 2026) — Inventario valorizado con drill-down Marca → Grupo → Subgrupo → Producto.
/// valor = Quantity × costo (LastPurchaseCost &gt; StandardCost &gt; 0 "sin costo"); los ítems sin
/// costo se cuentan aparte; % sobre el total del nivel; filtro de bodega; solo el tenant.
/// </summary>
public class InventoryValuationTests {
	private const string Tenant = "T-VAL";

	private static ApplicationDbContext CreateContext() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseInMemoryDatabase(Guid.NewGuid().ToString())
				.Options;
		return new ApplicationDbContext(options, new FakeTenantService(Tenant));
	}

	private static IInventoryValuationService Service(ApplicationDbContext ctx) =>
		new InventoryValuationService(ctx, new CostResolutionService(ctx));

	private static InventoryValuationController Controller(ApplicationDbContext ctx, string tenant = Tenant) {
		var c = new InventoryValuationController(Service(ctx));
		var identity = new ClaimsIdentity(new[] { new Claim("tenant_id", tenant) }, "Test");
		c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
		return c;
	}

	private static JsonElement Body(IActionResult result) {
		var obj = Assert.IsAssignableFrom<ObjectResult>(result);
		return JsonSerializer.SerializeToElement(obj.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
	}

	private sealed class Seeded {
		public Brand Roberlo = null!, Pintuco = null!;
		public ProductGroup Masillas = null!, Fondos = null!;
		public ProductSubgroup Poliester = null!;
		public Warehouse Principal = null!, Lab = null!;
		public Product R1 = null!, R2 = null!, P1 = null!, SinMarca = null!;
	}

	/// <summary>
	/// ROBERLO / MASILLAS / POLIESTER: R1 galón ×10 @ LastPurchase 50.000 (Standard 48.000) = 500.000 en PRINCIPAL
	///                                  R1 cuarto ×4 @ Standard 20.000 (sin LastPurchase)   =  80.000 en LAB
	/// ROBERLO / FONDOS (sin subgrupo): R2 ×5 sin costo                                      =       0 (sin costo)
	/// PINTUCO / MASILLAS / POLIESTER:  P1 ×20 @ LastPurchase 10.000                          = 200.000 en PRINCIPAL
	/// (Sin marca) / (sin grupo):       S1 ×1 @ Standard 1.000                                =   1.000
	/// Ítem en cero (ignorado) y un ítem de OTRO tenant ×100 @ 99.999 (invisible).
	/// Total tenant = 781.000; sin costo = 1.
	/// </summary>
	private static async Task<Seeded> SeedAsync(ApplicationDbContext ctx) {
		var s = new Seeded {
			Roberlo = new Brand { TenantId = Tenant, Code = "ROB", Name = "ROBERLO", IsActive = true },
			Pintuco = new Brand { TenantId = Tenant, Code = "PIN", Name = "PINTUCO", IsActive = true },
			Masillas = new ProductGroup { TenantId = Tenant, Name = "MASILLAS" },
			Fondos = new ProductGroup { TenantId = Tenant, Name = "FONDOS" },
			Principal = new Warehouse { TenantId = Tenant, Code = "PRI", Name = "PRINCIPAL", IsActive = true },
			Lab = new Warehouse { TenantId = Tenant, Code = "LAB", Name = "LABORATORIO", IsActive = true },
		};
		s.Poliester = new ProductSubgroup { TenantId = Tenant, ProductGroupId = s.Masillas.Id, Name = "POLIESTER" };
		s.R1 = new Product { TenantId = Tenant, Code = "ROB-0001", Name = "MASILLA ROBERLO", BrandId = s.Roberlo.Id, ProductGroupId = s.Masillas.Id, ProductSubgroupId = s.Poliester.Id, IsActive = true };
		s.R2 = new Product { TenantId = Tenant, Code = "ROB-0002", Name = "FONDO ROBERLO", BrandId = s.Roberlo.Id, ProductGroupId = s.Fondos.Id, IsActive = true };
		s.P1 = new Product { TenantId = Tenant, Code = "PIN-0001", Name = "MASILLA PINTUCO", BrandId = s.Pintuco.Id, ProductGroupId = s.Masillas.Id, ProductSubgroupId = s.Poliester.Id, IsActive = true };
		s.SinMarca = new Product { TenantId = Tenant, Code = "S-0001", Name = "SUELTO", IsActive = true };

		var bpGal = new BrandPresentation { TenantId = Tenant, BrandId = s.Roberlo.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 3.785m, DisplayName = "GALON" };
		var bpCua = new BrandPresentation { TenantId = Tenant, BrandId = s.Roberlo.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 0.9m, DisplayName = "CUARTO" };
		var bpP = new BrandPresentation { TenantId = Tenant, BrandId = s.Pintuco.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 1, DisplayName = "UNIDAD" };

		var r1g = new ProductPresentation { TenantId = Tenant, ProductId = s.R1.Id, BrandPresentationId = bpGal.Id, Sku = "R1G", IsActive = true };
		var r1c = new ProductPresentation { TenantId = Tenant, ProductId = s.R1.Id, BrandPresentationId = bpCua.Id, Sku = "R1C", IsActive = true };
		var r2g = new ProductPresentation { TenantId = Tenant, ProductId = s.R2.Id, BrandPresentationId = bpGal.Id, Sku = "R2G", IsActive = true };
		var p1u = new ProductPresentation { TenantId = Tenant, ProductId = s.P1.Id, BrandPresentationId = bpP.Id, Sku = "P1U", IsActive = true };
		var s1u = new ProductPresentation { TenantId = Tenant, ProductId = s.SinMarca.Id, BrandPresentationId = bpP.Id, Sku = "S1U", IsActive = true };

		ctx.Brands.AddRange(s.Roberlo, s.Pintuco);
		ctx.ProductGroups.AddRange(s.Masillas, s.Fondos);
		ctx.ProductSubgroups.Add(s.Poliester);
		ctx.Warehouses.AddRange(s.Principal, s.Lab);
		ctx.Products.AddRange(s.R1, s.R2, s.P1, s.SinMarca);
		ctx.BrandPresentations.AddRange(bpGal, bpCua, bpP);
		ctx.ProductPresentations.AddRange(r1g, r1c, r2g, p1u, s1u);
		ctx.ProductCosts.AddRange(
			new ProductCost { TenantId = Tenant, ProductId = s.R1.Id, ProductPresentationId = r1g.Id, StandardCost = 48000, LastPurchaseCost = 50000, IsCurrent = true },
			new ProductCost { TenantId = Tenant, ProductId = s.R1.Id, ProductPresentationId = r1c.Id, StandardCost = 20000, LastPurchaseCost = null, IsCurrent = true },
			// versión histórica (no vigente) con otro costo: no debe usarse
			new ProductCost { TenantId = Tenant, ProductId = s.R1.Id, ProductPresentationId = r1g.Id, StandardCost = 1, LastPurchaseCost = 1, IsCurrent = false },
			new ProductCost { TenantId = Tenant, ProductId = s.P1.Id, ProductPresentationId = p1u.Id, StandardCost = 0, LastPurchaseCost = 10000, IsCurrent = true },
			new ProductCost { TenantId = Tenant, ProductId = s.SinMarca.Id, ProductPresentationId = s1u.Id, StandardCost = 1000, IsCurrent = true });
		ctx.InventoryItems.AddRange(
			new InventoryItem { TenantId = Tenant, ProductId = s.R1.Id, ProductPresentationId = r1g.Id, WarehouseId = s.Principal.Id, Quantity = 10, RowVersion = new byte[8] },
			new InventoryItem { TenantId = Tenant, ProductId = s.R1.Id, ProductPresentationId = r1c.Id, WarehouseId = s.Lab.Id, Quantity = 4, RowVersion = new byte[8] },
			new InventoryItem { TenantId = Tenant, ProductId = s.R2.Id, ProductPresentationId = r2g.Id, WarehouseId = s.Principal.Id, Quantity = 5, RowVersion = new byte[8] },
			new InventoryItem { TenantId = Tenant, ProductId = s.P1.Id, ProductPresentationId = p1u.Id, WarehouseId = s.Principal.Id, Quantity = 20, RowVersion = new byte[8] },
			new InventoryItem { TenantId = Tenant, ProductId = s.SinMarca.Id, ProductPresentationId = s1u.Id, WarehouseId = s.Principal.Id, Quantity = 1, RowVersion = new byte[8] },
			new InventoryItem { TenantId = Tenant, ProductId = s.P1.Id, ProductPresentationId = p1u.Id, WarehouseId = s.Lab.Id, Quantity = 0, RowVersion = new byte[8] });

		// Otro tenant
		const string other = "T-OTRO";
		var ob = new Brand { TenantId = other, Code = "ROB", Name = "ROBERLO", IsActive = true };
		var ow = new Warehouse { TenantId = other, Code = "PRI", Name = "PRINCIPAL", IsActive = true };
		var op = new Product { TenantId = other, Code = "ROB-9999", Name = "AJENO", BrandId = ob.Id, IsActive = true };
		var obp = new BrandPresentation { TenantId = other, BrandId = ob.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 1, DisplayName = "UNIDAD" };
		var opp = new ProductPresentation { TenantId = other, ProductId = op.Id, BrandPresentationId = obp.Id, Sku = "O1", IsActive = true };
		ctx.Brands.Add(ob); ctx.Warehouses.Add(ow); ctx.Products.Add(op); ctx.BrandPresentations.Add(obp); ctx.ProductPresentations.Add(opp);
		ctx.ProductCosts.Add(new ProductCost { TenantId = other, ProductId = op.Id, ProductPresentationId = opp.Id, LastPurchaseCost = 99999, IsCurrent = true });
		ctx.InventoryItems.Add(new InventoryItem { TenantId = other, ProductId = op.Id, ProductPresentationId = opp.Id, WarehouseId = ow.Id, Quantity = 100, RowVersion = new byte[8] });

		await ctx.SaveChangesAsync();
		return s;
	}

	[Fact]
	public async Task Brand_TotalesPrecedenciaDeCosto_YSinCostoAparte() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx);

		var r = await Service(ctx).ComputeAsync(Tenant, new ValuationQuery { Level = ValuationLevel.Brand });

		Assert.Equal(781000m, r.TotalValue);
		Assert.Equal(5, r.ItemCount);           // el ítem en 0 y el del otro tenant no cuentan
		Assert.Equal(1, r.ItemsWithoutCost);    // R2 sin costo, reportado aparte
		Assert.Equal(4, r.ItemsWithCost);
		Assert.Equal(3, r.Rows.Count);          // ROBERLO, PINTUCO, (Sin marca)

		var rob = r.Rows.Single(x => x.Id == s.Roberlo.Id);
		Assert.Equal("ROBERLO", rob.Name);
		Assert.Equal(580000m, rob.TotalValue);  // 500.000 (LastPurchase, no Standard 48.000) + 80.000 (Standard) + 0
		Assert.Equal(3, rob.ItemCount);
		Assert.Equal(19m, rob.TotalUnits);
		Assert.Equal(1, rob.ItemsWithoutCost);
		Assert.Equal(74.3m, rob.Percentage);    // 580.000 / 781.000

		var pin = r.Rows.Single(x => x.Id == s.Pintuco.Id);
		Assert.Equal(200000m, pin.TotalValue);
		Assert.Equal(25.6m, pin.Percentage);

		var sin = r.Rows.Single(x => x.Id == null);
		Assert.Equal("(Sin marca)", sin.Name);
		Assert.Equal(1000m, sin.TotalValue);

		// Orden por valor descendente
		Assert.Equal(new[] { "ROBERLO", "PINTUCO", "(Sin marca)" }, r.Rows.Select(x => x.Name).ToArray());
	}

	[Fact]
	public async Task DrillDown_MarcaGrupoSubgrupoProducto_ConDetallePorPresentacion() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx);
		var svc = Service(ctx);

		// Nivel grupo dentro de ROBERLO: MASILLAS 580.000 y FONDOS 0 (sin costo)
		var g = await svc.ComputeAsync(Tenant, new ValuationQuery { Level = ValuationLevel.Group, BrandId = s.Roberlo.Id });
		Assert.Equal("ROBERLO", g.BrandName);
		Assert.Equal(580000m, g.TotalValue);    // el total se recalcula al nivel
		Assert.Equal(2, g.Rows.Count);
		var mas = g.Rows.Single(x => x.Id == s.Masillas.Id);
		Assert.Equal(580000m, mas.TotalValue);
		Assert.Equal(100m, mas.Percentage);
		var fon = g.Rows.Single(x => x.Id == s.Fondos.Id);
		Assert.Equal(0m, fon.TotalValue);
		Assert.Equal(1, fon.ItemsWithoutCost);

		// Nivel subgrupo dentro de ROBERLO / MASILLAS
		var sg = await svc.ComputeAsync(Tenant, new ValuationQuery { Level = ValuationLevel.Subgroup, BrandId = s.Roberlo.Id, GroupId = s.Masillas.Id });
		Assert.Equal("MASILLAS", sg.GroupName);
		var pol = Assert.Single(sg.Rows);
		Assert.Equal(s.Poliester.Id, pol.Id);
		Assert.Equal("POLIESTER", pol.Name);

		// Nivel producto: R1 con 2 presentaciones y el origen del costo
		var p = await svc.ComputeAsync(Tenant, new ValuationQuery { Level = ValuationLevel.Product, BrandId = s.Roberlo.Id, GroupId = s.Masillas.Id, SubgroupId = s.Poliester.Id });
		Assert.Equal("POLIESTER", p.SubgroupName);
		var r1 = Assert.Single(p.Rows);
		Assert.Equal("ROB-0001", r1.Code);
		Assert.Equal("MASILLA ROBERLO", r1.Name);
		Assert.NotNull(r1.Details);
		Assert.Equal(2, r1.Details!.Count);
		var cua = r1.Details.Single(d => d.Presentation == "CUARTO");
		Assert.Equal("LABORATORIO", cua.Warehouse);
		Assert.Equal(4m, cua.Quantity);
		Assert.Equal(20000m, cua.UnitCost);
		Assert.Equal(ValuationCostSources.Standard, cua.CostSource);
		Assert.Equal(80000m, cua.Value);
		var gal = r1.Details.Single(d => d.Presentation == "GALON");
		Assert.Equal(50000m, gal.UnitCost);
		Assert.Equal(ValuationCostSources.LastPurchase, gal.CostSource);
		Assert.Equal(500000m, gal.Value);

		// Producto sin costo: detalle con NONE, costo 0
		var f = await svc.ComputeAsync(Tenant, new ValuationQuery { Level = ValuationLevel.Product, BrandId = s.Roberlo.Id, GroupId = s.Fondos.Id });
		var r2 = Assert.Single(f.Rows);
		Assert.Equal(1, r2.ItemsWithoutCost);
		Assert.Equal(ValuationCostSources.None, Assert.Single(r2.Details!).CostSource);
	}

	[Fact]
	public async Task GuidEmpty_FiltraLosSinAsignar() {
		using var ctx = CreateContext();
		await SeedAsync(ctx);
		var r = await Service(ctx).ComputeAsync(Tenant, new ValuationQuery { Level = ValuationLevel.Product, BrandId = Guid.Empty });
		Assert.Equal("(Sin marca)", r.BrandName);
		var row = Assert.Single(r.Rows);
		Assert.Equal("S-0001", row.Code);
		Assert.Equal(1000m, r.TotalValue);
	}

	[Fact]
	public async Task FiltroBodega_EnTodosLosNiveles() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx);
		var svc = Service(ctx);

		var lab = await svc.ComputeAsync(Tenant, new ValuationQuery { Level = ValuationLevel.Brand, WarehouseId = s.Lab.Id });
		Assert.Equal("LABORATORIO", lab.WarehouseName);
		Assert.Equal(80000m, lab.TotalValue);   // solo R1 cuarto ×4 (el P1 en LAB está en 0)
		var rob = Assert.Single(lab.Rows);
		Assert.Equal(s.Roberlo.Id, rob.Id);

		var pri = await svc.ComputeAsync(Tenant, new ValuationQuery { Level = ValuationLevel.Product, BrandId = s.Roberlo.Id, WarehouseId = s.Principal.Id });
		Assert.Equal(500000m, pri.TotalValue);
		Assert.Equal(2, pri.Rows.Count);        // R1 (solo galón) y R2
		Assert.Single(pri.Rows.Single(x => x.Code == "ROB-0001").Details!);
	}

	[Fact]
	public async Task OtroTenant_NoVeNada() {
		using var ctx = CreateContext();
		await SeedAsync(ctx);
		// El servicio filtra por el tenant recibido; el query filter global va por el del contexto.
		var r = await Service(ctx).ComputeAsync("T-NADIE", new ValuationQuery { Level = ValuationLevel.Brand });
		Assert.Equal(0m, r.TotalValue);
		Assert.Empty(r.Rows);
	}

	[Fact]
	public async Task Controller_RespuestaJson_YNivelInvalido() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx);

		var body = Body(await Controller(ctx).Valuation("brand"));
		Assert.Equal("brand", body.GetProperty("level").GetString());
		Assert.Equal(781000m, body.GetProperty("totalValue").GetDecimal());
		Assert.Equal(1, body.GetProperty("itemsWithoutCost").GetInt32());
		var first = body.GetProperty("rows")[0];
		Assert.Equal("ROBERLO", first.GetProperty("name").GetString());
		Assert.Equal(74.3m, first.GetProperty("percentage").GetDecimal());
		Assert.Equal(JsonValueKind.Null, first.GetProperty("details").ValueKind);

		var prod = Body(await Controller(ctx).Valuation("PRODUCT", s.Roberlo.Id, s.Masillas.Id, s.Poliester.Id));
		Assert.Equal("ROBERLO", prod.GetProperty("filters").GetProperty("brandName").GetString());
		Assert.Equal(2, prod.GetProperty("rows")[0].GetProperty("details").GetArrayLength());

		var bad = await Controller(ctx).Valuation("sku");
		Assert.IsType<BadRequestObjectResult>(bad);
	}
}
