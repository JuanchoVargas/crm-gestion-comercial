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
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// 2026-09-18 (auditoría H4 / Bloque 6): departamento y ciudad del cliente son FK a clasificadores.
/// La UI manda ids; el import/API vieja manda nombres (se resuelven sin tildes ni mayúsculas);
/// el texto guardado es SIEMPRE el nombre canónico del clasificador (antes se guardaba en
/// MAYÚSCULAS y el DxSelectBox no lo encontraba al reabrir).
/// </summary>
public class CustomerGeoClassifierTests {
	private const string Tenant = "T-GEO";

	private static ApplicationDbContext Ctx() =>
		new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, new FakeTenantService(Tenant));

	private static CustomersAdminController Ctrl(ApplicationDbContext ctx) {
		var c = new CustomersAdminController(ctx, NullLogger<CustomersAdminController>.Instance);
		var id = new ClaimsIdentity(new[] { new Claim("tenant_id", Tenant), new Claim(ClaimTypes.Email, "geo@test.local") }, "Test");
		c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(id) } };
		return c;
	}

	private sealed record Geo(int Cund, int Chia, int Soacha, int Antioquia, int Medellin, PriceList Lista);

	private static async Task<Geo> SeedAsync(ApplicationDbContext ctx) {
		var td = new ClassifierType { Code = "departamento", Name = "Departamento", IsHierarchical = true, CreatedBy = "t" };
		var tc = new ClassifierType { Code = "ciudad", Name = "Ciudad", IsHierarchical = true, CreatedBy = "t" };
		ctx.AddRange(td, tc); await ctx.SaveChangesAsync();
		var cund = new Classifier { TypeId = td.Id, Name = "Cundinamarca", Code = "CO-CUN", CreatedBy = "t" };
		var ant = new Classifier { TypeId = td.Id, Name = "Antioquia", Code = "CO-ANT", CreatedBy = "t" };
		ctx.AddRange(cund, ant); await ctx.SaveChangesAsync();
		var chia = new Classifier { TypeId = tc.Id, Name = "Chía", ParentId = cund.Id, CreatedBy = "t" };
		var soacha = new Classifier { TypeId = tc.Id, Name = "Soacha", ParentId = cund.Id, CreatedBy = "t" };
		var med = new Classifier { TypeId = tc.Id, Name = "Medellín", ParentId = ant.Id, CreatedBy = "t" };
		ctx.AddRange(chia, soacha, med);
		var lista = new PriceList { TenantId = Tenant, Name = "General", ListType = PriceListType.MARGIN, GeneralPct = 30, RoundingMultiple = 100, IsActive = true, ValidFrom = DateTime.UtcNow.AddDays(-1) };
		ctx.Add(lista);
		await ctx.SaveChangesAsync();
		return new Geo(cund.Id, chia.Id, soacha.Id, ant.Id, med.Id, lista);
	}

	private static CustomersAdminController.UpsertCustomerRequest Req(Guid lista, string? dept = null, string? city = null, int? deptId = null, int? cityId = null, string name = "CLIENTE GEO") =>
		new(null, name, "NIT", "900", dept, city, null, null, null, null, null, Locality: "SUBA", DefaultPriceListId: lista, DepartmentId: deptId, CityId: cityId);

	private static string Err(IActionResult r) =>
		JsonSerializer.SerializeToElement(Assert.IsType<BadRequestObjectResult>(r).Value).GetProperty("error").GetString()!;

	[Fact]
	public async Task PorId_GuardaFK_YNombreCanonico_YGetByIdDevuelveLosIds() {
		using var ctx = Ctx(); var g = await SeedAsync(ctx); var ctrl = Ctrl(ctx);
		var res = await ctrl.Create(Req(g.Lista.Id, deptId: g.Cund, cityId: g.Chia));
		Assert.IsType<CreatedAtActionResult>(res);
		var c = await ctx.Customers.SingleAsync();
		Assert.Equal(g.Cund, c.DepartmentClassifierId); Assert.Equal(g.Chia, c.CityClassifierId);
		Assert.Equal("Cundinamarca", c.Department); Assert.Equal("Chía", c.City); // ya no MAYÚSCULAS

		var get = JsonSerializer.SerializeToElement(Assert.IsType<OkObjectResult>(await ctrl.GetById(c.Id)).Value);
		Assert.Equal(g.Cund, get.GetProperty("departmentId").GetInt32());
		Assert.Equal(g.Chia, get.GetProperty("cityId").GetInt32());
	}

	[Fact]
	public async Task PorNombre_SinTildesNiMayusculas_Resuelve_YDerivaDepartamentoDeLaCiudad() {
		using var ctx = Ctx(); var g = await SeedAsync(ctx); var ctrl = Ctrl(ctx);
		// Import/API vieja: 'CUNDINAMARCA' + 'CHIA' (como quedaron en prod)
		Assert.IsType<CreatedAtActionResult>(await ctrl.Create(Req(g.Lista.Id, dept: "CUNDINAMARCA", city: " chia ")));
		var c = await ctx.Customers.SingleAsync();
		Assert.Equal(g.Chia, c.CityClassifierId); Assert.Equal("Chía", c.City); Assert.Equal("Cundinamarca", c.Department);

		// Solo ciudad: el departamento sale del padre
		Assert.IsType<CreatedAtActionResult>(await ctrl.Create(Req(g.Lista.Id, city: "MEDELLIN", name: "OTRO")));
		var m = await ctx.Customers.SingleAsync(x => x.Name == "OTRO");
		Assert.Equal(g.Antioquia, m.DepartmentClassifierId); Assert.Equal("Antioquia", m.Department); Assert.Equal("Medellín", m.City);
	}

	[Fact]
	public async Task Rechaza_CiudadDeOtroDepartamento_YNombresInexistentes() {
		using var ctx = Ctx(); var g = await SeedAsync(ctx); var ctrl = Ctrl(ctx);
		Assert.Contains("no pertenece al departamento Cundinamarca", Err(await ctrl.Create(Req(g.Lista.Id, deptId: g.Cund, cityId: g.Medellin))));
		Assert.Contains("no existe en la lista de departamentos", Err(await ctrl.Create(Req(g.Lista.Id, dept: "NARNIA"))));
		Assert.Contains("no existe en el departamento Antioquia", Err(await ctrl.Create(Req(g.Lista.Id, dept: "Antioquia", city: "Chía"))));
		Assert.Equal(0, await ctx.Customers.CountAsync());
	}

	[Fact]
	public async Task Update_LimpiaDepartamentoYCiudad_CuandoLaUIMandaNulos() {
		using var ctx = Ctx(); var g = await SeedAsync(ctx); var ctrl = Ctrl(ctx);
		Assert.IsType<CreatedAtActionResult>(await ctrl.Create(Req(g.Lista.Id, deptId: g.Cund, cityId: g.Soacha)));
		var c = await ctx.Customers.SingleAsync();
		// La UI manda department/city = null y sin ids: queda vacío (no revive el texto viejo)
		Assert.IsType<OkObjectResult>(await ctrl.Update(c.Id, Req(g.Lista.Id) with { Code = c.Code }));
		var again = await ctx.Customers.AsNoTracking().SingleAsync();
		Assert.Null(again.DepartmentClassifierId); Assert.Null(again.CityClassifierId);
		Assert.Equal(string.Empty, again.Department); Assert.Equal(string.Empty, again.City);
	}
}
