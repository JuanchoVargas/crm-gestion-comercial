using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Infrastructure;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using Nemedi.CRM.Infrastructure.Data;
using DevExtreme.AspNet.Data;
using System.Security.Claims;

namespace Nemedi.CRM.Api.Controllers.Admin;

/// <summary>
/// Sprint 4 — PEDIDOS (spec §5.8): PENDIENTE→DESPACHADO→ENTREGADO→CERRADO
/// (+ANULADO solo desde PENDIENTE). Nacen de una cotización aprobada con el
/// precio CONGELADO (jamás se re-resuelve) y la ruta heredada del cliente.
/// DESPACHAR genera la SALIDA (SalesDocument CONFIRMED): movimiento OUT por el
/// flujo header/lines contra la bodega elegida, tipo de entrega
/// MOSTRADOR/DOMICILIO, costo VIGENTE al momento del despacho
/// (ICostResolutionService) y utilidad por línea y documento. La salida queda
/// con Total listo como gancho para caja (spec §5.10, pendiente de decisiones
/// del cliente). Fuera del piloto.
/// </summary>
[ApiController]
[Route("api/v1/admin/sales-orders")]
[Authorize(Policy = "AdminOnly")]
public class SalesOrdersController : ControllerBase {
	private readonly ApplicationDbContext _db;
	private readonly ICostResolutionService _costs;
	private readonly IInventoryMovementService _movementService;
	private readonly ILogger<SalesOrdersController> _logger;

	public SalesOrdersController(ApplicationDbContext db, ICostResolutionService costs,
		IInventoryMovementService movementService, ILogger<SalesOrdersController> logger) {
		_db = db;
		_costs = costs;
		_movementService = movementService;
		_logger = logger;
	}

	private string GetUserName() => User.GetUserName();

	public record DispatchRequest(Guid WarehouseId, Guid SellerId, DeliveryType DeliveryType, bool AllowInsufficientStock = false, DateTime? Date = null, string? Notes = null);

	// ── Grid ──

