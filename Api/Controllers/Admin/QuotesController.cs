using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Infrastructure;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using Nemedi.CRM.Infrastructure.Data;
using DevExtreme.AspNet.Data;

namespace Nemedi.CRM.Api.Controllers.Admin;

/// <summary>
/// Sprint 4 — COTIZACIONES (spec §5.7): BORRADOR→ENVIADA→APROBADA (+RECHAZADA).
/// El precio de cada línea resuelve por IPriceResolutionService con el CLIENTE
/// (lista efectiva cliente×marca, regla dura: sin lista = línea imposible).
/// La vista previa resuelve al vuelo SIN persistir; al APROBAR el precio queda
/// CONGELADO en la línea (snapshot con desglose) y se GENERA el pedido con las
/// líneas copiadas y la ruta heredada del cliente. Numeración COT-año-######
/// al enviar. Fuera del piloto (no está en el allowlist).
/// </summary>
[ApiController]
[Route("api/v1/admin/quotes")]
[Authorize(Policy = "AdminOnly")]
public class QuotesController : ControllerBase {
	private readonly ApplicationDbContext _db;
	private readonly IPriceResolutionService _prices;
	private readonly ILogger<QuotesController> _logger;

	public QuotesController(ApplicationDbContext db, IPriceResolutionService prices, ILogger<QuotesController> logger) {
		_db = db;
		_prices = prices;
		_logger = logger;
	}

	private string GetUserName() => User.GetUserName();

	// ── DTOs ──

	// UnitPrice + PriceEdited = precio COTIZADO editable de la línea (REQ Andrés).
	public record QuoteLineRequest(Guid ProductId, Guid ProductPresentationId, decimal Quantity, decimal? UnitPrice = null, bool PriceEdited = false);
	// PriceListId = lista ELEGIDA para toda la cotización (opcional; NULL = lista del cliente).
	public record UpsertQuoteRequest(DateTime Date, Guid CustomerId, Guid? PriceListId, DateTime? ValidUntil, string? Notes, List<QuoteLineRequest> Lines);

	// ── Grid ──

