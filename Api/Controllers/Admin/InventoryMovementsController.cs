using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using Nemedi.CRM.Infrastructure.Data;
using DevExtreme.AspNet.Data;
using DevExtreme.AspNet.Data.ResponseModel;

using Nemedi.CRM.Api.Infrastructure;

namespace Nemedi.CRM.Api.Controllers.Admin;

[Authorize(Roles = "SuperAdmin,Admin")]
[ApiController]
[Route("api/v1/admin/inventory-movements")]
public partial class InventoryMovementsController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly IInventoryMovementService _movementService;
    private readonly ICostResolutionService _costs;
    private readonly ILogger<InventoryMovementsController> _logger;
    private readonly IWebHostEnvironment _env;

    public InventoryMovementsController(
        ApplicationDbContext db,
        IInventoryMovementService movementService,
        ICostResolutionService costs,
        ILogger<InventoryMovementsController> logger,
        IWebHostEnvironment env
    )
    {
        _db = db;
        _movementService = movementService;
        _costs = costs;
        _logger = logger;
        _env = env;
    }

    /// <summary>
    /// Crear nuevo movimiento de inventario con actualización automática de stock.
    /// </summary>
    /// <remarks>
    /// Ejemplo JSON:
    /// <code>
    /// {
    ///   "date": "2026-01-13T10:00:00Z",
    ///   "type": "IN",
    ///   "warehouseId": "guid-bodega-origen",
    ///   "warehouseToId": null,
    ///   "reason": "Compra orden PO-123",
    ///   "notes": "Entrada de mercancía",
    ///   "referenceType": "PurchaseOrder",
    ///   "referenceId": "PO-123",
    ///   "lines": [
    ///     {
    ///       "productId": "guid-producto",
    ///       "productPresentationId": "guid-presentacion",
    ///       "quantity": 100,
    ///       "unitCost": 25.50
    ///     }
    ///   ]
    /// }
    /// </code>
    /// </remarks>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] InventoryMovementCreateRequest request)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var userName = GetUserName();

        // Block manual creation of IN/OUT — those are system-generated (PO confirm, Sales confirm)
        if (request.Type == InventoryMovementType.IN || request.Type == InventoryMovementType.OUT)
        {
            return BadRequest(new { error = "Los movimientos de tipo Entrada (IN) y Salida (OUT) son generados automáticamente por el sistema. Use Ajustes de Inventario para correcciones manuales." });
        }

        // ADJUST requires a reason (audit trail for manual corrections)
        if (request.Type == InventoryMovementType.ADJUST && string.IsNullOrWhiteSpace(request.Reason))
        {
            return BadRequest(new { error = "Los ajustes de inventario requieren una razón obligatoria." });
        }

        // Validar bodega origen (FirstOrDefaultAsync respects global query filters)
        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == request.WarehouseId);
        if (warehouse == null)
        {
            return NotFound(new { error = "Bodega origen no encontrada." });
        }

        // Validar bodega destino (si es TRANSFER)
        if (request.Type == InventoryMovementType.TRANSFER)
        {
            if (!request.WarehouseToId.HasValue)
            {
                return BadRequest(new { error = "TRANSFER requiere bodega destino (warehouseToId)." });
            }
            if (request.WarehouseToId == request.WarehouseId)
            {
                return BadRequest(new { error = "Bodega origen y destino deben ser distintas." });
            }

            var warehouseTo = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == request.WarehouseToId.Value);
            if (warehouseTo == null)
            {
                return NotFound(new { error = "Bodega destino no encontrada." });
            }
        }

        // Validate ProductPresentationId is not empty on all lines
        if (request.Lines.Any(l => l.ProductPresentationId == Guid.Empty))
            return BadRequest(new { error = "Presentación es requerida en todas las líneas." });

        // Validar que todos los productos existan
        var productIds = request.Lines.Select(l => l.ProductId).Distinct().ToList();
        var existingProducts = await _db.Products
            .Where(p => productIds.Contains(p.Id) && p.TenantId == tenantId)
            .Select(p => p.Id)
            .ToListAsync();

        if (existingProducts.Count != productIds.Count)
        {
            return BadRequest(new { error = "Uno o más productos no existen o no pertenecen al tenant." });
        }

        // Validar proveedor (solo relevante para IN)
        Guid? effectiveSupplierId = null;
        if (request.Type == InventoryMovementType.IN && request.SupplierId.HasValue)
        {
            var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == request.SupplierId.Value);
            if (supplier == null)
                return NotFound(new { error = "Proveedor no encontrado o no pertenece al tenant." });
            effectiveSupplierId = supplier.Id;
        }
        // Si es IN con ReferenceType=PURCHASE, proveedor es obligatorio
        if (request.Type == InventoryMovementType.IN
            && string.Equals(request.ReferenceType, "PURCHASE", StringComparison.OrdinalIgnoreCase)
            && !effectiveSupplierId.HasValue)
        {
            return BadRequest(new { error = "Para entradas tipo Compra (PURCHASE), el proveedor es obligatorio." });
        }

        // Delegate to shared service
        using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            var result = await _movementService.CreateMovementAsync(new CreateMovementCommand
            {
                TenantId = tenantId,
                UserName = userName,
                Date = request.Date,
                Type = request.Type,
                WarehouseId = request.WarehouseId,
                WarehouseToId = request.WarehouseToId,
                SupplierId = effectiveSupplierId,
                Reason = request.Reason,
                Notes = request.Notes,
                ReferenceType = request.ReferenceType,
                ReferenceId = request.ReferenceId,
                Lines = request.Lines.Select(l => new CreateMovementLineCommand
                {
                    ProductId = l.ProductId,
                    ProductPresentationId = l.ProductPresentationId,
                    Quantity = l.Quantity,
                    UnitCost = l.UnitCost
                }).ToList()
            });

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new
            {
                id = result.MovementId,
                wasNegative = result.WasNegative,
                alertsGenerated = result.AlertsGenerated,
                alertsAutoResolved = result.AlertsAutoResolved,
                stockStatus = result.StockStatus
            });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Error al crear movimiento de inventario");

            if (_env.IsDevelopment())
                return StatusCode(500, new
                {
                    error = "Error interno al procesar el movimiento.",
                    detail = ex.Message,
                    inner = ex.InnerException?.Message
                });

            return StatusCode(500, new { error = "Error interno al procesar el movimiento." });
        }
    }

    private string GetUserName() => User.GetUserName();

    /// <summary>
    /// Obtener disponibilidad de inventario por bodega.
    /// Retorna productos/presentaciones con stock en la bodega indicada.
    /// </summary>
    [HttpGet("availability")]
    public async Task<IActionResult> GetAvailability([FromQuery] Guid warehouseId, [FromQuery] Guid? productId = null)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        var query = _db.InventoryItems
            .Where(i => i.TenantId == tenantId && i.WarehouseId == warehouseId)
            .Where(i => !i.Product.IsDeleted && i.Product.IsActive);

        if (productId.HasValue)
            query = query.Where(i => i.ProductId == productId.Value);

        var items = await query
            .Select(i => new AvailabilityDto
            {
                ProductId = i.ProductId,
                ProductName = i.Product.Name,
                ProductCode = i.Product.Code,
                BrandName = i.Product.Brand != null ? i.Product.Brand.Name : null,
                ProductPresentationId = i.ProductPresentationId,
                PresentationName = i.ProductPresentation.BrandPresentation.DisplayName,
                Quantity = i.Quantity,
                MinStock = i.MinStock,
                MaxStock = i.MaxStock
            })
            .OrderBy(i => i.ProductName)
            .ThenBy(i => i.PresentationName)
            .ToListAsync();

        return Ok(items);
    }

    /// <summary>
    /// Actualizar MinStock/MaxStock de un InventoryItem.
    /// </summary>
    [HttpPut("stock/{id:guid}/limits")]
    public async Task<IActionResult> UpdateStockLimits(Guid id, [FromBody] StockLimitsRequest request)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var item = await _db.InventoryItems.FirstOrDefaultAsync(i => i.Id == id && i.TenantId == tenantId);
        if (item == null) return NotFound(new { error = "Item de inventario no encontrado." });

        if (request.MinStock < 0) return BadRequest(new { error = "MinStock no puede ser negativo." });
        if (request.MaxStock < 0) return BadRequest(new { error = "MaxStock no puede ser negativo." });
        if (request.MaxStock > 0 && request.MaxStock < request.MinStock)
            return BadRequest(new { error = "MaxStock debe ser mayor o igual a MinStock." });

        item.MinStock = request.MinStock;
        item.MaxStock = request.MaxStock;
        item.UpdatedAt = DateTime.UtcNow;
        item.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();
        return Ok(new { id = item.Id, minStock = item.MinStock, maxStock = item.MaxStock });
    }

    /// <summary>
    /// Obtener movimientos con carga remota DevExtreme.
    /// </summary>
    [HttpPost("dx")]
    public async Task<LoadResult> GetMovementsDx([FromBody] DataSourceLoadOptionsBase loadOptions)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        // Proyección DTO con joins para nombres legibles
        var query = _db.InventoryMovements
            .Where(m => m.TenantId == tenantId)
            .Select(m => new InventoryMovementDto
            {
                Id = m.Id,
                Date = m.Date,
                Type = m.Type,
                WarehouseId = m.WarehouseId,
                WarehouseName = m.Warehouse.Name,
                WarehouseToId = m.WarehouseToId,
                WarehouseToName = m.WarehouseToId.HasValue ? m.WarehouseTo!.Name : null,
                SupplierId = m.SupplierId,
                SupplierName = m.SupplierId.HasValue ? m.Supplier!.Name : null,
                Reason = m.Reason,
                ReferenceType = m.ReferenceType,
                ReferenceId = m.ReferenceId,
                WasNegative = m.WasNegative,
                CreatedAt = m.CreatedAt,
                CreatedBy = m.CreatedBy
            });

        return await DataSourceLoader.LoadAsync(query, loadOptions);
    }

    /// <summary>
    /// Obtener stock actual con carga remota DevExtreme.
    /// </summary>
    [HttpPost("stock/dx")]
    public async Task<LoadResult> GetStockDx([FromBody] DataSourceLoadOptionsBase loadOptions, [FromQuery] string? search = null)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        var items = DatosDeExistencias(tenantId, search);

        var query = items
            .Select(x => new StockDto
            {
                Id = x.Item.Id,
                WarehouseId = x.Item.WarehouseId,
                WarehouseName = x.Bodega,
                ProductId = x.Item.ProductId,
                ProductCode = x.Codigo,
                ProductName = x.Nombre,
                BrandName = x.Marca,
                ProductPresentationId = x.Item.ProductPresentationId,
                PresentationName = x.Presentacion,
                Quantity = x.Item.Quantity,
                MinStock = x.Item.MinStock,
                MaxStock = x.Item.MaxStock,
                EffectiveMinStock = x.Item.MinStock > 0 ? x.Item.MinStock : x.MinimoBodega,
                EffectiveMaxStock = x.Item.MaxStock > 0 ? x.Item.MaxStock : x.MaximoBodega,
                LastUpdated = x.Item.LastUpdated,
                ProductoEliminado = x.Eliminado,
            });

        return await DataSourceLoader.LoadAsync(query, loadOptions);
    }

    /// <summary>
    /// Base común de las dos vistas de existencias (hoy y a una fecha de corte).
    ///
    /// Los nombres se traen con subconsultas que IGNORAN el filtro de borrados en vez de
    /// con las navegaciones. Con las navegaciones, un producto borrado lógicamente convertía
    /// el JOIN en excluyente: su stock DESAPARECÍA de la lista aunque siguiera en la bodega,
    /// mientras el contador —que se calcula antes de la proyección— lo seguía contando. De
    /// ahí el "62 registros" sobre una lista de 41. Ahora la fila sale, marcada como
    /// eliminada, que es la única forma de que alguien se entere y lo ajuste.
    /// Al ignorar el filtro hay que reponer el de tenant a mano: va explícito.
    /// (El borrado de productos con existencias ya está bloqueado en ProductsAdminController;
    /// esto es para lo que quedó borrado antes de ese bloqueo.)
    /// </summary>
    private IQueryable<DatosExistencia> DatosDeExistencias(string tenantId, string? search)
    {
        var items = _db.InventoryItems.Where(i => i.TenantId == tenantId);

        // Bloque 3 (sep 2026) — buscador de existencias: código, nombre o marca
        // (mismo patrón ?search= de customers/dx; el front lo manda con debounce).
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            items = items.Where(i =>
                _db.Products.IgnoreQueryFilters().Any(p => p.Id == i.ProductId && p.TenantId == tenantId
                    && (p.Code.ToLower().Contains(s) || p.Name.ToLower().Contains(s)
                        || (p.Brand != null && p.Brand.Name.ToLower().Contains(s)))));
        }

        return items.Select(i => new DatosExistencia
        {
            Item = i,
            Codigo = _db.Products.IgnoreQueryFilters()
                .Where(p => p.Id == i.ProductId && p.TenantId == tenantId).Select(p => p.Code).FirstOrDefault(),
            Nombre = _db.Products.IgnoreQueryFilters()
                .Where(p => p.Id == i.ProductId && p.TenantId == tenantId).Select(p => p.Name).FirstOrDefault(),
            Marca = _db.Products.IgnoreQueryFilters()
                .Where(p => p.Id == i.ProductId && p.TenantId == tenantId)
                .Select(p => p.Brand != null ? p.Brand.Name : null).FirstOrDefault(),
            Presentacion = _db.ProductPresentations.IgnoreQueryFilters()
                .Where(pp => pp.Id == i.ProductPresentationId && pp.TenantId == tenantId)
                .Select(pp => pp.BrandPresentation.DisplayName).FirstOrDefault(),
            Bodega = _db.Warehouses.IgnoreQueryFilters()
                .Where(w => w.Id == i.WarehouseId && w.TenantId == tenantId).Select(w => w.Name).FirstOrDefault(),
            MinimoBodega = _db.Warehouses.IgnoreQueryFilters()
                .Where(w => w.Id == i.WarehouseId && w.TenantId == tenantId).Select(w => w.DefaultMinStock).FirstOrDefault(),
            MaximoBodega = _db.Warehouses.IgnoreQueryFilters()
                .Where(w => w.Id == i.WarehouseId && w.TenantId == tenantId).Select(w => w.DefaultMaxStock).FirstOrDefault(),
            Eliminado = _db.Products.IgnoreQueryFilters()
                .Any(p => p.Id == i.ProductId && p.TenantId == tenantId && p.IsDeleted)
                || _db.ProductPresentations.IgnoreQueryFilters()
                .Any(pp => pp.Id == i.ProductPresentationId && pp.TenantId == tenantId && pp.IsDeleted),
        });
    }

    /// <summary>Fila cruda de existencias con los nombres ya resueltos (ver DatosDeExistencias).</summary>
    private sealed class DatosExistencia
    {
        public InventoryItem Item { get; set; } = null!;
        public string? Codigo { get; set; }
        public string? Nombre { get; set; }
        public string? Marca { get; set; }
        public string? Presentacion { get; set; }
        public string? Bodega { get; set; }
        public decimal MinimoBodega { get; set; }
        public decimal MaximoBodega { get; set; }
        public bool Eliminado { get; set; }
    }

    /// <summary>
    /// R14 (oct 2026) — Existencias a una FECHA DE CORTE, reconstruidas sumando el libro de
    /// movimientos hacia adelante.
    ///
    /// Se suma el libro en vez de restarle a las existencias de hoy los movimientos posteriores.
    /// Aritméticamente da lo mismo (ninguna cantidad guardada es un valor absoluto: todas son
    /// deltas con signo), pero sumar el libro no hereda el estado de <c>InventoryItems</c>: si
    /// algún día el stock vivo se desvía del libro, esto dice la verdad en lugar de propagar el
    /// error hacia atrás a todos los informes históricos a la vez. Un script SQL de
    /// verificación (no incluido en esta copia) comprueba que hoy coinciden.
    ///
    /// Distingue CERO de SIN REGISTRO: una fila cuyo primer movimiento es POSTERIOR al corte no
    /// tenía saldo cero ese día — es que todavía no existía en el libro. La base de existencias
    /// se cargó en tandas de import, así que sin esta distinción la mayoría de los productos
    /// aparecería en cero para cualquier fecha anterior a su carga y el reporte parecería roto.
    /// </summary>
    [HttpPost("stock/as-of/dx")]
    public async Task<ActionResult<LoadResult>> GetStockAsOfDx(
        [FromBody] DataSourceLoadOptionsBase loadOptions,
        [FromQuery] string? date = null,
        [FromQuery] string? search = null)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        if (string.IsNullOrWhiteSpace(date))
            return BadRequest(new { error = "Indique la fecha de corte." });

        DateTime hasta;
        try
        {
            // Fin del día en hora Colombia: mismo convenio [desde, hasta) del resto del sistema.
            hasta = ColombiaTime.ParseRangeBound(date, isUpperBound: true)!.Value;
        }
        catch (FormatException)
        {
            return BadRequest(new { error = "La fecha de corte no es válida. Use el formato AAAA-MM-DD." });
        }

        // El libro no empieza el día que arrancó el negocio, sino el día del primer movimiento
        // registrado. Antes de esa fecha la respuesta honesta no es "cero", es "no hay libro".
        // Se calcula por tenant en vez de fijarlo: cada uno empezó a registrar cuando empezó.
        var inicioLibro = await _db.InventoryMovements
            .Where(m => m.TenantId == tenantId && !m.IsDeleted)
            .MinAsync(m => (DateTime?)m.Date);

        if (inicioLibro == null)
            return BadRequest(new { error = "Todavía no hay movimientos de inventario registrados, así que no se pueden calcular existencias a una fecha." });

        if (hasta <= inicioLibro.Value)
        {
            var desde = ColombiaTime.LocalDate(inicioLibro.Value);
            return BadRequest(new
            {
                error = $"El libro de movimientos empieza el {desde:dd/MM/yyyy}. " +
                        $"No hay forma de saber las existencias de una fecha anterior: elija el {desde:dd/MM/yyyy} o una posterior.",
            });
        }

        // Misma base que la vista de hoy: así una y otra muestran exactamente las mismas
        // filas, incluidas las de un producto borrado con stock (ver DatosDeExistencias).
        var items = DatosDeExistencias(tenantId, search);

        // Líneas vivas de movimientos vivos del tenant. El filtro global de las líneas mira
        // Movement.TenantId y la propia IsDeleted, pero NO la del movimiento: explícito aquí.
        var lineas = _db.InventoryMovementLines
            .Where(l => !l.IsDeleted && !l.Movement.IsDeleted && l.Movement.TenantId == tenantId);

        var query = items.Select(x => new StockAsOfDto
        {
            Id = x.Item.Id,
            WarehouseId = x.Item.WarehouseId,
            WarehouseName = x.Bodega,
            ProductId = x.Item.ProductId,
            ProductCode = x.Codigo,
            ProductName = x.Nombre,
            BrandName = x.Marca,
            ProductPresentationId = x.Item.ProductPresentationId,
            PresentationName = x.Presentacion,
            ProductoEliminado = x.Eliminado,

            // Saldo al corte: lo que movió la bodega del encabezado, más lo que le entró por
            // transferencias desde otra bodega (la línea es una sola y mueve las dos puntas).
            Quantity =
                lineas.Where(l => l.ProductId == x.Item.ProductId
                               && l.ProductPresentationId == x.Item.ProductPresentationId
                               && l.Movement.WarehouseId == x.Item.WarehouseId
                               && l.Movement.Date < hasta)
                      .Sum(l => StockDelta.Suman.Contains(l.Movement.Type) ? l.Quantity
                              : StockDelta.Restan.Contains(l.Movement.Type) ? -l.Quantity
                              : 0m)
              + lineas.Where(l => l.ProductId == x.Item.ProductId
                               && l.ProductPresentationId == x.Item.ProductPresentationId
                               && l.Movement.Type == InventoryMovementType.TRANSFER
                               && l.Movement.WarehouseToId == x.Item.WarehouseId
                               && l.Movement.Date < hasta)
                      .Sum(l => l.Quantity),

            // Primer movimiento de ESTA fila (cualquier fecha): sirve para decir "cargado el ..."
            FirstMovementDate =
                lineas.Where(l => l.ProductId == x.Item.ProductId
                               && l.ProductPresentationId == x.Item.ProductPresentationId
                               && (l.Movement.WarehouseId == x.Item.WarehouseId || l.Movement.WarehouseToId == x.Item.WarehouseId))
                      .Min(l => (DateTime?)l.Movement.Date),

            CurrentQuantity = x.Item.Quantity,
        });

        var result = await DataSourceLoader.LoadAsync(query, loadOptions);

        // SinRegistro se resuelve aquí y no en el SELECT para que no se pueda filtrar por él en
        // el servidor con una semántica distinta a la que se ve: una fila "sin registro" no es
        // una fila en cero, y la grilla y el Excel tienen que decirlo igual.
        foreach (var fila in (result.data ?? Enumerable.Empty<object>()).OfType<StockAsOfDto>())
        {
            fila.SinRegistro = fila.FirstMovementDate == null || fila.FirstMovementDate >= hasta;
            if (fila.SinRegistro) fila.Quantity = 0;
        }

        return Ok(result);
    }

    /// <summary>
    /// Bloque 3 (sep 2026) — consulta rápida de existencias: escribir un código,
    /// nombre o marca y ver de inmediato el saldo por presentación y bodega.
    /// Lista liviana (máx. 50) para autocompletar/consultas puntuales; la grid de
    /// Existencias usa stock/dx?search= para paginar del lado del servidor.
    /// </summary>
    [HttpGet("stock-lookup")]
    public async Task<IActionResult> StockLookup([FromQuery] string? q = null)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var term = q?.Trim().ToLower();
        if (string.IsNullOrWhiteSpace(term) || term.Length < 2)
            return Ok(new List<object>());

        var results = await _db.InventoryItems.AsNoTracking()
            .Where(ii => ii.TenantId == tenantId && !ii.IsDeleted)
            .Where(ii =>
                ii.Product.Code.ToLower().Contains(term) ||
                ii.Product.Name.ToLower().Contains(term) ||
                (ii.Product.Brand != null && ii.Product.Brand.Name.ToLower().Contains(term)))
            .Select(ii => new
            {
                codigo = ii.Product.Code,
                producto = ii.Product.Name,
                marca = ii.Product.Brand != null ? ii.Product.Brand.Name : "",
                presentacion = ii.ProductPresentation.BrandPresentation.DisplayName,
                bodega = ii.Warehouse.Name,
                cantidad = ii.Quantity,
                minimo = ii.MinStock > 0 ? ii.MinStock : ii.Warehouse.DefaultMinStock,
                maximo = ii.MaxStock > 0 ? ii.MaxStock : ii.Warehouse.DefaultMaxStock
            })
            .OrderBy(x => x.codigo).ThenBy(x => x.presentacion).ThenBy(x => x.bodega)
            .Take(50)
            .ToListAsync();

        return Ok(results);
    }

    /// <summary>
    /// Bloque 5/6 — ENTRADAS: grid de consulta de los documentos ENT- generados
    /// por recepciones de OC (movimientos IN con DocNumber). Cada entrada nace al
    /// recibir una orden de compra con su factura.
    /// </summary>
    [HttpPost("entries/dx")]
    public async Task<LoadResult> GetEntriesDx([FromBody] DataSourceLoadOptionsBase loadOptions)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var query = _db.InventoryMovements
            .Where(m => m.TenantId == tenantId && m.Type == InventoryMovementType.IN && m.DocNumber != null)
            .Select(m => new
            {
                id = m.Id,
                docNumber = m.DocNumber,            // ENT-año-######
                date = m.Date,
                invoiceNumber = m.InvoiceNumber,    // factura del proveedor
                ocReference = m.ReferenceId,        // N° de la OC (PO-…)
                supplierName = m.SupplierId.HasValue ? m.Supplier!.Name : null,
                warehouseName = m.Warehouse.Name,
                createdBy = m.CreatedBy,
                total = m.Lines.Where(l => !l.IsDeleted).Sum(l => l.Quantity * (l.UnitCost ?? 0)),
                lineCount = m.Lines.Count(l => !l.IsDeleted)
            });
        return await DataSourceLoader.LoadAsync(query, loadOptions);
    }

    /// <summary>Detalle de una entrada (documento ENT-) para consulta/impresión.</summary>
    [HttpGet("entries/{id:guid}")]
    public async Task<IActionResult> GetEntry(Guid id)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var m = await _db.InventoryMovements
            .Where(x => x.Id == id && x.TenantId == tenantId && x.Type == InventoryMovementType.IN)
            .Select(x => new
            {
                id = x.Id,
                docNumber = x.DocNumber,
                date = x.Date,
                invoiceNumber = x.InvoiceNumber,
                ocReference = x.ReferenceId,
                supplierName = x.SupplierId.HasValue ? x.Supplier!.Name : null,
                warehouseName = x.Warehouse.Name,
                notes = x.Notes,
                createdBy = x.CreatedBy,
                lines = x.Lines.Where(l => !l.IsDeleted).Select(l => new
                {
                    productCode = l.Product.Code,
                    productName = l.Product.Name,
                    supplierCode = l.ProductPresentation.SupplierCode,
                    presentationName = l.ProductPresentation.BrandPresentation.DisplayName,
                    quantity = l.Quantity,
                    unitCost = l.UnitCost ?? 0,
                    lineTotal = l.Quantity * (l.UnitCost ?? 0)
                }).ToList()
            })
            .FirstOrDefaultAsync();
        if (m == null) return NotFound(new { error = "Entrada no encontrada." });
        return Ok(m);
    }

    /// <summary>
    /// Obtener alertas activas de stock.
    /// </summary>
    [HttpGet("alerts")]
    public async Task<IActionResult> GetActiveAlerts()
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        var alerts = await _db.StockAlerts
            .Where(a => a.TenantId == tenantId && !a.IsResolved)
            .OrderByDescending(a => a.TriggeredAt)
            .Select(a => new StockAlertDto
            {
                Id = a.Id,
                Type = a.Type,
                WarehouseId = a.WarehouseId,
                WarehouseName = a.Warehouse.Name,
                ProductId = a.ProductId,
                ProductCode = a.Product.Code,
                ProductName = a.Product.Name,
                BrandName = a.Product.Brand != null ? a.Product.Brand.Name : null,
                ProductPresentationId = a.ProductPresentationId,
                PresentationName = a.ProductPresentation.BrandPresentation.DisplayName,
                TriggeredAt = a.TriggeredAt,
                Message = a.Message,
                IsResolved = a.IsResolved
            })
            .ToListAsync();

        return Ok(alerts);
    }

    /// <summary>
    /// Obtener detalle de un movimiento con sus líneas (incluye nombres de producto/presentación).
    /// </summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        var movement = await _db.InventoryMovements
            .Where(m => m.Id == id && m.TenantId == tenantId)
            .Select(m => new InventoryMovementDetailDto
            {
                Id = m.Id,
                Date = m.Date,
                Type = m.Type,
                WarehouseId = m.WarehouseId,
                WarehouseName = m.Warehouse.Name,
                WarehouseToId = m.WarehouseToId,
                WarehouseToName = m.WarehouseToId.HasValue ? m.WarehouseTo!.Name : null,
                SupplierId = m.SupplierId,
                SupplierName = m.SupplierId.HasValue ? m.Supplier!.Name : null,
                Reason = m.Reason,
                Notes = m.Notes,
                ReferenceType = m.ReferenceType,
                ReferenceId = m.ReferenceId,
                WasNegative = m.WasNegative,
                CreatedAt = m.CreatedAt,
                CreatedBy = m.CreatedBy,
                Lines = m.Lines.Select(l => new InventoryMovementLineDto
                {
                    Id = l.Id,
                    ProductId = l.ProductId,
                    ProductCode = l.Product.Code,
                    ProductName = l.Product.Name,
                    BrandName = l.Product.Brand != null ? l.Product.Brand.Name : null,
                    ProductPresentationId = l.ProductPresentationId,
                    PresentationName = l.ProductPresentation.BrandPresentation.DisplayName,
                    Quantity = l.Quantity,
                    UnitCost = l.UnitCost,
                    ConversionFactor = l.ConversionFactor
                }).ToList()
            })
            .FirstOrDefaultAsync();

        if (movement == null)
        {
            return NotFound(new { error = "Movimiento no encontrado." });
        }

        return Ok(movement);
    }

    /// <summary>
    /// Histórico de movimientos con filtros avanzados (DevExtreme).
    /// Soporta filtrado por producto (a nivel de línea), rango de fechas, creador, etc.
    /// </summary>
    [HttpPost("history/dx")]
    public async Task<LoadResult> GetHistoryDx(
        [FromBody] DataSourceLoadOptionsBase loadOptions,
        [FromQuery] Guid? productId,
        // 2026-09-18 (H6): instante ISO "Z" o fecha sola (día en Colombia) — ver ColombiaTime
        [FromQuery] string? dateFrom,
        [FromQuery] string? dateTo,
        [FromQuery] string? createdBy,
        [FromQuery] InventoryMovementType? type,
        [FromQuery] Guid? warehouseId)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        var query = _db.InventoryMovements
            .Where(m => m.TenantId == tenantId);

        // Date range filter
        var fromUtc = ColombiaTime.ParseRangeBound(dateFrom, isUpperBound: false);
        var toUtc = ColombiaTime.ParseRangeBound(dateTo, isUpperBound: true);
        if (fromUtc.HasValue)
            query = query.Where(m => m.Date >= fromUtc.Value);
        if (toUtc.HasValue)
            query = query.Where(m => m.Date < toUtc.Value);

        // Product filter: movements that contain at least one line with this product
        if (productId.HasValue)
            query = query.Where(m => m.Lines.Any(l => l.ProductId == productId.Value));

        // CreatedBy filter (exact match)
        if (!string.IsNullOrWhiteSpace(createdBy))
            query = query.Where(m => m.CreatedBy == createdBy);

        // Type filter
        if (type.HasValue)
            query = query.Where(m => m.Type == type.Value);

        // Warehouse filter
        if (warehouseId.HasValue)
            query = query.Where(m => m.WarehouseId == warehouseId.Value || m.WarehouseToId == warehouseId.Value);

        var projected = query.Select(m => new InventoryMovementDto
        {
            Id = m.Id,
            Date = m.Date,
            Type = m.Type,
            WarehouseId = m.WarehouseId,
            WarehouseName = m.Warehouse.Name,
            WarehouseToId = m.WarehouseToId,
            WarehouseToName = m.WarehouseToId.HasValue ? m.WarehouseTo!.Name : null,
            SupplierId = m.SupplierId,
            SupplierName = m.SupplierId.HasValue ? m.Supplier!.Name : null,
            Reason = m.Reason,
            ReferenceType = m.ReferenceType,
            ReferenceId = m.ReferenceId,
            WasNegative = m.WasNegative,
            CreatedAt = m.CreatedAt,
            CreatedBy = m.CreatedBy,
            // Extra fields for history view
            LinesCount = m.Lines.Count,
            ProductsSummary = string.Join(", ",
                m.Lines.Select(l => l.Product.Name).Distinct().Take(3))
        });

        loadOptions.RequireTotalCount = true;
        return await DataSourceLoader.LoadAsync(projected, loadOptions);
    }

    /// <summary>
    /// Lista de usuarios que han creado movimientos (para filtro autocomplete).
    /// </summary>
    [HttpGet("creators")]
    public async Task<IActionResult> GetCreators()
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var creators = await _db.InventoryMovements
            .Where(m => m.TenantId == tenantId)
            .Select(m => m.CreatedBy)
            .Distinct()
            .OrderBy(c => c)
            .ToListAsync();
        return Ok(creators);
    }

    /// <summary>
    /// Marcar una alerta como resuelta.
    /// </summary>
    [HttpPut("alerts/{id}/resolve")]
    public async Task<IActionResult> ResolveAlert(Guid id)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        var alert = await _db.StockAlerts
            .FirstOrDefaultAsync(a => a.Id == id && a.TenantId == tenantId);

        if (alert == null)
            return NotFound(new { error = "Alerta no encontrada." });

        // Verificar que la condición de la alerta ya se haya corregido
        var totalStock = await _db.InventoryItems
            .Where(i => i.TenantId == tenantId
                && i.WarehouseId == alert.WarehouseId
                && i.ProductId == alert.ProductId)
            .SumAsync(i => (decimal?)i.Quantity) ?? 0m;

        if (alert.Type == StockAlertType.NegativeStock && totalStock < 0)
        {
            return BadRequest(new { error = "No se puede resolver esta alerta porque el stock actual aún es negativo. Registre un movimiento de entrada para corregir la cantidad." });
        }

        if (alert.Type == StockAlertType.LowStock)
        {
            var effectiveMin = await _db.InventoryItems
                .Where(i => i.TenantId == tenantId
                    && i.WarehouseId == alert.WarehouseId
                    && i.ProductId == alert.ProductId)
                .Select(i => i.MinStock > 0
                    ? i.MinStock
                    : _db.Warehouses.Where(w => w.Id == alert.WarehouseId).Select(w => w.DefaultMinStock).FirstOrDefault())
                .FirstOrDefaultAsync();

            if (effectiveMin > 0 && totalStock < effectiveMin)
            {
                return BadRequest(new { error = $"No se puede resolver esta alerta porque el stock actual ({totalStock:0}) aún está por debajo del mínimo ({effectiveMin:0}). Registre un movimiento de entrada para alcanzar el umbral." });
            }
        }

        alert.IsResolved = true;
        await _db.SaveChangesAsync();

        return Ok(new { message = "Alerta resuelta exitosamente." });
    }
}

