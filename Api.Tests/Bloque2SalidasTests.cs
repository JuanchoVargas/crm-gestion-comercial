using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Nemedi.CRM.Api.Controllers.Admin;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Infrastructure.Data.Services;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Bloque 2 — Salidas de mostrador (venta directa). Vendedor como entidad
/// (código VEN-), precio automático por la lista del cliente (mismo motor de la
/// cadena), precio COBRADO editable con rastro lista-vs-cobrado, valorización
/// con margen SOBRE VENTA, descuento de stock y validación de stock (bloqueo
/// salvo autorización explícita).
/// </summary>
public class Bloque2SalidasTests {
	private const string Tenant = "T-B2";
	private const string UserEmail = "vendedor@demo.example.com";

	private sealed class FakeEnv : IWebHostEnvironment {
		public string ApplicationName { get; set; } = "Api.Tests";
		public string ContentRootPath { get; set; } = ".";
		public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
		public string EnvironmentName { get; set; } = "Development";
		public string WebRootPath { get; set; } = ".";
		public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
	}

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

	private static SalesDocumentsController Sales(ApplicationDbContext ctx) =>
		WithUser(new SalesDocumentsController(ctx,
			new InventoryMovementService(ctx, NullLogger<InventoryMovementService>.Instance),
			NullLogger<SalesDocumentsController>.Instance, new FakeEnv(),
			new CostResolutionService(ctx),
			new PriceResolutionService(ctx, new CostResolutionService(ctx))));

	private static SellersController SellersCtl(ApplicationDbContext ctx) =>
		WithUser(new SellersController(ctx, NullLogger<SellersController>.Instance));

	private static JsonElement Body(IActionResult result) {
		var obj = Assert.IsAssignableFrom<ObjectResult>(result);
		return JsonSerializer.SerializeToElement(obj.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
	}

	private sealed record Seeded(Product Product, ProductPresentation Pp, PriceList Lista, Customer Customer, Warehouse Warehouse, Seller Seller);

	/// <summary>Catálogo canónico (igual que la cadena): costo 100.000, lista MARGIN
	/// 40% sobre venta (→ 166.700), cliente con lista general, bodega con 20 uds.</summary>
	private static async Task<Seeded> SeedAsync(ApplicationDbContext ctx, bool conLista = true, decimal stock = 20) {
		var brand = new Brand { TenantId = Tenant, Code = "TON", Name = "TONNER" };
		var product = new Product { TenantId = Tenant, Code = "P-1", Name = "VINILO TONNER", BrandId = brand.Id };
		var bp = new BrandPresentation {
			TenantId = Tenant, BrandId = brand.Id, PresentationId = Guid.NewGuid(),
			UnitOfMeasureId = Guid.NewGuid(), Content = 1, DisplayName = "Galón"
		};
		var pp = new ProductPresentation { TenantId = Tenant, ProductId = product.Id, BrandPresentationId = bp.Id };
		var lista = new PriceList {
			TenantId = Tenant, Name = "Pública", ListType = PriceListType.MARGIN,
			GeneralPct = 40, RoundingMultiple = 100, IsActive = true, ValidFrom = DateTime.UtcNow.AddDays(-1)
		};
		var customer = new Customer {
			TenantId = Tenant, Code = "CLI-001", Name = "FERRETERÍA DEMO",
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
			ProductPresentationId = pp.Id, Quantity = stock, RowVersion = new byte[8], CreatedBy = "test"
		});
		await ctx.SaveChangesAsync();
		return new Seeded(product, pp, lista, customer, wh, seller);
	}

	private static async Task<Guid> CreateDraftAsync(ApplicationDbContext ctx, Seeded s, decimal qty = 5, Guid? sellerId = null) {
		var c = Sales(ctx);
		var res = await c.Create(new SalesDocumentsController.CreateSalesDocumentRequest(
			DateTime.UtcNow, s.Customer.Id, s.Warehouse.Id, sellerId ?? s.Seller.Id, DeliveryType.MOSTRADOR, "e2e",
			new List<SalesDocumentsController.SalesDocumentLineRequest> { new(s.Product.Id, s.Pp.Id, qty) }));
		Assert.IsType<CreatedAtActionResult>(res);
		return (await ctx.SalesDocuments.SingleAsync()).Id;
	}

	// ─────────────────────────────────────────────
	// Vendedor: código automático VEN-
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Vendedor_Create_GeneraCodigoConsecutivoVEN() {
		using var ctx = CreateContext();
		var ctl = SellersCtl(ctx);

		var a = Body(await ctl.Create(new SellersController.SellerRequest("Vendedor Dos", null, true)));
		var b = Body(await ctl.Create(new SellersController.SellerRequest("Vendedor Tres", null, true)));

		Assert.Equal("VEN-000001", a.GetProperty("code").GetString());
		Assert.Equal("VEN-000002", b.GetProperty("code").GetString());
		Assert.Equal(2, await ctx.Sellers.CountAsync());
	}

