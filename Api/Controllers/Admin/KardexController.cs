using Nemedi.CRM.Api.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;

namespace Nemedi.CRM.Api.Controllers.Admin;

/// <summary>
/// Kardex: consulta de solo lectura del historial de movimientos de inventario
/// de un producto en una bodega, con saldo acumulado (running balance).
/// No modifica datos de inventario ni movimientos.
/// </summary>
[Authorize(Roles = "SuperAdmin,Admin")]
[ApiController]
[Route("api/v1/admin/kardex")]
public class KardexController : ControllerBase {
    private readonly ApplicationDbContext _db;

    public KardexController(ApplicationDbContext db) {
        _db = db;
    }

    /// <summary>
    /// Obtener Kardex de un producto en una bodega.
    /// Retorna el historial de movimientos con columnas Entrada/Salida y saldo acumulado.
    /// Incluye columnas en unidad base (EntradaBase/SalidaBase/BalanceBase) usando ConversionFactor.
    /// </summary>
    /// <param name="productId">ID del producto (requerido)</param>
    /// <param name="warehouseId">ID de la bodega (requerido)</param>
    /// <param name="from">Fecha inicio del rango (default: primer día del mes actual, UTC)</param>
    /// <param name="to">Fecha fin del rango (default: ahora UTC)</param>
    /// <param name="productPresentationId">
    /// Filtrar por ProductPresentationId específico. Omitir = todas las presentaciones.
    /// </param>
    /// <param name="movementType">Filtrar filas visibles por tipo (IN=0, OUT=1, ADJUST=2, TRANSFER=3, RETURN=4).</param>
    /// <param name="balanceMode">
    /// Modo de cálculo del saldo acumulado (Balance). Valores:
    /// - "real" (default): el saldo incluye TODOS los tipos de movimiento, incluso los ocultos por movementType.
    ///   Útil para ver el stock real en cada punto del tiempo.
    /// - "filtered": el saldo solo incluye los movimientos que pasan el filtro movementType.
    ///   Útil para analizar el impacto aislado de un tipo de movimiento.
    /// Solo tiene efecto cuando se usa movementType. Sin movementType, ambos modos son idénticos.
    /// </param>
    [HttpGet]
    public async Task<IActionResult> Get(
        [FromQuery] Guid productId,
        [FromQuery] Guid warehouseId,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null,
        [FromQuery] Guid? productPresentationId = null,
        [FromQuery] InventoryMovementType? movementType = null,
        [FromQuery] string balanceMode = "real"
    ) {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        // 2026-09-18 (H6): el default es el mes en curso en COLOMBIA (antes: 1° del mes en UTC).
        // 'from'/'to' llegan como instante ISO "Z" (el front ya lo hacía) y se respetan tal cual.
        var fromDate = from.HasValue ? AsUtc(from.Value)
            : ColombiaTime.StartOfDayUtc(new DateTime(ColombiaTime.Today.Year, ColombiaTime.Today.Month, 1));
        var toDate = to.HasValue ? AsUtc(to.Value) : DateTime.UtcNow;

        if (fromDate > toDate)
            return BadRequest(new { error = "'from' debe ser anterior o igual a 'to'." });

        balanceMode = balanceMode.ToLowerInvariant();
        if (balanceMode != "real" && balanceMode != "filtered")
            return BadRequest(new { error = "balanceMode debe ser 'real' o 'filtered'." });

        var useFilteredBalance = balanceMode == "filtered" && movementType.HasValue;

        // Validate product exists in tenant — include UnitOfMeasure for BaseUnitName
        var product = await _db.Products
            .Include(p => p.UnitOfMeasure)
            .Where(p => p.Id == productId && p.TenantId == tenantId && !p.IsDeleted)
            .Select(p => new { p.Code, p.Name, BaseUnitName = p.UnitOfMeasure != null ? p.UnitOfMeasure.Name : "Unidad" })
            .FirstOrDefaultAsync();

        if (product == null)
            return NotFound(new { error = "Producto no encontrado." });

        // Validate warehouse exists in tenant
        var warehouse = await _db.Warehouses
            .Where(w => w.Id == warehouseId && w.TenantId == tenantId)
            .Select(w => new { w.Name })
            .FirstOrDefaultAsync();

        if (warehouse == null)
            return NotFound(new { error = "Bodega no encontrada." });

        // ── Base query: lines for this product that affect the queried warehouse ──
        // ProductPresentationId is NOT nullable — filter directly by value when provided.
        IQueryable<InventoryMovementLine> BuildBaseQuery() {
            var q = _db.InventoryMovementLines
                .Where(l => l.ProductId == productId)
                .Where(l => l.Movement.TenantId == tenantId)
                .Where(l => l.Movement.WarehouseId == warehouseId
                         || l.Movement.WarehouseToId == warehouseId);

            if (productPresentationId.HasValue) {
                q = q.Where(l => l.ProductPresentationId == productPresentationId.Value);
            }

            return q;
        }

        // ── 1. Initial balance: sum of deltas before 'from' ──
        var initialBalanceQuery = BuildBaseQuery()
            .Where(l => l.Movement.Date < fromDate);

        if (useFilteredBalance)
            initialBalanceQuery = initialBalanceQuery.Where(l => l.Movement.Type == movementType!.Value);

        // Initial balance in presentation units
        var initialBalance = await initialBalanceQuery
            .Select(l => (decimal?)(
                l.Movement.Type == InventoryMovementType.TRANSFER
                    ? (l.Movement.WarehouseId == warehouseId ? -l.Quantity : l.Quantity)
                    : l.Movement.Type == InventoryMovementType.OUT
                        ? -l.Quantity
                        : l.Quantity
            ))
            .SumAsync() ?? 0m;

        // Initial balance in base units (Quantity * ConversionFactor)
        var initialBalanceBase = await initialBalanceQuery
            .Select(l => (decimal?)(
                (l.Movement.Type == InventoryMovementType.TRANSFER
                    ? (l.Movement.WarehouseId == warehouseId ? -l.Quantity : l.Quantity)
                    : l.Movement.Type == InventoryMovementType.OUT
                        ? -l.Quantity
                        : l.Quantity) * l.ConversionFactor
            ))
            .SumAsync() ?? 0m;

        // ── 2. Rows in date range ──
        var rowsQuery = BuildBaseQuery()
            .Where(l => l.Movement.Date >= fromDate && l.Movement.Date <= toDate);

        if (useFilteredBalance)
            rowsQuery = rowsQuery.Where(l => l.Movement.Type == movementType!.Value);

        var rows = await rowsQuery
            .OrderBy(l => l.Movement.Date)
            .ThenBy(l => l.Movement.CreatedAt)
            .Select(l => new {
                l.Movement.Date,
                l.Movement.Type,
                l.Movement.Reason,
                l.Movement.ReferenceType,
                l.Movement.ReferenceId,
                PresentationName = l.ProductPresentation.BrandPresentation.DisplayName,
                l.Quantity,
                l.UnitCost,
                l.ConversionFactor,
                l.Movement.CreatedBy,
                MovementId = l.Movement.Id,
                MovementWarehouseId = l.Movement.WarehouseId,
                SupplierName = l.Movement.SupplierId.HasValue ? l.Movement.Supplier!.Name : null
            })
            .ToListAsync();

        // ── 3. Build rows with running balance ──
        var balance = initialBalance;
        var balanceBase = initialBalanceBase;
        var kardexRows = new List<KardexRowDto>();

        foreach (var r in rows) {
            var delta = CalculateDelta(r.Type, r.Quantity, r.MovementWarehouseId, warehouseId);
            var deltaBase = delta * r.ConversionFactor;

            var passesFilter = !movementType.HasValue || r.Type == movementType.Value;

            if (!useFilteredBalance || passesFilter) {
                balance += delta;
                balanceBase += deltaBase;
            }

            if (!passesFilter)
                continue;

            kardexRows.Add(new KardexRowDto {
                Date = r.Date,
                MovementType = r.Type.ToString(),
                Reason = r.Reason,
                ReferenceType = r.ReferenceType,
                ReferenceId = r.ReferenceId,
                PresentationName = r.PresentationName,
                ConversionFactor = r.ConversionFactor,
                Entrada = delta > 0 ? delta : 0,
                Salida = delta < 0 ? Math.Abs(delta) : 0,
                EntradaBase = deltaBase > 0 ? deltaBase : 0,
                SalidaBase = deltaBase < 0 ? Math.Abs(deltaBase) : 0,
                UnitCost = r.UnitCost,
                TotalLinea = r.UnitCost.HasValue ? r.Quantity * r.UnitCost.Value : null,
                Balance = balance,
                BalanceBase = balanceBase,
                CreatedBy = r.CreatedBy,
                MovementId = r.MovementId,
                SupplierName = r.SupplierName
            });
        }

        return Ok(new KardexResponse {
            ProductId = productId,
            ProductCode = product.Code,
            ProductName = product.Name,
            BaseUnitName = product.BaseUnitName,
            WarehouseId = warehouseId,
            WarehouseName = warehouse.Name,
            From = fromDate,
            To = toDate,
            InitialBalance = initialBalance,
            InitialBalanceBase = initialBalanceBase,
            BalanceMode = balanceMode,
            Rows = kardexRows
        });
    }

