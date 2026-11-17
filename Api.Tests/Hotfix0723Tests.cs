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
using Nemedi.CRM.Api.Infrastructure;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// HOTFIX post-reunión 21/07 (implementado 2026-07-23):
///  - códigos consecutivos de maestros asignados por el SERVIDOR (EntityCodes),
///  - ShortCode de presentación automático,
///  - plazos de crédito como set fijo (0, 8, 10, 15, 30).
/// </summary>
public class Hotfix0723Tests {
	private const string Tenant = "T-HF23";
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

	private static JsonElement Body(IActionResult result) {
		var obj = Assert.IsAssignableFrom<ObjectResult>(result);
		return JsonSerializer.SerializeToElement(obj.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
	}

	private static async Task<PriceList> SeedListAsync(ApplicationDbContext ctx) {
		var list = new PriceList {
			TenantId = Tenant, Name = "Pública", ListType = PriceListType.MARGIN,
			GeneralPct = 40, RoundingMultiple = 100, IsActive = true, ValidFrom = DateTime.UtcNow.AddDays(-1)
		};
		ctx.Add(list);
		await ctx.SaveChangesAsync();
		return list;
	}

	private static CustomersAdminController.UpsertCustomerRequest CustomerRequest(
			string? code, Guid defaultList, int creditDays = 0, string name = "FERRETERÍA DEMO") =>
		new(Code: code, Name: name, DocumentType: "NIT", DocumentNumber: "999000003-7",
			Department: "BOGOTÁ D.C.", City: "BOGOTÁ D.C.", ContactName: null, Address: null,
			Phone: null, Phone2: null, Email: null, Locality: "KENNEDY",
			CreditDays: creditDays, DefaultPriceListId: defaultList);

	// ─────────────────────────────────────────────
	// EntityCodes: el consecutivo lo asigna el servidor
	// ─────────────────────────────────────────────

	[Fact]
	public void MaxExistingConsecutive_IgnoraCodigosLibres_YParseaLosDelServidor() {
		// "1" (manual) y "CLI-000007" cuentan; el NIT no.
		Assert.Equal(7, EntityCodes.MaxExistingConsecutive(new[] { "1", "CLI-000007", "999000004-1" }, "CLI"));
		Assert.Equal(1, EntityCodes.MaxExistingConsecutive(new[] { "1", "999000004-1" }, "CLI"));
		Assert.Equal(0, EntityCodes.MaxExistingConsecutive(new[] { "999000004-1", "ABC" }, "PRV"));
	}

	[Fact]
	public async Task Customer_SinCodigo_ElServidorAsignaConsecutivo() {
		using var ctx = CreateContext();
		var list = await SeedListAsync(ctx);
		var controller = WithUser(new CustomersAdminController(ctx, NullLogger<CustomersAdminController>.Instance));

		// Cliente existente con código manual "1" (caso real de producción):
		// el contador arranca DESPUÉS del mayor consecutivo existente.
		ctx.Add(new Customer { TenantId = Tenant, Code = "1", Name = "EXISTENTE", Locality = "SUBA", DefaultPriceListId = list.Id });
		await ctx.SaveChangesAsync();

		var res = await controller.Create(CustomerRequest(code: null, defaultList: list.Id));
		Assert.IsType<CreatedAtActionResult>(res);
		Assert.Equal("CLI-000002", Body(res).GetProperty("code").GetString());

		// El siguiente sigue la secuencia
		var res2 = await controller.Create(CustomerRequest(code: null, defaultList: list.Id, name: "OTRO CLIENTE"));
		Assert.Equal("CLI-000003", Body(res2).GetProperty("code").GetString());
	}

	[Fact]
	public async Task Customer_ConCodigoExplicito_SeRespeta() {
		using var ctx = CreateContext();
		var list = await SeedListAsync(ctx);
		var controller = WithUser(new CustomersAdminController(ctx, NullLogger<CustomersAdminController>.Instance));

		var res = await controller.Create(CustomerRequest(code: "MI-CODIGO", defaultList: list.Id));
		Assert.IsType<CreatedAtActionResult>(res);
		Assert.Equal("MI-CODIGO", (await ctx.Customers.SingleAsync()).Code);
	}

	[Fact]
	public async Task Supplier_SinCodigo_IgnoraNits_YAsignaConsecutivo() {
		using var ctx = CreateContext();
		var controller = WithUser(new SuppliersAdminController(ctx, NullLogger<SuppliersAdminController>.Instance));

		// Proveedores seedados con NIT como código (caso real): NO cuentan como consecutivo
		ctx.Add(new Supplier { TenantId = Tenant, Code = "999000004-1", Name = "PROVEEDOR DEMO" });
		await ctx.SaveChangesAsync();

		var res = await controller.Create(new SuppliersAdminController.UpsertSupplierRequest(
			Code: null, Name: "NUEVO PROVEEDOR", DocumentType: null, DocumentNumber: null,
			Department: null, City: null, ContactName: null, Address: null,
			Phone: null, Phone2: null, Email: null));
		Assert.IsType<CreatedAtActionResult>(res);
		Assert.Equal("PRV-000001", Body(res).GetProperty("code").GetString());
	}

	// ─────────────────────────────────────────────
	// Maestros: ShortCode automático del servidor (23/07 — los 4 maestros;
	// ningún maestro puede quedar con código NULL al crear)
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Presentation_SinShortCode_ElServidorAsignaElSiguiente() {
		using var ctx = CreateContext();
		var uom = new UnitOfMeasure { TenantId = Tenant, Name = "LITROS", Abbreviation = "lt" };
		ctx.Add(uom);
		ctx.Add(new Presentation { TenantId = Tenant, Name = "GALON", ShortCode = "37", DefaultUnitOfMeasureId = uom.Id });
		await ctx.SaveChangesAsync();
		var controller = WithUser(new PresentationsAdminController(ctx, NullLogger<PresentationsAdminController>.Instance));

		var res = await controller.Create(new PresentationsAdminController.UpsertPresentationRequest(
			Name: "CUARTO 1,1 Kg", ShortCode: null, DefaultUnitOfMeasureId: uom.Id));
		Assert.IsType<CreatedAtActionResult>(res);
		Assert.Equal("38", Body(res).GetProperty("shortCode").GetString());  // 37 existente → siguiente 38
	}

	[Fact]
	public async Task UnitOfMeasure_SinShortCode_ElServidorAsignaElSiguiente() {
		using var ctx = CreateContext();
		ctx.Add(new UnitOfMeasure { TenantId = Tenant, Name = "METRO", Abbreviation = "mt", ShortCode = "05" });
		await ctx.SaveChangesAsync();
		var controller = WithUser(new UnitsOfMeasureController(ctx, NullLogger<UnitsOfMeasureController>.Instance));

		var res = await controller.Create(new UnitsOfMeasureController.UpsertUnitOfMeasureRequest(
			Name: "Mililitro", Abbreviation: "ml", ShortCode: null));
		Assert.IsType<CreatedAtActionResult>(res);
		Assert.Equal("06", Body(res).GetProperty("shortCode").GetString());
		Assert.NotNull((await ctx.UnitOfMeasures.SingleAsync(u => u.Name == "Mililitro")).ShortCode);
	}

	[Fact]
	public async Task ProductGroup_SinShortCode_ElServidorAsignaElSiguiente() {
		using var ctx = CreateContext();
		ctx.Add(new ProductGroup { TenantId = Tenant, Name = "VINILOS", ShortCode = "16" });
		await ctx.SaveChangesAsync();
		var controller = WithUser(new ProductGroupsController(ctx, NullLogger<ProductGroupsController>.Instance));

		var res = await controller.Create(new ProductGroupsController.UpsertProductGroupRequest(
			Name: "SELLANTES", ShortCode: null));
		Assert.IsType<CreatedAtActionResult>(res);
		Assert.Equal("17", Body(res).GetProperty("shortCode").GetString());
	}

	[Fact]
	public async Task ProductSubgroup_SinShortCode_ElServidorAsignaElSiguiente_Ancho3() {
		using var ctx = CreateContext();
		var group = new ProductGroup { TenantId = Tenant, Name = "VINILOS", ShortCode = "01" };
		ctx.Add(group);
		ctx.Add(new ProductSubgroup { TenantId = Tenant, ProductGroupId = group.Id, Name = "EXTERIOR", ShortCode = "105" });
		await ctx.SaveChangesAsync();
		var controller = WithUser(new ProductSubgroupsController(ctx, NullLogger<ProductSubgroupsController>.Instance));

		var res = await controller.Create(new ProductSubgroupsController.UpsertProductSubgroupRequest(
			ProductGroupId: group.Id, Name: "INTERIOR", ShortCode: null));
		Assert.IsType<CreatedAtActionResult>(res);
		Assert.Equal("106", Body(res).GetProperty("shortCode").GetString());
	}

	// ─────────────────────────────────────────────
	// Plazos de crédito fijos: 0, 8, 10, 15, 30
	// ─────────────────────────────────────────────

	[Theory]
	[InlineData(0)]
	[InlineData(8)]
	[InlineData(10)]
	[InlineData(15)]
	[InlineData(30)]
	public async Task CreditDays_ValoresPermitidos_Pasan(int dias) {
		using var ctx = CreateContext();
		var list = await SeedListAsync(ctx);
		var controller = WithUser(new CustomersAdminController(ctx, NullLogger<CustomersAdminController>.Instance));

		var res = await controller.Create(CustomerRequest(code: null, defaultList: list.Id, creditDays: dias));
		Assert.IsType<CreatedAtActionResult>(res);
	}

	[Theory]
	[InlineData(5)]
	[InlineData(45)]
	[InlineData(-1)]
	public async Task CreditDays_ValoresNoEstandar_Rechazados(int dias) {
		using var ctx = CreateContext();
		var list = await SeedListAsync(ctx);
		var controller = WithUser(new CustomersAdminController(ctx, NullLogger<CustomersAdminController>.Instance));

		var res = await controller.Create(CustomerRequest(code: null, defaultList: list.Id, creditDays: dias));
		Assert.IsType<BadRequestObjectResult>(res);
	}
}