	[Fact]
	public async Task Vendedor_Me_DevuelveElSellerVinculadoAlUsuario() {
		using var ctx = CreateContext();
		var userId = Guid.NewGuid().ToString();
		ctx.Add(new Seller { TenantId = Tenant, Code = "VEN-000009", Name = "Vendedora Cuatro", UserId = userId, IsActive = true });
		await ctx.SaveChangesAsync();

		var ctl = SellersCtl(ctx);
		// Usuario logueado = Vendedora Cuatro (NameIdentifier vinculado al Seller)
		ctl.ControllerContext.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] {
			new Claim("tenant_id", Tenant),
			new Claim(ClaimTypes.NameIdentifier, userId),
		}, "Test"));

		var body = Body(await ctl.Me());
		Assert.Equal("Vendedora Cuatro", body.GetProperty("name").GetString());

		// Un usuario SIN Seller vinculado → null (queda obligatorio elegir)
		ctl.ControllerContext.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[] {
			new Claim("tenant_id", Tenant),
			new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
		}, "Test"));
		var none = Assert.IsAssignableFrom<ObjectResult>(await ctl.Me());
		Assert.Null(none.Value);
	}

	// ─────────────────────────────────────────────
	// Venta directa feliz: precio por lista del cliente, congela, descuenta stock,
	// valoriza con margen SOBRE VENTA
	// ─────────────────────────────────────────────

	[Fact]
	public async Task VentaDirecta_ResuelvePrecioPorLista_Congela_DescuentaStock_YValoriza() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx);
		var docId = await CreateDraftAsync(ctx, s, qty: 5);

		// Preview: el precio de lista sale del motor con la lista del cliente
		var preview = Body(await Sales(ctx).LookupPrices(docId));
		var pl = preview.GetProperty("lines")[0];
		Assert.True(pl.GetProperty("found").GetBoolean());
		Assert.Equal(166_700m, pl.GetProperty("listUnitPrice").GetDecimal());
		Assert.Equal(20m, pl.GetProperty("available").GetDecimal());

		// Confirmar sin override → cobra el precio de lista
		var res = Body(await Sales(ctx).Confirm(docId, null));
		Assert.Matches(@"^SAL-\d{4}-\d{6}$", res.GetProperty("docNumber").GetString());
		Assert.Equal(833_500m, res.GetProperty("total").GetDecimal());        // 166.700 × 5
		Assert.Equal(500_000m, res.GetProperty("costoTotal").GetDecimal());   // 100.000 × 5
		Assert.Equal(333_500m, res.GetProperty("utilidad").GetDecimal());
		Assert.Equal(40.01m, res.GetProperty("margen").GetDecimal());         // margen SOBRE VENTA

		var doc = await ctx.SalesDocuments.Include(d => d.Lines).SingleAsync();
		var line = doc.Lines.Single();
		Assert.Equal(SalesDocumentStatus.CONFIRMED, doc.Status);
		Assert.Equal(PaymentStatus.PENDING, doc.PaymentStatus);              // gancho para caja
		Assert.Equal(s.Seller.Id, doc.SellerId);
		Assert.Equal("Vendedor Uno", doc.SellerName);
		Assert.Equal(166_700m, line.ListUnitPrice);                          // lista congelada
		Assert.Equal(166_700m, line.UnitPrice);                             // cobrado = lista (sin descuento)
		Assert.Equal(100_000m, line.UnitCost);                              // costo vigente

		var stock = await ctx.InventoryItems.SingleAsync();
		Assert.Equal(15m, stock.Quantity);                                  // 20 − 5
		Assert.Equal(InventoryMovementType.OUT, (await ctx.InventoryMovements.SingleAsync()).Type);
	}

	// ─────────────────────────────────────────────
	// Precio editable: guarda lista vs cobrado (descuento otorgado)
	// ─────────────────────────────────────────────

	[Fact]
	public async Task VentaDirecta_PrecioEditable_GuardaListaYCobrado() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx);
		var docId = await CreateDraftAsync(ctx, s, qty: 5);
		var lineId = (await ctx.SalesDocumentLines.SingleAsync()).Id;

		// Cobrar 150.000 (descuento sobre la lista 166.700, por encima del costo)
		var body = new SalesDocumentsController.ConfirmSalesRequest(
			new List<SalesDocumentsController.ConfirmLineOverride> { new(lineId, 150_000m) }, false);
		var res = Body(await Sales(ctx).Confirm(docId, body));

		Assert.Equal(750_000m, res.GetProperty("total").GetDecimal());       // 150.000 × 5

		var line = await ctx.SalesDocumentLines.SingleAsync();
		Assert.Equal(166_700m, line.ListUnitPrice);                          // lista resuelta
		Assert.Equal(150_000m, line.UnitPrice);                             // cobrado (editado)
		// Descuento otorgado por línea = (166.700 − 150.000) × 5 = 83.500
		Assert.Equal(83_500m, (line.ListUnitPrice - line.UnitPrice) * line.Quantity);
	}

	// ─────────────────────────────────────────────
	// Regla dura: cobrado por debajo del costo
	// ─────────────────────────────────────────────

	[Fact]
	public async Task VentaDirecta_CobradoBajoCosto_400_YNoConfirma() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx);
		var docId = await CreateDraftAsync(ctx, s, qty: 5);
		var lineId = (await ctx.SalesDocumentLines.SingleAsync()).Id;

		var body = new SalesDocumentsController.ConfirmSalesRequest(
			new List<SalesDocumentsController.ConfirmLineOverride> { new(lineId, 90_000m) }, false); // < costo 100.000
		var res = await Sales(ctx).Confirm(docId, body);

		Assert.IsType<BadRequestObjectResult>(res);
		Assert.Contains("costo", Body(res).GetProperty("details")[0].GetProperty("error").GetString());
		Assert.Equal(SalesDocumentStatus.DRAFT, (await ctx.SalesDocuments.SingleAsync()).Status);
		Assert.Equal(20m, (await ctx.InventoryItems.SingleAsync()).Quantity);  // stock intacto
	}

	// ─────────────────────────────────────────────
	// Regla dura: cliente sin lista efectiva
	// ─────────────────────────────────────────────

	[Fact]
	public async Task VentaDirecta_ClienteSinLista_400ConDetalleClaro() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx, conLista: false);
		var docId = await CreateDraftAsync(ctx, s, qty: 5);

		var res = await Sales(ctx).Confirm(docId, null);

		Assert.IsType<BadRequestObjectResult>(res);
		Assert.Contains("lista", Body(res).GetProperty("details")[0].GetProperty("error").GetString());
		Assert.Equal(SalesDocumentStatus.DRAFT, (await ctx.SalesDocuments.SingleAsync()).Status);
	}

	// ─────────────────────────────────────────────
	// Validación de stock: bloquea, y solo con autorización explícita permite negativo
	// ─────────────────────────────────────────────

	[Fact]
	public async Task VentaDirecta_StockInsuficiente_BloqueaYLuegoAutoriza() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx, stock: 20);
		var docId = await CreateDraftAsync(ctx, s, qty: 25);   // se piden 25, hay 20

		// 1) Sin autorización → 400 con bandera para autorizar; nada cambia
		var blocked = await Sales(ctx).Confirm(docId, new SalesDocumentsController.ConfirmSalesRequest(null, false));
		Assert.IsType<BadRequestObjectResult>(blocked);
		var b = Body(blocked);
		Assert.True(b.GetProperty("canAuthorize").GetBoolean());
		Assert.Equal("Stock insuficiente para una o más líneas.", b.GetProperty("error").GetString());
		Assert.Equal(SalesDocumentStatus.DRAFT, (await ctx.SalesDocuments.SingleAsync()).Status);
		Assert.Equal(20m, (await ctx.InventoryItems.SingleAsync()).Quantity);

		// 2) Con autorización explícita → confirma, inventario en negativo, rastro en notas
		var ok = Body(await Sales(ctx).Confirm(docId, new SalesDocumentsController.ConfirmSalesRequest(null, true)));
		Assert.True(ok.GetProperty("authorizedInsufficientStock").GetBoolean());
		var doc = await ctx.SalesDocuments.SingleAsync();
		Assert.Equal(SalesDocumentStatus.CONFIRMED, doc.Status);
		Assert.Contains("autorizada sin stock", doc.Notes!, StringComparison.OrdinalIgnoreCase);
		Assert.Equal(-5m, (await ctx.InventoryItems.SingleAsync()).Quantity);   // 20 − 25
	}

	// ─────────────────────────────────────────────
	// Vendedor obligatorio en la salida
	// ─────────────────────────────────────────────

	[Fact]
	public async Task VentaDirecta_SinVendedor_NoConfirma() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx);
		var docId = await CreateDraftAsync(ctx, s, qty: 1);
		// Simular una salida sin vendedor (p.ej. legacy migrada a NULL)
		var doc = await ctx.SalesDocuments.SingleAsync();
		doc.SellerId = null;
		await ctx.SaveChangesAsync();

		var res = await Sales(ctx).Confirm(docId, null);
		Assert.IsType<BadRequestObjectResult>(res);
		Assert.Contains("vendedor", Body(res).GetProperty("error").GetString(), StringComparison.OrdinalIgnoreCase);
	}
}
