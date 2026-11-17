using System;
using System.Collections.Generic;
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
/// Sprint 3 — Bloque 1: resolución por CLIENTE (cliente×marca sin fallback),
/// re-cálculo ignorando overrides fijos (regeneración masiva) y el generador
/// de precios reconvertido sobre IPriceResolutionService.
/// </summary>
public class Sprint3PricingTests {
	private const string Tenant = "T-S3";
	private const string UserEmail = "vendedor@demo.example.com";

	private static ApplicationDbContext CreateContext(string tenantId = Tenant) {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseInMemoryDatabase(Guid.NewGuid().ToString())
				.Options;
		return new ApplicationDbContext(options, new FakeTenantService(tenantId));
	}

	private static PriceResolutionService CreateService(ApplicationDbContext ctx)
		=> new(ctx, new CostResolutionService(ctx));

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

	/// <summary>Serializa el valor anónimo de un ObjectResult para asertar campos.</summary>
	private static JsonElement Body(IActionResult result) {
		var obj = Assert.IsAssignableFrom<ObjectResult>(result);
		return JsonSerializer.SerializeToElement(obj.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
	}

	/// <summary>BrandPresentation real: Preview hace Include de esta navegación
	/// requerida (con query filter) y un id fantasma dejaría la fila fuera.</summary>
	private static BrandPresentation NewBrandPresentation(Guid brandId, string displayName = "Galón 3,785 lt") =>
		new() {
			TenantId = Tenant, BrandId = brandId, PresentationId = Guid.NewGuid(),
			UnitOfMeasureId = Guid.NewGuid(), Content = 1, DisplayName = displayName
		};

	private static async Task<(Brand brand, Product product, ProductPresentation pp, PriceList list)> SeedAsync(
			ApplicationDbContext ctx,
			decimal? generalPct = 40,
			decimal? standardCost = 100_000,
			PriceListType listType = PriceListType.MARGIN) {
		var brand = new Brand { TenantId = Tenant, Code = "TON", Name = "TONNER" };
		var product = new Product { TenantId = Tenant, Code = "P-1", Name = "VINILO TONNER", BrandId = brand.Id };
		var bp = NewBrandPresentation(brand.Id);
		var pp = new ProductPresentation { TenantId = Tenant, ProductId = product.Id, BrandPresentationId = bp.Id };
		var list = new PriceList {
			TenantId = Tenant, Name = "Pública", ListType = listType,
			GeneralPct = generalPct, RoundingMultiple = 100, IsActive = true,
			ValidFrom = DateTime.UtcNow.AddDays(-1)
		};
		ctx.AddRange(brand, product, bp, pp, list);
		if (standardCost.HasValue) {
			ctx.Add(new ProductCost {
				TenantId = Tenant, ProductId = product.Id, ProductPresentationId = pp.Id,
				StandardCost = standardCost.Value, IsCurrent = true
			});
		}
		await ctx.SaveChangesAsync();
		return (brand, product, pp, list);
	}

	private static async Task<Customer> SeedCustomerAsync(ApplicationDbContext ctx, string name = "FERRETERÍA DEMO") {
		var c = new Customer { TenantId = Tenant, Code = "CLI-001", Name = name };
		ctx.Add(c);
		await ctx.SaveChangesAsync();
		return c;
	}

	// ─────────────────────────────────────────────
	// 1d — Resolución por cliente (cliente×marca, sin fallback)
	// ─────────────────────────────────────────────

	[Fact]
	public async Task ResolveForCustomer_ConAsignacionDeMarca_ResuelvePorElMotor() {
		using var ctx = CreateContext();
		var (brand, _, pp, list) = await SeedAsync(ctx);
		var customer = await SeedCustomerAsync(ctx);
		ctx.Add(new CustomerBrandPriceList { TenantId = Tenant, CustomerId = customer.Id, BrandId = brand.Id, PriceListId = list.Id });
		await ctx.SaveChangesAsync();
		var svc = CreateService(ctx);

		var r = await svc.ResolveForCustomerAsync(pp.Id, customer.Id);

		Assert.Equal(166_700m, r.FinalPrice);                     // 40% sobre venta: 100.000/0,6 = 166.666,67 → redondeo a 100 → 166.700
		Assert.Equal(list.Id, r.PriceListId);
		Assert.Equal(PriceResolutionLevel.LIST_GENERAL, r.Level);
	}

	[Fact]
	public async Task ResolveForCustomer_SinAsignacion_ErrorClaro_JamasPrecio0() {
		using var ctx = CreateContext();
		var (_, _, pp, _) = await SeedAsync(ctx);
		var customer = await SeedCustomerAsync(ctx);
		var svc = CreateService(ctx);

		var ex = await Assert.ThrowsAsync<PriceResolutionException>(() => svc.ResolveForCustomerAsync(pp.Id, customer.Id));
		Assert.Contains("FERRETERÍA DEMO", ex.Message);          // dice QUIÉN
		Assert.Contains("TONNER", ex.Message);                    // y para QUÉ marca
	}

	[Fact]
	public async Task ResolveForCustomer_ProductoSinMarca_ErrorClaro() {
		using var ctx = CreateContext();
		var product = new Product { TenantId = Tenant, Code = "P-NB", Name = "SIN MARCA" };
		var pp = new ProductPresentation { TenantId = Tenant, ProductId = product.Id, BrandPresentationId = Guid.NewGuid() };
		ctx.AddRange(product, pp);
		var customer = await SeedCustomerAsync(ctx);
		await ctx.SaveChangesAsync();
		var svc = CreateService(ctx);

		var ex = await Assert.ThrowsAsync<PriceResolutionException>(() => svc.ResolveForCustomerAsync(pp.Id, customer.Id));
		Assert.Contains("marca", ex.Message, StringComparison.OrdinalIgnoreCase);
	}

	// ─────────────────────────────────────────────
	// 1c — ignoreFixedOverride: la regeneración recalcula, sin romper la jerarquía
	// ─────────────────────────────────────────────

	[Fact]
	public async Task IgnoreFixedOverride_Recalcula_PeroRespetaOverrideDePct() {
		using var ctx = CreateContext();
		var (_, product, pp, list) = await SeedAsync(ctx);
		ctx.Add(new PriceListItem { PriceListId = list.Id, ProductId = product.Id, ProductPresentationId = pp.Id, Price = 123_456 });
		await ctx.SaveChangesAsync();
		var svc = CreateService(ctx);

		// Normal: gana el fijo
		Assert.Equal(123_456m, (await svc.ResolveAsync(pp.Id, list.Id)).FinalPrice);
		// Regeneración: ignora el fijo y recalcula por jerarquía (40% sobre venta → 166.700)
		var recalc = await svc.ResolveAsync(pp.Id, list.Id, ignoreFixedOverride: true);
		Assert.Equal(166_700m, recalc.FinalPrice);
		Assert.Equal(PriceResolutionLevel.LIST_GENERAL, recalc.Level);

		// Un override de % del producto SÍ se respeta aunque se ignore el fijo
		// (25% sobre venta: 100.000/0,75 = 133.333,33 → redondeo → 133.300)
		var item = await ctx.PriceListsItems.SingleAsync();
		item.Price = null;
		item.MarginPct = 25;
		await ctx.SaveChangesAsync();
		var conPct = await svc.ResolveAsync(pp.Id, list.Id, ignoreFixedOverride: true);
		Assert.Equal(133_300m, conPct.FinalPrice);
		Assert.Equal(PriceResolutionLevel.PRODUCT_OVERRIDE, conPct.Level);
	}

	// ─────────────────────────────────────────────
	// 1c — Generador reconvertido: preview con desglose del motor
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Generacion_Preview_TraeDesgloseDelMotor_YEstados() {
		using var ctx = CreateContext();
		var (brand, product, pp, list) = await SeedAsync(ctx);
		// Segundo producto SIN costo → fila de error del motor
		var p2 = new Product { TenantId = Tenant, Code = "P-2", Name = "SIN COSTO", BrandId = brand.Id };
		var bp2 = NewBrandPresentation(brand.Id, "Cuñete 18,925 lt");
		var pp2 = new ProductPresentation { TenantId = Tenant, ProductId = p2.Id, BrandPresentationId = bp2.Id };
		ctx.AddRange(p2, bp2, pp2);
		await ctx.SaveChangesAsync();

		var controller = WithUser(new PriceGenerationController(ctx, CreateService(ctx)));
		var res = await controller.Preview(new PriceGenerationController.PreviewRequest(list.Id));
		var body = Body(res);

		Assert.Equal(2, body.GetProperty("totalItems").GetInt32());
		Assert.Equal(1, body.GetProperty("readyCount").GetInt32());
		Assert.Equal(1, body.GetProperty("errorCount").GetInt32());

		var items = body.GetProperty("items").EnumerateArray().ToList();
		var ready = items.Single(i => i.GetProperty("status").GetString() == "ready");
		Assert.Equal(166_700m, ready.GetProperty("suggestedPrice").GetDecimal());
		Assert.Equal("LIST_GENERAL", ready.GetProperty("level").GetString());
		Assert.False(string.IsNullOrEmpty(ready.GetProperty("formula").GetString())); // desglose visible

		var error = items.Single(i => i.GetProperty("status").GetString() == "error");
		Assert.Contains("costo", error.GetProperty("warning").GetString()!, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public async Task Generacion_Preview_RespetaOverrideDePct_YMarcaUnchanged() {
		using var ctx = CreateContext();
		var (brand, product, pp, list) = await SeedAsync(ctx);
		// pp2: mismo producto, otra presentación con override de % → pct_override
		var bp2 = NewBrandPresentation(brand.Id, "Cuñete 18,925 lt");
		var pp2 = new ProductPresentation { TenantId = Tenant, ProductId = product.Id, BrandPresentationId = bp2.Id };
		ctx.AddRange(bp2, pp2);
		ctx.Add(new ProductCost { TenantId = Tenant, ProductId = product.Id, ProductPresentationId = pp2.Id, StandardCost = 100_000, IsCurrent = true });
		ctx.Add(new PriceListItem { PriceListId = list.Id, ProductId = product.Id, ProductPresentationId = pp2.Id, MarginPct = 25 });
		// pp1 ya congelada al valor del motor → unchanged
		ctx.Add(new PriceListItem { PriceListId = list.Id, ProductId = product.Id, ProductPresentationId = pp.Id, Price = 166_700 });
		await ctx.SaveChangesAsync();

		var controller = WithUser(new PriceGenerationController(ctx, CreateService(ctx)));
		var body = Body(await controller.Preview(new PriceGenerationController.PreviewRequest(list.Id)));

		Assert.Equal(1, body.GetProperty("unchangedCount").GetInt32());
		Assert.Equal(1, body.GetProperty("pctOverrideCount").GetInt32());
	}

	[Fact]
	public async Task Generacion_Apply_PersisteOverridesFijos_RevalidandoContraElMotor() {
		using var ctx = CreateContext();
		var (_, product, pp, list) = await SeedAsync(ctx);
		var controller = WithUser(new PriceGenerationController(ctx, CreateService(ctx)));

		// Precio correcto (el del motor: 40% sobre venta → 166.700) → crea el override fijo
		var ok = Body(await controller.Apply(new PriceGenerationController.ApplyRequest(list.Id,
			new List<PriceGenerationController.ApplyItem> { new(product.Id, pp.Id, 166_700) })));
		Assert.Equal(1, ok.GetProperty("created").GetInt32());
		var item = await ctx.PriceListsItems.SingleAsync();
		Assert.Equal(166_700m, item.Price);
		Assert.Equal(UserEmail, item.CreatedBy);                  // auditoría real, no "System"

		// Ahora el motor devuelve el fijo… pero la regeneración lo ignora: re-apply = updated
		var again = Body(await controller.Apply(new PriceGenerationController.ApplyRequest(list.Id,
			new List<PriceGenerationController.ApplyItem> { new(product.Id, pp.Id, 166_700) })));
		Assert.Equal(1, again.GetProperty("updated").GetInt32());

		// Precio desfasado (≠ motor) → error, no persiste
		var stale = Body(await controller.Apply(new PriceGenerationController.ApplyRequest(list.Id,
			new List<PriceGenerationController.ApplyItem> { new(product.Id, pp.Id, 999_999) })));
		Assert.Equal(1, stale.GetProperty("errors").GetArrayLength());
	}

	[Fact]
	public async Task Generacion_Apply_NoCongelaOverridesDePct() {
		using var ctx = CreateContext();
		var (_, product, pp, list) = await SeedAsync(ctx);
		ctx.Add(new PriceListItem { PriceListId = list.Id, ProductId = product.Id, ProductPresentationId = pp.Id, MarginPct = 25 });
		await ctx.SaveChangesAsync();
		var controller = WithUser(new PriceGenerationController(ctx, CreateService(ctx)));

		var res = Body(await controller.Apply(new PriceGenerationController.ApplyRequest(list.Id,
			new List<PriceGenerationController.ApplyItem> { new(product.Id, pp.Id, 133_300) })));

		Assert.Equal(0, res.GetProperty("created").GetInt32());
		Assert.Equal(1, res.GetProperty("errors").GetArrayLength());
		var item = await ctx.PriceListsItems.SingleAsync();
		Assert.Null(item.Price);                                  // el % del producto sigue intacto
		Assert.Equal(25m, item.MarginPct);
	}

	[Fact]
	public async Task Generacion_ListaFija_SeAdministraPorOverrides_NoPorGeneracion() {
		using var ctx = CreateContext();
		var (_, product, pp, list) = await SeedAsync(ctx, generalPct: null, listType: PriceListType.FIXED);
		var controller = WithUser(new PriceGenerationController(ctx, CreateService(ctx)));

		Assert.IsType<BadRequestObjectResult>(await controller.Preview(new PriceGenerationController.PreviewRequest(list.Id)));
		Assert.IsType<BadRequestObjectResult>(await controller.Apply(new PriceGenerationController.ApplyRequest(list.Id,
			new List<PriceGenerationController.ApplyItem> { new(product.Id, pp.Id, 100) })));
	}
}
