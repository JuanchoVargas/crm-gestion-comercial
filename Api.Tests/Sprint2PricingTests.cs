using System;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Infrastructure.Data.Services;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Sprint 2 — motor de listas de precios. Decisiones cerradas con el cliente (16/07):
/// el precio real SIEMPRE sale de una lista (el PVP del producto es la referencia del
/// fabricante), y la jerarquía de margen es override de PRODUCTO > % de MARCA en la
/// lista > % GENERAL de la lista. Datos canónicos: TONNER, costo 100.000, Pública 40%.
/// </summary>
public class Sprint2PricingTests {
	private const string Tenant = "T-S2";

	private static ApplicationDbContext CreateContext(string tenantId = Tenant) {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseInMemoryDatabase(Guid.NewGuid().ToString())
				.Options;
		return new ApplicationDbContext(options, new FakeTenantService(tenantId));
	}

	private static PriceResolutionService CreateService(ApplicationDbContext ctx)
		=> new(ctx, new CostResolutionService(ctx));

	/// <summary>Marca TONNER + producto + presentación + costo vigente + lista.</summary>
	private static async Task<(Brand brand, Product product, ProductPresentation pp, PriceList list)> SeedAsync(
			ApplicationDbContext ctx,
			PriceListType listType = PriceListType.MARGIN,
			decimal? generalPct = 40,
			decimal rounding = 100,
			decimal? standardCost = 100_000,
			decimal? pvpFabricante = null) {

		var brand = new Brand { TenantId = Tenant, Code = "TON", Name = "TONNER" };
		var product = new Product { TenantId = Tenant, Code = "P-TON-1", Name = "VINILO TONNER", BrandId = brand.Id };
		var pp = new ProductPresentation { TenantId = Tenant, ProductId = product.Id, BrandPresentationId = Guid.NewGuid(), Sku = "0101001-0001-02" };
		var list = new PriceList {
			TenantId = Tenant,
			Name = "Pública",
			ListType = listType,
			GeneralPct = generalPct,
			RoundingMultiple = rounding,
			IsActive = true,
			ValidFrom = DateTime.UtcNow.AddDays(-1)
		};
		ctx.AddRange(brand, product, pp, list);
		if (standardCost.HasValue || pvpFabricante.HasValue) {
			ctx.Add(new ProductCost {
				TenantId = Tenant,
				ProductId = product.Id,
				ProductPresentationId = pp.Id,
				StandardCost = standardCost ?? 0,
				SuggestedRetailPrice = pvpFabricante,
				IsCurrent = true,
				PvpSource = pvpFabricante.HasValue ? PvpSources.Manual : PvpSources.Derived
			});
		}
		await ctx.SaveChangesAsync();
		return (brand, product, pp, list);
	}

	// ─────────────────────────────────────────────
	// 1. Caso canónico: TONNER en Pública
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Tonner_EnPublica_SinMargenDeMarca_AplicaGeneral40() {
		using var ctx = CreateContext();
		var (_, _, pp, list) = await SeedAsync(ctx);
		var svc = CreateService(ctx);

		var r = await svc.ResolveAsync(pp.Id, list.Id);

		Assert.Equal(166_700m, r.FinalPrice);                    // 100.000 ÷ (1 − 40%) = 166.666,67 → redondeo a 100 → 166.700
		Assert.Equal(PriceResolutionLevel.LIST_GENERAL, r.Level);
		Assert.Equal(PriceBasis.CostoVigente, r.Basis);
		Assert.Equal(100_000m, r.BasisValue);
		Assert.Equal(40m, r.Pct);
	}

	[Fact]
	public async Task Tonner_EnPublica_ConMargenDeMarca_GanaLaMarca() {
		using var ctx = CreateContext();
		var (brand, _, pp, list) = await SeedAsync(ctx);
		ctx.Add(new PriceListBrandMargin { TenantId = Tenant, PriceListId = list.Id, BrandId = brand.Id, Pct = 35 });
		await ctx.SaveChangesAsync();
		var svc = CreateService(ctx);

		var r = await svc.ResolveAsync(pp.Id, list.Id);

		Assert.Equal(153_800m, r.FinalPrice);                    // el 35% de TONNER pisa el 40% general: 100.000/0,65 → 153.800
		Assert.Equal(PriceResolutionLevel.BRAND_MARGIN, r.Level);
		Assert.Equal(35m, r.Pct);
	}

