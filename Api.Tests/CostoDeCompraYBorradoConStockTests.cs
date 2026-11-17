using System;
using System.Collections.Generic;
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
using Nemedi.CRM.Domain.Services;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Infrastructure.Data.Services;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Oct 2026 — dos reglas que faltaban y que se tocan entre sí:
///
/// 1. UNA DEVOLUCIÓN NO FIJA EL COSTO DE COMPRA. Antes, cualquier movimiento RETURN con
///    costo pisaba LastPurchaseCost. La anulación de una venta se libraba de milagro
///    (el controlador manda UnitCost = null), pero una devolución creada a mano sí
///    lo pisaba: el endpoint de movimientos solo bloquea IN y OUT manuales. Un costo de
///    devolución no dice lo que cuesta comprar el producto, y tomarlo como tal corrompe
///    el margen de todo lo que se venda después.
///
/// 2. NO SE BORRA UN PRODUCTO CON EXISTENCIAS. El borrado es lógico, así que no borraba el
///    stock: lo escondía. La fila seguía en la bodega pero desaparecía de Existencias, del
///    Valorizado y del Kardex, porque esas consultas unen con el producto. El contador, que
///    se calcula antes de esa unión, lo seguía contando: de ahí "62 registros" sobre una
///    lista de 41.
/// </summary>
public class CostoDeCompraYBorradoConStockTests {
	private const string Tenant = "T-COSTO";

	private static ApplicationDbContext Ctx(string nombre) => new(
		new DbContextOptionsBuilder<ApplicationDbContext>()
			.UseInMemoryDatabase(nombre)
			.Options,
		new FakeTenantService(Tenant));

	private static readonly Guid Bodega = Guid.NewGuid();
	private static readonly Guid Producto = Guid.NewGuid();
	private static readonly Guid Presentacion = Guid.NewGuid();

	/// <summary>
	/// Maestros y, opcionalmente, la fila de existencias.
	/// RowVersion se asigna a mano: es un rowversion de SQL Server que la base en memoria
	/// no genera y exige igualmente, así que sin esto revienta al guardar.
	/// </summary>
	private static async Task SembrarAsync(ApplicationDbContext ctx, decimal stock = 0, bool conFilaDeExistencias = true) {
		ctx.Warehouses.Add(new Warehouse { Id = Bodega, TenantId = Tenant, Code = "PRI", Name = "PRINCIPAL", IsActive = true, CreatedBy = "seed" });
		ctx.Products.Add(new Product { Id = Producto, TenantId = Tenant, Code = "P-001", Name = "Producto de prueba", CreatedBy = "seed" });
		ctx.ProductPresentations.Add(new ProductPresentation { Id = Presentacion, TenantId = Tenant, ProductId = Producto, CreatedBy = "seed" });
		if (conFilaDeExistencias) {
			ctx.InventoryItems.Add(new InventoryItem {
				TenantId = Tenant, WarehouseId = Bodega, ProductId = Producto,
				ProductPresentationId = Presentacion, Quantity = stock, CreatedBy = "seed",
				RowVersion = new byte[8],
			});
		}
		await ctx.SaveChangesAsync();
	}

	private static CreateMovementCommand Movimiento(InventoryMovementType tipo, decimal cantidad, decimal? costo) => new() {
		TenantId = Tenant, UserName = "prueba", Date = new DateTime(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc),
		Type = tipo, WarehouseId = Bodega, Reason = "prueba",
		Lines = new List<CreateMovementLineCommand> {
			new() { ProductId = Producto, ProductPresentationId = Presentacion, Quantity = cantidad, UnitCost = costo },
		},
	};

	private static async Task<decimal?> UltimoCostoAsync(ApplicationDbContext ctx) =>
		await ctx.ProductCosts
			.Where(c => c.ProductId == Producto && c.ProductPresentationId == Presentacion && c.IsCurrent)
			.Select(c => (decimal?)c.LastPurchaseCost)
			.FirstOrDefaultAsync();

	// ── 1. Devoluciones y costo de compra ──

	[Fact] // Una ENTRADA sí fija el último costo de compra
	public async Task EntradaConCosto_FijaElUltimoCostoDeCompra() {
		await using var ctx = Ctx(nameof(EntradaConCosto_FijaElUltimoCostoDeCompra));
		await SembrarAsync(ctx);
		var svc = new InventoryMovementService(ctx, NullLogger<InventoryMovementService>.Instance);

		await svc.CreateMovementAsync(Movimiento(InventoryMovementType.IN, 10, 1000));
		await ctx.SaveChangesAsync();

		Assert.Equal(1000m, await UltimoCostoAsync(ctx));
	}