	[HttpPost("dx")]
	public async Task<IActionResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions) {
		var projected = _db.SalesOrders.AsNoTracking().Select(so => new {
			id = so.Id,
			docNumber = so.DocNumber,
			date = so.Date,
			customerId = so.CustomerId,
			customerName = so.Customer.Name,
			quoteDocNumber = so.Quote.DocNumber,
			route = so.Route,
			status = so.Status,
			total = so.Total,
			salesDocumentId = so.SalesDocumentId,
			salesDocNumber = so.SalesDocument != null ? so.SalesDocument.DocNumber : null,
			deliveryType = so.SalesDocument != null ? so.SalesDocument.DeliveryType : null,
			notes = so.Notes,
			createdAt = so.CreatedAt,
			codeSort = so.DocNumber ?? "ZZZZZZZ"
		});

		DxDefaults.EnsureDefaultSort(loadOptions, "codeSort");
		loadOptions.RequireTotalCount = true;
		return Ok(await DataSourceLoader.LoadAsync(projected, loadOptions));
	}

	[HttpGet("{id:guid}")]
	public async Task<IActionResult> GetById(Guid id) {
		var so = await _db.SalesOrders.AsNoTracking()
			.Where(x => x.Id == id)
			.Select(x => new {
				id = x.Id,
				docNumber = x.DocNumber,
				date = x.Date,
				customerId = x.CustomerId,
				customerName = x.Customer.Name,
				quoteId = x.QuoteId,
				quoteDocNumber = x.Quote.DocNumber,
				route = x.Route,
				status = x.Status,
				subtotal = x.Subtotal,
				total = x.Total,
				notes = x.Notes,
				salesDocumentId = x.SalesDocumentId,
				salesDocNumber = x.SalesDocument != null ? x.SalesDocument.DocNumber : null,
				deliveryType = x.SalesDocument != null ? x.SalesDocument.DeliveryType : null,
				lines = x.Lines.Where(l => !l.IsDeleted).Select(l => new {
					id = l.Id,
					productId = l.ProductId,
					productName = l.Product.Name,
					brandName = l.Product.Brand != null ? l.Product.Brand.Name : null,
					productPresentationId = l.ProductPresentationId,
					presentationName = l.ProductPresentation.BrandPresentation.DisplayName,
					quantity = l.Quantity,
					unitPrice = l.UnitPrice,     // snapshot congelado de la cotización
					lineTotal = l.LineTotal,
					priceLevel = l.PriceLevel,
					priceFormula = l.PriceFormula
				}).ToList()
			})
			.FirstOrDefaultAsync();

		if (so == null) return NotFound(new { error = "Pedido no encontrado." });
		return Ok(so);
	}

	// ── DESPACHAR (PENDIENTE → DESPACHADO): genera la SALIDA ──

	[HttpPost("{id:guid}/dispatch")]
	public async Task<IActionResult> Dispatch(Guid id, [FromBody] DispatchRequest req) {
		var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
		var userName = GetUserName();

		var order = await _db.SalesOrders
			.Include(o => o.Lines.Where(l => !l.IsDeleted))
			.FirstOrDefaultAsync(o => o.Id == id);
		if (order == null) return NotFound(new { error = "Pedido no encontrado." });
		if (order.Status != SalesOrderStatus.PENDING)
			return BadRequest(new { error = "Solo se puede despachar un pedido PENDIENTE." });
		if (!order.Lines.Any())
			return BadRequest(new { error = "El pedido no tiene líneas." });
		var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == req.WarehouseId && w.IsActive);
		if (warehouse == null) return BadRequest(new { error = "Bodega no encontrada o inactiva." });

		// Bloque 2 — vendedor de la salida (entidad Seller; ya no del login)
		var seller = await _db.Sellers.FirstOrDefaultAsync(s => s.Id == req.SellerId && s.IsActive);
		if (seller == null) return BadRequest(new { error = "Vendedor no encontrado o inactivo." });

		// Bloque 2 — validar stock disponible ANTES de despachar (bloquea salvo
		// autorización explícita, misma regla que la venta directa de mostrador).
		var stockErrors = new List<object>();
		foreach (var line in order.Lines) {
			var available = await GetAvailableStockAsync(req.WarehouseId, line.ProductId, line.ProductPresentationId);
			if (line.Quantity > available)
				stockErrors.Add(new {
					productId = line.ProductId,
					productPresentationId = line.ProductPresentationId,
					requested = line.Quantity,
					available,
					error = $"Stock insuficiente: se piden {line.Quantity:N0} y hay {available:N0} disponibles."
				});
		}
		if (stockErrors.Count > 0 && !req.AllowInsufficientStock)
			return BadRequest(new { error = "Stock insuficiente para una o más líneas.", canAuthorize = true, stockErrors });

		var isRelational = _db.Database.IsRelational();
		await using var tx = isRelational ? await _db.Database.BeginTransactionAsync() : null;
		try {
			var now = req.Date ?? DateTime.UtcNow;

			// 1. La SALIDA nace CONFIRMED con los precios CONGELADOS del pedido
			//    (jamás se re-resuelven) y el costo VIGENTE al despacho.
			var notes = req.Notes ?? $"Salida del pedido {order.DocNumber}";
			if (stockErrors.Count > 0 && req.AllowInsufficientStock)
				notes = $"{notes} | Despacho autorizado sin stock suficiente por {userName} el {now:yyyy-MM-dd HH:mm}";
			var salida = new SalesDocument {
				TenantId = tenantId,
				DocNumber = await DocNumbers.NextAsync(_db, tenantId, "SAL"),
				CustomerId = order.CustomerId,
				WarehouseId = req.WarehouseId,
				OrderId = order.Id,
				DeliveryType = req.DeliveryType,
				SellerId = seller.Id,
				SellerName = seller.Name,
				Status = SalesDocumentStatus.CONFIRMED,
				PaymentStatus = PaymentStatus.PENDING,   // gancho para caja (spec §5.10)
				Date = now,
				Notes = notes,
				CreatedBy = userName
			};

			var movementLines = new List<CreateMovementLineCommand>();
			decimal subtotal = 0, costoTotal = 0;
			var utilidadLineas = new List<object>();

			foreach (var line in order.Lines) {
				// Costo vigente al momento del despacho — punto único de costos
				var cost = await _costs.GetCurrentAsync(line.ProductId, line.ProductPresentationId);
				var unitCost = cost != null
					? (cost.StandardCost > 0 ? cost.StandardCost : (cost.LastPurchaseCost ?? 0m))
					: 0m;

				salida.Lines.Add(new SalesDocumentLine {
					ProductId = line.ProductId,
					ProductPresentationId = line.ProductPresentationId,
					Quantity = line.Quantity,
					UnitPrice = line.UnitPrice,          // congelado en la cotización (jamás se re-resuelve)
					// Rastro del descuento: el precio de lista resuelto en la cotización
					// (si hubo descuento manual en la línea) o el propio precio si no.
					// Lo consume el Resumen Diario (por vendedor/marca).
					ListUnitPrice = line.ListUnitPrice ?? line.UnitPrice,
					UnitCost = unitCost,                 // vigente al despacho
					LineTotal = line.LineTotal,
					PriceListId = line.PriceListId
				});

				subtotal += line.LineTotal;
				costoTotal += unitCost * line.Quantity;
				utilidadLineas.Add(new {
					productId = line.ProductId,
					productPresentationId = line.ProductPresentationId,
					quantity = line.Quantity,
					unitPrice = line.UnitPrice,
					unitCost,
					ventaLinea = line.LineTotal,
					costoLinea = unitCost * line.Quantity,
					utilidad = line.LineTotal - unitCost * line.Quantity
				});

				movementLines.Add(new CreateMovementLineCommand {
					ProductId = line.ProductId,
					ProductPresentationId = line.ProductPresentationId,
					Quantity = line.Quantity,
					UnitCost = unitCost
				});
			}

			salida.Subtotal = subtotal;
			salida.Tax = 0;
			salida.Total = subtotal;
			_db.SalesDocuments.Add(salida);

			// 2. Movimiento OUT (flujo header/lines existente) contra la bodega elegida
			var movResult = await _movementService.CreateMovementAsync(new CreateMovementCommand {
				TenantId = tenantId,
				UserName = userName,
				Date = now,
				Type = InventoryMovementType.OUT,
				WarehouseId = req.WarehouseId,
				Reason = $"Despacho pedido {order.DocNumber} ({req.DeliveryType})",
				ReferenceType = "SALES_ORDER",
				ReferenceId = salida.DocNumber,
				Lines = movementLines
			});

			// 3. Transición del pedido
			order.Status = SalesOrderStatus.DISPATCHED;
			order.SalesDocumentId = salida.Id;
			order.UpdatedAt = DateTime.UtcNow;
			order.UpdatedBy = userName;

			await _db.SaveChangesAsync();
			if (tx != null) await tx.CommitAsync();

			var utilidad = subtotal - costoTotal;
			return Ok(new {
				id = order.Id,
				status = order.Status,
				salesDocumentId = salida.Id,
				salesDocNumber = salida.DocNumber,
				deliveryType = salida.DeliveryType,
				movementId = movResult.MovementId,
				wasNegative = movResult.WasNegative,
				// Valorización (spec §5.9): utilidad por línea y por documento
				ventaTotal = subtotal,
				costoTotal,
				utilidad,
				margen = subtotal != 0 ? Math.Round(utilidad / subtotal * 100, 2) : 0,
				lineas = utilidadLineas
			});
		} catch (Exception ex) {
			if (tx != null) await tx.RollbackAsync();
			_logger.LogError(ex, "Error al despachar pedido {Id}", id);
			return StatusCode(500, new { error = "Error interno al despachar el pedido." });
		}
	}

	// ── Transiciones simples ──

	[HttpPost("{id:guid}/deliver")]
	public async Task<IActionResult> Deliver(Guid id) => await Transition(id,
		from: SalesOrderStatus.DISPATCHED, to: SalesOrderStatus.DELIVERED,
		error: "Solo se puede marcar ENTREGADO un pedido DESPACHADO.");

	[HttpPost("{id:guid}/close")]
	public async Task<IActionResult> Close(Guid id) => await Transition(id,
		from: SalesOrderStatus.DELIVERED, to: SalesOrderStatus.CLOSED,
		error: "Solo se puede CERRAR un pedido ENTREGADO.");

	[HttpPost("{id:guid}/cancel")]
	public async Task<IActionResult> Cancel(Guid id) => await Transition(id,
		from: SalesOrderStatus.PENDING, to: SalesOrderStatus.CANCELLED,
		error: "Solo se puede ANULAR un pedido PENDIENTE (un despacho ya movió inventario).");

	private async Task<IActionResult> Transition(Guid id, SalesOrderStatus from, SalesOrderStatus to, string error) {
		var order = await _db.SalesOrders.FirstOrDefaultAsync(o => o.Id == id);
		if (order == null) return NotFound(new { error = "Pedido no encontrado." });
		if (order.Status != from) return BadRequest(new { error });

		order.Status = to;
		order.UpdatedAt = DateTime.UtcNow;
		order.UpdatedBy = GetUserName();
		await _db.SaveChangesAsync();
		return Ok(new { id = order.Id, status = order.Status });
	}

	// Bloque 2 — stock disponible de un producto/presentación en una bodega
	// (misma regla que la venta directa; filtro global de tenant + IsDeleted aplica).
	private async Task<decimal> GetAvailableStockAsync(Guid warehouseId, Guid productId, Guid productPresentationId) {
		var qty = await _db.InventoryItems
			.AsNoTracking()
			.Where(i => i.WarehouseId == warehouseId
				&& i.ProductId == productId
				&& i.ProductPresentationId == productPresentationId)
			.Select(i => (decimal?)i.Quantity)
			.FirstOrDefaultAsync();
		return qty ?? 0m;
	}
}
