using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using Nemedi.CRM.Infrastructure.Data;
using DevExtreme.AspNet.Data;
using DevExtreme.AspNet.Data.ResponseModel;
using System.Security.Claims;

using Nemedi.CRM.Api.Infrastructure;

namespace Nemedi.CRM.Api.Controllers.Admin;

[Authorize(Roles = "SuperAdmin,Admin")]
[ApiController]
[Route("api/v1/admin/sales")]
public class SalesDocumentsController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly IInventoryMovementService _movementService;
    private readonly ILogger<SalesDocumentsController> _logger;
    private readonly IWebHostEnvironment _env;
    private readonly ICostResolutionService _costs;
    private readonly IPriceResolutionService _prices;

    public SalesDocumentsController(ApplicationDbContext db, IInventoryMovementService movementService, ILogger<SalesDocumentsController> logger, IWebHostEnvironment env, ICostResolutionService costs, IPriceResolutionService prices)
    {
        _db = db;
        _movementService = movementService;
        _logger = logger;
        _env = env;
        _costs = costs;
        _prices = prices;
    }

    // ── DTOs ──

    public record CreateSalesDocumentRequest(
        DateTime Date,
        Guid CustomerId,
        Guid WarehouseId,
        Guid SellerId,
        DeliveryType? DeliveryType,
        string? Notes,
        List<SalesDocumentLineRequest> Lines
    );

    public record UpdateSalesDocumentRequest(
        DateTime Date,
        Guid CustomerId,
        Guid WarehouseId,
        Guid SellerId,
        DeliveryType? DeliveryType,
        string? Notes,
        List<SalesDocumentLineRequest> Lines
    );

    public record SalesDocumentLineRequest(
        Guid ProductId,
        Guid ProductPresentationId,
        decimal Quantity
    );

    // Bloque 2 — cuerpo (opcional) del confirm: override del precio COBRADO por
    // línea (descuento otorgado) + autorización explícita de venta sin stock.
    public record ConfirmSalesRequest(
        List<ConfirmLineOverride>? Lines,
        bool AllowInsufficientStock
    );

    public record ConfirmLineOverride(
        Guid LineId,
        decimal? ChargedPrice
    );

    private static string MethodLabel(string method) => method switch {
        "CASH" => "Efectivo", "NEQUI" => "Nequi", "DAVIPLATA" => "Daviplata", "BANK_TRANSFER" => "Transferencia bancaria", _ => method };

    public record CreatePaymentRequest(
        DateTime PaymentDate,
        decimal Amount,
        string Method,
        string? Reference,
        string? Notes
    );

    // ── Grid DevExtreme ──

    [HttpPost("dx")]
    public async Task<LoadResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions, [FromQuery] string? status = null,
        [FromQuery] string? dateFrom = null, [FromQuery] string? dateTo = null)
    {
        var baseQuery = _db.SalesDocuments.AsNoTracking();
        // 4B (H6): rango opcional desde/hasta — instante ISO "Z" o fecha sola = día en Colombia (ColombiaTime)
        var fromUtc = ColombiaTime.ParseRangeBound(dateFrom, isUpperBound: false);
        var toUtc = ColombiaTime.ParseRangeBound(dateTo, isUpperBound: true);
        if (fromUtc.HasValue) baseQuery = baseQuery.Where(sd => sd.Date >= fromUtc.Value);
        if (toUtc.HasValue) baseQuery = baseQuery.Where(sd => sd.Date < toUtc.Value);
        // Filtro opcional por estado (p.ej. Inventario » Salidas solo muestra CONFIRMED)
        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<SalesDocumentStatus>(status, true, out var st))
            baseQuery = baseQuery.Where(sd => sd.Status == st);

        var query = baseQuery
            .Select(sd => new
            {
                id = sd.Id,
                docNumber = sd.DocNumber,
                date = sd.Date,
                customerId = sd.CustomerId,
                customerName = sd.Customer.Name,
                warehouseId = sd.WarehouseId,
                warehouseName = sd.Warehouse.Name,
                sellerId = sd.SellerId,
                sellerName = sd.SellerName,
                status = sd.Status,
                subtotal = sd.Subtotal,
                tax = sd.Tax,
                total = sd.Total,
                paymentStatus = sd.PaymentStatus,
                totalPaid = sd.Payments.Where(p => !p.IsDeleted).Sum(p => p.Amount),
                pendingBalance = sd.Total - sd.Payments.Where(p => !p.IsDeleted).Sum(p => p.Amount),
                // Sprint 4 — salida de la cadena: pedido origen, tipo de entrega
                // y valorización (utilidad visible en el grid, spec §5.9)
                orderId = sd.OrderId,
                orderDocNumber = sd.Order != null ? sd.Order.DocNumber : null,
                deliveryType = sd.DeliveryType,
                costoTotal = sd.Lines.Where(l => !l.IsDeleted).Sum(l => l.UnitCost * l.Quantity),
                utilidad = sd.Total - sd.Lines.Where(l => !l.IsDeleted).Sum(l => l.UnitCost * l.Quantity),
                notes = sd.Notes,
                createdAt = sd.CreatedAt,
                createdBy = sd.CreatedBy
            });

        loadOptions.RequireTotalCount = true;
        return await DataSourceLoader.LoadAsync(query, loadOptions);
    }

    // ── Get by ID with lines ──

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var doc = await _db.SalesDocuments
            .AsNoTracking()
            .Where(sd => sd.Id == id)
            .Select(sd => new
            {
                id = sd.Id,
                docNumber = sd.DocNumber,
                date = sd.Date,
                customerId = sd.CustomerId,
                customerName = sd.Customer.Name,
                warehouseId = sd.WarehouseId,
                warehouseName = sd.Warehouse.Name,
                sellerId = sd.SellerId,
                sellerName = sd.SellerName,
                status = sd.Status,
                subtotal = sd.Subtotal,
                tax = sd.Tax,
                total = sd.Total,
                paymentStatus = sd.PaymentStatus,
                totalPaid = sd.Payments.Where(p => !p.IsDeleted).Sum(p => p.Amount),
                pendingBalance = sd.Total - sd.Payments.Where(p => !p.IsDeleted).Sum(p => p.Amount),
                // Sprint 4 — salida de la cadena + valorización (spec §5.9)
                orderId = sd.OrderId,
                orderDocNumber = sd.Order != null ? sd.Order.DocNumber : null,
                deliveryType = sd.DeliveryType,
                costoTotal = sd.Lines.Where(l => !l.IsDeleted).Sum(l => l.UnitCost * l.Quantity),
                utilidad = sd.Total - sd.Lines.Where(l => !l.IsDeleted).Sum(l => l.UnitCost * l.Quantity),
                notes = sd.Notes,
                createdAt = sd.CreatedAt,
                createdBy = sd.CreatedBy,
                lines = sd.Lines.Where(l => !l.IsDeleted).Select(l => new
                {
                    id = l.Id,
                    productId = l.ProductId,
                    productName = l.Product.Name,
                    productCode = l.Product.Code,
                    brandName = l.Product.Brand != null ? l.Product.Brand.Name : null,
                    productPresentationId = l.ProductPresentationId,
                    presentationName = l.ProductPresentation.BrandPresentation.DisplayName,
                    quantity = l.Quantity,
                    unitPrice = l.UnitPrice,
                    // Precio de lista resuelto + descuento otorgado (Bloque 2)
                    listUnitPrice = l.ListUnitPrice,
                    descuento = l.ListUnitPrice > 0 ? (l.ListUnitPrice - l.UnitPrice) * l.Quantity : 0m,
                    unitCost = l.UnitCost,
                    lineTotal = l.LineTotal,
                    // Utilidad por línea (venta - costo del despacho)
                    utilidadLinea = l.LineTotal - l.UnitCost * l.Quantity,
                    priceListId = l.PriceListId
                }).ToList(),
                payments = sd.Payments.Where(p => !p.IsDeleted).OrderByDescending(p => p.PaymentDate).Select(p => new
                {
                    id = p.Id,
                    paymentDate = p.PaymentDate,
                    amount = p.Amount,
                    method = p.Method,
                    reference = p.Reference,
                    notes = p.Notes,
                    createdAt = p.CreatedAt,
                    createdBy = p.CreatedBy
                }).ToList()
            })
            .FirstOrDefaultAsync();

        if (doc == null) return NotFound(new { error = "Documento de venta no encontrado." });
        return Ok(doc);
    }

    // ── Create DRAFT ──

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateSalesDocumentRequest req)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(tenantId)) return Unauthorized(new { error = "Tenant no encontrado en el token" });

        var userName = GetUserName();

        // Validate customer
        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == req.CustomerId && c.IsActive);
        if (customer == null) return BadRequest(new { error = "Cliente no encontrado o inactivo." });

        // Validate warehouse
        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == req.WarehouseId);
        if (warehouse == null) return BadRequest(new { error = "Bodega no encontrada." });

        // Bloque 2 — vendedor obligatorio (entidad Seller; ya no del login)
        var seller = await _db.Sellers.FirstOrDefaultAsync(s => s.Id == req.SellerId && s.IsActive);
        if (seller == null) return BadRequest(new { error = "Vendedor no encontrado o inactivo." });

        if (req.Lines == null || req.Lines.Count == 0)
            return BadRequest(new { error = "Debe agregar al menos una línea." });

        var doc = new SalesDocument
        {
            TenantId = tenantId,
            Date = req.Date,
            CustomerId = req.CustomerId,
            WarehouseId = req.WarehouseId,
            SellerId = seller.Id,
            SellerName = seller.Name,   // snapshot para grid/impresión
            DeliveryType = req.DeliveryType,
            Status = SalesDocumentStatus.DRAFT,
            Notes = req.Notes,
            CreatedBy = userName
        };

        foreach (var lineReq in req.Lines)
        {
            doc.Lines.Add(new SalesDocumentLine
            {
                ProductId = lineReq.ProductId,
                ProductPresentationId = lineReq.ProductPresentationId,
                Quantity = lineReq.Quantity,
                UnitPrice = 0,
                LineTotal = 0
            });
        }

        _db.SalesDocuments.Add(doc);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(GetById), new { id = doc.Id }, new { id = doc.Id });
    }

    // ── Update DRAFT ──

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateSalesDocumentRequest req)
    {
        var doc = await _db.SalesDocuments
            .FirstOrDefaultAsync(sd => sd.Id == id);

        if (doc == null) return NotFound(new { error = "Documento no encontrado." });
        if (doc.Status != SalesDocumentStatus.DRAFT)
            return BadRequest(new { error = "Solo se pueden editar documentos en estado BORRADOR." });

        var userName = GetUserName();

        // Validate customer
        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == req.CustomerId && c.IsActive);
        if (customer == null) return BadRequest(new { error = "Cliente no encontrado o inactivo." });

        // Validate warehouse
        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(w => w.Id == req.WarehouseId);
        if (warehouse == null) return BadRequest(new { error = "Bodega no encontrada." });

        // Bloque 2 — vendedor obligatorio (entidad Seller)
        var seller = await _db.Sellers.FirstOrDefaultAsync(s => s.Id == req.SellerId && s.IsActive);
        if (seller == null) return BadRequest(new { error = "Vendedor no encontrado o inactivo." });

        if (req.Lines == null || req.Lines.Count == 0)
            return BadRequest(new { error = "Debe agregar al menos una línea." });

        doc.Date = req.Date;
        doc.CustomerId = req.CustomerId;
        doc.WarehouseId = req.WarehouseId;
        doc.SellerId = seller.Id;
        doc.SellerName = seller.Name;
        doc.DeliveryType = req.DeliveryType;
        doc.Notes = req.Notes;
        doc.UpdatedAt = DateTime.UtcNow;
        doc.UpdatedBy = userName;

        // Soft-delete old lines via bulk update (bypasses change tracker)
        await _db.SalesDocumentLines
            .Where(l => l.SalesDocumentId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.IsDeleted, true));

        // Add new lines directly to DbSet
        foreach (var lineReq in req.Lines)
        {
            _db.SalesDocumentLines.Add(new SalesDocumentLine
            {
                SalesDocumentId = doc.Id,
                ProductId = lineReq.ProductId,
                ProductPresentationId = lineReq.ProductPresentationId,
                Quantity = lineReq.Quantity,
                UnitPrice = 0,
                LineTotal = 0
            });
        }

        await _db.SaveChangesAsync();
        return Ok(new { id = doc.Id });
    }

    // ── Delete DRAFT ──

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var doc = await _db.SalesDocuments.FirstOrDefaultAsync(sd => sd.Id == id);
        if (doc == null) return NotFound(new { error = "Documento no encontrado." });
        if (doc.Status != SalesDocumentStatus.DRAFT)
            return BadRequest(new { error = doc.Status == SalesDocumentStatus.VOIDED
                ? "Este documento ya está anulado y queda como histórico."
                : "Este documento ya fue confirmado. Use Anular para revertirlo." });

        doc.IsDeleted = true;
        doc.UpdatedAt = DateTime.UtcNow;
        doc.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();
        return Ok(new { id = doc.Id, deleted = true });
    }

    // ── Lookup Prices (preview, no persist) ──

    [HttpPost("{id:guid}/lookup-prices")]
    public async Task<IActionResult> LookupPrices(Guid id)
    {
        var doc = await _db.SalesDocuments
            .AsNoTracking()
            .Include(sd => sd.Lines.Where(l => !l.IsDeleted))
                .ThenInclude(l => l.Product)
                    .ThenInclude(p => p.Brand)
            .Include(sd => sd.Lines.Where(l => !l.IsDeleted))
                .ThenInclude(l => l.ProductPresentation)
                    .ThenInclude(pp => pp.BrandPresentation)
            .FirstOrDefaultAsync(sd => sd.Id == id);

        if (doc == null) return NotFound(new { error = "Documento no encontrado." });

        var now = DateTime.UtcNow;
        var results = new List<object>();
        decimal subtotal = 0;

        foreach (var line in doc.Lines)
        {
            var (priceResult, priceError) = await LookupPriceForLine(doc.CustomerId, line.ProductPresentationId);

            // Lookup cost for below-cost warning
            decimal? baseCost = null;
            var costRecord = await _costs.Current
                .AsNoTracking()
                .Where(pc => pc.ProductId == line.ProductId && pc.ProductPresentationId == line.ProductPresentationId)
                .Select(pc => new { pc.StandardCost, pc.LastPurchaseCost })
                .FirstOrDefaultAsync();
            if (costRecord != null)
                baseCost = costRecord.StandardCost > 0 ? costRecord.StandardCost : costRecord.LastPurchaseCost;

            // Bloque 2 — stock disponible en la bodega de la venta (para avisar en el preview)
            var available = await GetAvailableStockAsync(doc.WarehouseId, line.ProductId, line.ProductPresentationId);

            if (priceResult != null)
            {
                var lineTotal = line.Quantity * priceResult.FinalPrice;
                subtotal += lineTotal;
                var belowCost = baseCost.HasValue && baseCost.Value > 0 && priceResult.FinalPrice < baseCost.Value;
                results.Add(new
                {
                    id = line.Id,   // id de la línea (para mapear el override de precio en el confirm)
                    productId = line.ProductId,
                    productName = line.Product?.Name,
                    brandName = line.Product?.Brand?.Name,
                    productPresentationId = line.ProductPresentationId,
                    presentationName = line.ProductPresentation?.BrandPresentation?.DisplayName,
                    quantity = line.Quantity,
                    // Precio de LISTA resuelto = referencia; el cobrado por defecto es el
                    // mismo, editable en el preview (descuento otorgado).
                    listUnitPrice = priceResult.FinalPrice,
                    unitPrice = priceResult.FinalPrice,
                    lineTotal,
                    priceListId = (Guid?)priceResult.PriceListId,
                    priceListName = priceResult.PriceListName,
                    priceLevel = priceResult.Level.ToString(),
                    found = true,
                    standardCost = baseCost,
                    belowCost,
                    available,
                    insufficientStock = available < line.Quantity
                });
            }
            else
            {
                results.Add(new
                {
                    id = line.Id,
                    productId = line.ProductId,
                    productName = line.Product?.Name,
                    brandName = line.Product?.Brand?.Name,
                    productPresentationId = line.ProductPresentationId,
                    presentationName = line.ProductPresentation?.BrandPresentation?.DisplayName,
                    quantity = line.Quantity,
                    listUnitPrice = (decimal?)null,
                    unitPrice = (decimal?)null,
                    lineTotal = (decimal?)null,
                    priceListId = (Guid?)null,
                    found = false,
                    error = priceError,
                    standardCost = baseCost,
                    belowCost = false,
                    available,
                    insufficientStock = available < line.Quantity
                });
            }
        }

        return Ok(new
        {
            lines = results,
            subtotal,
            tax = 0m,
            total = subtotal
        });
    }

    // ── Confirm (core logic) ──

    [HttpPost("{id:guid}/confirm")]
    public async Task<IActionResult> Confirm(Guid id, [FromBody] ConfirmSalesRequest? req = null)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var userName = GetUserName();

        var doc = await _db.SalesDocuments
            .Include(sd => sd.Lines.Where(l => !l.IsDeleted))
                .ThenInclude(l => l.Product)
            .Include(sd => sd.Lines.Where(l => !l.IsDeleted))
                .ThenInclude(l => l.ProductPresentation)
                    .ThenInclude(pp => pp.BrandPresentation)
            .FirstOrDefaultAsync(sd => sd.Id == id);

        if (doc == null) return NotFound(new { error = "Documento no encontrado." });
        if (doc.Status != SalesDocumentStatus.DRAFT)
            return BadRequest(new { error = "Solo se pueden confirmar documentos en estado BORRADOR." });
        if (doc.Lines.Count == 0)
            return BadRequest(new { error = "El documento no tiene líneas." });
        if (doc.Lines.Any(l => l.Quantity <= 0))
            return BadRequest(new { error = "Todas las líneas deben tener cantidad mayor a 0." });
        // Bloque 2 — vendedor obligatorio en la salida
        if (doc.SellerId == null)
            return BadRequest(new { error = "La salida requiere un vendedor. Asigne el vendedor antes de confirmar." });

        // Override del precio COBRADO por línea (descuento otorgado), indexado por línea
        var overrides = (req?.Lines ?? new List<ConfirmLineOverride>())
            .Where(o => o.ChargedPrice.HasValue)
            .ToDictionary(o => o.LineId, o => o.ChargedPrice!.Value);

        // Transacción solo en proveedor relacional (in-memory no la soporta; mismo
        // patrón que SalesOrdersController.Dispatch).
        var isRelational = _db.Database.IsRelational();
        await using var transaction = isRelational ? await _db.Database.BeginTransactionAsync() : null;
        try
        {
            var now = DateTime.UtcNow;
            var priceErrors = new List<object>();
            // costo por línea (resuelto una sola vez, reutilizado en snapshot + OUT)
            var lineCosts = new Dictionary<Guid, decimal?>();

            // 1. Resolver precio de LISTA por línea (motor con la lista efectiva del
            //    cliente por marca) y aplicar el precio COBRADO (override o lista).
            foreach (var line in doc.Lines)
            {
                var (priceResult, priceError) = await LookupPriceForLine(doc.CustomerId, line.ProductPresentationId);
                if (priceResult == null)
                {
                    priceErrors.Add(new
                    {
                        productId = line.ProductId,
                        productName = line.Product?.Name ?? "Unknown",
                        productPresentationId = line.ProductPresentationId,
                        presentationName = line.ProductPresentation?.BrandPresentation?.DisplayName,
                        error = priceError ?? "No se pudo resolver el precio."
                    });
                    continue;
                }

                // Precio de lista (referencia) y precio cobrado (editable)
                var listPrice = priceResult.FinalPrice;
                var charged = overrides.TryGetValue(line.Id, out var ov) && ov > 0 ? ov : listPrice;

                // Costo vigente (una sola resolución por línea)
                var costRecord = await _costs.Current
                    .AsNoTracking()
                    .Where(pc => pc.ProductId == line.ProductId && pc.ProductPresentationId == line.ProductPresentationId)
                    .Select(pc => new { pc.StandardCost, pc.LastPurchaseCost })
                    .FirstOrDefaultAsync();
                decimal? lineCost = costRecord == null
                    ? null
                    : (costRecord.StandardCost > 0 ? costRecord.StandardCost : costRecord.LastPurchaseCost);
                lineCosts[line.Id] = lineCost;

                // Regla dura: el precio COBRADO nunca por debajo del costo (aplica también
                // al descuento otorgado — el descuento no puede vender bajo costo).
                var baseCost = lineCost ?? 0m;
                if (baseCost > 0 && charged < baseCost)
                {
                    priceErrors.Add(new
                    {
                        productId = line.ProductId,
                        productName = line.Product?.Name ?? "Unknown",
                        productPresentationId = line.ProductPresentationId,
                        presentationName = line.ProductPresentation?.BrandPresentation?.DisplayName,
                        error = $"Precio cobrado ({charged:N2}) es inferior al costo ({baseCost:N2}). No se permite vender por debajo del costo."
                    });
                    continue;
                }

                // Snapshot congelado: lista resuelta + cobrado + costo
                line.ListUnitPrice = listPrice;
                line.UnitPrice = charged;
                line.LineTotal = line.Quantity * charged;
                line.UnitCost = lineCost ?? 0m;
                line.PriceListId = priceResult.PriceListId;
            }

            if (priceErrors.Count > 0)
            {
                if (transaction != null) await transaction.RollbackAsync();
                return BadRequest(new
                {
                    error = "No se pudo resolver o aplicar el precio para una o más líneas.",
                    details = priceErrors
                });
            }

            // 2. Validar stock disponible ANTES de descontar. Por defecto bloquea;
            //    solo con autorización explícita (AllowInsufficientStock) se permite
            //    la venta dejando stock negativo, con rastro en Notas.
            var stockErrors = new List<object>();
            foreach (var line in doc.Lines)
            {
                var available = await GetAvailableStockAsync(doc.WarehouseId, line.ProductId, line.ProductPresentationId);
                if (line.Quantity > available)
                {
                    stockErrors.Add(new
                    {
                        productId = line.ProductId,
                        productName = line.Product?.Name ?? "Unknown",
                        productPresentationId = line.ProductPresentationId,
                        presentationName = line.ProductPresentation?.BrandPresentation?.DisplayName,
                        requested = line.Quantity,
                        available,
                        error = $"Stock insuficiente: se piden {line.Quantity:N0} y hay {available:N0} disponibles."
                    });
                }
            }

            var allowInsufficient = req?.AllowInsufficientStock ?? false;
            if (stockErrors.Count > 0 && !allowInsufficient)
            {
                if (transaction != null) await transaction.RollbackAsync();
                return BadRequest(new
                {
                    error = "Stock insuficiente para una o más líneas.",
                    // La UI muestra la casilla de autorización explícita con esta bandera.
                    canAuthorize = true,
                    stockErrors
                });
            }

            // 3. Numeración SAL- (punto único, testable in-memory)
            var docNumber = await DocNumbers.NextAsync(_db, tenantId, "SAL");

            // 4. Totales
            var subtotal = doc.Lines.Sum(l => l.LineTotal);
            doc.Subtotal = subtotal;
            doc.Tax = 0;
            doc.Total = subtotal;
            doc.DocNumber = docNumber;
            doc.Status = SalesDocumentStatus.CONFIRMED;
            doc.PaymentStatus = PaymentStatus.PENDING;   // gancho para caja (spec §5.10)
            doc.UpdatedAt = now;
            doc.UpdatedBy = userName;

            // Rastro de autorización de venta sin stock suficiente
            if (stockErrors.Count > 0 && allowInsufficient)
            {
                var stamp = $"Venta autorizada sin stock suficiente por {userName} el {now:yyyy-MM-dd HH:mm}";
                doc.Notes = string.IsNullOrEmpty(doc.Notes) ? stamp : $"{doc.Notes} | {stamp}";
            }

            // 5. Movimiento OUT contra la bodega (costo vigente ya resuelto por línea)
            var movementLines = doc.Lines.Select(line => new CreateMovementLineCommand
            {
                ProductId = line.ProductId,
                ProductPresentationId = line.ProductPresentationId,
                Quantity = line.Quantity,
                UnitCost = lineCosts.TryGetValue(line.Id, out var c) ? c : null
            }).ToList();

            var movResult = await _movementService.CreateMovementAsync(new CreateMovementCommand
            {
                TenantId = tenantId,
                UserName = userName,
                Date = now,
                Type = InventoryMovementType.OUT,
                WarehouseId = doc.WarehouseId,
                Reason = $"Venta {docNumber}",
                ReferenceType = "SALE",
                ReferenceId = docNumber,
                Lines = movementLines
            });

            await _db.SaveChangesAsync();
            if (transaction != null) await transaction.CommitAsync();

            // Valorización (spec §5.9): utilidad y margen SOBRE VENTA
            var costoTotal = doc.Lines.Sum(l => l.UnitCost * l.Quantity);
            var utilidad = doc.Total - costoTotal;
            return Ok(new
            {
                id = doc.Id,
                docNumber,
                total = doc.Total,
                costoTotal,
                utilidad,
                margen = doc.Total != 0 ? Math.Round(utilidad / doc.Total * 100, 2) : 0,
                wasNegative = movResult.WasNegative,
                alertsGenerated = movResult.AlertsGenerated,
                authorizedInsufficientStock = stockErrors.Count > 0 && allowInsufficient
            });
        }
        catch (Exception ex)
        {
            if (transaction != null) await transaction.RollbackAsync();
            _logger.LogError(ex, "Error al confirmar venta {Id}", id);

            if (_env.IsDevelopment())
                return StatusCode(500, new { error = "Error interno al confirmar la venta.", detail = ex.Message, inner = ex.InnerException?.Message });

            return StatusCode(500, new { error = "Error interno al confirmar la venta." });
        }
    }

    // ── Payments: List ──

    [HttpGet("{id:guid}/payments")]
    public async Task<IActionResult> GetPayments(Guid id)
    {
        var doc = await _db.SalesDocuments.AsNoTracking().FirstOrDefaultAsync(sd => sd.Id == id);
        if (doc == null) return NotFound(new { error = "Documento de venta no encontrado." });

        var payments = await _db.SalesPayments
            .AsNoTracking()
            .Where(p => p.SalesDocumentId == id)
            .OrderByDescending(p => p.PaymentDate)
            .Select(p => new
            {
                id = p.Id,
                paymentDate = p.PaymentDate,
                amount = p.Amount,
                method = p.Method,
                reference = p.Reference,
                notes = p.Notes,
                createdAt = p.CreatedAt,
                createdBy = p.CreatedBy
            })
            .ToListAsync();

        var totalPaid = payments.Sum(p => p.amount);
        return Ok(new
        {
            total = doc.Total,
            totalPaid,
            pendingBalance = doc.Total - totalPaid,
            paymentStatus = doc.PaymentStatus,
            payments
        });
    }

    // ── Payments: Create ──

    [HttpPost("{id:guid}/payments")]
    public async Task<IActionResult> CreatePayment(Guid id, [FromBody] CreatePaymentRequest req)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var userName = GetUserName();

        var doc = await _db.SalesDocuments.FirstOrDefaultAsync(sd => sd.Id == id);
        if (doc == null) return NotFound(new { error = "Documento de venta no encontrado." });

        if (doc.Status != SalesDocumentStatus.CONFIRMED)
            return BadRequest(new { error = "Solo se pueden registrar pagos en ventas confirmadas." });

        if (req.Amount <= 0)
            return BadRequest(new { error = "El monto debe ser mayor a 0." });

        if (req.PaymentDate == default)
            return BadRequest(new { error = "La fecha de pago es requerida." });

        // Validate payment method
        if (!Enum.TryParse<PaymentMethod>(req.Method, true, out var method))
            return BadRequest(new { error = $"Método de pago inválido: {req.Method}. Valores válidos: CASH, NEQUI, DAVIPLATA, BANK_TRANSFER." });

        // ── Idempotency: detect duplicate payment (same sale, amount, method within 60s) ──
        var recentCutoff = DateTime.UtcNow.AddSeconds(-60);
        var duplicate = await _db.SalesPayments
            .FirstOrDefaultAsync(p =>
                p.SalesDocumentId == id
                && !p.IsDeleted
                && p.Amount == req.Amount
                && p.Method == method
                && p.CreatedAt >= recentCutoff);
        if (duplicate != null)
        {
            _logger.LogWarning("Duplicate payment detected for Sale {SaleId}: amount={Amount}, method={Method}, existingPaymentId={PaymentId}",
                id, req.Amount, method, duplicate.Id);
            return Ok(new { id = duplicate.Id, duplicate = true, message = "Pago duplicado detectado (mismo monto y método en los últimos 60 segundos)." });
        }

        // Calculate current total paid (excluding soft-deleted)
        var currentTotalPaid = await _db.SalesPayments
            .Where(p => p.SalesDocumentId == id && !p.IsDeleted)
            .SumAsync(p => p.Amount);

        var pendingBalance = doc.Total - currentTotalPaid;
        if (req.Amount > pendingBalance)
            return BadRequest(new { error = $"El monto ({req.Amount:N2}) excede el saldo pendiente ({pendingBalance:N2})." });

        const int maxRetries = 3;
        for (int attempt = 0; attempt < maxRetries; attempt++)
        {
            using var transaction = await _db.Database.BeginTransactionAsync();
            try
            {
                if (attempt > 0)
                {
                    // Re-read doc + recalc on retry
                    _db.Entry(doc).State = EntityState.Detached;
                    doc = await _db.SalesDocuments.FirstOrDefaultAsync(sd => sd.Id == id);
                    if (doc == null) return NotFound(new { error = "Documento de venta no encontrado." });
                    currentTotalPaid = await _db.SalesPayments
                        .Where(p => p.SalesDocumentId == id && !p.IsDeleted)
                        .SumAsync(p => p.Amount);
                    pendingBalance = doc.Total - currentTotalPaid;
                    if (req.Amount > pendingBalance)
                        return BadRequest(new { error = $"El monto ({req.Amount:N2}) excede el saldo pendiente ({pendingBalance:N2})." });
                }

                // ── Account integration (Phase 3): la cuenta se resuelve por método ANTES de tocar
                // el documento. 2026-09-18 (H2 / Bloque 5): sin cuenta activa → 400, sin pago huérfano.
                var methodString = method.ToString();
                // Prefer the default account for this payment method; fallback a la activa más antigua (determinista)
                var account = await _db.Accounts.FirstOrDefaultAsync(a =>
                    a.TenantId == tenantId
                    && a.PaymentMethod == methodString
                    && a.IsActive
                    && a.IsDefaultForPaymentMethod)
                    ?? await _db.Accounts.Where(a =>
                        a.TenantId == tenantId
                        && a.PaymentMethod == methodString
                        && a.IsActive).OrderBy(a => a.CreatedAt).FirstOrDefaultAsync();
                if (account == null)
                {
                    await transaction.RollbackAsync();
                    _logger.LogWarning("CreatePayment rechazado: sin cuenta activa para el método {Method} (SalesDocumentId={DocId})", methodString, id);
                    return BadRequest(new { error = $"El método de pago {MethodLabel(methodString)} no tiene una cuenta activa asociada. Configure la cuenta (Reportes » Cuentas) antes de registrar el pago." });
                }

                var payment = new SalesPayment
                {
                    TenantId = tenantId,
                    SalesDocumentId = id,
                    PaymentDate = req.PaymentDate,
                    Amount = req.Amount,
                    Method = method,
                    Reference = req.Reference,
                    Notes = req.Notes,
                    CreatedBy = userName
                };

                _db.SalesPayments.Add(payment);

                // Recalculate PaymentStatus
                var newTotalPaid = currentTotalPaid + req.Amount;
                doc.PaymentStatus = ComputePaymentStatus(newTotalPaid, doc.Total);
                doc.UpdatedAt = DateTime.UtcNow;
                doc.UpdatedBy = userName;

                // ── auto-create INCOME movement en la cuenta resuelta arriba ──
                string? accountWarning = null;
                Guid? accountMovementId = null;
                if (account != null)
                {
                    var newBalance = account.CurrentBalance + req.Amount;
                    var accountMovement = new AccountMovement
                    {
                        TenantId = tenantId,
                        AccountId = account.Id,
                        MovementType = AccountMovementType.INCOME,
                        Amount = req.Amount,
                        BalanceAfter = newBalance,
                        MovementDate = req.PaymentDate,
                        Description = $"Pago venta {doc.DocNumber}",
                        Reference = doc.DocNumber,
                        SourceEntityType = "SalesPayment",
                        SourceEntityId = payment.Id,
                        CreatedBy = userName
                    };
                    _db.AccountMovements.Add(accountMovement);
                    account.CurrentBalance = newBalance;
                    account.UpdatedAt = DateTime.UtcNow;
                    account.UpdatedBy = userName;
                    accountMovementId = accountMovement.Id;
                }
                // (el rechazo por falta de cuenta activa ocurre ANTES de crear el pago — H2 / Bloque 5)

                await _db.SaveChangesAsync();
                await transaction.CommitAsync();

                var result = new Dictionary<string, object?>
                {
                    ["id"] = payment.Id,
                    ["paymentStatus"] = doc.PaymentStatus,
                    ["totalPaid"] = newTotalPaid,
                    ["pendingBalance"] = doc.Total - newTotalPaid
                };
                if (accountMovementId.HasValue)
                    result["accountMovementId"] = accountMovementId.Value;
                if (accountWarning != null)
                    result["accountWarning"] = accountWarning;

                return CreatedAtAction(nameof(GetPayments), new { id }, result);
            }
            catch (DbUpdateConcurrencyException) when (attempt < maxRetries - 1)
            {
                await transaction.RollbackAsync();
                _logger.LogWarning("Concurrency conflict on CreatePayment (SaleId={Id}), retry {Attempt}", id, attempt + 1);
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                _logger.LogError(ex, "Error al registrar pago para venta {Id}", id);

                if (_env.IsDevelopment())
                    return StatusCode(500, new { error = "Error interno al registrar el pago.", detail = ex.Message, inner = ex.InnerException?.Message });

                return StatusCode(500, new { error = "Error interno al registrar el pago." });
            }
        }
        return StatusCode(409, new { error = "Conflicto de concurrencia al registrar pago. Intente de nuevo." });
    }

    // ── Payments: Void (soft delete) ──

    [HttpDelete("payments/{paymentId:guid}")]
    public async Task<IActionResult> VoidPayment(Guid paymentId)
    {
        var userName = GetUserName();

        var payment = await _db.SalesPayments.FirstOrDefaultAsync(p => p.Id == paymentId);
        if (payment == null) return NotFound(new { error = "Pago no encontrado." });

        var doc = await _db.SalesDocuments.FirstOrDefaultAsync(sd => sd.Id == payment.SalesDocumentId);
        if (doc == null) return NotFound(new { error = "Documento de venta no encontrado." });

        const int maxRetries = 3;
        for (int attempt = 0; attempt < maxRetries; attempt++)
        {
            using var transaction = await _db.Database.BeginTransactionAsync();
            try
            {
                if (attempt > 0)
                {
                    // Re-read entities on retry
                    _db.Entry(payment).State = EntityState.Detached;
                    _db.Entry(doc).State = EntityState.Detached;
                    payment = await _db.SalesPayments.FirstOrDefaultAsync(p => p.Id == paymentId);
                    if (payment == null) return NotFound(new { error = "Pago no encontrado." });
                    doc = await _db.SalesDocuments.FirstOrDefaultAsync(sd => sd.Id == payment.SalesDocumentId);
                    if (doc == null) return NotFound(new { error = "Documento de venta no encontrado." });
                }

                // 1. Soft-delete the payment
                payment.IsDeleted = true;
                payment.UpdatedAt = DateTime.UtcNow;
                payment.UpdatedBy = userName;

                // 2. Reverse the associated AccountMovement (if any)
                Guid? reversalMovementId = null;
                var originalMovement = await _db.AccountMovements
                    .FirstOrDefaultAsync(m =>
                        m.SourceEntityType == "SalesPayment"
                        && m.SourceEntityId == paymentId
                        && !m.IsDeleted);

                if (originalMovement != null)
                {
                    // Idempotency: check if a reversal already exists for this movement
                    var alreadyReversed = await _db.AccountMovements
                        .AnyAsync(m =>
                            m.RelatedMovementId == originalMovement.Id
                            && m.MovementType == AccountMovementType.EXPENSE
                            && !m.IsDeleted);

                    if (!alreadyReversed)
                    {
                        var account = await _db.Accounts.FirstOrDefaultAsync(a => a.Id == originalMovement.AccountId);
                        if (account != null)
                        {
                            var newBalance = account.CurrentBalance - originalMovement.Amount;
                            var reversalMovement = new AccountMovement
                            {
                                TenantId = originalMovement.TenantId,
                                AccountId = originalMovement.AccountId,
                                MovementType = AccountMovementType.EXPENSE,
                                Amount = originalMovement.Amount,
                                BalanceAfter = newBalance,
                                MovementDate = DateTime.UtcNow,
                                Description = $"Reversa pago anulado — {doc.DocNumber}",
                                Reference = doc.DocNumber,
                                SourceEntityType = "SalesPayment",
                                SourceEntityId = paymentId,
                                RelatedMovementId = originalMovement.Id,
                                CreatedBy = userName
                            };
                            _db.AccountMovements.Add(reversalMovement);
                            account.CurrentBalance = newBalance;
                            account.UpdatedAt = DateTime.UtcNow;
                            account.UpdatedBy = userName;
                            reversalMovementId = reversalMovement.Id;
                        }
                        else
                        {
                            _logger.LogWarning("VoidPayment: Cuenta {AccountId} no encontrada para reversa de movimiento {MovementId}",
                                originalMovement.AccountId, originalMovement.Id);
                        }
                    }
                }

                // 3. Recalculate PaymentStatus (excluding this payment now)
                var newTotalPaid = await _db.SalesPayments
                    .Where(p => p.SalesDocumentId == doc.Id && p.Id != paymentId && !p.IsDeleted)
                    .SumAsync(p => p.Amount);

                doc.PaymentStatus = ComputePaymentStatus(newTotalPaid, doc.Total);
                doc.UpdatedAt = DateTime.UtcNow;
                doc.UpdatedBy = userName;

                await _db.SaveChangesAsync();
                await transaction.CommitAsync();

                var result = new Dictionary<string, object?>
                {
                    ["id"] = paymentId,
                    ["voided"] = true,
                    ["paymentStatus"] = doc.PaymentStatus,
                    ["totalPaid"] = newTotalPaid,
                    ["pendingBalance"] = doc.Total - newTotalPaid
                };
                if (reversalMovementId.HasValue)
                    result["reversalMovementId"] = reversalMovementId.Value;

                return Ok(result);
            }
            catch (DbUpdateConcurrencyException) when (attempt < maxRetries - 1)
            {
                await transaction.RollbackAsync();
                _logger.LogWarning("Concurrency conflict on VoidPayment ({PaymentId}), retry {Attempt}", paymentId, attempt + 1);
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                _logger.LogError(ex, "Error al anular pago {PaymentId}", paymentId);

                if (_env.IsDevelopment())
                    return StatusCode(500, new { error = "Error interno al anular el pago.", detail = ex.Message });

                return StatusCode(500, new { error = "Error interno al anular el pago." });
            }
        }
        return StatusCode(409, new { error = "Conflicto de concurrencia al anular pago. Intente de nuevo." });
    }

    // ── Void Sale (full reversal) ──

    [HttpPost("{id:guid}/void")]
    public async Task<IActionResult> VoidSale(Guid id)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? "";
        var userName = GetUserName();

        var doc = await _db.SalesDocuments
            .Include(sd => sd.Lines.Where(l => !l.IsDeleted))
            .FirstOrDefaultAsync(sd => sd.Id == id);

        if (doc == null) return NotFound(new { error = "Documento de venta no encontrado." });

        // Idempotency: already voided
        if (doc.Status == SalesDocumentStatus.VOIDED)
            return Ok(new { id, voided = true, message = "La venta ya fue anulada previamente." });

        if (doc.Status != SalesDocumentStatus.CONFIRMED)
            return BadRequest(new { error = "Solo se pueden anular ventas confirmadas." });

        const int maxRetries = 3;
        for (int attempt = 0; attempt < maxRetries; attempt++)
        {
            using var transaction = await _db.Database.BeginTransactionAsync();
            try
            {
                if (attempt > 0)
                {
                    // Detach all tracked entities for clean re-read
                    foreach (var entry in _db.ChangeTracker.Entries().ToList())
                        entry.State = EntityState.Detached;
                    doc = await _db.SalesDocuments
                        .Include(sd => sd.Lines.Where(l => !l.IsDeleted))
                        .FirstOrDefaultAsync(sd => sd.Id == id);
                    if (doc == null) return NotFound(new { error = "Documento de venta no encontrado." });
                    if (doc.Status == SalesDocumentStatus.VOIDED)
                        return Ok(new { id, voided = true, message = "La venta ya fue anulada previamente." });
                }

                var now = DateTime.UtcNow;
                var reversedPayments = new List<Guid>();
                var reversedAccountMovements = new List<Guid>();

                // 1. Void all active payments (+ reverse their account movements)
                var activePayments = await _db.SalesPayments
                    .Where(p => p.SalesDocumentId == id && !p.IsDeleted)
                    .ToListAsync();

                foreach (var payment in activePayments)
                {
                    payment.IsDeleted = true;
                    payment.UpdatedAt = now;
                    payment.UpdatedBy = userName;
                    reversedPayments.Add(payment.Id);

                    // Reverse associated AccountMovement (same logic as VoidPayment)
                    var originalMovement = await _db.AccountMovements
                        .FirstOrDefaultAsync(m =>
                            m.SourceEntityType == "SalesPayment"
                            && m.SourceEntityId == payment.Id
                            && !m.IsDeleted);

                    if (originalMovement != null)
                    {
                        var alreadyReversed = await _db.AccountMovements
                            .AnyAsync(m =>
                                m.RelatedMovementId == originalMovement.Id
                                && m.MovementType == AccountMovementType.EXPENSE
                                && !m.IsDeleted);

                        if (!alreadyReversed)
                        {
                            var account = await _db.Accounts.FirstOrDefaultAsync(a => a.Id == originalMovement.AccountId);
                            if (account != null)
                            {
                                var newBalance = account.CurrentBalance - originalMovement.Amount;
                                var reversalMovement = new AccountMovement
                                {
                                    TenantId = tenantId,
                                    AccountId = account.Id,
                                    MovementType = AccountMovementType.EXPENSE,
                                    Amount = originalMovement.Amount,
                                    BalanceAfter = newBalance,
                                    MovementDate = now,
                                    Description = $"Reversa anulación venta {doc.DocNumber}",
                                    Reference = doc.DocNumber,
                                    SourceEntityType = "SalesPayment",
                                    SourceEntityId = payment.Id,
                                    RelatedMovementId = originalMovement.Id,
                                    CreatedBy = userName
                                };
                                _db.AccountMovements.Add(reversalMovement);
                                account.CurrentBalance = newBalance;
                                account.UpdatedAt = now;
                                account.UpdatedBy = userName;
                                reversedAccountMovements.Add(reversalMovement.Id);
                            }
                        }
                    }
                }

                // 2. Reverse inventory: create RETURN movement to restore stock
                Guid? returnMovementId = null;
                if (doc.Lines.Any())
                {
                    var returnLines = doc.Lines.Select(line => new CreateMovementLineCommand
                    {
                        ProductId = line.ProductId,
                        ProductPresentationId = line.ProductPresentationId,
                        Quantity = line.Quantity,
                        UnitCost = null // RETURN from void — no cost update needed
                    }).ToList();

                    var movResult = await _movementService.CreateMovementAsync(new CreateMovementCommand
                    {
                        TenantId = tenantId,
                        UserName = userName,
                        Date = now,
                        Type = InventoryMovementType.RETURN,
                        WarehouseId = doc.WarehouseId,
                        Reason = $"Anulación venta {doc.DocNumber}",
                        ReferenceType = "SALE_VOID",
                        ReferenceId = doc.DocNumber,
                        Lines = returnLines
                    });
                    returnMovementId = movResult.MovementId;
                }

                // 3. Mark document as VOIDED
                doc.Status = SalesDocumentStatus.VOIDED;
                doc.PaymentStatus = PaymentStatus.PENDING;
                doc.UpdatedAt = now;
                doc.UpdatedBy = userName;
                doc.Notes = string.IsNullOrEmpty(doc.Notes)
                    ? $"ANULADA por {userName} el {now:yyyy-MM-dd HH:mm}"
                    : $"{doc.Notes} | ANULADA por {userName} el {now:yyyy-MM-dd HH:mm}";

                await _db.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new
                {
                    id,
                    voided = true,
                    docNumber = doc.DocNumber,
                    returnMovementId,
                    reversedPayments = reversedPayments.Count,
                    reversedAccountMovements = reversedAccountMovements.Count
                });
            }
            catch (DbUpdateConcurrencyException) when (attempt < maxRetries - 1)
            {
                await transaction.RollbackAsync();
                _logger.LogWarning("Concurrency conflict on VoidSale ({Id}), retry {Attempt}", id, attempt + 1);
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                _logger.LogError(ex, "Error al anular venta {Id}", id);

                if (_env.IsDevelopment())
                    return StatusCode(500, new { error = "Error interno al anular la venta.", detail = ex.Message, inner = ex.InnerException?.Message });

                return StatusCode(500, new { error = "Error interno al anular la venta." });
            }
        }
        return StatusCode(409, new { error = "Conflicto de concurrencia al anular la venta. Intente de nuevo." });
    }

    // ── Private helpers ──

    private static PaymentStatus ComputePaymentStatus(decimal totalPaid, decimal total)
    {
        if (totalPaid <= 0) return PaymentStatus.PENDING;
        if (totalPaid >= total) return PaymentStatus.PAID;
        return PaymentStatus.PARTIAL;
    }

    private string GetUserName() => User.GetUserName();

    // Bloque 2 — stock disponible de un producto/presentación en una bodega.
    // InventoryItem.ProductPresentationId no es nullable (ya no hay "unidad base"),
    // así que la coincidencia es exacta. El filtro global de tenant + IsDeleted
    // aplica automáticamente.
    private async Task<decimal> GetAvailableStockAsync(Guid warehouseId, Guid productId, Guid productPresentationId)
    {
        var qty = await _db.InventoryItems
            .AsNoTracking()
            .Where(i => i.WarehouseId == warehouseId
                && i.ProductId == productId
                && i.ProductPresentationId == productPresentationId)
            .Select(i => (decimal?)i.Quantity)
            .FirstOrDefaultAsync();
        return qty ?? 0m;
    }

    // Sprint 3 / 1d: el precio de una línea de venta SIEMPRE sale del motor
    // (IPriceResolutionService) con la lista efectiva del cliente para la marca
    // del producto (decisión 16/07: asignación cliente×marca, sin fallback).
    // Devuelve (resultado, null) o (null, motivo claro para el usuario).
    private async Task<(PriceResolutionResult? result, string? error)> LookupPriceForLine(Guid customerId, Guid productPresentationId)
    {
        try
        {
            var r = await _prices.ResolveForCustomerAsync(productPresentationId, customerId);
            return (r, null);
        }
        catch (PriceResolutionException ex)
        {
            return (null, ex.Message);
        }
    }

}
