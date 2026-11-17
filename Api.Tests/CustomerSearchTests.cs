using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using DevExtreme.AspNet.Data;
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
/// Ventas › Clientes (sep 2026) — customers/dx?search= sin mayúsculas ni tildes
/// ("bogota" encuentra "Bogotá"), desde 2 caracteres y combinado (AND) con los
/// filtros por columna. Mismo enfoque COLLATE que el buscador de productos.
/// </summary>
public class CustomerSearchTests {
	private const string Tenant = "T-CSR";

	private static ApplicationDbContext Ctx() =>
		new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, new FakeTenantService(Tenant));

	private static CustomersAdminController Ctrl(ApplicationDbContext ctx) {
		var c = new CustomersAdminController(ctx, NullLogger<CustomersAdminController>.Instance);
		var id = new ClaimsIdentity(new[] { new Claim("tenant_id", Tenant), new Claim(ClaimTypes.Role, "Admin") }, "Test");
		c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(id) } };
		return c;
	}

	/// <summary>
	/// CLI-000001 Ferretería Peña Demo (Bogotá, localidad Engativá, contacto José Peña);
	/// CLI-000002 PINTURAS DEMO DEL SUR (Medellín, doc 999000002, pinturas@sur.example.com);
	/// CLI-000003 Depósito Central (Bogotá, barrio Chapinero).
	/// </summary>
	private static async Task SeedAsync(ApplicationDbContext ctx) {
		ctx.Customers.AddRange(
			new Customer { TenantId = Tenant, Code = "CLI-000001", Name = "Ferretería Peña Demo", City = "Bogotá", Locality = "Engativá", ContactName = "José Peña", DocumentNumber = "800000001", Email = "compras@ferreteria.example.com" },
			new Customer { TenantId = Tenant, Code = "CLI-000002", Name = "PINTURAS DEMO DEL SUR", City = "Medellín", DocumentNumber = "999000002", ContactName = "Ana", Email = "pinturas@sur.example.com" },
			new Customer { TenantId = Tenant, Code = "CLI-000003", Name = "Depósito Central", City = "Bogotá", Neighborhood = "Chapinero", ContactName = "Luis", DocumentNumber = "700", Email = "" });
		await ctx.SaveChangesAsync();
	}

	private static async Task<List<string>> Codes(ApplicationDbContext ctx, string? search, IList? filter = null) {
		var result = await Ctrl(ctx).Dx(new DataSourceLoadOptionsBase { RequireTotalCount = true, Filter = filter }, null, search);
		var ok = Assert.IsType<OkObjectResult>(result);
		var json = JsonSerializer.SerializeToElement(ok.Value);
		return json.GetProperty("data").EnumerateArray().Select(e => e.GetProperty("code").GetString()!).OrderBy(c => c).ToList();
	}

	[Theory]
	[InlineData("bogota", new[] { "CLI-000001", "CLI-000003" })]   // ciudad, sin tilde
	[InlineData("BOGOTÁ", new[] { "CLI-000001", "CLI-000003" })]   // con tilde y mayúsculas
	[InlineData("ferreteria pena demo", new[] { "CLI-000001" })]       // nombre sin tildes ni eñe
	[InlineData("engativa", new[] { "CLI-000001" })]               // localidad
	[InlineData("chapinero", new[] { "CLI-000003" })]              // barrio
	[InlineData("jose pena", new[] { "CLI-000001" })]              // contacto
	[InlineData("999000", new[] { "CLI-000002" })]                 // documento
	[InlineData("@sur.example.com", new[] { "CLI-000002" })]                // email
	[InlineData("cli-000002", new[] { "CLI-000002" })]             // código
	[InlineData("medellin", new[] { "CLI-000002" })]
	public async Task Busca_sin_tildes_ni_mayusculas(string search, string[] expected) {
		await using var ctx = Ctx();
		await SeedAsync(ctx);
		Assert.Equal(expected, await Codes(ctx, search));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("b")]
	public async Task Vacio_o_menos_de_2_caracteres_devuelve_todo(string? search) {
		await using var ctx = Ctx();
		await SeedAsync(ctx);
		Assert.Equal(3, (await Codes(ctx, search)).Count);
	}

	[Fact]
	public async Task Se_combina_con_filtro_por_columna() {
		await using var ctx = Ctx();
		await SeedAsync(ctx);
		var filter = new List<object> { "code", "=", "CLI-000003" };
		Assert.Equal(new[] { "CLI-000003" }, await Codes(ctx, "bogota", filter));
		Assert.Empty(await Codes(ctx, "medellin", filter));
	}

	[Fact]
	public void SqlServer_compara_con_collation_sin_tildes() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseSqlServer("Data Source=.;Initial Catalog=none;Trusted_Connection=True;TrustServerCertificate=True")
				.Options;
		using var ctx = new ApplicationDbContext(options, new FakeTenantService(Tenant));
		var sql = CustomerSearch.Apply(ctx.Customers, "bogota", ctx).ToQueryString();
		foreach (var col in new[] { "[Code]", "[Name]", "[DocumentNumber]", "[City]", "[Neighborhood]", "[Locality]", "[ContactName]", "[Email]" })
			Assert.Contains(col + " COLLATE Latin1_General_CI_AI", sql);
	}
}
