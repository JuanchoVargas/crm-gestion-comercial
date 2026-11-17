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
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Infrastructure.Data.Services;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Sprint 4 — cadena de ventas (spec §5.7-5.9): cotización → pedido → salida.
/// Flujo de estados, snapshot de precios CONGELADO al aprobar (jamás se
/// re-resuelve), regla dura de lista cliente×marca, costo VIGENTE al despacho,
/// utilidad por línea/documento y stock descontado.
/// </summary>
public class Sprint4SalesChainTests {
	private const string Tenant = "T-S4";
	private const string UserEmail = "vendedor@demo.example.com";

	private static ApplicationDbContext CreateContext() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseInMemoryDatabase(Guid.NewGuid().ToString())
				.Options;
		return new ApplicationDbContext(options, new FakeTenantService(Tenant));
	}

	private static T WithUser<T>(T controller) where T : ControllerBase {
		var identity = new ClaimsIdentity(new[] {
			new Claim("tenant_id", Tenant),
			new Claim(ClaimTypes.Email, UserEmail),
			new Claim(ClaimTypes.GivenName, "Vendedor"),
			new Claim(ClaimTypes.Surname, "Demo"),
			new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString())
		}, "Test");
		controller.ControllerContext = new ControllerContext {
			HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
		};
		return controller;
	}

	private static QuotesController Quotes(ApplicationDbContext ctx) =>
		WithUser(new QuotesController(ctx, new PriceResolutionService(ctx, new CostResolutionService(ctx)), NullLogger<QuotesController>.Instance));

	private static SalesOrdersController Orders(ApplicationDbContext ctx) =>
		WithUser(new SalesOrdersController(ctx, new CostResolutionService(ctx),
			new InventoryMovementService(ctx, NullLogger<InventoryMovementService>.Instance),
			NullLogger<SalesOrdersController>.Instance));

	private static JsonElement Body(IActionResult result) {
		var obj = Assert.IsAssignableFrom<ObjectResult>(result);
		return JsonSerializer.SerializeToElement(obj.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
	}

	private sealed record Seeded(Brand Brand, Product Product, ProductPresentation Pp, PriceList Lista, Customer Customer, Warehouse Warehouse, Seller Seller);

	/// <summary>Catálogo canónico: TONNER, costo vigente 100.000, lista Pública
	/// MARGIN 40% sobre venta, redondeo 100 (→ precio 166.700), cliente KENNEDY→OCCIDENTE
	/// con lista general asignada, bodega con 20 unidades de stock.</summary>
	private static async Task<Seeded> SeedAsync(ApplicationDbContext ctx, bool conLista = true) {
		var brand = new Brand { TenantId = Tenant, Code = "TON", Name = "TONNER" };
		var product = new Product { TenantId = Tenant, Code = "P-1", Name = "VINILO TONNER", BrandId = brand.Id };
		var bp = new BrandPresentation {
			TenantId = Tenant, BrandId = brand.Id, PresentationId = Guid.NewGuid(),
			UnitOfMeasureId = Guid.NewGuid(), Content = 1, DisplayName = "Galón 3,785 lt"
		};
		var pp = new ProductPresentation { TenantId = Tenant, ProductId = product.Id, BrandPresentationId = bp.Id };
		var lista = new PriceList {
			TenantId = Tenant, Name = "Pública", ListType = PriceListType.MARGIN,
			GeneralPct = 40, RoundingMultiple = 100, IsActive = true, ValidFrom = DateTime.UtcNow.AddDays(-1)
		};
		var customer = new Customer {
			TenantId = Tenant, Code = "CLI-001", Name = "FERRETERÍA DEMO",
			Locality = "KENNEDY", Route = "OCCIDENTE",
			DefaultPriceListId = conLista ? lista.Id : null
		};
		var wh = new Warehouse { TenantId = Tenant, Code = "PPAL", Name = "PRINCIPAL" };
		var seller = new Seller { TenantId = Tenant, Code = "VEN-000001", Name = "Vendedor Uno", IsActive = true };
		ctx.AddRange(brand, product, bp, pp, lista, customer, wh, seller);
		ctx.Add(new ProductCost {
			TenantId = Tenant, ProductId = product.Id, ProductPresentationId = pp.Id,
			StandardCost = 100_000, IsCurrent = true
		});
		ctx.Add(new InventoryItem {
			TenantId = Tenant, WarehouseId = wh.Id, ProductId = product.Id,
			ProductPresentationId = pp.Id, Quantity = 20, RowVersion = new byte[8], CreatedBy = "test"
		});
		await ctx.SaveChangesAsync();
		return new Seeded(brand, product, pp, lista, customer, wh, seller);
	}

	private static async Task<Guid> CreateDraftQuoteAsync(ApplicationDbContext ctx, Seeded s, decimal qty = 5) {
		var controller = Quotes(ctx);
		var res = await controller.Create(new QuotesController.UpsertQuoteRequest(
			DateTime.UtcNow, s.Customer.Id, null, null, "e2e",
			new List<QuotesController.QuoteLineRequest> { new(s.Product.Id, s.Pp.Id, qty) }));
		Assert.IsType<CreatedAtActionResult>(res);
		return (await ctx.Quotes.SingleAsync()).Id;
	}

	// ─────────────────────────────────────────────
	// Integración: la cadena completa feliz
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Cadena_Completa_CongelaPrecio_DescuentaStock_YCalculaUtilidad() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx);
		var quotes = Quotes(ctx);
		var orders = Orders(ctx);
		var quoteId = await CreateDraftQuoteAsync(ctx, s, qty: 5);

		// Enviar: numeración COT
		var sent = Body(await quotes.Send(quoteId));
		Assert.Matches(@"^COT-\d{4}-\d{6}$", sent.GetProperty("docNumber").GetString());

		// Aprobar: congela el snapshot y genera el pedido con la ruta del cliente
		var approved = Body(await quotes.Approve(quoteId));
		Assert.Equal("OCCIDENTE", approved.GetProperty("route").GetString());
		Assert.Matches(@"^PED-\d{4}-\d{6}$", approved.GetProperty("orderDocNumber").GetString());
		var orderId = approved.GetProperty("orderId").GetGuid();

		var quoteLine = await ctx.QuoteLines.SingleAsync();
		Assert.Equal(166_700m, quoteLine.UnitPrice);              // 100.000 ÷ 0,6 → 166.700 (margen sobre venta)
		Assert.Equal("LIST_GENERAL", quoteLine.PriceLevel);
		Assert.False(string.IsNullOrEmpty(quoteLine.PriceFormula)); // desglose persistido
		Assert.Equal(QuoteStatus.APPROVED, (await ctx.Quotes.SingleAsync()).Status);

		// El % de la lista CAMBIA después de aprobar → el snapshot NO se mueve
		s.Lista.GeneralPct = 50;
		await ctx.SaveChangesAsync();

		// Despachar: salida CONFIRMED con precio congelado y costo vigente
		var dispatched = Body(await orders.Dispatch(orderId,
			new SalesOrdersController.DispatchRequest(s.Warehouse.Id, s.Seller.Id, DeliveryType.DOMICILIO)));

		Assert.Matches(@"^SAL-\d{4}-\d{6}$", dispatched.GetProperty("salesDocNumber").GetString());
		Assert.Equal(833_500m, dispatched.GetProperty("ventaTotal").GetDecimal());   // 166.700 × 5 — el snapshot NO se movió con el 50%
		Assert.Equal(500_000m, dispatched.GetProperty("costoTotal").GetDecimal());   // 100.000 × 5
		Assert.Equal(333_500m, dispatched.GetProperty("utilidad").GetDecimal());
		Assert.Equal(40.01m, dispatched.GetProperty("margen").GetDecimal());         // margen sobre venta ≈ 40% (coherente con el 40% de la lista)

		var salida = await ctx.SalesDocuments.Include(d => d.Lines).SingleAsync();
		Assert.Equal(SalesDocumentStatus.CONFIRMED, salida.Status);
		Assert.Equal(orderId, salida.OrderId);
		Assert.Equal(DeliveryType.DOMICILIO, salida.DeliveryType);
		Assert.Equal(166_700m, salida.Lines.Single().UnitPrice);  // congelado
		Assert.Equal(100_000m, salida.Lines.Single().UnitCost);   // vigente al despacho

		// Stock descontado por el movimiento OUT
		var stock = await ctx.InventoryItems.SingleAsync();
		Assert.Equal(15m, stock.Quantity);                        // 20 − 5
		Assert.Equal(InventoryMovementType.OUT, (await ctx.InventoryMovements.SingleAsync()).Type);

		// Pedido encadenado
		var order = await ctx.SalesOrders.SingleAsync();
		Assert.Equal(SalesOrderStatus.DISPATCHED, order.Status);
		Assert.Equal(salida.Id, order.SalesDocumentId);
	}

	// ─────────────────────────────────────────────
	// Regla dura: cliente sin lista efectiva
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Aprobar_ClienteSinLista_400ConDetalle_YNadaCambia() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx, conLista: false);
		var quotes = Quotes(ctx);
		var quoteId = await CreateDraftQuoteAsync(ctx, s);
		await quotes.Send(quoteId);

		var res = await quotes.Approve(quoteId);
		Assert.IsType<BadRequestObjectResult>(res);
		var body = Body(res);
		Assert.Contains("lista", body.GetProperty("details")[0].GetProperty("error").GetString());

		Assert.Equal(QuoteStatus.SENT, (await ctx.Quotes.SingleAsync()).Status);  // sigue ENVIADA
		Assert.Empty(ctx.SalesOrders.ToList());                                    // sin pedido
		Assert.Null((await ctx.QuoteLines.SingleAsync()).UnitPrice);               // sin snapshot
	}

	// ─────────────────────────────────────────────
	// Máquinas de estado
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Cotizacion_Estados_SoloTransicionesDeLaSpec() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx);
		var quotes = Quotes(ctx);
		var quoteId = await CreateDraftQuoteAsync(ctx, s);

		// Aprobar en BORRADOR → 400 (la spec pasa por ENVIADA)
		Assert.IsType<BadRequestObjectResult>(await quotes.Approve(quoteId));

		await quotes.Send(quoteId);
		// Enviar dos veces → 400; editar una ENVIADA → 400
		Assert.IsType<BadRequestObjectResult>(await quotes.Send(quoteId));
		Assert.IsType<BadRequestObjectResult>(await quotes.Update(quoteId,
			new QuotesController.UpsertQuoteRequest(DateTime.UtcNow, s.Customer.Id, null, null, null,
				new List<QuotesController.QuoteLineRequest> { new(s.Product.Id, s.Pp.Id, 1) })));

		// Rechazar una ENVIADA → RECHAZADA; y una RECHAZADA no se aprueba
		Assert.IsType<OkObjectResult>(await quotes.Reject(quoteId));
		Assert.Equal(QuoteStatus.REJECTED, (await ctx.Quotes.SingleAsync()).Status);
		Assert.IsType<BadRequestObjectResult>(await quotes.Approve(quoteId));
	}

	[Fact]
	public async Task Pedido_Estados_AnularSoloPendiente_YCicloEntrega() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx);
		var quotes = Quotes(ctx);
		var orders = Orders(ctx);
		var quoteId = await CreateDraftQuoteAsync(ctx, s);
		await quotes.Send(quoteId);
		var orderId = Body(await quotes.Approve(quoteId)).GetProperty("orderId").GetGuid();

		// deliver/close antes de despachar → 400
		Assert.IsType<BadRequestObjectResult>(await orders.Deliver(orderId));
		Assert.IsType<BadRequestObjectResult>(await orders.Close(orderId));

		await orders.Dispatch(orderId, new SalesOrdersController.DispatchRequest(s.Warehouse.Id, s.Seller.Id, DeliveryType.MOSTRADOR));

		// Anular tras despachar → 400 (ya movió inventario); despachar dos veces → 400
		Assert.IsType<BadRequestObjectResult>(await orders.Cancel(orderId));
		Assert.IsType<BadRequestObjectResult>(await orders.Dispatch(orderId,
			new SalesOrdersController.DispatchRequest(s.Warehouse.Id, s.Seller.Id, DeliveryType.MOSTRADOR)));

		// DESPACHADO → ENTREGADO → CERRADO
		Assert.IsType<OkObjectResult>(await orders.Deliver(orderId));
		Assert.IsType<OkObjectResult>(await orders.Close(orderId));
		Assert.Equal(SalesOrderStatus.CLOSED, (await ctx.SalesOrders.SingleAsync()).Status);
	}

	// ─────────────────────────────────────────────
	// Costo vigente AL DESPACHO (el precio congelado no se toca)
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Despacho_UsaCostoVigente_SinTocarElPrecioCongelado() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx);
		var quotes = Quotes(ctx);
		var orders = Orders(ctx);
		var quoteId = await CreateDraftQuoteAsync(ctx, s, qty: 2);
		await quotes.Send(quoteId);
		var orderId = Body(await quotes.Approve(quoteId)).GetProperty("orderId").GetGuid();

		// El costo cambia ENTRE aprobar y despachar (recepción de compra a 110.000)
		var costSvc = new CostResolutionService(ctx);
		await costSvc.RegisterPurchaseCostAsync(Tenant, s.Product.Id, s.Pp.Id, 110_000, DateTime.UtcNow, "test");
		await ctx.SaveChangesAsync();

		var dispatched = Body(await orders.Dispatch(orderId,
			new SalesOrdersController.DispatchRequest(s.Warehouse.Id, s.Seller.Id, DeliveryType.DOMICILIO)));

		Assert.Equal(333_400m, dispatched.GetProperty("ventaTotal").GetDecimal()); // 166.700 × 2 congelado
		Assert.Equal(220_000m, dispatched.GetProperty("costoTotal").GetDecimal()); // 110.000 × 2 vigente
		Assert.Equal(113_400m, dispatched.GetProperty("utilidad").GetDecimal());
		Assert.Equal(110_000m, (await ctx.SalesDocuments.Include(d => d.Lines).SingleAsync()).Lines.Single().UnitCost);
	}
}
