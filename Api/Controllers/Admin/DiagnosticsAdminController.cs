using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;

namespace Nemedi.CRM.Api.Controllers.Admin;

/// <summary>
/// Bloque 7 (2026-09-01) — diagnóstico SOLO LECTURA de los documentos
/// transaccionales del tenant (ventas, pedidos, cotizaciones, OC, movimientos de
/// inventario, pagos, movimientos de cuenta). Sirve para que el equipo técnico
/// vea qué datos de prueba hay antes de limpiarlos por SQL con
/// los scripts SQL de mantenimiento del proyecto (no incluidos en esta copia).
///
/// A PROPÓSITO no existe un endpoint de borrado de documentos: borrar rompe la
/// trazabilidad (kardex, reversas, idempotencia) que ya está construida y probada.
/// </summary>
[ApiController]
[Route("api/v1/admin/diagnostics")]
[Authorize(Policy = "AdminOnly")]
public class DiagnosticsAdminController : ControllerBase {
	private readonly ApplicationDbContext _db;

	public DiagnosticsAdminController(ApplicationDbContext db) {
		_db = db;
	}

	/// <summary>
	/// GET /api/v1/admin/diagnostics/documents-summary — conteos por tipo y estado.
	/// `total` cuenta los documentos vivos (query filters: tenant + no borrados);
	/// `deleted` cuenta aparte los borrados lógicamente del tenant, que la limpieza
	/// SQL también debe considerar.
	/// </summary>
	[HttpGet("documents-summary")]
	public async Task<IActionResult> DocumentsSummary(CancellationToken ct) {
		var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
		if (string.IsNullOrWhiteSpace(tenantId)) return Unauthorized();

		// ── Ventas / salidas (SAL-) ──
		var salesByStatus = await GroupAsync(_db.SalesDocuments, d => d.Status, ct);
		var salesByPayment = await GroupAsync(_db.SalesDocuments, d => d.PaymentStatus, ct);
		var salesDeleted = await _db.SalesDocuments.IgnoreQueryFilters()
			.CountAsync(d => d.TenantId == tenantId && d.IsDeleted, ct);
		var salesLines = await _db.SalesDocumentLines.IgnoreQueryFilters()
			.CountAsync(l => l.SalesDocument.TenantId == tenantId, ct);

		// ── Pedidos (PED-) ──
		var ordersByStatus = await GroupAsync(_db.SalesOrders, o => o.Status, ct);
		var ordersDeleted = await _db.SalesOrders.IgnoreQueryFilters()
			.CountAsync(o => o.TenantId == tenantId && o.IsDeleted, ct);
		var orderLines = await _db.SalesOrderLines.IgnoreQueryFilters()
			.CountAsync(l => l.SalesOrder.TenantId == tenantId, ct);

		// ── Cotizaciones (COT-) ──
		var quotesByStatus = await GroupAsync(_db.Quotes, q => q.Status, ct);
		var quotesDeleted = await _db.Quotes.IgnoreQueryFilters()
			.CountAsync(q => q.TenantId == tenantId && q.IsDeleted, ct);
		var quoteLines = await _db.QuoteLines.IgnoreQueryFilters()
			.CountAsync(l => l.Quote.TenantId == tenantId, ct);

		// ── Órdenes de compra (PO-) ──
		var poByStatus = await GroupAsync(_db.PurchaseOrders, p => p.Status, ct);
		var poDeleted = await _db.PurchaseOrders.IgnoreQueryFilters()
			.CountAsync(p => p.TenantId == tenantId && p.IsDeleted, ct);
		var poLines = await _db.PurchaseOrderLines.IgnoreQueryFilters()
			.CountAsync(l => l.PurchaseOrder.TenantId == tenantId, ct);

		// ── Movimientos de inventario (kardex) ──
		var movByType = await GroupAsync(_db.InventoryMovements, m => m.Type, ct);
		var movDeleted = await _db.InventoryMovements.IgnoreQueryFilters()
			.CountAsync(m => m.TenantId == tenantId && m.IsDeleted, ct);
		var movLines = await _db.InventoryMovementLines.IgnoreQueryFilters()
			.CountAsync(l => l.Movement.TenantId == tenantId, ct);

		// ── Pagos y cuentas ──
		var paymentsTotal = await _db.SalesPayments.CountAsync(ct);
		var paymentsDeleted = await _db.SalesPayments.IgnoreQueryFilters()
			.CountAsync(p => p.TenantId == tenantId && p.IsDeleted, ct);
		var paymentsAmount = await _db.SalesPayments.SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;
		var accMovByType = await GroupAsync(_db.AccountMovements, m => m.MovementType, ct);
		var accMovDeleted = await _db.AccountMovements.IgnoreQueryFilters()
			.CountAsync(m => m.TenantId == tenantId && m.IsDeleted, ct);
		var accounts = await _db.Accounts.AsNoTracking()
			.OrderBy(a => a.Name)
			.Select(a => new {
				id = a.Id,
				name = a.Name,
				accountType = a.AccountType.ToString(),
				initialBalance = a.InitialBalance,
				currentBalance = a.CurrentBalance,
				movements = a.Movements.Count(m => !m.IsDeleted)
			})
			.ToListAsync(ct);

		// ── Existencias y alertas (derivadas de los movimientos) ──
		var stockRows = await _db.InventoryItems.CountAsync(ct);
		var stockWithQty = await _db.InventoryItems.CountAsync(i => i.Quantity != 0, ct);
		var stockQty = await _db.InventoryItems.SumAsync(i => (decimal?)i.Quantity, ct) ?? 0m;
		var alerts = await _db.StockAlerts.CountAsync(ct);

		// ── Consecutivos (para decidir si se reinician tras la limpieza) ──
		var sequences = await _db.DocumentSequences.AsNoTracking()
			.Where(s => s.TenantId == tenantId)
			.OrderBy(s => s.DocType).ThenBy(s => s.Year)
			.Select(s => new { docType = s.DocType, year = s.Year, lastNumber = s.LastNumber })
			.ToListAsync(ct);

		return Ok(new {
			tenantId,
			generatedAt = DateTime.UtcNow,
			salesDocuments = new {
				total = salesByStatus.Values.Sum(),
				deleted = salesDeleted,
				lines = salesLines,
				byStatus = salesByStatus,
				byPaymentStatus = salesByPayment
			},
			salesOrders = new { total = ordersByStatus.Values.Sum(), deleted = ordersDeleted, lines = orderLines, byStatus = ordersByStatus },
			quotations = new { total = quotesByStatus.Values.Sum(), deleted = quotesDeleted, lines = quoteLines, byStatus = quotesByStatus },
			purchaseOrders = new { total = poByStatus.Values.Sum(), deleted = poDeleted, lines = poLines, byStatus = poByStatus },
			inventoryMovements = new { total = movByType.Values.Sum(), deleted = movDeleted, lines = movLines, byType = movByType },
			payments = new { total = paymentsTotal, deleted = paymentsDeleted, amount = paymentsAmount },
			accountMovements = new { total = accMovByType.Values.Sum(), deleted = accMovDeleted, byType = accMovByType },
			accounts,
			inventory = new { rows = stockRows, rowsWithStock = stockWithQty, totalQuantity = stockQty, stockAlerts = alerts },
			documentSequences = sequences,
			cleanupScript = "script SQL de limpieza de datos de prueba (todos los DELETE comentados; ejecutar a mano, solo en pruebas)"
		});
	}

	/// <summary>Conteo por valor de un enum, como diccionario nombre → cantidad (respeta query filters).</summary>
	private static async Task<Dictionary<string, int>> GroupAsync<T, TKey>(
		IQueryable<T> source,
		System.Linq.Expressions.Expression<Func<T, TKey>> keySelector,
		CancellationToken ct) where TKey : struct, Enum {
		var rows = await source
			.GroupBy(keySelector)
			.Select(g => new { g.Key, Count = g.Count() })
			.ToListAsync(ct);
		return rows.OrderBy(r => r.Key).ToDictionary(r => r.Key.ToString(), r => r.Count);
	}
}
