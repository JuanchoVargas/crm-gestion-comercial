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
using Nemedi.CRM.Infrastructure.Data;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// 2026-09-18 (Bloque 9): Proveedores usa EXACTAMENTE el mismo resolvedor de departamento/ciudad
/// que Clientes (GeoClassifierResolver) — FK a clasificadores + nombre canónico, ids o nombres.
/// </summary>
public class SupplierGeoClassifierTests {
	private const string Tenant = "T-GEO-PRV";

	private static ApplicationDbContext Ctx() {
		var ctx = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, new FakeTenantService(Tenant));
		GeoSeed.Seed(ctx);
		return ctx;
	}

	private static SuppliersAdminController Ctrl(ApplicationDbContext ctx) {
		var c = new SuppliersAdminController(ctx, NullLogger<SuppliersAdminController>.Instance);
		var id = new ClaimsIdentity(new[] { new Claim("tenant_id", Tenant), new Claim(ClaimTypes.Email, "geo@test.local") }, "Test");
		c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(id) } };
		return c;
	}

	private static async Task<(int Cund, int Soacha, int DC, int BogotaCity)> IdsAsync(ApplicationDbContext ctx) {
		var cund = await ctx.Classifiers.SingleAsync(c => c.Name == "Cundinamarca");
		var dc = await ctx.Classifiers.SingleAsync(c => c.Name == "Bogotá D.C." && c.ParentId == null);
		var soacha = await ctx.Classifiers.SingleAsync(c => c.Name == "Soacha");
		var bog = await ctx.Classifiers.SingleAsync(c => c.Name == "Bogotá D.C." && c.ParentId != null);
		return (cund.Id, soacha.Id, dc.Id, bog.Id);
	}

	private static SuppliersAdminController.UpsertSupplierRequest Req(string? dept = null, string? city = null, int? deptId = null, int? cityId = null, string name = "PROVEEDOR GEO") =>
		new(null, name, "NIT", "900", dept, city, null, null, null, null, null, DepartmentId: deptId, CityId: cityId);

	private static string Err(IActionResult r) =>
		JsonSerializer.SerializeToElement(Assert.IsType<BadRequestObjectResult>(r).Value).GetProperty("error").GetString()!;

	[Fact]
	public async Task PorId_GuardaFK_YNombreCanonico_YGetByIdDevuelveLosIds() {
		using var ctx = Ctx(); var ids = await IdsAsync(ctx); var ctrl = Ctrl(ctx);
		Assert.IsType<CreatedAtActionResult>(await ctrl.Create(Req(deptId: ids.Cund, cityId: ids.Soacha)));
		var s = await ctx.Suppliers.SingleAsync();
		Assert.Equal(ids.Cund, s.DepartmentClassifierId); Assert.Equal(ids.Soacha, s.CityClassifierId);
		Assert.Equal("Cundinamarca", s.Department); Assert.Equal("Soacha", s.City);
		var get = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await ctrl.GetById(s.Id)).Value);
		Assert.Equal(ids.Cund, get.GetProperty("departmentId").GetInt32());
		Assert.Equal(ids.Soacha, get.GetProperty("cityId").GetInt32());
	}

	[Fact]
	public async Task PorNombre_ComoElSeedViejo_Resuelve_YRechazaCiudadDeOtroDepartamento() {
		using var ctx = Ctx(); var ids = await IdsAsync(ctx); var ctrl = Ctrl(ctx);
		// API vieja: 'CUNDINAMARCA' + 'SOACHA' (MAYÚSCULAS, como el seed 202607101000)
		Assert.IsType<CreatedAtActionResult>(await ctrl.Create(Req(dept: "CUNDINAMARCA", city: "SOACHA")));
		var s = await ctx.Suppliers.SingleAsync();
		Assert.Equal(ids.Soacha, s.CityClassifierId); Assert.Equal("Soacha", s.City); Assert.Equal("Cundinamarca", s.Department);
		// Ciudad que no cuelga del departamento → 400 (mismo mensaje que Clientes)
		Assert.Contains("no pertenece al departamento Cundinamarca", Err(await ctrl.Create(Req(deptId: ids.Cund, cityId: ids.BogotaCity, name: "OTRO"))));
		Assert.Contains("no existe en el departamento Cundinamarca", Err(await ctrl.Create(Req(dept: "Cundinamarca", city: "Bogotá", name: "OTRO2"))));
		Assert.Equal(1, await ctx.Suppliers.CountAsync());
	}

	[Fact]
	public async Task Update_ConIds_CambiaFKYTexto_YConNulosLimpia() {
		using var ctx = Ctx(); var ids = await IdsAsync(ctx); var ctrl = Ctrl(ctx);
		Assert.IsType<CreatedAtActionResult>(await ctrl.Create(Req(deptId: ids.Cund, cityId: ids.Soacha)));
		var s = await ctx.Suppliers.SingleAsync();
		Assert.IsType<OkObjectResult>(await ctrl.Update(s.Id, Req(deptId: ids.DC, cityId: ids.BogotaCity)));
		Assert.Equal("Bogotá D.C.", s.Department); Assert.Equal(ids.BogotaCity, s.CityClassifierId);
		Assert.IsType<OkObjectResult>(await ctrl.Update(s.Id, Req()));
		Assert.Null(s.DepartmentClassifierId); Assert.Null(s.CityClassifierId); Assert.Equal(string.Empty, s.City);
	}

	[Fact]
	public void ResolvedorCompartido_NormalizaTildesMayusculasYEspacios() {
		Assert.Equal("CHIA", GeoClassifierResolver.Normalize(" Chía "));
		Assert.Equal("BOGOTA D.C.", GeoClassifierResolver.Normalize("bogotá   d.c."));
		Assert.Equal("ITAGUI", GeoClassifierResolver.Normalize("Itagüí"));
	}
}
