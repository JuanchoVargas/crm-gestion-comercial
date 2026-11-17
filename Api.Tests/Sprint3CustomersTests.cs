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
using Nemedi.CRM.Domain;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Infrastructure.Data.Services;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Sprint 3 — Bloque 2: clientes spec funcional (ruta derivada de localidad,
/// regla dura de listas cliente×marca) y resolución de precio por cliente con
/// lista general + overrides por marca.
/// </summary>
public class Sprint3CustomersTests {
	private const string Tenant = "T-S3C";
	private const string UserEmail = "vendedor@demo.example.com";

	private static ApplicationDbContext CreateContext() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseInMemoryDatabase(Guid.NewGuid().ToString())
				.Options;
		var ctx = new ApplicationDbContext(options, new FakeTenantService(Tenant));
		GeoSeed.Seed(ctx); // H4 (Bloque 6): departamento/ciudad ahora son FK a clasificadores
		return ctx;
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

	private static CustomersAdminController CreateController(ApplicationDbContext ctx)
		=> WithUser(new CustomersAdminController(ctx, NullLogger<CustomersAdminController>.Instance));

	private static JsonElement Body(IActionResult result) {
		var obj = Assert.IsAssignableFrom<ObjectResult>(result);
		return JsonSerializer.SerializeToElement(obj.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
	}

	private static CustomersAdminController.UpsertCustomerRequest NewRequest(
			string code = "CLI-001", string locality = "KENNEDY", Guid? defaultList = null, int creditDays = 30) =>
		new(Code: code, Name: "FERRETERÍA DEMO", DocumentType: "NIT", DocumentNumber: "999000003-7",
			// en mayúsculas a propósito: H4 (Bloque 6) resuelve por nombre sin distinguir caja/tildes
			Department: "CUNDINAMARCA", City: "SOACHA", ContactName: "Don Pedro", Address: "CL 1 # 1-01",
			Phone: "6011234567", Phone2: null, Email: "compras@cliente.example.com",
			Neighborhood: "LA ESPAÑOLA", Locality: locality, CreditDays: creditDays,
			Notes: "entregar en la mañana", DefaultPriceListId: defaultList);

	private static async Task<PriceList> SeedListAsync(ApplicationDbContext ctx, string name = "Pública") {
		var list = new PriceList {
			TenantId = Tenant, Name = name, ListType = PriceListType.MARGIN,
			GeneralPct = 40, RoundingMultiple = 100, IsActive = true, ValidFrom = DateTime.UtcNow.AddDays(-1)
		};
		ctx.Add(list);
		await ctx.SaveChangesAsync();
		return list;
	}

	// ─────────────────────────────────────────────
	// 2b — Mapa localidad → ruta (VERBATIM de la spec §5.11)
	// ─────────────────────────────────────────────

	[Fact]
	public void MapaDeRutas_EsElDeLaSpec_Completo() {
		Assert.Equal(21, BogotaRoutes.RutaPorLocalidad.Count);
		Assert.Equal("NORTE", BogotaRoutes.Resolve("USAQUÉN"));
		Assert.Equal("CENTRO", BogotaRoutes.Resolve("LA CANDELARIA"));
		Assert.Equal("ORIENTE", BogotaRoutes.Resolve("RAFAEL URIBE"));   // tal cual la spec
		Assert.Equal("OCCIDENTE", BogotaRoutes.Resolve("PUENTE ARANDA"));
		Assert.Equal("SUR", BogotaRoutes.Resolve("CIUDAD BOLÍVAR"));
		Assert.Equal("ESPECIAL", BogotaRoutes.Resolve("MUNICIPIO / OTRO"));
		Assert.Equal("NORTE", BogotaRoutes.Resolve("suba"));             // case-insensitive
		Assert.Null(BogotaRoutes.Resolve("MEDELLÍN"));                   // no es localidad
		Assert.Null(BogotaRoutes.Resolve(null));
	}

	// ─────────────────────────────────────────────
	// 2a+2b — Cliente: ruta SIEMPRE derivada, localidad validada
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Create_DerivaLaRuta_DeLaLocalidad() {
		using var ctx = CreateContext();
		var list = await SeedListAsync(ctx);
		var controller = CreateController(ctx);

		var res = await controller.Create(NewRequest(locality: "KENNEDY", defaultList: list.Id));
		Assert.IsType<CreatedAtActionResult>(res);

		var c = await ctx.Customers.SingleAsync();
		Assert.Equal("OCCIDENTE", c.Route);                              // derivada, no vino en el payload
		Assert.Equal(30, c.CreditDays);
		Assert.Equal("LA ESPAÑOLA", c.Neighborhood);
		Assert.Equal(UserEmail, c.CreatedBy);

		// Cambiar la localidad recalcula la ruta
		var upd = await controller.Update(c.Id, NewRequest(locality: "MUNICIPIO / OTRO", defaultList: list.Id));
		Assert.IsType<OkObjectResult>(upd);
		Assert.Equal("ESPECIAL", (await ctx.Customers.SingleAsync()).Route);
	}

	[Fact]
	public async Task Create_LocalidadInvalidaOFaltante_400() {
		using var ctx = CreateContext();
		var list = await SeedListAsync(ctx);
		var controller = CreateController(ctx);

		var sinLocalidad = await controller.Create(NewRequest(locality: null!, defaultList: list.Id));
		Assert.IsType<BadRequestObjectResult>(sinLocalidad);

		var invalida = await controller.Create(NewRequest(locality: "MEDELLÍN", defaultList: list.Id));
		var body = Body(invalida);
		Assert.Contains("MUNICIPIO / OTRO", body.GetProperty("error").GetString());
		Assert.Empty(ctx.Customers.ToList());
	}

	// ─────────────────────────────────────────────
	// 2c — REGLA DURA: ninguna marca sin lista efectiva
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Create_SinListaGeneral_ConMarcasActivas_400ConNombres() {
		using var ctx = CreateContext();
		ctx.Add(new Brand { TenantId = Tenant, Code = "TON", Name = "TONNER", ShortCode = "01" });
		await ctx.SaveChangesAsync();
		// Existe una lista activa (pero el cliente no la asigna): la REGLA DURA
		// debe listar las marcas sin cubrir, no el mensaje de "cero listas".
		await SeedListAsync(ctx);
		var controller = CreateController(ctx);

		var res = await controller.Create(NewRequest(defaultList: null));
		var body = Body(res);
		Assert.IsType<BadRequestObjectResult>(res);
		Assert.Contains("TONNER", body.GetProperty("error").GetString());
		Assert.Empty(ctx.Customers.ToList());
	}

	[Fact]
	public async Task Create_SinNingunaLista_ConMarcasActivas_400MensajeAccionable() {
		using var ctx = CreateContext();
		ctx.Add(new Brand { TenantId = Tenant, Code = "TON", Name = "TONNER", ShortCode = "01" });
		await ctx.SaveChangesAsync();
		// Estado "cero listas": no hay NINGUNA lista que asignar → el error genérico
		// ("cubra todas las marcas") sería un callejón; se exige el mensaje accionable.
		var controller = CreateController(ctx);

		var res = await controller.Create(NewRequest(defaultList: null));
		var body = Body(res);
		Assert.IsType<BadRequestObjectResult>(res);
		Assert.Contains("No hay listas de precios creadas", body.GetProperty("error").GetString());
		Assert.Empty(ctx.Customers.ToList());
	}

	[Fact]
	public async Task SaveBrandPriceLists_QuitarLaGeneral_SinCubrirMarcas_400() {
		using var ctx = CreateContext();
		var list = await SeedListAsync(ctx);
		var brand = new Brand { TenantId = Tenant, Code = "TON", Name = "TONNER", ShortCode = "01" };
		ctx.Add(brand);
		await ctx.SaveChangesAsync();
		var controller = CreateController(ctx);
		await controller.Create(NewRequest(defaultList: list.Id));
		var customer = await ctx.Customers.SingleAsync();

		// Quitar la general sin overrides → 400 (quedarían marcas sin lista)
		var res = await controller.SaveBrandPriceLists(customer.Id,
			new CustomersAdminController.SaveBrandPriceListsRequest(null,
				new List<CustomersAdminController.BrandPriceListRow> { new(brand.Id, null) }));
		Assert.IsType<BadRequestObjectResult>(res);
		Assert.Contains("TONNER", Body(res).GetProperty("error").GetString());

		// Cubrir la marca explícitamente sí permite quitar la general
		var ok = await controller.SaveBrandPriceLists(customer.Id,
			new CustomersAdminController.SaveBrandPriceListsRequest(null,
				new List<CustomersAdminController.BrandPriceListRow> { new(brand.Id, list.Id) }));
		Assert.IsType<OkObjectResult>(ok);
		Assert.Null((await ctx.Customers.SingleAsync()).DefaultPriceListId);
		Assert.Single(ctx.CustomerBrandPriceLists.Where(cb => !cb.IsDeleted).ToList());
	}

	// ─────────────────────────────────────────────
	// 2d — Resolución por cliente: general, override por marca, imposible
	// ─────────────────────────────────────────────

	private static async Task<(Brand brand, ProductPresentation pp, PriceList publica, PriceList distr, Customer customer)> SeedResolutionAsync(ApplicationDbContext ctx) {
		var brand = new Brand { TenantId = Tenant, Code = "TON", Name = "TONNER" };
		var product = new Product { TenantId = Tenant, Code = "P-1", Name = "VINILO", BrandId = brand.Id };
		var pp = new ProductPresentation { TenantId = Tenant, ProductId = product.Id, BrandPresentationId = Guid.NewGuid() };
		var publica = new PriceList { TenantId = Tenant, Name = "Pública", ListType = PriceListType.MARGIN, GeneralPct = 40, RoundingMultiple = 100, IsActive = true, ValidFrom = DateTime.UtcNow.AddDays(-1) };
		var distr = new PriceList { TenantId = Tenant, Name = "Distribuidores", ListType = PriceListType.MARGIN, GeneralPct = 20, RoundingMultiple = 100, IsActive = true, ValidFrom = DateTime.UtcNow.AddDays(-1) };
		var customer = new Customer { TenantId = Tenant, Code = "CLI-001", Name = "FERRETERÍA DEMO" };
		ctx.AddRange(brand, product, pp, publica, distr, customer);
		ctx.Add(new ProductCost { TenantId = Tenant, ProductId = product.Id, ProductPresentationId = pp.Id, StandardCost = 100_000, IsCurrent = true });
		await ctx.SaveChangesAsync();
		return (brand, pp, publica, distr, customer);
	}

	[Fact]
	public async Task ResolveForCustomer_ListaGeneral_CubreTodasLasMarcas() {
		using var ctx = CreateContext();
		var (_, pp, publica, _, customer) = await SeedResolutionAsync(ctx);
		customer.DefaultPriceListId = publica.Id;
		await ctx.SaveChangesAsync();
		var svc = new PriceResolutionService(ctx, new CostResolutionService(ctx));

		var r = await svc.ResolveForCustomerAsync(pp.Id, customer.Id);
		Assert.Equal(166_700m, r.FinalPrice);                     // general Pública 40% sobre venta: 100.000/0,6 → 166.700
		Assert.Equal(publica.Id, r.PriceListId);
	}

	[Fact]
	public async Task ResolveForCustomer_OverrideDeMarca_GanaALaGeneral() {
		using var ctx = CreateContext();
		var (brand, pp, publica, distr, customer) = await SeedResolutionAsync(ctx);
		customer.DefaultPriceListId = publica.Id;
		ctx.Add(new CustomerBrandPriceList { TenantId = Tenant, CustomerId = customer.Id, BrandId = brand.Id, PriceListId = distr.Id });
		await ctx.SaveChangesAsync();
		var svc = new PriceResolutionService(ctx, new CostResolutionService(ctx));

		var r = await svc.ResolveForCustomerAsync(pp.Id, customer.Id);
		Assert.Equal(125_000m, r.FinalPrice);                     // Distribuidores 20% sobre venta pisa la general: 100.000/0,8 = 125.000
		Assert.Equal(distr.Id, r.PriceListId);
	}

	[Fact]
	public async Task ResolveForCustomer_SinGeneralNiOverride_ErrorClaro() {
		using var ctx = CreateContext();
		var (_, pp, _, _, customer) = await SeedResolutionAsync(ctx);
		var svc = new PriceResolutionService(ctx, new CostResolutionService(ctx));

		var ex = await Assert.ThrowsAsync<PriceResolutionException>(() => svc.ResolveForCustomerAsync(pp.Id, customer.Id));
		Assert.Contains("lista general", ex.Message);
	}
}
