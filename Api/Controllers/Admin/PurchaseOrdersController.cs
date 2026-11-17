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
[Route("api/v1/admin/purchase-orders")]
public class PurchaseOrdersController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly IInventoryMovementService _movementService;
    private readonly ICostResolutionService _costs;
    private readonly ILogger<PurchaseOrdersController> _logger;
    private readonly IWebHostEnvironment _env;

    public PurchaseOrdersController(
        ApplicationDbContext db,
        IInventoryMovementService movementService,
        ICostResolutionService costs,
        ILogger<PurchaseOrdersController> logger,
        IWebHostEnvironment env)
    {
        _db = db;
        _movementService = movementService;
        _costs = costs;
        _logger = logger;
        _env = env;
    }

    // ── DTOs ──

    public record CreatePurchaseOrderRequest(
        DateTime Date,
        Guid SupplierId,
        Guid WarehouseId,
        DateTime? ExpectedDate,
        string? Notes,
        List<PurchaseOrderLineRequest> Lines,
        Guid? BrandId = null
    );

    public record UpdatePurchaseOrderRequest(
        DateTime Date,
        Guid SupplierId,
        Guid WarehouseId,
        DateTime? ExpectedDate,
        string? Notes,
        List<PurchaseOrderLineRequest> Lines,
        Guid? BrandId = null
    );

    public record PurchaseOrderLineRequest(
        Guid ProductId,
        Guid ProductPresentationId,
        decimal OrderedQuantity,
        decimal UnitCost
    );

    public record ReceiveLineRequest(
        Guid PurchaseOrderLineId,
        decimal QuantityReceivedNow,
        // Sprint 3 / 3b — costo REAL de la recepción (spec §5.6); null = el de la OC
        decimal? UnitCostActual = null
    );

    public record ReceiveRequest(
        DateTime? Date,
        string? Notes,
        List<ReceiveLineRequest> Lines,
        // Bloque 5/6 — número de la factura del proveedor (obligatorio): la
        // entrada se concilia contra la OC ("la factura debe dar igual que la OC").
        string? InvoiceNumber = null
    );

    // ── Grid DevExtreme ──

    [HttpPost("dx")]
    public async Task<LoadResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions,
        [FromQuery] string? dateFrom = null, [FromQuery] string? dateTo = null)
    {
        // 4B (H6): rango opcional desde/hasta — instante ISO "Z" o fecha sola = día en Colombia (ColombiaTime)
        var fromUtc = ColombiaTime.ParseRangeBound(dateFrom, isUpperBound: false);
        var toUtc = ColombiaTime.ParseRangeBound(dateTo, isUpperBound: true);
        var baseQuery = _db.PurchaseOrders.AsNoTracking();
        if (fromUtc.HasValue) baseQuery = baseQuery.Where(po => po.Date >= fromUtc.Value);
        if (toUtc.HasValue) baseQuery = baseQuery.Where(po => po.Date < toUtc.Value);
        var query = baseQuery
            .Select(po => new
            {
                id = po.Id,
                docNumber = po.DocNumber,
                date = po.Date,
                expectedDate = po.ExpectedDate,
                supplierId = po.SupplierId,
                supplierName = po.Supplier.Name,
                brandId = po.BrandId,
                brandName = po.Brand != null ? po.Brand.Name : null,
                warehouseId = po.WarehouseId,
                warehouseName = po.Warehouse.Name,
                status = po.Status,
                total = po.Lines.Where(l => !l.IsDeleted).Sum(l => l.OrderedQuantity * l.UnitCost),
                notes = po.Notes,
                lastMovementId = po.LastMovementId,
                lastReceiptDate = po.LastMovementId != null ? po.LastMovement!.Date : (DateTime?)null,
                lastReceiptBy = po.LastMovementId != null ? po.LastMovement!.CreatedBy : null,
                createdAt = po.CreatedAt,
                createdBy = po.CreatedBy
            });

        loadOptions.RequireTotalCount = true;
        return await DataSourceLoader.LoadAsync(query, loadOptions);
    }

    // ── Get by ID with lines ──

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var po = await _db.PurchaseOrders
            .AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new
            {
                id = p.Id,
                docNumber = p.DocNumber,
                date = p.Date,
                expectedDate = p.ExpectedDate,
                supplierId = p.SupplierId,
                supplierName = p.Supplier.Name,
                brandId = p.BrandId,
                brandName = p.Brand != null ? p.Brand.Name : null,
                warehouseId = p.WarehouseId,
                warehouseName = p.Warehouse.Name,
                status = p.Status,
                notes = p.Notes,
                lastMovementId = p.LastMovementId,
                createdAt = p.CreatedAt,
                createdBy = p.CreatedBy,
                lines = p.Lines.Where(l => !l.IsDeleted).Select(l => new
                {
                    id = l.Id,
                    productId = l.ProductId,
                    productName = l.Product.Name,
                    productCode = l.Product.Code,
                    // "Código proveedor" en las líneas de la OC (sprint UX-claridad):
                    // el código POR PRESENTACIÓN manda; si no hay, cae al de producto
                    // (ManufacturerRef / "casa matriz").
                    supplierCode = l.ProductPresentation.SupplierCode,
                    sku = l.ProductPresentation.Sku,
                    manufacturerRef = l.Product.ManufacturerRef,
                    brandName = l.Product.Brand != null ? l.Product.Brand.Name : null,
                    productPresentationId = l.ProductPresentationId,
                    presentationName = l.ProductPresentation.BrandPresentation.DisplayName,
                    orderedQuantity = l.OrderedQuantity,
                    receivedQuantity = l.ReceivedQuantity,
                    pendingQuantity = l.OrderedQuantity - l.ReceivedQuantity,
                    unitCost = l.UnitCost,
                    // Bloque 2/3 (2026-09-01): al reabrir un borrador la línea trae la
                    // existencia actual (todas las bodegas) y el costo conocido vigente,
                    // igual que cuando se agrega desde el buscador (search-presentations).
                    currentStock = _db.InventoryItems
                        .Where(ii => ii.ProductPresentationId == l.ProductPresentationId)
                        .Sum(ii => (decimal?)ii.Quantity) ?? 0m,
                    lastPurchaseCost = _db.ProductCosts
                        .Where(c => c.ProductPresentationId == l.ProductPresentationId && c.IsCurrent)
                        .Select(c => c.LastPurchaseCost)
                        .FirstOrDefault(),
                    standardCost = _db.ProductCosts
                        .Where(c => c.ProductPresentationId == l.ProductPresentationId && c.IsCurrent)
                        .Select(c => (decimal?)c.StandardCost)
                        .FirstOrDefault()
                }).ToList()
            })
            .FirstOrDefaultAsync();

        if (po == null) return NotFound(new { error = "Orden de compra no encontrada." });

        // Desglose de existencia por bodega ("12 en Bodega A, 3 en Bodega B"), una
        // sola consulta para todas las líneas.
        var ppIds = po.lines.Select(l => l.productPresentationId).Distinct().ToList();
        var stockRows = await _db.InventoryItems.AsNoTracking()
            .Where(i => ppIds.Contains(i.ProductPresentationId) && i.Quantity != 0)
            .Select(i => new { i.ProductPresentationId, i.Quantity, WarehouseName = i.Warehouse.Name })
            .ToListAsync();
        var stockDetail = stockRows
            .GroupBy(s => s.ProductPresentationId)
            .ToDictionary(
                g => g.Key,
                g => string.Join(", ", g.OrderBy(x => x.WarehouseName).Select(x => $"{x.Quantity:0.##} en {x.WarehouseName}")));

        return Ok(new
        {
            po.id, po.docNumber, po.date, po.expectedDate, po.supplierId, po.supplierName,
            po.brandId, po.brandName, po.warehouseId, po.warehouseName, po.status, po.notes,
            po.lastMovementId, po.createdAt, po.createdBy,
            lines = po.lines.Select(l => new
            {
                l.id, l.productId, l.productName, l.productCode, l.supplierCode, l.sku, l.manufacturerRef,
                l.brandName, l.productPresentationId, l.presentationName, l.orderedQuantity,
                l.receivedQuantity, l.pendingQuantity, l.unitCost, l.currentStock,
                l.lastPurchaseCost, l.standardCost,
                stockDetail = stockDetail.TryGetValue(l.productPresentationId, out var d) ? d : ""
            }).ToList()
        });
    }

    // ── Pendientes por ingresar (backorder) — Bloque 5/6 ──
    // Líneas de OC abiertas (EMITIDA/PARCIAL) con cantidad aún por recibir.
    [HttpGet("pending")]
    public async Task<IActionResult> Pending([FromQuery] Guid? supplierId = null)
    {
        var q = _db.PurchaseOrders
            .Where(p => p.Status == PurchaseOrderStatus.ISSUED || p.Status == PurchaseOrderStatus.PARTIAL);
        if (supplierId is Guid sid) q = q.Where(p => p.SupplierId == sid);

        var rows = await q
            .SelectMany(p => p.Lines
                .Where(l => !l.IsDeleted && l.OrderedQuantity > l.ReceivedQuantity)
                .Select(l => new
                {
                    purchaseOrderId = p.Id,
                    docNumber = p.DocNumber,
                    status = p.Status,
                    date = p.Date,
                    expectedDate = p.ExpectedDate,
                    supplierId = p.SupplierId,
                    supplierName = p.Supplier.Name,
                    warehouseName = p.Warehouse.Name,
                    productId = l.ProductId,
                    productCode = l.Product.Code,
                    productName = l.Product.Name,
                    supplierCode = l.ProductPresentation.SupplierCode,
                    presentationName = l.ProductPresentation.BrandPresentation.DisplayName,
                    orderedQuantity = l.OrderedQuantity,
                    receivedQuantity = l.ReceivedQuantity,
                    pendingQuantity = l.OrderedQuantity - l.ReceivedQuantity,
                    unitCost = l.UnitCost
                }))
            .ToListAsync();

        var now = DateTime.UtcNow;
        var result = rows
            .Select(r => new
            {
                r.purchaseOrderId, r.docNumber, status = r.status.ToString(), r.date, r.expectedDate,
                r.supplierId, r.supplierName, r.warehouseName,
                r.productId, r.productCode, r.productName, r.supplierCode, r.presentationName,
                r.orderedQuantity, r.receivedQuantity, r.pendingQuantity, r.unitCost,
                daysOpen = (int)Math.Floor((now - r.date).TotalDays)
            })
            .OrderByDescending(r => r.daysOpen)
            .ToList();

        return Ok(result);
    }

    // ── Create DRAFT ──

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreatePurchaseOrderRequest req)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var userName = GetUserName();

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == req.SupplierId && s.IsActive);
        if (supplier == null) return BadRequest(new { error = "Proveedor no encontrado o inactivo." });

        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == req.WarehouseId);
        if (warehouse == null) return BadRequest(new { error = "Bodega no encontrada." });

        if (req.Lines == null || req.Lines.Count == 0)
            return BadRequest(new { error = "Debe agregar al menos una línea." });

        if (req.Lines.Any(l => l.OrderedQuantity <= 0))
            return BadRequest(new { error = "Todas las líneas deben tener cantidad mayor a 0." });

        if (req.Lines.Any(l => l.UnitCost < 0))
            return BadRequest(new { error = "El costo unitario no puede ser negativo." });

        var brandError = await ValidateBrandAsync(req.BrandId, req.Lines);
        if (brandError != null) return BadRequest(new { error = brandError });

        var po = new PurchaseOrder
        {
            TenantId = tenantId,
            Date = req.Date,
            SupplierId = req.SupplierId,
            BrandId = req.BrandId,
            WarehouseId = req.WarehouseId,
            ExpectedDate = req.ExpectedDate,
            Notes = req.Notes,
            Status = PurchaseOrderStatus.DRAFT,
            CreatedBy = userName
        };

        foreach (var lineReq in req.Lines)
        {
            po.Lines.Add(new PurchaseOrderLine
            {
                ProductId = lineReq.ProductId,
                ProductPresentationId = lineReq.ProductPresentationId,
                OrderedQuantity = lineReq.OrderedQuantity,
                ReceivedQuantity = 0,
                UnitCost = lineReq.UnitCost
            });
        }

        _db.PurchaseOrders.Add(po);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(GetById), new { id = po.Id }, new { id = po.Id });
    }

    // ── Update DRAFT ──

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdatePurchaseOrderRequest req)
    {
        var po = await _db.PurchaseOrders
            .FirstOrDefaultAsync(p => p.Id == id);

        if (po == null) return NotFound(new { error = "Orden de compra no encontrada." });
        if (po.Status != PurchaseOrderStatus.DRAFT)
            return BadRequest(new { error = "Solo se pueden editar órdenes en estado BORRADOR." });

        var userName = GetUserName();

        var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == req.SupplierId && s.IsActive);
        if (supplier == null) return BadRequest(new { error = "Proveedor no encontrado o inactivo." });

        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == req.WarehouseId);
        if (warehouse == null) return BadRequest(new { error = "Bodega no encontrada." });

        if (req.Lines == null || req.Lines.Count == 0)
            return BadRequest(new { error = "Debe agregar al menos una línea." });

        if (req.Lines.Any(l => l.OrderedQuantity <= 0))
            return BadRequest(new { error = "Todas las líneas deben tener cantidad mayor a 0." });

        var brandError = await ValidateBrandAsync(req.BrandId, req.Lines);
        if (brandError != null) return BadRequest(new { error = brandError });

        po.Date = req.Date;
        po.SupplierId = req.SupplierId;
        po.BrandId = req.BrandId;
        po.WarehouseId = req.WarehouseId;
        po.ExpectedDate = req.ExpectedDate;
        po.Notes = req.Notes;
        po.UpdatedAt = DateTime.UtcNow;
        po.UpdatedBy = userName;

        // Soft-delete old lines via bulk update (bypasses change tracker)
        await _db.PurchaseOrderLines
            .Where(l => l.PurchaseOrderId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.IsDeleted, true));

        // Add new lines directly to DbSet
        foreach (var lineReq in req.Lines)
        {
            _db.PurchaseOrderLines.Add(new PurchaseOrderLine
            {
                PurchaseOrderId = po.Id,
                ProductId = lineReq.ProductId,
                ProductPresentationId = lineReq.ProductPresentationId,
                OrderedQuantity = lineReq.OrderedQuantity,
                ReceivedQuantity = 0,
                UnitCost = lineReq.UnitCost
            });
        }

        await _db.SaveChangesAsync();
        return Ok(new { id = po.Id });
    }

    // ── Delete DRAFT ──

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var po = await _db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == id);
        if (po == null) return NotFound(new { error = "Orden de compra no encontrada." });
        if (po.Status != PurchaseOrderStatus.DRAFT)
            return BadRequest(new { error = po.Status switch {
                PurchaseOrderStatus.ISSUED => "Esta orden ya fue emitida. Use Cancelar para revertirla; no se puede eliminar.",
                PurchaseOrderStatus.PARTIAL or PurchaseOrderStatus.RECEIVED => "Esta orden ya tiene mercancía recibida (hay entradas de inventario). No se puede eliminar ni cancelar.",
                PurchaseOrderStatus.CANCELLED => "Esta orden ya está cancelada y queda como histórico.",
                _ => "Esta orden ya fue cerrada; no se puede eliminar." } });

        po.IsDeleted = true;
        po.UpdatedAt = DateTime.UtcNow;
        po.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();
        return Ok(new { id = po.Id, deleted = true });
    }

    // ── Issue (DRAFT → ISSUED) ──

    [HttpPost("{id:guid}/issue")]
    public async Task<IActionResult> Issue(Guid id)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var userName = GetUserName();

        var po = await _db.PurchaseOrders
            .Include(p => p.Lines)
            .FirstOrDefaultAsync(p => p.Id == id);

        if (po == null) return NotFound(new { error = "Orden de compra no encontrada." });
        if (po.Status != PurchaseOrderStatus.DRAFT)
            return BadRequest(new { error = "Solo se pueden emitir órdenes en estado BORRADOR." });
        if (!po.Lines.Any(l => !l.IsDeleted))
            return BadRequest(new { error = "La orden no tiene líneas." });

        // Generate DocNumber
        var now = DateTime.UtcNow;
        var year = now.Year;

        using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            var sequence = await _db.DocumentSequences
                .FromSqlRaw("SELECT * FROM DocumentSequences WITH (UPDLOCK) WHERE TenantId = {0} AND DocType = {1} AND [Year] = {2}", tenantId, "PO", year)
                .FirstOrDefaultAsync();

            if (sequence == null)
            {
                sequence = new DocumentSequence
                {
                    TenantId = tenantId,
                    DocType = "PO",
                    Year = year,
                    LastNumber = 0
                };
                _db.DocumentSequences.Add(sequence);
                await _db.SaveChangesAsync();

                sequence = await _db.DocumentSequences
                    .FromSqlRaw("SELECT * FROM DocumentSequences WITH (UPDLOCK) WHERE TenantId = {0} AND DocType = {1} AND [Year] = {2}", tenantId, "PO", year)
                    .FirstOrDefaultAsync();
            }

            sequence!.LastNumber++;
            var docNumber = $"PO-{year}-{sequence.LastNumber:D6}";

            po.DocNumber = docNumber;
            po.Status = PurchaseOrderStatus.ISSUED;
            po.UpdatedAt = now;
            po.UpdatedBy = userName;

            await _db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new { id = po.Id, docNumber, status = po.Status });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            _logger.LogError(ex, "Error al emitir orden de compra {Id}", id);

            if (_env.IsDevelopment())
                return StatusCode(500, new { error = "Error interno al emitir la orden.", detail = ex.Message, inner = ex.InnerException?.Message });

            return StatusCode(500, new { error = "Error interno al emitir la orden." });
        }
    }

    // ── Receive (ISSUED/PARTIAL → PARTIAL/RECEIVED) ──

    [HttpPost("{id:guid}/receive")]
    public async Task<IActionResult> Receive(Guid id, [FromBody] ReceiveRequest req)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var userName = GetUserName();

        var po = await _db.PurchaseOrders
            .Include(p => p.Lines.Where(l => !l.IsDeleted))
            .FirstOrDefaultAsync(p => p.Id == id);

        if (po == null) return NotFound(new { error = "Orden de compra no encontrada." });
        if (po.Status != PurchaseOrderStatus.ISSUED && po.Status != PurchaseOrderStatus.PARTIAL)
            return BadRequest(new { error = "Solo se pueden recibir órdenes en estado EMITIDA o PARCIAL." });

        if (req.Lines == null || req.Lines.Count == 0)
            return BadRequest(new { error = "Debe especificar al menos una línea a recibir." });

        // Bloque 5/6 — la factura del proveedor es obligatoria en la recepción.
        if (string.IsNullOrWhiteSpace(req.InvoiceNumber))
            return BadRequest(new { error = "El número de factura del proveedor es obligatorio para registrar la entrada." });

        // Validate each receive line — Sprint 3 / 3b: la recepción captura el
        // costo REAL (spec §5.6: verificar si cambió respecto al registrado)
        var poLinesById = po.Lines.ToDictionary(l => l.Id);
        var movementLines = new List<CreateMovementLineCommand>();
        var plan = new List<(PurchaseOrderLine poLine, decimal qty, decimal actualCost)>();

        foreach (var recvLine in req.Lines)
        {
            if (!poLinesById.TryGetValue(recvLine.PurchaseOrderLineId, out var poLine))
                return BadRequest(new { error = $"Línea {recvLine.PurchaseOrderLineId} no pertenece a esta orden." });

            if (recvLine.QuantityReceivedNow <= 0)
                return BadRequest(new { error = "La cantidad recibida debe ser mayor a 0." });

            var pending = poLine.OrderedQuantity - poLine.ReceivedQuantity;
            if (recvLine.QuantityReceivedNow > pending)
                return BadRequest(new { error = $"La cantidad recibida ({recvLine.QuantityReceivedNow}) excede la pendiente ({pending}) para el producto." });

            var actualCost = recvLine.UnitCostActual ?? poLine.UnitCost;
            if (actualCost <= 0)
                return BadRequest(new { error = "El costo real de la recepción debe ser mayor a 0." });

            plan.Add((poLine, recvLine.QuantityReceivedNow, actualCost));
            movementLines.Add(new CreateMovementLineCommand
            {
                ProductId = poLine.ProductId,
                ProductPresentationId = poLine.ProductPresentationId,
                Quantity = recvLine.QuantityReceivedNow,
                UnitCost = actualCost
            });
        }

        // Guard in-memory (tests): igual que ProductsAdmin/PriceGeneration
        var isRelational = _db.Database.IsRelational();
        await using var transaction = isRelational ? await _db.Database.BeginTransactionAsync() : null;
        try
        {
            var receiveDate = req.Date ?? DateTime.UtcNow;

            // 1. Verificación y actualización de costo (spec §5.6): si el costo
            //    real difiere del vigente, nueva versión vía ICostResolutionService
            //    (historial intacto, PVP conservado pero PvpStale). Punto único.
            // 2026-10-22: el costo se registra UNA vez por producto+presentación. Si el mismo SKU viene en
            // varias líneas de la orden con costos distintos, se aplica el PROMEDIO PONDERADO POR CANTIDAD
            // de esta recepción; antes se llamaba línea por línea y quedaba el de la última procesada, que
            // dependía del orden y era arbitrario. "costoAplicado" en las novedades es el que quedó.
            var novedades = new List<object>();
            foreach (var grupo in plan.GroupBy(p => new { p.poLine.ProductId, p.poLine.ProductPresentationId }))
            {
                var cantidadTotal = grupo.Sum(x => x.qty);
                var costoAplicado = cantidadTotal > 0
                    ? grupo.Sum(x => x.qty * x.actualCost) / cantidadTotal
                    : grupo.First().actualCost;

                var vigenteAntes = await _costs.GetCurrentAsync(grupo.Key.ProductId, grupo.Key.ProductPresentationId);
                var costoVigenteAntes = vigenteAntes?.StandardCost;

                var (current, costChanged) = await _costs.RegisterPurchaseCostAsync(
                    tenantId, grupo.Key.ProductId, grupo.Key.ProductPresentationId, costoAplicado, receiveDate, userName);

                foreach (var (poLine, qty, actualCost) in grupo)
                {
                    var faltante = poLine.OrderedQuantity - poLine.ReceivedQuantity - qty;
                    if (costChanged || faltante > 0 || actualCost != poLine.UnitCost || costoAplicado != actualCost)
                    {
                        novedades.Add(new
                        {
                            purchaseOrderLineId = poLine.Id,
                            productId = poLine.ProductId,
                            productPresentationId = poLine.ProductPresentationId,
                            recibido = qty,
                            faltante = faltante > 0 ? faltante : 0,
                            costoOC = poLine.UnitCost,
                            costoVigenteAntes,
                            costoReal = actualCost,
                            costoAplicado,
                            costoActualizado = costChanged,
                            pvpMarcadoDesactualizado = costChanged && current.PvpStale
                        });
                    }
                }
            }

            // 2. Documento soporte "ENTRADA" numerado (ENT-año-######, DocNumbers)
            //    + movimiento IN al inventario (flujo header/lines existente).
            //    SkipCostUpdate: el costo ya quedó registrado arriba.
            var invoiceNumber = req.InvoiceNumber!.Trim();
            var entNumber = await DocNumbers.NextAsync(_db, tenantId, "ENT");
            var movResult = await _movementService.CreateMovementAsync(new CreateMovementCommand
            {
                TenantId = tenantId,
                UserName = userName,
                Date = receiveDate,
                Type = InventoryMovementType.IN,
                WarehouseId = po.WarehouseId,
                SupplierId = po.SupplierId,
                Reason = $"Recepción OC {po.DocNumber}",
                ReferenceType = "PURCHASE_ORDER",
                ReferenceId = po.DocNumber,
                DocNumber = entNumber,
                InvoiceNumber = invoiceNumber,
                Notes = req.Notes,
                SkipCostUpdate = true,
                Lines = movementLines
            });

            // Update received quantities on PO lines
            foreach (var recvLine in req.Lines)
            {
                var poLine = poLinesById[recvLine.PurchaseOrderLineId];
                poLine.ReceivedQuantity += recvLine.QuantityReceivedNow;
            }

            // Update PO status
            var allReceived = po.Lines.All(l => l.ReceivedQuantity >= l.OrderedQuantity);
            po.Status = allReceived ? PurchaseOrderStatus.RECEIVED : PurchaseOrderStatus.PARTIAL;
            po.LastMovementId = movResult.MovementId;
            po.UpdatedAt = DateTime.UtcNow;
            po.UpdatedBy = userName;

            await _db.SaveChangesAsync();
            if (transaction != null) await transaction.CommitAsync();

            return Ok(new
            {
                id = po.Id,
                status = po.Status,
                movementId = movResult.MovementId,
                // Documento soporte de entrada + factura conciliada contra la OC
                entrada = entNumber,
                invoiceNumber,
                wasNegative = movResult.WasNegative,
                alertsGenerated = movResult.AlertsGenerated,
                // Reporte de novedades por documento (spec §5.6): faltantes y cambios de costo
                novedades
            });
        }
        catch (Exception ex)
        {
            if (transaction != null) await transaction.RollbackAsync();
            _logger.LogError(ex, "Error al recibir orden de compra {Id}", id);

            if (_env.IsDevelopment())
                return StatusCode(500, new { error = "Error interno al recibir la orden.", detail = ex.Message, inner = ex.InnerException?.Message });

            return StatusCode(500, new { error = "Error interno al recibir la orden." });
        }
    }

    // ── Cancel (DRAFT/ISSUED → CANCELLED) ──

    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id)
    {
        var po = await _db.PurchaseOrders
            .Include(p => p.Lines)
            .FirstOrDefaultAsync(p => p.Id == id);

        if (po == null) return NotFound(new { error = "Orden de compra no encontrada." });

        // Can cancel DRAFT or ISSUED only. PARTIAL cannot be cancelled (has received inventory).
        if (po.Status == PurchaseOrderStatus.PARTIAL)
            return BadRequest(new { error = "No se puede cancelar una orden con recepciones parciales. Ya se registró inventario." });
        if (po.Status == PurchaseOrderStatus.RECEIVED || po.Status == PurchaseOrderStatus.CLOSED)
            return BadRequest(new { error = "No se puede anular una orden recibida o cerrada." });
        if (po.Status == PurchaseOrderStatus.CANCELLED)
            return BadRequest(new { error = "La orden ya está anulada." });

        po.Status = PurchaseOrderStatus.CANCELLED;
        po.UpdatedAt = DateTime.UtcNow;
        po.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();
        return Ok(new { id = po.Id, status = po.Status });
    }

    // ── Close (RECEIVED → CLOSED) — CERRADA de la spec §5.5 ──

    [HttpPost("{id:guid}/close")]
    public async Task<IActionResult> Close(Guid id)
    {
        var po = await _db.PurchaseOrders.FirstOrDefaultAsync(p => p.Id == id);
        if (po == null) return NotFound(new { error = "Orden de compra no encontrada." });
        if (po.Status != PurchaseOrderStatus.RECEIVED)
            return BadRequest(new { error = "Solo se puede cerrar una orden completamente RECIBIDA." });

        po.Status = PurchaseOrderStatus.CLOSED;
        po.UpdatedAt = DateTime.UtcNow;
        po.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();
        return Ok(new { id = po.Id, status = po.Status });
    }

    // Sprint 3 / 3a — OC por marca (spec §5.5): si la OC declara marca, todas
    // las líneas deben ser de productos de esa marca.
    private async Task<string?> ValidateBrandAsync(Guid? brandId, List<PurchaseOrderLineRequest> lines)
    {
        if (brandId is not Guid bid) return null;
        var brand = await _db.Brands.FirstOrDefaultAsync(b => b.Id == bid && b.IsActive);
        if (brand == null) return "Marca no encontrada o inactiva.";

        var productIds = lines.Select(l => l.ProductId).Distinct().ToList();
        var offBrand = await _db.Products
            .Where(p => productIds.Contains(p.Id) && p.BrandId != bid)
            .Select(p => p.Name)
            .ToListAsync();
        if (offBrand.Count > 0)
            return $"La OC es de la marca '{brand.Name}' pero tiene productos de otra: {string.Join(", ", offBrand.Take(3))}{(offBrand.Count > 3 ? "…" : "")}.";
        return null;
    }

    private string GetUserName() => User.GetUserName();
}