	// ─────────────────────────────────────────────
	// 2. Jerarquía completa: producto pisa marca pisa lista
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Jerarquia_OverrideDeProducto_PisaMarca_PisaGeneral() {
		using var ctx = CreateContext();
		var (brand, product, pp, list) = await SeedAsync(ctx);
		ctx.Add(new PriceListBrandMargin { TenantId = Tenant, PriceListId = list.Id, BrandId = brand.Id, Pct = 35 });
		ctx.Add(new PriceListItem { PriceListId = list.Id, ProductId = product.Id, ProductPresentationId = pp.Id, MarginPct = 25 });
		await ctx.SaveChangesAsync();
		var svc = CreateService(ctx);

		var r = await svc.ResolveAsync(pp.Id, list.Id);

		Assert.Equal(133_300m, r.FinalPrice);                    // 25% del producto gana a 35% marca y 40% general: 100.000/0,75 → 133.300
		Assert.Equal(PriceResolutionLevel.PRODUCT_OVERRIDE, r.Level);
		Assert.Equal(25m, r.Pct);
	}

	[Fact]
	public async Task OverrideFijo_GanaSobreTodo_YNoSeRedondea() {
		using var ctx = CreateContext();
		var (brand, product, pp, list) = await SeedAsync(ctx);
		ctx.Add(new PriceListBrandMargin { TenantId = Tenant, PriceListId = list.Id, BrandId = brand.Id, Pct = 35 });
		ctx.Add(new PriceListItem { PriceListId = list.Id, ProductId = product.Id, ProductPresentationId = pp.Id, Price = 123_456 });
		await ctx.SaveChangesAsync();
		var svc = CreateService(ctx);

		var r = await svc.ResolveAsync(pp.Id, list.Id);

		Assert.Equal(123_456m, r.FinalPrice);                    // el valor explícito, sin redondeo a la centena
		Assert.Equal(PriceResolutionLevel.FIXED_OVERRIDE, r.Level);
		Assert.Equal(PriceBasis.PrecioFijo, r.Basis);
		Assert.Null(r.Pct);
	}

	// ─────────────────────────────────────────────
	// 3. Tipo descuento: PVP fabricante × (1 − desc)
	// ─────────────────────────────────────────────

	[Fact]
	public async Task ListaDescuento_UsaPvpFabricante() {
		using var ctx = CreateContext();
		var (_, _, pp, list) = await SeedAsync(ctx, listType: PriceListType.DISCOUNT, generalPct: 15,
				standardCost: 100_000, pvpFabricante: 200_000);
		var svc = CreateService(ctx);

		var r = await svc.ResolveAsync(pp.Id, list.Id);

		Assert.Equal(170_000m, r.FinalPrice);                    // 200.000 × (1 − 15%)
		Assert.Equal(PriceBasis.PvpFabricante, r.Basis);
		Assert.Equal(200_000m, r.BasisValue);
	}

	[Fact]
	public async Task ListaDescuento_SinPvpFabricante_ErrorClaro() {
		using var ctx = CreateContext();
		var (_, _, pp, list) = await SeedAsync(ctx, listType: PriceListType.DISCOUNT, generalPct: 15,
				standardCost: 100_000, pvpFabricante: null);
		var svc = CreateService(ctx);

		var ex = await Assert.ThrowsAsync<PriceResolutionException>(() => svc.ResolveAsync(pp.Id, list.Id));
		Assert.Contains("PVP", ex.Message);
	}

	// ─────────────────────────────────────────────
	// 4. Sin costo vigente → error claro, jamás precio 0
	// ─────────────────────────────────────────────

