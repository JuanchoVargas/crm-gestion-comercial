using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using DevExtreme.AspNet.Data;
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
/// Bloque 5 (2026-09-01) — "Consulta de precios": resolución EN LOTE de todas las
/// presentaciones de una lista (ResolveManyAsync) con las mismas reglas que
/// ResolveAsync, y el endpoint price-lists/{id}/prices/dx que la expone.
/// </summary>
public class PriceQueryResolvedTests {
	private const string Tenant = "T-PQ";

	private static ApplicationDbContext CreateContext() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseInMemoryDatabase(Guid.NewGuid().ToString())
				.Options;
		return new ApplicationDbContext(options, new FakeTenantService(Tenant));
	}

	private static T WithUser<T>(T controller) where T : ControllerBase {
		var identity = new ClaimsIdentity(new[] { new Claim("tenant_id", Tenant), new Claim(ClaimTypes.Email, "t@t.com") }, "Test");
		controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
		return controller;
	}

	private static JsonElement Body(IActionResult result) {
		var obj = Assert.IsAssignableFrom<ObjectResult>(result);
		return JsonSerializer.SerializeToElement(obj.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
	}

	/// <summary>
	/// Catálogo con 3 presentaciones: (a) con costo y margen de marca, (b) con costo y
	/// precio especial fijo, (c) SIN costo → sin precio. Lista MARGIN 40 % general,
	/// marca al 20 %, redondeo a 100.
	/// </summary>
	private static async Task<(PriceList list, ProductPresentation a, ProductPresentation b, ProductPresentation c)> SeedAsync(ApplicationDbContext ctx) {
		var brand = new Brand { TenantId = Tenant, Code = "TON", Name = "TONNER", IsActive = true };
		var product = new Product { TenantId = Tenant, Code = "P-1", Name = "VINILO TONNER", BrandId = brand.Id, IsActive = true };
		var bp1 = new BrandPresentation { TenantId = Tenant, BrandId = brand.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 1, DisplayName = "Galón" };
		var bp2 = new BrandPresentation { TenantId = Tenant, BrandId = brand.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 1, DisplayName = "Cuarto" };
		var bp3 = new BrandPresentation { TenantId = Tenant, BrandId = brand.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 1, DisplayName = "Cuñete" };
		var a = new ProductPresentation { TenantId = Tenant, ProductId = product.Id, BrandPresentationId = bp1.Id, Sku = "A-01", IsActive = true };
		var b = new ProductPresentation { TenantId = Tenant, ProductId = product.Id, BrandPresentationId = bp2.Id, Sku = "B-01", IsActive = true };
		var c = new ProductPresentation { TenantId = Tenant, ProductId = product.Id, BrandPresentationId = bp3.Id, Sku = "C-01", IsActive = true };
		var list = new PriceList {
			TenantId = Tenant, Name = "Pública", ListType = PriceListType.MARGIN,
			GeneralPct = 40, RoundingMultiple = 100, IsActive = true, ValidFrom = DateTime.UtcNow.AddDays(-1)
		};
		ctx.AddRange(brand, product, bp1, bp2, bp3, a, b, c, list);
		ctx.Add(new PriceListBrandMargin { TenantId = Tenant, PriceListId = list.Id, BrandId = brand.Id, Pct = 20 });
		ctx.Add(new ProductCost { TenantId = Tenant, ProductId = product.Id, ProductPresentationId = a.Id, StandardCost = 100_000, IsCurrent = true });
		ctx.Add(new ProductCost { TenantId = Tenant, ProductId = product.Id, ProductPresentationId = b.Id, StandardCost = 50_000, IsCurrent = true });
		ctx.Add(new PriceListItem { PriceListId = list.Id, ProductId = product.Id, ProductPresentationId = b.Id, Price = 77_777 });
		await ctx.SaveChangesAsync();
		return (list, a, b, c);
	}

	[Fact]
	public async Task ResolveMany_MismoResultadoQueResolveUnoAUno_YMotivoCuandoNoHayPrecio() {
		using var ctx = CreateContext();
		var (list, a, b, c) = await SeedAsync(ctx);
		var svc = new PriceResolutionService(ctx, new CostResolutionService(ctx));

		var many = await svc.ResolveManyAsync(new[] { a.Id, b.Id, c.Id, Guid.NewGuid() }, list.Id);

		// (a) margen de marca 20 % sobre venta: 100.000 ÷ 0,8 = 125.000
		var one = await svc.ResolveAsync(a.Id, list.Id);
		Assert.True(many[a.Id].Found);
		Assert.Equal(one.FinalPrice, many[a.Id].Result!.FinalPrice);
		Assert.Equal(125_000m, many[a.Id].Result!.FinalPrice);
		Assert.Equal(PriceResolutionLevel.BRAND_MARGIN, many[a.Id].Result!.Level);

		// (b) precio especial fijo gana y no se redondea
		Assert.Equal(77_777m, many[b.Id].Result!.FinalPrice);
		Assert.Equal(PriceResolutionLevel.FIXED_OVERRIDE, many[b.Id].Result!.Level);

		// (c) sin costo → sin precio, con motivo claro (nunca 0)
		Assert.False(many[c.Id].Found);
		Assert.Contains("Sin costo vigente", many[c.Id].Error);

		// id inexistente → motivo, no excepción
		Assert.Equal(4, many.Count);
		Assert.Contains(many.Values, o => o.Error != null && o.Error.Contains("no existe"));
	}

	[Fact]
	public async Task ResolveMany_ListaInactiva_TodasConMotivo() {
		using var ctx = CreateContext();
		var (list, a, b, _) = await SeedAsync(ctx);
		list.IsActive = false;
		await ctx.SaveChangesAsync();
		var svc = new PriceResolutionService(ctx, new CostResolutionService(ctx));

		var many = await svc.ResolveManyAsync(new[] { a.Id, b.Id }, list.Id);

		Assert.All(many.Values, o => Assert.False(o.Found));
		Assert.All(many.Values, o => Assert.Contains("inactiva", o.Error));
	}

	[Fact]
	public async Task ConsultaPrecios_Dx_DevuelveTodasLasPresentaciones_ConPrecioYMotivo() {
		using var ctx = CreateContext();
		var (list, a, b, c) = await SeedAsync(ctx);
		var costs = new CostResolutionService(ctx);
		var controller = WithUser(new PriceListsController(ctx, new PriceResolutionService(ctx, costs), costs));

		var res = Body(await controller.ResolvedPricesDx(list.Id, new DataSourceLoadOptionsBase { Take = 50 }));
		var rows = res.GetProperty("data").EnumerateArray().ToList();
		Assert.Equal(3, res.GetProperty("totalCount").GetInt32());
		Assert.Equal(3, rows.Count);

		var rowA = rows.Single(r => r.GetProperty("productPresentationId").GetGuid() == a.Id);
		Assert.True(rowA.GetProperty("found").GetBoolean());
		Assert.Equal(125_000m, rowA.GetProperty("price").GetDecimal());
		Assert.Equal("Margen de la marca", rowA.GetProperty("levelLabel").GetString());
		Assert.Equal(100_000m, rowA.GetProperty("standardCost").GetDecimal());
		Assert.Equal(20m, rowA.GetProperty("marginPct").GetDecimal()); // (125.000 − 100.000) / 125.000

		var rowB = rows.Single(r => r.GetProperty("productPresentationId").GetGuid() == b.Id);
		Assert.Equal("Precio especial fijo", rowB.GetProperty("levelLabel").GetString());

		var rowC = rows.Single(r => r.GetProperty("productPresentationId").GetGuid() == c.Id);
		Assert.False(rowC.GetProperty("found").GetBoolean());
		Assert.Contains("Sin costo vigente", rowC.GetProperty("error").GetString());

		// Buscar por SKU y "solo sin precio"
		var bySku = Body(await controller.ResolvedPricesDx(list.Id, new DataSourceLoadOptionsBase { Take = 50 }, search: "b-01"));
		Assert.Equal(1, bySku.GetProperty("totalCount").GetInt32());
		var problems = Body(await controller.ResolvedPricesDx(list.Id, new DataSourceLoadOptionsBase { Take = 50 }, onlyProblems: true));
		Assert.Equal(1, problems.GetProperty("totalCount").GetInt32());
	}
}
