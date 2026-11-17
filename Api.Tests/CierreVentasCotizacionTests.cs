using System;
using System.Collections.Generic;
using System.IO;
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
/// Cierre de Ventas — cotización con precio EDITABLE por línea (REQ1), lista de
/// precios de CABECERA con jerarquía editado > lista cabecera > lista cliente
/// (REQ2) e importación de líneas por Excel con validación por fila (REQ3).
/// </summary>
public class CierreVentasCotizacionTests {
	private const string Tenant = "T-CV";

	private static ApplicationDbContext CreateContext() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
			.UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
		return new ApplicationDbContext(options, new FakeTenantService(Tenant));
	}

	private static QuotesController Quotes(ApplicationDbContext ctx) {
		var c = new QuotesController(ctx, new PriceResolutionService(ctx, new CostResolutionService(ctx)), NullLogger<QuotesController>.Instance);
		var identity = new ClaimsIdentity(new[] {
			new Claim("tenant_id", Tenant),
			new Claim(ClaimTypes.Email, "caja@demo.example.com"),
			new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())
		}, "Test");
		c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
		return c;
	}

	private static JsonElement Body(IActionResult result) {
		var obj = Assert.IsAssignableFrom<ObjectResult>(result);
		return JsonSerializer.SerializeToElement(obj.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
	}

	private sealed record Seeded(Product Product, ProductPresentation Pp, PriceList Publica, PriceList Distribuidores, Customer Customer);

	// Costo 100.000; Pública MARGIN 40% → 166.700; Distribuidores MARGIN 50% → 200.000.
	private static async Task<Seeded> SeedAsync(ApplicationDbContext ctx) {
		var brand = new Brand { TenantId = Tenant, Code = "TON", Name = "TONNER" };
		var product = new Product { TenantId = Tenant, Code = "P-1", Name = "VINILO TONNER", BrandId = brand.Id };
		var bp = new BrandPresentation { TenantId = Tenant, BrandId = brand.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 1, DisplayName = "Galón" };
		var pp = new ProductPresentation { TenantId = Tenant, ProductId = product.Id, BrandPresentationId = bp.Id, Sku = "TON-GAL-01" };
		var publica = new PriceList { TenantId = Tenant, Name = "Pública", ListType = PriceListType.MARGIN, GeneralPct = 40, RoundingMultiple = 100, IsActive = true, ValidFrom = DateTime.UtcNow.AddDays(-1) };
		var distri = new PriceList { TenantId = Tenant, Name = "Distribuidores", ListType = PriceListType.MARGIN, GeneralPct = 50, RoundingMultiple = 100, IsActive = true, ValidFrom = DateTime.UtcNow.AddDays(-1) };
		var customer = new Customer { TenantId = Tenant, Code = "CLI-001", Name = "FERRETERÍA", DefaultPriceListId = publica.Id };
		ctx.AddRange(brand, product, bp, pp, publica, distri, customer);
		ctx.Add(new ProductCost { TenantId = Tenant, ProductId = product.Id, ProductPresentationId = pp.Id, StandardCost = 100_000, IsCurrent = true });
		await ctx.SaveChangesAsync();
		return new Seeded(product, pp, publica, distri, customer);
	}

	private static async Task<Guid> CreateSentQuoteAsync(ApplicationDbContext ctx, Seeded s, Guid? headerList, List<QuotesController.QuoteLineRequest> lines) {
		var q = Quotes(ctx);
		Assert.IsType<CreatedAtActionResult>(await q.Create(new QuotesController.UpsertQuoteRequest(
			DateTime.UtcNow, s.Customer.Id, headerList, null, "e2e", lines)));
		var id = (await ctx.Quotes.SingleAsync()).Id;
		await q.Send(id);
		return id;
	}

	// ── REQ1: precio editable por línea + rastro lista-vs-cotizado ──
	[Fact]
	public async Task Cotizacion_PrecioEditable_CongelaCotizadoYRastreaLista() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx);
		// Línea editada a 150.000 (lista sería 166.700)
		var id = await CreateSentQuoteAsync(ctx, s, headerList: null, lines: new() {
			new(s.Product.Id, s.Pp.Id, 2, UnitPrice: 150_000m, PriceEdited: true)
		});

		var approved = Body(await Quotes(ctx).Approve(id));
		Assert.Matches(@"^PED-\d{4}-\d{6}$", approved.GetProperty("orderDocNumber").GetString());

		var line = await ctx.QuoteLines.SingleAsync();
		Assert.Equal(166_700m, line.ListUnitPrice);   // lista resuelta (rastro)
		Assert.Equal(150_000m, line.UnitPrice);       // cotizado congelado (editado)
		Assert.Equal(300_000m, line.LineTotal);       // 150.000 × 2
		Assert.True(line.IsPriceEdited);

		// El rastro llega al pedido
		var ol = await ctx.SalesOrderLines.SingleAsync();
		Assert.Equal(150_000m, ol.UnitPrice);
		Assert.Equal(166_700m, ol.ListUnitPrice);
	}

	// ── REQ2: lista de cabecera manda sobre la del cliente; el editado manda sobre la cabecera ──
	[Fact]
	public async Task Cotizacion_ListaCabecera_ResuelveConEsaLista_YEditadoManda() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx);
		// Cliente tiene Pública, pero la cotización se hace con Distribuidores (200.000).
		// Línea 1 sin editar → 200.000; Línea 2 editada a 180.000.
		var id = await CreateSentQuoteAsync(ctx, s, headerList: s.Distribuidores.Id, lines: new() {
			new(s.Product.Id, s.Pp.Id, 1),
			new(s.Product.Id, s.Pp.Id, 1, UnitPrice: 180_000m, PriceEdited: true)
		});

		Body(await Quotes(ctx).Approve(id));

		var quote = await ctx.Quotes.SingleAsync();
		Assert.Equal(s.Distribuidores.Id, quote.PriceListId);   // trazabilidad de la lista usada

		var lines = await ctx.QuoteLines.OrderBy(l => l.UnitPrice).ToListAsync();
		// Línea editada (180.000) y línea por lista de cabecera (200.000)
		Assert.Equal(180_000m, lines[0].UnitPrice);
		Assert.Equal(200_000m, lines[0].ListUnitPrice);         // lista de cabecera = referencia
		Assert.Equal(200_000m, lines[1].UnitPrice);
		Assert.Equal(200_000m, lines[1].ListUnitPrice);
	}
}
