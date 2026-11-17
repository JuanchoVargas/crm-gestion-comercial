using System;
using System.Linq;
using System.Security.Claims;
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
/// Oct 2026 — códigos cortos de grupo: el servidor asigna "el mayor + 1" pero ya no cuenta los grupos
/// borrados lógicamente (los desactivados sí conservan su código) y, al llegar a 99, usa el menor código
/// libre. Reutilizar el código de un grupo borrado no repite SKUs (el consecutivo PPPP del SKU los
/// distingue). Sin el arreglo, con 99 códigos ocupados —aunque sea por borrados— la creación daba 409.
/// </summary>
public class ProductGroupShortCodeTests {
	private const string Tenant = "T-GRP";

	private static ApplicationDbContext CreateContext() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
			.UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
		return new ApplicationDbContext(options, new FakeTenantService(Tenant));
	}

	private static ProductGroupsController Controller(ApplicationDbContext ctx) {
		var c = new ProductGroupsController(ctx, NullLogger<ProductGroupsController>.Instance);
		var identity = new ClaimsIdentity(new[] { new Claim("tenant_id", Tenant) }, "Test");
		c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
		return c;
	}

	private static void SeedGroup(ApplicationDbContext ctx, int code, bool deleted) {
		ctx.ProductGroups.Add(new ProductGroup {
			TenantId = Tenant, Name = $"GRUPO {code:D2}{(deleted ? " BORRADO" : "")}",
			ShortCode = code.ToString("D2"), IsActive = !deleted, IsDeleted = deleted, CreatedBy = "test",
		});
	}

	private static async Task<string?> CrearYLeerCodigoAsync(ApplicationDbContext ctx, string nombre) {
		var res = await Controller(ctx).Create(new ProductGroupsController.UpsertProductGroupRequest(Name: nombre));
		if (res is ConflictObjectResult) return null;
		Assert.IsType<CreatedAtActionResult>(res);
		return await ctx.ProductGroups.IgnoreQueryFilters().Where(g => g.Name == nombre).Select(g => g.ShortCode).FirstAsync();
	}

	[Fact]
	public async Task LosGruposBorrados_NoCuentanParaElCodigo() {
		await using var ctx = CreateContext();
		for (int i = 1; i <= 5; i++) SeedGroup(ctx, i, deleted: false);   // 01-05 activos
		for (int i = 6; i <= 99; i++) SeedGroup(ctx, i, deleted: true);   // 06-99 borrados
		await ctx.SaveChangesAsync();

		var codigo = await CrearYLeerCodigoAsync(ctx, "GRUPO NUEVO");
		Assert.Equal("06", codigo); // mayor entre los NO borrados (05) + 1; sin el arreglo sería 409
	}

	[Fact]
	public async Task CuandoLlegaAl99_UsaElMenorHueco() {
		await using var ctx = CreateContext();
		for (int i = 1; i <= 99; i++) if (i != 50) SeedGroup(ctx, i, deleted: false); // activos 01-99 menos 50
		await ctx.SaveChangesAsync();

		var codigo = await CrearYLeerCodigoAsync(ctx, "GRUPO HUECO");
		Assert.Equal("50", codigo); // sin el arreglo: mayor (99) + 1 → 409
	}

	[Fact]
	public async Task Con99ActivosSinHueco_Responde409() {
		await using var ctx = CreateContext();
		for (int i = 1; i <= 99; i++) SeedGroup(ctx, i, deleted: false);
		await ctx.SaveChangesAsync();

		var res = await Controller(ctx).Create(new ProductGroupsController.UpsertProductGroupRequest(Name: "GRUPO LLENO"));
		Assert.IsType<ConflictObjectResult>(res);
	}
}
