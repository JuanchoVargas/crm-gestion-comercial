using System;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Controllers.Admin;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Infrastructure.Data.Services;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// 2026-07-28 — el Código corto de la lista de precios lo asigna el SERVIDOR
/// (mayor del tenant + 1, ancho fijo 2), igual que el resto de maestros
/// (EntityCodes): el cliente ya NO lo digita y req.ShortCode se ignora, así la
/// colisión es imposible por diseño. Al agotarse (99) responde 409 con mensaje claro.
/// </summary>
public class PriceListShortCodeTests {
	private const string Tenant = "T-PL";

	private static ApplicationDbContext CreateContext() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
			.UseInMemoryDatabase(Guid.NewGuid().ToString())
			.Options;
		return new ApplicationDbContext(options, new FakeTenantService(Tenant));
	}

	private static PriceListsController Controller(ApplicationDbContext ctx) {
		var costs = new CostResolutionService(ctx);
		var c = new PriceListsController(ctx, new PriceResolutionService(ctx, costs), costs);
		var identity = new ClaimsIdentity(new[] {
			new Claim("tenant_id", Tenant),
			new Claim(ClaimTypes.Email, "admin@demo.example.com")
		}, "Test");
		c.ControllerContext = new ControllerContext {
			HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
		};
		return c;
	}

	private static string ShortCodeOf(IActionResult result) {
		var created = Assert.IsType<CreatedAtActionResult>(result);
		var json = JsonSerializer.SerializeToElement(created.Value,
			new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
		return json.GetProperty("shortCode").GetString()!;
	}

	[Fact]
	public async Task Create_AsignaCodigo_AutomaticoYConsecutivo_IgnorandoElDelCliente() {
		using var ctx = CreateContext();
		// Estado inicial como el seed real: dos listas con 01 y 02.
		ctx.AddRange(
			new PriceList { TenantId = Tenant, Name = "LISTA A", ShortCode = "01" },
			new PriceList { TenantId = Tenant, Name = "LISTA B", ShortCode = "02" });
		await ctx.SaveChangesAsync();

		var c = Controller(ctx);
		// Dos listas seguidas: el servidor asigna 03 y 04. El ShortCode "99" que manda
		// el cliente se IGNORA (colisión imposible por diseño).
		var r1 = await c.Create(new PriceListsController.UpsertPriceListRequest("Lista 1", ShortCode: "99"));
		var r2 = await c.Create(new PriceListsController.UpsertPriceListRequest("Lista 2"));

		Assert.Equal("03", ShortCodeOf(r1));
		Assert.Equal("04", ShortCodeOf(r2));

		// Sin choque: los códigos son todos únicos.
		var codes = await ctx.PriceLists.Select(p => p.ShortCode).ToListAsync();
		Assert.Equal(codes.Count, codes.Distinct().Count());
	}

	[Fact]
	public async Task Create_CuandoSeAgotanLos99Codigos_Responde409ConMensajeClaro() {
		using var ctx = CreateContext();
		ctx.Add(new PriceList { TenantId = Tenant, Name = "TOPE", ShortCode = "99" });
		await ctx.SaveChangesAsync();

		var res = await Controller(ctx).Create(
			new PriceListsController.UpsertPriceListRequest("Nueva"));

		var conflict = Assert.IsType<ConflictObjectResult>(res);
		var json = JsonSerializer.SerializeToElement(conflict.Value,
			new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
		Assert.Contains("99", json.GetProperty("error").GetString()!);
	}
}