	[Fact] // EL CASO: una devolución con costo NO puede pisar el costo de compra
	public async Task DevolucionConCosto_NoPisaElUltimoCostoDeCompra() {
		await using var ctx = Ctx(nameof(DevolucionConCosto_NoPisaElUltimoCostoDeCompra));
		await SembrarAsync(ctx);
		var svc = new InventoryMovementService(ctx, NullLogger<InventoryMovementService>.Instance);

		await svc.CreateMovementAsync(Movimiento(InventoryMovementType.IN, 10, 1000));
		await ctx.SaveChangesAsync();

		// Una devolución llega con un costo cualquiera (el de la venta, p. ej.)
		await svc.CreateMovementAsync(Movimiento(InventoryMovementType.RETURN, 3, 7500));
		await ctx.SaveChangesAsync();

		Assert.Equal(1000m, await UltimoCostoAsync(ctx)); // sigue siendo el de la compra
	}

	[Fact] // La devolución sí mueve el stock: lo que no toca es el costo
	public async Task DevolucionConCosto_SiSumaAlStock() {
		await using var ctx = Ctx(nameof(DevolucionConCosto_SiSumaAlStock));
		await SembrarAsync(ctx);
		var svc = new InventoryMovementService(ctx, NullLogger<InventoryMovementService>.Instance);

		await svc.CreateMovementAsync(Movimiento(InventoryMovementType.IN, 10, 1000));
		await svc.CreateMovementAsync(Movimiento(InventoryMovementType.RETURN, 3, 7500));
		await ctx.SaveChangesAsync();

		var fila = await ctx.InventoryItems.SingleAsync(i => i.ProductId == Producto);
		Assert.Equal(13m, fila.Quantity);
	}

	[Fact] // Sin costo previo, una devolución tampoco lo inventa
	public async Task DevolucionSinCompraPrevia_NoDejaCostoDeCompra() {
		await using var ctx = Ctx(nameof(DevolucionSinCompraPrevia_NoDejaCostoDeCompra));
		await SembrarAsync(ctx);
		var svc = new InventoryMovementService(ctx, NullLogger<InventoryMovementService>.Instance);

		await svc.CreateMovementAsync(Movimiento(InventoryMovementType.RETURN, 5, 4200));
		await ctx.SaveChangesAsync();

		Assert.Null(await UltimoCostoAsync(ctx));
	}

	// ── 2. Borrado con existencias ──

