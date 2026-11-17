using System;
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
using Nemedi.CRM.Infrastructure.Data.Services;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Ajuste 24/07 — el lookup de marcas filtra en el SERVIDOR:
///  · configuredOnly: solo marcas con el asistente completo (≥1 grupo Y ≥1 presentación).
///    Elegir una marca sin parametrizar dejaba los desplegables dependientes vacíos.
///  · withProductsOnly: criterio de los módulos de precios (nada que precificar sin productos).
///  · includeBrandId: en EDICIÓN la marca actual se muestra aunque ya no cumpla el filtro.
/// La plantilla Excel usa el mismo criterio: marca sin parametrizar → error claro, no un
/// archivo con desplegables vacíos.
/// </summary>
public class BrandLookupTests {
	private const string Tenant = "T-BL";

	private static ApplicationDbContext CreateContext() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseInMemoryDatabase(Guid.NewGuid().ToString())
				.Options;
		return new ApplicationDbContext(options, new FakeTenantService(Tenant));
	}

	private static T WithUser<T>(T controller) where T : ControllerBase {
		var identity = new ClaimsIdentity(new[] {
			new Claim("tenant_id", Tenant),
			new Claim(ClaimTypes.Email, "vendedor@demo.example.com")
		}, "Test");
		controller.ControllerContext = new ControllerContext {
			HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
		};
		return controller;
	}

	private static BrandsAdminController BrandsController(ApplicationDbContext ctx) =>
		WithUser(new BrandsAdminController(ctx, NullLogger<BrandsAdminController>.Instance));

	private static ProductsAdminController ProductsController(ApplicationDbContext ctx) =>
		WithUser(new ProductsAdminController(ctx, new FakeTenantService(Tenant),
			new SkuGeneratorService(ctx), new CostResolutionService(ctx)));

	/// <summary>Nombres de las marcas devueltas por el lookup (proyección anónima).</summary>
	private static string[] Names(IActionResult result) {
		var ok = Assert.IsType<OkObjectResult>(result);
		var json = JsonSerializer.SerializeToElement(ok.Value,
			new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
		return json.EnumerateArray().Select(b => b.GetProperty("name").GetString()!).ToArray();
	}

	/// <summary>Marca con el wizard completo: grupo + presentación habilitados.</summary>
	private static Brand SeedConfiguredBrand(ApplicationDbContext ctx, string code, string name, string shortCode) {
		var brand = new Brand { TenantId = Tenant, Code = code, Name = name, ShortCode = shortCode };
		var group = new ProductGroup { TenantId = Tenant, Name = $"GRUPO {code}", ShortCode = "01" };
		var pres = new Presentation { TenantId = Tenant, Name = "GALON 3,785 lt", ShortCode = "02" };
		var uom = new UnitOfMeasure { TenantId = Tenant, Name = "LITROS", Abbreviation = "lt", ShortCode = "01" };
		ctx.AddRange(brand, group, pres, uom,
			new BrandGroup { TenantId = Tenant, BrandId = brand.Id, ProductGroupId = group.Id },
			new BrandPresentation {
				TenantId = Tenant, BrandId = brand.Id, PresentationId = pres.Id,
				UnitOfMeasureId = uom.Id, Content = 3.785m, DisplayName = "GALON 3,785 lt", IsActive = true
			});
		return brand;
	}

	/// <summary>Marca recién creada: existe, pero sin nada del wizard.</summary>
	private static Brand SeedBareBrand(ApplicationDbContext ctx, string code, string name) {
		var brand = new Brand { TenantId = Tenant, Code = code, Name = name };
		ctx.Add(brand);
		return brand;
	}

	// ─────────────────────────────────────────────
	// configuredOnly — "solo marcas parametrizadas"
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Lookup_ConfiguredOnly_IncluyeParametrizada_YExcluyeSinParametrizar() {
		using var ctx = CreateContext();
		SeedConfiguredBrand(ctx, "TON", "TONNER", "01");
		SeedBareBrand(ctx, "NUE", "MARCA NUEVA");
		await ctx.SaveChangesAsync();

		var names = Names(await BrandsController(ctx).List(configuredOnly: true));

		Assert.Equal(new[] { "TONNER" }, names);
	}

	[Fact]
	public async Task Lookup_ConfiguredOnly_ExcluyeMarcaConGrupoPeroSinPresentacion() {
		using var ctx = CreateContext();
		var brand = SeedBareBrand(ctx, "MED", "MARCA A MEDIAS");
		var group = new ProductGroup { TenantId = Tenant, Name = "VINILOS", ShortCode = "01" };
		ctx.AddRange(group, new BrandGroup { TenantId = Tenant, BrandId = brand.Id, ProductGroupId = group.Id });
		await ctx.SaveChangesAsync();

		// Wizard a medias: el desplegable de presentación quedaría vacío
		Assert.Empty(Names(await BrandsController(ctx).List(configuredOnly: true)));
		// Sin el filtro sí aparece (la grid de marcas las sigue mostrando todas)
		Assert.Contains("MARCA A MEDIAS", Names(await BrandsController(ctx).List()));
	}

	[Fact]
	public async Task Lookup_ConfiguredOnly_IncludeBrandId_ConservaLaMarcaDelProductoEnEdicion() {
		using var ctx = CreateContext();
		SeedConfiguredBrand(ctx, "TON", "TONNER", "01");
		var vieja = SeedBareBrand(ctx, "OLD", "MARCA VIEJA");
		await ctx.SaveChangesAsync();

		var names = Names(await BrandsController(ctx).List(configuredOnly: true, includeBrandId: vieja.Id));

		Assert.Contains("MARCA VIEJA", names);   // producto viejo no se queda sin marca
		Assert.Contains("TONNER", names);
	}

	[Fact]
	public async Task Lookup_ConfiguredOnly_SinNingunaParametrizada_DevuelveListaVacia() {
		using var ctx = CreateContext();
		SeedBareBrand(ctx, "A", "MARCA A");
		SeedBareBrand(ctx, "B", "MARCA B");
		await ctx.SaveChangesAsync();

		// El front muestra el estado vacío accionable ("Configure primero una marca…")
		Assert.Empty(Names(await BrandsController(ctx).List(configuredOnly: true)));
	}

	// ─────────────────────────────────────────────
	// withProductsOnly — criterio de los módulos de precios
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Lookup_WithProductsOnly_SoloMarcasConProductos() {
		using var ctx = CreateContext();
		var conProductos = SeedConfiguredBrand(ctx, "TON", "TONNER", "01");
		SeedConfiguredBrand(ctx, "PHI", "PHILAAC", "02");   // parametrizada pero sin productos
		ctx.Add(new Product { TenantId = Tenant, Code = "P-1", Name = "VINILO", BrandId = conProductos.Id });
		await ctx.SaveChangesAsync();

		var names = Names(await BrandsController(ctx).List(withProductsOnly: true));

		Assert.Equal(new[] { "TONNER" }, names);
	}

	[Fact]
	public async Task Lookup_WithProductsOnly_IgnoraProductosBorrados() {
		using var ctx = CreateContext();
		var brand = SeedConfiguredBrand(ctx, "TON", "TONNER", "01");
		ctx.Add(new Product { TenantId = Tenant, Code = "P-1", Name = "VINILO", BrandId = brand.Id, IsDeleted = true });
		await ctx.SaveChangesAsync();

		Assert.Empty(Names(await BrandsController(ctx).List(withProductsOnly: true)));
	}

	// ─────────────────────────────────────────────
	// Plantilla Excel — mismo criterio que el lookup
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Plantilla_MarcaParametrizada_DevuelveElArchivo() {
		using var ctx = CreateContext();
		var brand = SeedConfiguredBrand(ctx, "TON", "TONNER", "01");
		await ctx.SaveChangesAsync();

		var res = await ProductsController(ctx).DownloadBrandTemplate(brand.Id);

		var file = Assert.IsType<FileContentResult>(res);
		Assert.NotEmpty(file.FileContents);
	}

	[Fact]
	public async Task Plantilla_MarcaSinParametrizar_ErrorClaro() {
		using var ctx = CreateContext();
		var brand = SeedBareBrand(ctx, "NUE", "MARCA NUEVA");
		await ctx.SaveChangesAsync();

		var res = await ProductsController(ctx).DownloadBrandTemplate(brand.Id);

		var bad = Assert.IsType<BadRequestObjectResult>(res);
		var json = JsonSerializer.SerializeToElement(bad.Value,
			new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
		Assert.Contains("wizard", json.GetProperty("error").GetString()!, StringComparison.OrdinalIgnoreCase);
	}

	// ─────────────────────────────────────────────
	// Código SKU de marca AUTOMÁTICO en servidor (cierre Fase B v2)
	// ─────────────────────────────────────────────

	private static string ShortCodeOf(IActionResult result) {
		var created = Assert.IsType<CreatedAtActionResult>(result);
		var json = JsonSerializer.SerializeToElement(created.Value,
			new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
		return json.GetProperty("shortCode").GetString()!;
	}

	[Fact]
	public async Task Create_AsignaCodigoSku_AutomaticoYConsecutivo_IgnorandoElDelCliente() {
		using var ctx = CreateContext();
		// Estado inicial como el seed real: dos marcas con 01 y 02.
		ctx.AddRange(
			new Brand { TenantId = Tenant, Code = "A", Name = "MARCA A", ShortCode = "01" },
			new Brand { TenantId = Tenant, Code = "B", Name = "MARCA B", ShortCode = "02" });
		await ctx.SaveChangesAsync();

		var c = BrandsController(ctx);
		// Dos marcas seguidas: el servidor asigna 03 y 04. El ShortCode "99" que manda
		// el cliente se IGNORA (colisión imposible por diseño).
		var r1 = await c.Create(new BrandsAdminController.UpsertBrandRequest("MAR1", "MARCA 1", ShortCode: "99"));
		var r2 = await c.Create(new BrandsAdminController.UpsertBrandRequest("MAR2", "MARCA 2"));

		Assert.Equal("03", ShortCodeOf(r1));
		Assert.Equal("04", ShortCodeOf(r2));

		// Sin choque: los códigos son todos únicos.
		var codes = await ctx.Brands.Select(b => b.ShortCode).ToListAsync();
		Assert.Equal(codes.Count, codes.Distinct().Count());
	}

	[Fact]
	public async Task Create_CuandoSeAgotanLos99Codigos_Responde409ConMensajeClaro() {
		using var ctx = CreateContext();
		ctx.Add(new Brand { TenantId = Tenant, Code = "MAX", Name = "TOPE", ShortCode = "99" });
		await ctx.SaveChangesAsync();

		var res = await BrandsController(ctx).Create(
			new BrandsAdminController.UpsertBrandRequest("NUE", "NUEVA"));

		var conflict = Assert.IsType<ConflictObjectResult>(res);
		var json = JsonSerializer.SerializeToElement(conflict.Value,
			new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
		Assert.Contains("99", json.GetProperty("error").GetString()!);
	}
}