    /// <summary>
    /// Obtener el último costo unitario registrado para un producto+bodega+presentación.
    /// Busca el movimiento IN o RETURN más reciente que tenga UnitCost != null.
    /// </summary>
    [HttpGet("last-unit-cost")]
    public async Task<IActionResult> GetLastUnitCost(
        [FromQuery] Guid productId,
        [FromQuery] Guid warehouseId,
        [FromQuery] Guid? productPresentationId = null
    ) {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        var query = _db.InventoryMovementLines
            .Where(l => l.ProductId == productId)
            .Where(l => l.Movement.TenantId == tenantId)
            .Where(l => l.Movement.WarehouseId == warehouseId)
            .Where(l => l.Movement.Type == InventoryMovementType.IN
                     || l.Movement.Type == InventoryMovementType.RETURN)
            .Where(l => l.UnitCost != null);

        if (productPresentationId.HasValue)
            query = query.Where(l => l.ProductPresentationId == productPresentationId.Value);

        var result = await query
            .OrderByDescending(l => l.Movement.Date)
            .ThenByDescending(l => l.Movement.CreatedAt)
            .Select(l => new { l.UnitCost, l.Movement.Date })
            .FirstOrDefaultAsync();

        if (result == null)
            return Ok(new { found = false, unitCost = (decimal?)null, date = (DateTime?)null });

        return Ok(new { found = true, unitCost = result.UnitCost, date = result.Date });
    }