	private static ProductsAdminController Controlador(ApplicationDbContext ctx) {
		// sku y costs no se usan en los borrados; el constructor solo los guarda
		var c = new ProductsAdminController(ctx, new FakeTenantService(Tenant), null!, null!);
		var usuario = new ClaimsPrincipal(new ClaimsIdentity(new[] {
			new Claim("tenant_id", Tenant), new Claim(ClaimTypes.Name, "prueba"),
		}, "prueba"));
		c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = usuario } };
		return c;
	}

	[Fact] // No se borra un producto que todavía tiene unidades en bodega
	public async Task BorrarProductoConExistencias_SeNiega_YDiceCuantasYDonde() {
		await using var ctx = Ctx(nameof(BorrarProductoConExistencias_SeNiega_YDiceCuantasYDonde));
		await SembrarAsync(ctx, stock: 7);

		var r = await Controlador(ctx).Delete(Producto);

		var conflicto = Assert.IsType<ConflictObjectResult>(r);
		var mensaje = conflicto.Value!.GetType().GetProperty("error")!.GetValue(conflicto.Value)!.ToString()!;
		Assert.Contains("7 unidades", mensaje);
		Assert.Contains("PRINCIPAL", mensaje);
		Assert.Contains("Ajuste el inventario", mensaje);

		// Y sigue vivo: el borrado no se aplicó a medias
		var p = await ctx.Products.IgnoreQueryFilters().SingleAsync(x => x.Id == Producto);
		Assert.False(p.IsDeleted);
		var pres = await ctx.ProductPresentations.IgnoreQueryFilters().SingleAsync(x => x.Id == Presentacion);
		Assert.False(pres.IsDeleted);
	}

	[Fact] // Con el inventario en cero sí se puede borrar
	public async Task BorrarProductoSinExistencias_Funciona() {
		await using var ctx = Ctx(nameof(BorrarProductoSinExistencias_Funciona));
		await SembrarAsync(ctx, conFilaDeExistencias: false);

		Assert.IsType<OkObjectResult>(await Controlador(ctx).Delete(Producto));
		var p = await ctx.Products.IgnoreQueryFilters().SingleAsync(x => x.Id == Producto);
		Assert.True(p.IsDeleted);
	}

	[Fact] // Una fila de existencias en CERO no bloquea: lo que estorba es el stock, no la fila
	public async Task BorrarProductoConFilaEnCero_Funciona() {
		await using var ctx = Ctx(nameof(BorrarProductoConFilaEnCero_Funciona));
		await SembrarAsync(ctx, stock: 0); // la fila existe, pero en cero

		Assert.IsType<OkObjectResult>(await Controlador(ctx).Delete(Producto));
	}

	[Fact] // Stock negativo también estorba: hay algo que cuadrar antes de borrar
	public async Task BorrarProductoConStockNegativo_SeNiega() {
		await using var ctx = Ctx(nameof(BorrarProductoConStockNegativo_SeNiega));
		await SembrarAsync(ctx, stock: -2);

		Assert.IsType<ConflictObjectResult>(await Controlador(ctx).Delete(Producto));
	}

	[Fact] // Y para una BODEGA, que es el caso más ancho: se lleva por delante todo su inventario
	public async Task BorrarBodegaConExistencias_SeNiega() {
		await using var ctx = Ctx(nameof(BorrarBodegaConExistencias_SeNiega));
		await SembrarAsync(ctx, stock: 9);
		var bodegas = new WarehousesController(ctx, NullLogger<WarehousesController>.Instance);
		bodegas.ControllerContext = new ControllerContext {
			HttpContext = new DefaultHttpContext {
				User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("tenant_id", Tenant) }, "prueba")),
			},
		};

		var r = await bodegas.Delete(Bodega);

		var conflicto = Assert.IsType<ConflictObjectResult>(r);
		var mensaje = conflicto.Value!.GetType().GetProperty("error")!.GetValue(conflicto.Value)!.ToString()!;
		Assert.Contains("PRINCIPAL", mensaje);
		Assert.Contains("9 unidades", mensaje);

		var w = await ctx.Warehouses.IgnoreQueryFilters().SingleAsync(x => x.Id == Bodega);
		Assert.False(w.IsDeleted);
	}

	// ── 3. Proveedores con órdenes abiertas y clientes con saldo ──

	private static readonly Guid Proveedor = Guid.NewGuid();
	private static readonly Guid Cliente = Guid.NewGuid();

	private static ControllerContext ContextoDePrueba() => new() {
		HttpContext = new DefaultHttpContext {
			User = new ClaimsPrincipal(new ClaimsIdentity(new[] {
				new Claim("tenant_id", Tenant), new Claim(ClaimTypes.Name, "prueba"),
			}, "prueba")),
		},
	};

	private static async Task SembrarOrdenAsync(ApplicationDbContext ctx, PurchaseOrderStatus estado, string doc) {
		ctx.Suppliers.Add(new Supplier { Id = Proveedor, TenantId = Tenant, Name = "PROVEEDOR UNO", CreatedBy = "seed" });
		ctx.PurchaseOrders.Add(new PurchaseOrder {
			TenantId = Tenant, SupplierId = Proveedor, WarehouseId = Bodega,
			DocNumber = doc, Status = estado, Date = new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc),
			CreatedBy = "seed",
		});
		await ctx.SaveChangesAsync();
	}

	[Theory] // Emitida o recibida a medias: todavía espera mercancía
	[InlineData(PurchaseOrderStatus.ISSUED)]
	[InlineData(PurchaseOrderStatus.PARTIAL)]
	public async Task BorrarProveedorConOrdenAbierta_SeNiega(PurchaseOrderStatus estado) {
		await using var ctx = Ctx($"{nameof(BorrarProveedorConOrdenAbierta_SeNiega)}-{estado}");
		await SembrarOrdenAsync(ctx, estado, "PO-2026-000123");
		var c = new SuppliersAdminController(ctx, NullLogger<SuppliersAdminController>.Instance) { ControllerContext = ContextoDePrueba() };

		var r = await c.Delete(Proveedor);

		var conflicto = Assert.IsType<ConflictObjectResult>(r);
		var mensaje = conflicto.Value!.GetType().GetProperty("error")!.GetValue(conflicto.Value)!.ToString()!;
		Assert.Contains("PROVEEDOR UNO", mensaje);
		Assert.Contains("PO-2026-000123", mensaje);
		Assert.Contains("Pendientes por ingresar", mensaje);

		var s = await ctx.Suppliers.IgnoreQueryFilters().SingleAsync(x => x.Id == Proveedor);
		Assert.False(s.IsDeleted);
	}

	[Theory] // Borrador, recibida, cancelada o cerrada: ya no espera nada
	[InlineData(PurchaseOrderStatus.DRAFT)]
	[InlineData(PurchaseOrderStatus.RECEIVED)]
	[InlineData(PurchaseOrderStatus.CANCELLED)]
	[InlineData(PurchaseOrderStatus.CLOSED)]
	public async Task BorrarProveedorSinOrdenesAbiertas_Funciona(PurchaseOrderStatus estado) {
		await using var ctx = Ctx($"{nameof(BorrarProveedorSinOrdenesAbiertas_Funciona)}-{estado}");
		await SembrarOrdenAsync(ctx, estado, "PO-2026-000124");
		var c = new SuppliersAdminController(ctx, NullLogger<SuppliersAdminController>.Instance) { ControllerContext = ContextoDePrueba() };

		Assert.IsType<OkObjectResult>(await c.Delete(Proveedor));
		var s = await ctx.Suppliers.IgnoreQueryFilters().SingleAsync(x => x.Id == Proveedor);
		Assert.True(s.IsDeleted);
	}

	/// <summary>Cliente con una venta confirmada y los pagos indicados.</summary>
	private static async Task SembrarVentaAsync(ApplicationDbContext ctx, decimal total, decimal pagado,
		SalesDocumentStatus estado = SalesDocumentStatus.CONFIRMED) {
		ctx.Customers.Add(new Customer { Id = Cliente, TenantId = Tenant, Name = "CLIENTE UNO", CreatedBy = "seed" });
		var venta = new SalesDocument {
			TenantId = Tenant, CustomerId = Cliente, WarehouseId = Bodega, DocNumber = "SAL-2026-000077",
			Status = estado, Total = total, Date = new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc),
			CreatedBy = "seed",
		};
		ctx.SalesDocuments.Add(venta);
		if (pagado > 0) {
			ctx.SalesPayments.Add(new SalesPayment {
				TenantId = Tenant, SalesDocumentId = venta.Id, Amount = pagado,
				Method = PaymentMethod.CASH, PaymentDate = venta.Date, CreatedBy = "seed",
			});
		}
		await ctx.SaveChangesAsync();
	}

	private static CustomersAdminController ControladorClientes(ApplicationDbContext ctx) =>
		new(ctx, NullLogger<CustomersAdminController>.Instance) { ControllerContext = ContextoDePrueba() };

	[Fact] // Deuda viva: borrarlo la escondería de Ventas y de Cuentas
	public async Task BorrarClienteConSaldoPendiente_SeNiega() {
		await using var ctx = Ctx(nameof(BorrarClienteConSaldoPendiente_SeNiega));
		await SembrarVentaAsync(ctx, total: 100_000, pagado: 40_000);

		var r = await ControladorClientes(ctx).Delete(Cliente);

		var conflicto = Assert.IsType<ConflictObjectResult>(r);
		var mensaje = conflicto.Value!.GetType().GetProperty("error")!.GetValue(conflicto.Value)!.ToString()!;
		Assert.Contains("CLIENTE UNO", mensaje);
		Assert.Contains("SAL-2026-000077", mensaje);
		Assert.Contains("60.000", mensaje); // el saldo, no el total

		var cli = await ctx.Customers.IgnoreQueryFilters().SingleAsync(x => x.Id == Cliente);
		Assert.False(cli.IsDeleted);
	}

	[Fact] // Todo cobrado: no hay deuda que esconder
	public async Task BorrarClienteConVentasPagadas_Funciona() {
		await using var ctx = Ctx(nameof(BorrarClienteConVentasPagadas_Funciona));
		await SembrarVentaAsync(ctx, total: 100_000, pagado: 100_000);

		Assert.IsType<OkObjectResult>(await ControladorClientes(ctx).Delete(Cliente));
	}

	[Fact] // Una venta ANULADA no cobra nada: no bloquea
	public async Task BorrarClienteConVentaAnulada_Funciona() {
		await using var ctx = Ctx(nameof(BorrarClienteConVentaAnulada_Funciona));
		await SembrarVentaAsync(ctx, total: 100_000, pagado: 0, estado: SalesDocumentStatus.VOIDED);

		Assert.IsType<OkObjectResult>(await ControladorClientes(ctx).Delete(Cliente));
	}

	[Fact] // Lo mismo para una presentación suelta
	public async Task BorrarPresentacionConExistencias_SeNiega() {
		await using var ctx = Ctx(nameof(BorrarPresentacionConExistencias_SeNiega));
		await SembrarAsync(ctx, stock: 4);

		var r = await Controlador(ctx).DeletePresentation(Producto, Presentacion);

		var conflicto = Assert.IsType<ConflictObjectResult>(r);
		var mensaje = conflicto.Value!.GetType().GetProperty("error")!.GetValue(conflicto.Value)!.ToString()!;
		Assert.Contains("Esta presentación tiene", mensaje);
		Assert.Contains("4 unidades", mensaje);

		var pres = await ctx.ProductPresentations.IgnoreQueryFilters().SingleAsync(x => x.Id == Presentacion);
		Assert.False(pres.IsDeleted);
	}
}