// ===================== DTOs =====================

public class InventoryMovementCreateRequest
{
    public DateTime Date { get; set; } = DateTime.UtcNow;
    public InventoryMovementType Type { get; set; }
    public Guid WarehouseId { get; set; }
    public Guid? WarehouseToId { get; set; }
    public Guid? SupplierId { get; set; }
    public string? Reason { get; set; }
    public string? Notes { get; set; }
    public string? ReferenceType { get; set; }
    public string? ReferenceId { get; set; }
    public List<InventoryMovementLineRequest> Lines { get; set; } = new();
}

public class InventoryMovementLineRequest
{
    public Guid ProductId { get; set; }
    public Guid ProductPresentationId { get; set; }
    public decimal Quantity { get; set; }
    public decimal? UnitCost { get; set; }
}

public class InventoryMovementDto
{
    public Guid Id { get; set; }
    public DateTime Date { get; set; }
    public InventoryMovementType Type { get; set; }
    public Guid WarehouseId { get; set; }
    public string? WarehouseName { get; set; }
    public Guid? WarehouseToId { get; set; }
    public string? WarehouseToName { get; set; }
    public Guid? SupplierId { get; set; }
    public string? SupplierName { get; set; }
    public string? Reason { get; set; }
    public string? ReferenceType { get; set; }
    public string? ReferenceId { get; set; }
    public bool WasNegative { get; set; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    // Extra fields for history view
    public int LinesCount { get; set; }
    public string? ProductsSummary { get; set; }
}

public class InventoryMovementDetailDto
{
    public Guid Id { get; set; }
    public DateTime Date { get; set; }
    public InventoryMovementType Type { get; set; }
    public Guid WarehouseId { get; set; }
    public string? WarehouseName { get; set; }
    public Guid? WarehouseToId { get; set; }
    public string? WarehouseToName { get; set; }
    public Guid? SupplierId { get; set; }
    public string? SupplierName { get; set; }
    public string? Reason { get; set; }
    public string? Notes { get; set; }
    public string? ReferenceType { get; set; }
    public string? ReferenceId { get; set; }
    public bool WasNegative { get; set; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public List<InventoryMovementLineDto> Lines { get; set; } = new();
}

public class InventoryMovementLineDto
{
    public Guid Id { get; set; }
    public Guid ProductId { get; set; }
    public string? ProductCode { get; set; }
    public string? ProductName { get; set; }
    public string? BrandName { get; set; }
    public Guid ProductPresentationId { get; set; }
    public string? PresentationName { get; set; }
    public decimal Quantity { get; set; }
    public decimal? UnitCost { get; set; }
    public decimal ConversionFactor { get; set; }
}

public class StockDto
{
    public Guid Id { get; set; }
    public Guid WarehouseId { get; set; }
    public string? WarehouseName { get; set; }
    public Guid ProductId { get; set; }
    public string? ProductCode { get; set; }
    public string? ProductName { get; set; }
    public string? BrandName { get; set; }
    public Guid ProductPresentationId { get; set; }
    public string? PresentationName { get; set; }
    public decimal Quantity { get; set; }
    public decimal MinStock { get; set; }
    public decimal MaxStock { get; set; }
    public decimal EffectiveMinStock { get; set; }
    public decimal EffectiveMaxStock { get; set; }
    public DateTime LastUpdated { get; set; }
    /// <summary>El producto o la presentación están borrados pero la fila conserva stock.</summary>
    public bool ProductoEliminado { get; set; }
}

/// <summary>
/// Una fila de "existencias a una fecha de corte" (R14).
///
/// <see cref="SinRegistro"/> es la diferencia que pidió el cliente: una fila sin ningún
/// movimiento antes del corte NO tenía cero ese día, simplemente todavía no estaba en el libro.
/// En pantalla y en el Excel se muestra "Sin registro" y la fecha en que se cargó, no un 0.
/// </summary>
public class StockAsOfDto
{
    public Guid Id { get; set; }
    public Guid WarehouseId { get; set; }
    public string? WarehouseName { get; set; }
    public Guid ProductId { get; set; }
    public string? ProductCode { get; set; }
    public string? ProductName { get; set; }
    public string? BrandName { get; set; }
    public Guid ProductPresentationId { get; set; }
    public string? PresentationName { get; set; }
    /// <summary>Saldo según el libro al corte. 0 cuando <see cref="SinRegistro"/> es true.</summary>
    public decimal Quantity { get; set; }
    /// <summary>Primer movimiento de esta fila, en cualquier fecha (para "cargado el ...").</summary>
    public DateTime? FirstMovementDate { get; set; }
    /// <summary>True si el primer movimiento es posterior al corte (o no hay ninguno).</summary>
    public bool SinRegistro { get; set; }
    /// <summary>Saldo de hoy, para comparar de un vistazo contra el del corte.</summary>
    public decimal CurrentQuantity { get; set; }
    /// <summary>El producto o la presentación están borrados pero la fila conserva stock.</summary>
    public bool ProductoEliminado { get; set; }
}

public class StockAlertDto
{
    public Guid Id { get; set; }
    public StockAlertType Type { get; set; }
    public Guid WarehouseId { get; set; }
    public string? WarehouseName { get; set; }
    public Guid ProductId { get; set; }
    public string? ProductCode { get; set; }
    public string? ProductName { get; set; }
    public string? BrandName { get; set; }
    public Guid ProductPresentationId { get; set; }
    public string? PresentationName { get; set; }
    public DateTime TriggeredAt { get; set; }
    public string Message { get; set; } = string.Empty;
    public bool IsResolved { get; set; }
}

public class AvailabilityDto
{
    public Guid ProductId { get; set; }
    public string? ProductName { get; set; }
    public string? ProductCode { get; set; }
    public string? BrandName { get; set; }
    public Guid ProductPresentationId { get; set; }
    public string? PresentationName { get; set; }
    public decimal Quantity { get; set; }
    public decimal MinStock { get; set; }
    public decimal MaxStock { get; set; }
}

public class StockLimitsRequest
{
    public decimal MinStock { get; set; }
    public decimal MaxStock { get; set; }
}