    /// <summary>
    /// Lookup de bodegas activas del tenant (para el selector del frontend).
    /// </summary>
    [HttpGet("warehouses")]
    public async Task<IActionResult> GetWarehouses() {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var warehouses = await _db.Warehouses
            .Where(w => w.TenantId == tenantId && w.IsActive)
            .OrderBy(w => w.Name)
            .Select(w => new { w.Id, w.Name, w.Code })
            .ToListAsync();
        return Ok(warehouses);
    }

    // Los DateTime del query string llegan con Kind=Utc (ISO con "Z") o Local/Unspecified
    // según el binder; se normalizan a instante UTC sin reinterpretar el reloj.
    private static DateTime AsUtc(DateTime d) => d.Kind switch {
        DateTimeKind.Utc => d,
        DateTimeKind.Local => d.ToUniversalTime(),
        _ => DateTime.SpecifyKind(d, DateTimeKind.Utc),
    };

    /// <summary>
    /// Calcula el delta (positivo o negativo) de una línea según el tipo de movimiento
    /// y la bodega consultada.
    /// TRANSFER: salida en bodega origen, entrada en bodega destino.
    /// ADJUST: quantity tal cual (puede ser + o -).
    /// </summary>
    /// Era una TERCERA copia de la regla de signos (con el servicio y la consulta a una
    /// fecha de corte). Ahora delega en StockDelta: una sola definición para los tres.
    private static decimal CalculateDelta(
        InventoryMovementType type,
        decimal quantity,
        Guid movementWarehouseId,
        Guid queriedWarehouseId
    ) => StockDelta.ParaBodegaConsultada(type, quantity, movementWarehouseId, queriedWarehouseId);
}

// ===================== Kardex DTOs =====================

public class KardexResponse {
    public Guid ProductId { get; set; }
    public string ProductCode { get; set; } = string.Empty;
    public string ProductName { get; set; } = string.Empty;
    public string BaseUnitName { get; set; } = "Unidad";
    public Guid WarehouseId { get; set; }
    public string WarehouseName { get; set; } = string.Empty;
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public decimal InitialBalance { get; set; }
    public decimal InitialBalanceBase { get; set; }
    /// <summary>"real" = saldo incluye todos los tipos; "filtered" = solo el tipo filtrado.</summary>
    public string BalanceMode { get; set; } = "real";
    public List<KardexRowDto> Rows { get; set; } = new();
}

public class KardexRowDto {
    public DateTime Date { get; set; }
    public string MovementType { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public string? ReferenceType { get; set; }
    public string? ReferenceId { get; set; }
    public string? PresentationName { get; set; }
    public decimal ConversionFactor { get; set; } = 1;
    public decimal Entrada { get; set; }
    public decimal Salida { get; set; }
    public decimal EntradaBase { get; set; }
    public decimal SalidaBase { get; set; }
    public decimal? UnitCost { get; set; }
    public decimal? TotalLinea { get; set; }
    public decimal Balance { get; set; }
    public decimal BalanceBase { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public Guid MovementId { get; set; }
    public string? SupplierName { get; set; }
}