	[Fact]
	public async Task SinCostoVigente_ErrorClaro_NoPrecio0() {
		using var ctx = CreateContext();
		var (_, _, pp, list) = await SeedAsync(ctx, standardCost: null);
		var svc = CreateService(ctx);

		var ex = await Assert.ThrowsAsync<PriceResolutionException>(() => svc.ResolveAsync(pp.Id, list.Id));
		Assert.Contains("costo", ex.Message, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public async Task CostoCero_TambienEsError() {
		using var ctx = CreateContext();
		var (_, _, pp, list) = await SeedAsync(ctx, standardCost: 0);
		var svc = CreateService(ctx);

		await Assert.ThrowsAsync<PriceResolutionException>(() => svc.ResolveAsync(pp.Id, list.Id));
	}

	// ─────────────────────────────────────────────
	// 5. Política de redondeo (a la centena por defecto, configurable por lista)
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Redondeo_ALaCentena_MasCercana() {
		using var ctx = CreateContext();
		// 115.999 ÷ 0,6 = 193.331,67 → a la centena más cercana = 193.300
		var (_, _, pp, list) = await SeedAsync(ctx, standardCost: 115_999);
		var svc = CreateService(ctx);

		var r = await svc.ResolveAsync(pp.Id, list.Id);

		Assert.Equal(193_331.67m, r.RawPrice);
		Assert.Equal(193_300m, r.FinalPrice);
	}

	[Fact]
	public async Task Redondeo_Configurable_PorLista() {
		using var ctx = CreateContext();
		// misma base, redondeo a 500: 193.331,67 → 193.500
		var (_, _, pp, list) = await SeedAsync(ctx, standardCost: 115_999, rounding: 500);
		var svc = CreateService(ctx);
		Assert.Equal(193_500m, (await svc.ResolveAsync(pp.Id, list.Id)).FinalPrice);
	}

	[Fact]
	public async Task Redondeo_0_Desactiva() {
		using var ctx = CreateContext();
		var (_, _, pp, list) = await SeedAsync(ctx, standardCost: 115_999, rounding: 0);
		var svc = CreateService(ctx);
		Assert.Equal(193_331.67m, (await svc.ResolveAsync(pp.Id, list.Id)).FinalPrice);
	}

	// ─────────────────────────────────────────────
	// 6. Guardas de la lista
	// ─────────────────────────────────────────────

	[Fact]
	public async Task ListaInexistente_Inactiva_OVencida_ErrorClaro() {
		using var ctx = CreateContext();
		var (_, _, pp, list) = await SeedAsync(ctx);
		var svc = CreateService(ctx);

		await Assert.ThrowsAsync<PriceResolutionException>(() => svc.ResolveAsync(pp.Id, Guid.NewGuid()));

		list.IsActive = false;
		await ctx.SaveChangesAsync();
		var exInactiva = await Assert.ThrowsAsync<PriceResolutionException>(() => svc.ResolveAsync(pp.Id, list.Id));
		Assert.Contains("inactiva", exInactiva.Message);

		list.IsActive = true;
		list.ValidTo = DateTime.UtcNow.AddDays(-1);
		await ctx.SaveChangesAsync();
		var exVencida = await Assert.ThrowsAsync<PriceResolutionException>(() => svc.ResolveAsync(pp.Id, list.Id));
		Assert.Contains("vigente", exVencida.Message);
	}

	[Fact]
	public async Task ListaSinPctEnNingunNivel_ErrorClaro() {
		using var ctx = CreateContext();
		var (_, _, pp, list) = await SeedAsync(ctx, generalPct: null);
		var svc = CreateService(ctx);

		var ex = await Assert.ThrowsAsync<PriceResolutionException>(() => svc.ResolveAsync(pp.Id, list.Id));
		Assert.Contains("margen general", ex.Message);
	}

	[Fact]
	public async Task ListaFija_SinOverride_ErrorClaro() {
		using var ctx = CreateContext();
		var (_, _, pp, list) = await SeedAsync(ctx, listType: PriceListType.FIXED, generalPct: null);
		var svc = CreateService(ctx);

		var ex = await Assert.ThrowsAsync<PriceResolutionException>(() => svc.ResolveAsync(pp.Id, list.Id));
		Assert.Contains("precio fijo", ex.Message);
	}

	[Fact]
	public async Task ListaFija_ConOverride_Resuelve() {
		using var ctx = CreateContext();
		var (_, product, pp, list) = await SeedAsync(ctx, listType: PriceListType.FIXED, generalPct: null, standardCost: null);
		ctx.Add(new PriceListItem { PriceListId = list.Id, ProductId = product.Id, ProductPresentationId = pp.Id, Price = 99_900 });
		await ctx.SaveChangesAsync();
		var svc = CreateService(ctx);

		var r = await svc.ResolveAsync(pp.Id, list.Id);
		Assert.Equal(99_900m, r.FinalPrice);                     // sin costo vigente: el fijo no necesita base
		Assert.Equal(PriceResolutionLevel.FIXED_OVERRIDE, r.Level);
	}

	// ─────────────────────────────────────────────
	// 7. Aislamiento multi-tenant (la lista de otro tenant no existe para mí)
	// ─────────────────────────────────────────────

	[Fact]
	public async Task ListaDeOtroTenant_NoSeResuelve() {
		var dbName = Guid.NewGuid().ToString();
		var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(dbName).Options;

		Guid ppId, listId;
		await using (var ctxA = new ApplicationDbContext(options, new FakeTenantService(Tenant))) {
			var seeded = await SeedAsync(ctxA);
			ppId = seeded.pp.Id;
			listId = seeded.list.Id;
		}

		await using var ctxB = new ApplicationDbContext(options, new FakeTenantService("OTRO-TENANT"));
		var svc = CreateService(ctxB);
		await Assert.ThrowsAsync<PriceResolutionException>(() => svc.ResolveAsync(ppId, listId));
	}
}