	[HttpPost("dx")]
	public async Task<IActionResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions) {
		var projected = _db.Quotes.AsNoTracking().Select(q => new {
			id = q.Id,
			docNumber = q.DocNumber,
			date = q.Date,
			validUntil = q.ValidUntil,
			customerId = q.CustomerId,
			customerName = q.Customer.Name,
			status = q.Status,
			total = q.Total,
			orderId = q.OrderId,
			orderDocNumber = q.Order != null ? q.Order.DocNumber : null,
			notes = q.Notes,
			createdAt = q.CreatedAt,
			createdBy = q.CreatedBy,
			// Orden por código de documento (borradores sin número al final)
			codeSort = q.DocNumber ?? "ZZZZZZZ"
		});

		DxDefaults.EnsureDefaultSort(loadOptions, "codeSort");
		loadOptions.RequireTotalCount = true;
		return Ok(await DataSourceLoader.LoadAsync(projected, loadOptions));
	}

	[HttpGet("{id:guid}")]
	public async Task<IActionResult> GetById(Guid id) {
		var q = await _db.Quotes.AsNoTracking()
			.Where(x => x.Id == id)
			.Select(x => new {
				id = x.Id,
				docNumber = x.DocNumber,
				date = x.Date,
				validUntil = x.ValidUntil,
				customerId = x.CustomerId,
				customerName = x.Customer.Name,
				// Lista de cabecera elegida (REQ2) + su nombre (trazabilidad)
				priceListId = x.PriceListId,
				priceListName = x.PriceList != null ? x.PriceList.Name : null,
				status = x.Status,
				subtotal = x.Subtotal,
				total = x.Total,
				notes = x.Notes,
				orderId = x.OrderId,
				orderDocNumber = x.Order != null ? x.Order.DocNumber : null,
				lines = x.Lines.Where(l => !l.IsDeleted).Select(l => new {
					id = l.Id,
					productId = l.ProductId,
					productName = l.Product.Name,
					brandName = l.Product.Brand != null ? l.Product.Brand.Name : null,
					productPresentationId = l.ProductPresentationId,
					presentationName = l.ProductPresentation.BrandPresentation.DisplayName,
					quantity = l.Quantity,
					// Precio cotizado (editable) + lista resuelta + si fue editado
					unitPrice = l.UnitPrice,
					listUnitPrice = l.ListUnitPrice,
					isPriceEdited = l.IsPriceEdited,
					lineTotal = l.LineTotal,
					priceListId = l.PriceListId,
					priceLevel = l.PriceLevel,
					priceFormula = l.PriceFormula
				}).ToList()
			})
			.FirstOrDefaultAsync();

		if (q == null) return NotFound(new { error = "Cotización no encontrada." });
		return Ok(q);
	}

	// ── CRUD de borrador ──

	[HttpPost]
	public async Task<IActionResult> Create([FromBody] UpsertQuoteRequest req) {
		var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
		if (string.IsNullOrWhiteSpace(tenantId)) return Unauthorized();

		var error = await ValidateAsync(req);
		if (error != null) return BadRequest(new { error });

		var quote = new Quote {
			TenantId = tenantId,
			Date = req.Date,
			CustomerId = req.CustomerId,
			PriceListId = req.PriceListId,
			ValidUntil = req.ValidUntil,
			Notes = req.Notes,
			Status = QuoteStatus.DRAFT,
			CreatedBy = GetUserName()
		};
		foreach (var l in req.Lines) {
			quote.Lines.Add(new QuoteLine {
				ProductId = l.ProductId,
				ProductPresentationId = l.ProductPresentationId,
				Quantity = l.Quantity,
				// Precio cotizado editable (REQ1): se guarda si viene editado
				UnitPrice = l.PriceEdited ? l.UnitPrice : null,
				IsPriceEdited = l.PriceEdited && l.UnitPrice.HasValue
			});
		}

		_db.Quotes.Add(quote);
		await _db.SaveChangesAsync();
		return CreatedAtAction(nameof(GetById), new { id = quote.Id }, new { id = quote.Id });
	}

	[HttpPut("{id:guid}")]
	public async Task<IActionResult> Update(Guid id, [FromBody] UpsertQuoteRequest req) {
		var quote = await _db.Quotes.Include(q => q.Lines).FirstOrDefaultAsync(q => q.Id == id);
		if (quote == null) return NotFound(new { error = "Cotización no encontrada." });
		if (quote.Status != QuoteStatus.DRAFT)
			return BadRequest(new { error = "Solo se pueden editar cotizaciones en BORRADOR." });

		var error = await ValidateAsync(req);
		if (error != null) return BadRequest(new { error });

		quote.Date = req.Date;
		quote.CustomerId = req.CustomerId;
		quote.PriceListId = req.PriceListId;
		quote.ValidUntil = req.ValidUntil;
		quote.Notes = req.Notes;
		quote.UpdatedAt = DateTime.UtcNow;
		quote.UpdatedBy = GetUserName();

		foreach (var l in quote.Lines) l.IsDeleted = true;
		foreach (var l in req.Lines) {
			_db.QuoteLines.Add(new QuoteLine {
				QuoteId = quote.Id,
				ProductId = l.ProductId,
				ProductPresentationId = l.ProductPresentationId,
				Quantity = l.Quantity,
				UnitPrice = l.PriceEdited ? l.UnitPrice : null,
				IsPriceEdited = l.PriceEdited && l.UnitPrice.HasValue
			});
		}

		await _db.SaveChangesAsync();
		return Ok(new { id = quote.Id });
	}

	[HttpDelete("{id:guid}")]
	public async Task<IActionResult> Delete(Guid id) {
		var quote = await _db.Quotes.FirstOrDefaultAsync(q => q.Id == id);
		if (quote == null) return NotFound(new { error = "Cotización no encontrada." });
		if (quote.Status != QuoteStatus.DRAFT)
			return BadRequest(new { error = quote.Status switch {
				QuoteStatus.SENT => "Esta cotización ya fue enviada. Use Rechazar para cerrarla; no se puede eliminar.",
				QuoteStatus.APPROVED => "Esta cotización ya fue aprobada y generó un pedido. Anule el pedido si corresponde; la cotización no se puede eliminar.",
				_ => "Esta cotización ya fue rechazada y queda como histórico; no se puede eliminar." } });

		quote.IsDeleted = true;
		quote.UpdatedAt = DateTime.UtcNow;
		quote.UpdatedBy = GetUserName();
		await _db.SaveChangesAsync();
		return Ok(new { id = quote.Id, deleted = true });
	}

	// ── Vista previa de precios (al vuelo, sin persistir) ──

	[HttpPost("{id:guid}/preview-prices")]
	public async Task<IActionResult> PreviewPrices(Guid id) {
		var quote = await _db.Quotes.AsNoTracking()
			.Include(q => q.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Product)
			.Include(q => q.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.ProductPresentation).ThenInclude(pp => pp.BrandPresentation)
			.FirstOrDefaultAsync(q => q.Id == id);
		if (quote == null) return NotFound(new { error = "Cotización no encontrada." });

		var rows = new List<object>();
		decimal subtotal = 0;
		var errores = 0;
		foreach (var line in quote.Lines) {
			try {
				// REQ2: resolver con la lista de cabecera si se eligió, si no la del cliente
				var r = await ResolveLineAsync(line.ProductPresentationId, quote.PriceListId, quote.CustomerId);
				// REQ1: el precio cotizado por defecto = lista; si la línea fue editada, se respeta
				var charged = line.IsPriceEdited && line.UnitPrice.HasValue ? line.UnitPrice.Value : r.FinalPrice;
				var lineTotal = charged * line.Quantity;
				subtotal += lineTotal;
				rows.Add(new {
					lineId = line.Id,
					productName = line.Product?.Name,
					presentationName = line.ProductPresentation?.BrandPresentation?.DisplayName,
					quantity = line.Quantity,
					found = true,
					listUnitPrice = r.FinalPrice,        // precio de lista (referencia)
					unitPrice = charged,                 // precio cotizado (editable)
					isPriceEdited = line.IsPriceEdited,
					descuento = Math.Max(0, r.FinalPrice - charged) * line.Quantity,
					lineTotal,
					priceListName = r.PriceListName,
					level = r.Level.ToString(),
					formula = r.Formula,
					error = (string?)null
				});
			} catch (PriceResolutionException ex) {
				errores++;
				rows.Add(new {
					lineId = line.Id,
					productName = line.Product?.Name,
					presentationName = line.ProductPresentation?.BrandPresentation?.DisplayName,
					quantity = line.Quantity,
					found = false,
					listUnitPrice = (decimal?)null,
					unitPrice = (decimal?)null,
					isPriceEdited = line.IsPriceEdited,
					descuento = (decimal?)null,
					lineTotal = (decimal?)null,
					priceListName = (string?)null,
					level = (string?)null,
					formula = (string?)null,
					error = ex.Message
				});
			}
		}

		return Ok(new { lines = rows, subtotal, total = subtotal, errores, priceListId = quote.PriceListId });
	}

	// ── Transiciones ──

	[HttpPost("{id:guid}/send")]
	public async Task<IActionResult> Send(Guid id) {
		var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
		var quote = await _db.Quotes.Include(q => q.Lines.Where(l => !l.IsDeleted)).FirstOrDefaultAsync(q => q.Id == id);
		if (quote == null) return NotFound(new { error = "Cotización no encontrada." });
		if (quote.Status != QuoteStatus.DRAFT)
			return BadRequest(new { error = "Solo se puede enviar una cotización en BORRADOR." });
		if (!quote.Lines.Any())
			return BadRequest(new { error = "La cotización no tiene líneas." });

		var isRelational = _db.Database.IsRelational();
		await using var tx = isRelational ? await _db.Database.BeginTransactionAsync() : null;

		quote.DocNumber = await NextDocNumberAsync(tenantId, "COT");
		quote.Status = QuoteStatus.SENT;
		quote.UpdatedAt = DateTime.UtcNow;
		quote.UpdatedBy = GetUserName();

		await _db.SaveChangesAsync();
		if (tx != null) await tx.CommitAsync();
		return Ok(new { id = quote.Id, docNumber = quote.DocNumber, status = quote.Status });
	}

	[HttpPost("{id:guid}/reject")]
	public async Task<IActionResult> Reject(Guid id) {
		var quote = await _db.Quotes.FirstOrDefaultAsync(q => q.Id == id);
		if (quote == null) return NotFound(new { error = "Cotización no encontrada." });
		if (quote.Status != QuoteStatus.DRAFT && quote.Status != QuoteStatus.SENT)
			return BadRequest(new { error = "Solo se puede rechazar una cotización en BORRADOR o ENVIADA." });

		quote.Status = QuoteStatus.REJECTED;
		quote.UpdatedAt = DateTime.UtcNow;
		quote.UpdatedBy = GetUserName();
		await _db.SaveChangesAsync();
		return Ok(new { id = quote.Id, status = quote.Status });
	}

	/// <summary>
	/// APROBAR (spec: APROBADA→PEDIDO): congela el precio de cada línea
	/// (snapshot del motor con desglose — jamás se re-resuelve después) y
	/// GENERA el pedido con las líneas copiadas y la ruta del cliente.
	/// Regla dura: cliente sin lista para la marca = 400 con detalle por línea.
	/// </summary>
	[HttpPost("{id:guid}/approve")]
	public async Task<IActionResult> Approve(Guid id) {
		var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
		var userName = GetUserName();

		var quote = await _db.Quotes
			.Include(q => q.Lines.Where(l => !l.IsDeleted)).ThenInclude(l => l.Product)
			.Include(q => q.Customer)
			.FirstOrDefaultAsync(q => q.Id == id);
		if (quote == null) return NotFound(new { error = "Cotización no encontrada." });
		if (quote.Status != QuoteStatus.SENT)
			return BadRequest(new { error = "Solo se puede aprobar una cotización ENVIADA." });
		if (!quote.Lines.Any())
			return BadRequest(new { error = "La cotización no tiene líneas." });

		var isRelational = _db.Database.IsRelational();
		await using var tx = isRelational ? await _db.Database.BeginTransactionAsync() : null;
		try {
			// 1. Congelar precios por el motor (regla dura, error claro por línea).
			//    Jerarquía (REQ1+REQ2): precio editado de línea > lista de cabecera > lista del cliente.
			var errores = new List<object>();
			decimal subtotal = 0;
			foreach (var line in quote.Lines) {
				try {
					var r = await ResolveLineAsync(line.ProductPresentationId, quote.PriceListId, quote.CustomerId);
					var charged = line.IsPriceEdited && line.UnitPrice.HasValue ? line.UnitPrice.Value : r.FinalPrice;
					line.ListUnitPrice = r.FinalPrice;       // lista resuelta (rastro del descuento)
					line.UnitPrice = charged;                // cotizado congelado
					line.LineTotal = charged * line.Quantity;
					line.PriceListId = r.PriceListId;
					line.PriceLevel = r.Level.ToString();
					line.PriceFormula = r.Formula;
					subtotal += line.LineTotal.Value;
				} catch (PriceResolutionException ex) {
					errores.Add(new { productName = line.Product?.Name, productPresentationId = line.ProductPresentationId, error = ex.Message });
				}
			}
			if (errores.Count > 0) {
				if (tx != null) await tx.RollbackAsync();
				return BadRequest(new { error = "No se pudo resolver el precio de una o más líneas.", details = errores });
			}

			quote.Subtotal = subtotal;
			quote.Total = subtotal;

			// 2. Generar el pedido (líneas COPIADAS con el snapshot; ruta del cliente)
			var order = new SalesOrder {
				TenantId = tenantId,
				DocNumber = await NextDocNumberAsync(tenantId, "PED"),
				QuoteId = quote.Id,
				CustomerId = quote.CustomerId,
				Status = SalesOrderStatus.PENDING,
				Date = DateTime.UtcNow,
				Route = quote.Customer.Route,   // heredada (spec §5.11)
				Subtotal = subtotal,
				Total = subtotal,
				Notes = quote.Notes,
				CreatedBy = userName
			};
			foreach (var line in quote.Lines) {
				order.Lines.Add(new SalesOrderLine {
					ProductId = line.ProductId,
					ProductPresentationId = line.ProductPresentationId,
					Quantity = line.Quantity,
					UnitPrice = line.UnitPrice!.Value,
					ListUnitPrice = line.ListUnitPrice,   // rastro del descuento hacia la salida
					LineTotal = line.LineTotal!.Value,
					PriceListId = line.PriceListId,
					PriceLevel = line.PriceLevel,
					PriceFormula = line.PriceFormula
				});
			}
			_db.SalesOrders.Add(order);

			quote.Status = QuoteStatus.APPROVED;
			quote.OrderId = order.Id;
			quote.UpdatedAt = DateTime.UtcNow;
			quote.UpdatedBy = userName;

			await _db.SaveChangesAsync();
			if (tx != null) await tx.CommitAsync();

			return Ok(new {
				id = quote.Id,
				status = quote.Status,
				orderId = order.Id,
				orderDocNumber = order.DocNumber,
				route = order.Route,
				total = order.Total
			});
		} catch (Exception ex) when (ex is not PriceResolutionException) {
			if (tx != null) await tx.RollbackAsync();
			_logger.LogError(ex, "Error al aprobar cotización {Id}", id);
			return StatusCode(500, new { error = "Error interno al aprobar la cotización." });
		}
	}

	// ── Resolver precios de líneas al vuelo (para el form: recalcular al cambiar
	//    la lista de cabecera o el cliente, sin guardar). REQ1/REQ2. ──
	public record ResolveLineReq(Guid ProductPresentationId, decimal Quantity);

	[HttpPost("resolve-lines")]
	public async Task<IActionResult> ResolveLines([FromQuery] Guid customerId, [FromQuery] Guid? priceListId, [FromBody] List<ResolveLineReq> lines) {
		if (!await _db.Customers.AnyAsync(c => c.Id == customerId && c.IsActive))
			return BadRequest(new { error = "Cliente no encontrado o inactivo." });
		if (priceListId.HasValue && !await _db.PriceLists.AnyAsync(pl => pl.Id == priceListId.Value && pl.IsActive))
			return BadRequest(new { error = "La lista de precios elegida no existe o está inactiva." });

		var rows = new List<object>();
		foreach (var l in lines ?? new List<ResolveLineReq>()) {
			try {
				var r = await ResolveLineAsync(l.ProductPresentationId, priceListId, customerId);
				rows.Add(new { productPresentationId = l.ProductPresentationId, found = true, listUnitPrice = r.FinalPrice, priceListName = r.PriceListName, error = (string?)null });
			} catch (PriceResolutionException ex) {
				rows.Add(new { productPresentationId = l.ProductPresentationId, found = false, listUnitPrice = (decimal?)null, priceListName = (string?)null, error = ex.Message });
			}
		}
		return Ok(new { rows });
	}

	// 2026-09-01 (Bloque 4): la importación de líneas por Excel (import-template /
	// import-lines) se retiró: el formulario de cotización agrega líneas solo con el
	// buscador único. Nada más consumía esos endpoints (verificado con grep).

	// ── Helpers ──

	private async Task<string?> ValidateAsync(UpsertQuoteRequest req) {
		if (req.Lines == null || req.Lines.Count == 0) return "Debe agregar al menos una línea.";
		if (req.Lines.Any(l => l.Quantity <= 0)) return "Todas las líneas deben tener cantidad mayor a 0.";
		if (!await _db.Customers.AnyAsync(c => c.Id == req.CustomerId && c.IsActive))
			return "Cliente no encontrado o inactivo.";
		if (req.PriceListId.HasValue && !await _db.PriceLists.AnyAsync(pl => pl.Id == req.PriceListId.Value && pl.IsActive))
			return "La lista de precios elegida no existe o está inactiva.";
		return null;
	}

	// Punto ÚNICO de resolución de la línea (jerarquía REQ2): si la cotización
	// eligió una lista de cabecera, TODAS las líneas se resuelven con ESA lista;
	// si no, con la lista efectiva del cliente por marca. El precio editado por
	// línea (REQ1) manda sobre ambos y se aplica en el caller.
	private Task<PriceResolutionResult> ResolveLineAsync(Guid productPresentationId, Guid? headerListId, Guid customerId)
		=> headerListId.HasValue
			? _prices.ResolveAsync(productPresentationId, headerListId.Value)
			: _prices.ResolveForCustomerAsync(productPresentationId, customerId);

	private Task<string> NextDocNumberAsync(string tenantId, string docType)
		=> DocNumbers.NextAsync(_db, tenantId, docType);
}
