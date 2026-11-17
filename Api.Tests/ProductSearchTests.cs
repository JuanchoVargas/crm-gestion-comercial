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
using Nemedi.CRM.Api.Controllers;
using Nemedi.CRM.Api.Infrastructure;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Catálogo › Productos (sep 2026) — buscador general de la grid: producto/dx?search=
/// busca en código, nombre, descripción, ref. fabricante, marca, grupo, subgrupo y
/// presentaciones (nombre, SKU, código proveedor); sin mayúsculas ni tildes; desde
/// 2 caracteres; combinado (AND) con los filtros por columna.
/// </summary>
public class ProductSearchTests {
	private const string Tenant = "T-PSR";

	private static ApplicationDbContext CreateContext() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseInMemoryDatabase(Guid.NewGuid().ToString())
				.Options;
		return new ApplicationDbContext(options, new FakeTenantService(Tenant));
	}

	private static LegacyProductsController Controller(ApplicationDbContext ctx) {
		var c = new LegacyProductsController(ctx);
		var identity = new ClaimsIdentity(new[] { new Claim("tenant_id", Tenant), new Claim(ClaimTypes.Role, "Admin") }, "Test");
		c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
		return c;
	}

	/// <summary>
	/// PHILAAC-0001 IMPRIMANTE VINILO (PHILAAC, ACRÍLICOS › SELLADORES) con presentación "GALÓN 3,785 lt",
	/// ref. fabricante 0250-5 y código proveedor 02-50;
	/// PINTUCO-0003 MASILLA POLIESTER (PINTUCO, AUTOMOTRIZ › MASILLAS) con "CUARTO 1,1 kg"
	/// y una presentación BORRADA "GALÓN 3,5 kg" (no debe hacer match);
	/// WEG-0001 BARNIZ HT (WEG, sin grupo) con "CUARTO 0,9 lt" y descripción "uso náutico".
	/// </summary>
	private static async Task SeedAsync(ApplicationDbContext ctx) {
		var phil = new Brand { TenantId = Tenant, Code = "PHI", Name = "PHILAAC", IsActive = true };
		var pin = new Brand { TenantId = Tenant, Code = "PIN", Name = "PINTUCO", IsActive = true };
		var weg = new Brand { TenantId = Tenant, Code = "WEG", Name = "WEG", IsActive = true };
		var gAcr = new ProductGroup { TenantId = Tenant, Name = "ACRÍLICOS" };
		var gAuto = new ProductGroup { TenantId = Tenant, Name = "AUTOMOTRIZ" };
		var sSel = new ProductSubgroup { TenantId = Tenant, ProductGroupId = gAcr.Id, Name = "SELLADORES" };
		var sMas = new ProductSubgroup { TenantId = Tenant, ProductGroupId = gAuto.Id, Name = "MASILLAS" };
		var p1 = new Product { TenantId = Tenant, Code = "PHILAAC-0001", Name = "IMPRIMANTE VINILO", BrandId = phil.Id, ProductGroupId = gAcr.Id, ProductSubgroupId = sSel.Id, ManufacturerRef = "0250-5", IsActive = true };
		var p2 = new Product { TenantId = Tenant, Code = "PINTUCO-0003", Name = "MASILLA POLIESTER", BrandId = pin.Id, ProductGroupId = gAuto.Id, ProductSubgroupId = sMas.Id, IsActive = true };
		var p3 = new Product { TenantId = Tenant, Code = "WEG-0001", Name = "BARNIZ HT", Description = "uso náutico", BrandId = weg.Id, IsActive = true };
		var bpGal = new BrandPresentation { TenantId = Tenant, BrandId = phil.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 3.785m, DisplayName = "GALÓN 3,785 lt" };
		var bpCua = new BrandPresentation { TenantId = Tenant, BrandId = pin.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 1.1m, DisplayName = "CUARTO 1,1 kg" };
		var bpGalPin = new BrandPresentation { TenantId = Tenant, BrandId = pin.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 3.5m, DisplayName = "GALÓN 3,5 kg" };
		var bpW = new BrandPresentation { TenantId = Tenant, BrandId = weg.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 0.9m, DisplayName = "CUARTO 0,9 lt" };
		ctx.AddRange(phil, pin, weg, gAcr, gAuto, sSel, sMas, p1, p2, p3, bpGal, bpCua, bpGalPin, bpW);
		ctx.AddRange(
			new ProductPresentation { TenantId = Tenant, ProductId = p1.Id, BrandPresentationId = bpGal.Id, Sku = "0201006-0001-02", SupplierCode = "02-50", IsActive = true },
			new ProductPresentation { TenantId = Tenant, ProductId = p2.Id, BrandPresentationId = bpCua.Id, Sku = "0301001-0003-01", IsActive = true },
			new ProductPresentation { TenantId = Tenant, ProductId = p2.Id, BrandPresentationId = bpGalPin.Id, Sku = "0301001-0003-02", IsActive = false, IsDeleted = true },
			new ProductPresentation { TenantId = Tenant, ProductId = p3.Id, BrandPresentationId = bpW.Id, Sku = "0400000-0001-01", IsActive = true });
		await ctx.SaveChangesAsync();
	}

	private static async Task<List<string>> Codes(ApplicationDbContext ctx, string? search, IList? filter = null) {
		var result = await Controller(ctx).Dx(new DataSourceLoadOptionsBase { RequireTotalCount = true, Filter = filter }, search);
		var ok = Assert.IsType<OkObjectResult>(result);
		var json = JsonSerializer.SerializeToElement(ok.Value);
		return json.GetProperty("data").EnumerateArray().Select(e => e.GetProperty("codigo").GetString()!).OrderBy(c => c).ToList();
	}

	[Theory]
	[InlineData("philaac-0001", "PHILAAC-0001")]   // código, sin mayúsculas
	[InlineData("masilla", "PINTUCO-0003")]       // nombre
	[InlineData("weg", "WEG-0001")]               // marca (y código)
	[InlineData("0250-5", "PHILAAC-0001")]        // referencia del fabricante
	[InlineData("02-50", "PHILAAC-0001")]         // código de proveedor de la presentación
	[InlineData("0301001", "PINTUCO-0003")]       // SKU de la presentación
	[InlineData("selladores", "PHILAAC-0001")]    // subgrupo
	[InlineData("automotriz", "PINTUCO-0003")]    // grupo
	[InlineData("nautico", "WEG-0001")]           // descripción, sin tilde
	public async Task Busca_en_cada_campo(string search, string expected) {
		await using var ctx = CreateContext();
		await SeedAsync(ctx);
		Assert.Equal(new[] { expected }, await Codes(ctx, search));
	}

	[Fact]
	public async Task Por_presentacion_ignora_tildes_y_presentaciones_borradas() {
		await using var ctx = CreateContext();
		await SeedAsync(ctx);
		// "galon" encuentra "GALÓN"; PINTUCO-0003 solo tiene galón BORRADO → no aparece.
		Assert.Equal(new[] { "PHILAAC-0001" }, await Codes(ctx, "galon"));
		Assert.Equal(new[] { "PHILAAC-0001" }, await Codes(ctx, "GALÓN"));
		Assert.Equal(new[] { "PINTUCO-0003", "WEG-0001" }, await Codes(ctx, "cuarto"));
		// Grupo con tilde, buscado sin tilde
		Assert.Equal(new[] { "PHILAAC-0001" }, await Codes(ctx, "acrilicos"));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("   ")]
	[InlineData("w")]   // 1 carácter: aún no filtra
	public async Task Vacio_o_menos_de_2_caracteres_devuelve_todo(string? search) {
		await using var ctx = CreateContext();
		await SeedAsync(ctx);
		Assert.Equal(3, (await Codes(ctx, search)).Count);
	}

	[Fact]
	public async Task Se_combina_con_filtro_por_columna() {
		await using var ctx = CreateContext();
		await SeedAsync(ctx);
		// "cuarto" trae PINTUCO-0003 y WEG-0001; el filtro de columna por grupo deja solo el primero.
		var filter = new List<object> { "groupName", "=", "AUTOMOTRIZ" };
		Assert.Equal(new[] { "PINTUCO-0003" }, await Codes(ctx, "cuarto", filter));
		// Sin coincidencia en ambos → vacío (AND, no OR)
		Assert.Empty(await Codes(ctx, "philaac", filter));
	}

	/// <summary>
	/// En SQL Server la base es CI_AS (sensible a tildes): cada comparación debe ir con
	/// COLLATE Latin1_General_CI_AI. Solo genera el SQL, no necesita conexión.
	/// </summary>
	[Fact]
	public void SqlServer_compara_con_collation_sin_tildes() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseSqlServer("Data Source=.;Initial Catalog=none;Trusted_Connection=True;TrustServerCertificate=True")
				.Options;
		using var ctx = new ApplicationDbContext(options, new FakeTenantService(Tenant));
		var sql = ProductSearch.Apply(ctx.Products, "galon", ctx).ToQueryString();
		Assert.Contains("COLLATE Latin1_General_CI_AI", sql);
		foreach (var col in new[] { "[Code]", "[Name]", "[Description]", "[ManufacturerRef]", "[DisplayName]", "[Sku]", "[SupplierCode]" })
			Assert.Contains(col + " COLLATE Latin1_General_CI_AI", sql);
	}

	/// <summary>
	/// Comprueba en el motor real (SQL Server local) que Latin1_General_CI_AI iguala
	/// "galon" con "GALÓN". Se omite en silencio si no hay SQL Server local.
	/// </summary>
	[Fact]
	public async Task SqlServer_collation_CI_AI_iguala_tildes() {
		const string master = "Data Source=localhost\\SQL2022; Initial Catalog=master; Trusted_Connection=True; TrustServerCertificate=True; Connect Timeout=4";
		try {
			await using var cn = new Microsoft.Data.SqlClient.SqlConnection(master);
			await cn.OpenAsync();
			await using var cmd = cn.CreateCommand();
			cmd.CommandText = "SELECT CASE WHEN N'GALÓN 3,785 lt' COLLATE Latin1_General_CI_AI LIKE N'%galon%' THEN 1 ELSE 0 END";
			Assert.Equal(1, (int)(await cmd.ExecuteScalarAsync())!);
		} catch (Microsoft.Data.SqlClient.SqlException) {
			// SQL Server local no disponible
		}
	}

	[Theory]
	[InlineData("GALÓN", "galon")]
	[InlineData("Acrílicos Ñandú", "acrilicos nandu")]
	[InlineData(null, "")]
	public void Fold_quita_tildes_y_mayusculas(string? input, string expected) =>
		Assert.Equal(expected, TextSearch.Fold(input));

	// ── Exportación del catálogo (oct 2026): la grid trae el nombre de la marca y las
	// presentaciones vigentes como texto, para que salgan en el Excel. ──

	private static async Task<Dictionary<string, JsonElement>> Rows(ApplicationDbContext ctx, IList? filter = null) {
		var result = await Controller(ctx).Dx(new DataSourceLoadOptionsBase { RequireTotalCount = true, Filter = filter }, null);
		var ok = Assert.IsType<OkObjectResult>(result);
		return JsonSerializer.SerializeToElement(ok.Value).GetProperty("data").EnumerateArray()
			.ToDictionary(e => e.GetProperty("codigo").GetString()!, e => e);
	}

	[Fact]
	public async Task Dx_devuelve_marca_y_presentaciones_vigentes() {
		await using var ctx = CreateContext();
		await SeedAsync(ctx);
		var rows = await Rows(ctx);
		Assert.Equal("PHILAAC", rows["PHILAAC-0001"].GetProperty("marca").GetString());
		Assert.Equal("GALÓN 3,785 lt", rows["PHILAAC-0001"].GetProperty("presentaciones").GetString());
		// La presentación borrada "GALÓN 3,5 kg" no sale
		Assert.Equal("CUARTO 1,1 kg", rows["PINTUCO-0003"].GetProperty("presentaciones").GetString());
		Assert.Equal("WEG", rows["WEG-0001"].GetProperty("marca").GetString());
	}

	[Fact]
	public async Task Dx_presentaciones_en_orden_alfabetico_y_separadas_por_punto_y_coma() {
		await using var ctx = CreateContext();
		var brand = new Brand { TenantId = Tenant, Code = "TON", Name = "TONNER", IsActive = true };
		BrandPresentation Bp(string name) => new() { TenantId = Tenant, BrandId = brand.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 1m, DisplayName = name };
		var bpGal = Bp("GALÓN 3,785 lt");
		var bpCua = Bp("CUARTO 0,946 lt");
		var bpBol = Bp("BOLSA 1 kg");
		var bpCun = Bp("CUÑETE 18,925 lt");
		var prod = new Product { TenantId = Tenant, Code = "TONNER-0001", Name = "VINILO TIPO 1", BrandId = brand.Id, IsActive = true };
		ctx.AddRange(brand, bpGal, bpCua, bpBol, bpCun, prod);
		ctx.AddRange(
			new ProductPresentation { TenantId = Tenant, ProductId = prod.Id, BrandPresentationId = bpGal.Id, IsActive = true },
			new ProductPresentation { TenantId = Tenant, ProductId = prod.Id, BrandPresentationId = bpBol.Id, IsActive = true },
			new ProductPresentation { TenantId = Tenant, ProductId = prod.Id, BrandPresentationId = bpCua.Id, IsActive = true },
			// Inactiva: no sale aunque no esté borrada
			new ProductPresentation { TenantId = Tenant, ProductId = prod.Id, BrandPresentationId = bpCun.Id, IsActive = false });
		await ctx.SaveChangesAsync();

		var rows = await Rows(ctx);
		// Alfabético, separadas por "; " (los nombres llevan coma decimal); la inactiva (CUÑETE) no sale
		Assert.Equal("BOLSA 1 kg; CUARTO 0,946 lt; GALÓN 3,785 lt", rows["TONNER-0001"].GetProperty("presentaciones").GetString());
		Assert.Equal(3, rows["TONNER-0001"].GetProperty("presentationCount").GetInt32());
	}

	/// <summary>
	/// Oct 2026: el 500 de producto/dx devolvía ex.Message y la traza (stackTrace) en el cuerpo.
	/// Ahora: mensaje genérico + código de seguimiento; la excepción va solo al log.
	/// </summary>
	[Fact]
	public async Task Dx_con_error_responde_500_generico_sin_detalles_de_la_excepcion() {
		await using var ctx = CreateContext();
		await SeedAsync(ctx);
		var c = Controller(ctx);
		c.HttpContext.Request.Headers["x-correlation-id"] = "cod-prueba-123";

		var result = await c.Dx(new DataSourceLoadOptionsBase { Filter = new List<object> { "campoQueNoExiste", "=", "x" } }, null);

		var obj = Assert.IsType<ObjectResult>(result);
		Assert.Equal(500, obj.StatusCode);
		var json = JsonSerializer.SerializeToElement(obj.Value);
		Assert.Equal("No se pudo cargar la lista de productos. Ocurrió un error en el servidor. Si continúa, avise a soporte con este código: cod-prueba-123",
			json.GetProperty("error").GetString());
		Assert.Equal("cod-prueba-123", json.GetProperty("correlationId").GetString());
		Assert.False(json.TryGetProperty("stackTrace", out _));
		Assert.DoesNotContain("campoQueNoExiste", json.GetRawText());
		Assert.DoesNotContain(" at ", json.GetRawText());
	}

	[Fact]
	public async Task Filtro_por_columna_marca_usa_el_nombre() {
		await using var ctx = CreateContext();
		await SeedAsync(ctx);
		var rows = await Rows(ctx, new List<object> { "marca", "=", "PINTUCO" });
		Assert.Equal(new[] { "PINTUCO-0003" }, rows.Keys.ToArray());
	}
}
