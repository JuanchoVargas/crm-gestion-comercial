using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Nemedi.CRM.Api.Infrastructure;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;

namespace Nemedi.CRM.Infrastructure.Data.Services;

public class InventoryMovementService : IInventoryMovementService
{
    private readonly ApplicationDbContext _db;
    private readonly ILogger<InventoryMovementService> _logger;
    private const int MaxConcurrencyRetries = 3;

    public InventoryMovementService(ApplicationDbContext db, ILogger<InventoryMovementService> logger)
    {
        _db = db;
        _logger = logger;
    }

    public async Task<CreateMovementResult> CreateMovementAsync(CreateMovementCommand cmd)
    {
        // Pre-load conversion factors: ProductPresentation → BrandPresentation.Content
        var ppIds = cmd.Lines
            .Select(l => l.ProductPresentationId)
            .Distinct()
            .ToList();
        var presentationFactors = ppIds.Any()
            ? await _db.ProductPresentations
                .Include(pp => pp.BrandPresentation)
                .Where(pp => ppIds.Contains(pp.Id))
                .ToDictionaryAsync(pp => pp.Id, pp => pp.BrandPresentation.Content)
            : new Dictionary<Guid, decimal>();

        // Force null for context-irrelevant fields
        var effectiveWarehouseToId = cmd.Type == InventoryMovementType.TRANSFER
            ? cmd.WarehouseToId : null;

        // Create movement header
        var movement = new InventoryMovement
        {
            Id = Guid.NewGuid(),
            TenantId = cmd.TenantId,
            Date = cmd.Date,
            Type = cmd.Type,
            WarehouseId = cmd.WarehouseId,
            WarehouseToId = effectiveWarehouseToId,
            SupplierId = cmd.SupplierId,
            Reason = cmd.Reason,
            Notes = cmd.Notes,
            ReferenceType = cmd.ReferenceType,
            ReferenceId = cmd.ReferenceId,
            DocNumber = cmd.DocNumber,
            InvoiceNumber = cmd.InvoiceNumber,
            WasNegative = false,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = cmd.UserName
        };
        _db.InventoryMovements.Add(movement);

        // Create lines
        foreach (var lineCmd in cmd.Lines)
        {
            decimal conversionFactor = 1m;
            if (presentationFactors.TryGetValue(lineCmd.ProductPresentationId, out var factor))
                conversionFactor = factor > 0 ? factor : 1m;

            _db.InventoryMovementLines.Add(new InventoryMovementLine
            {
                Id = Guid.NewGuid(),
                MovementId = movement.Id,
                ProductId = lineCmd.ProductId,
                ProductPresentationId = lineCmd.ProductPresentationId,
                Quantity = lineCmd.Quantity,
                UnitCost = lineCmd.UnitCost,
                ConversionFactor = conversionFactor
            });
        }

        // Update stock for each line
        bool wasNegativeDetected = false;
        var alertsToCreate = new List<StockAlert>();

        foreach (var lineCmd in cmd.Lines)
        {
            // El signo de cada tipo vive en StockDelta, compartido con la reconstrucción del
            // saldo a una fecha (R14): si se escribiera aquí aparte, el histórico y el stock
            // vivo se desviarían el día que alguien agregue un tipo de movimiento.
            if (cmd.Type == InventoryMovementType.TRANSFER && effectiveWarehouseToId.HasValue)
            {
                // Source warehouse: subtract
                var (negOrigen, alertsOrigen) = await UpdateSingleWarehouseStock(
                    cmd.TenantId, cmd.WarehouseId, lineCmd.ProductId, lineCmd.ProductPresentationId,
                    StockDelta.EnBodegaDelEncabezado(cmd.Type, lineCmd.Quantity), movement.Id, cmd.UserName);
                if (negOrigen) wasNegativeDetected = true;
                alertsToCreate.AddRange(alertsOrigen);

                // Destination warehouse: add
                var (negDest, alertsDest) = await UpdateSingleWarehouseStock(
                    cmd.TenantId, effectiveWarehouseToId.Value, lineCmd.ProductId, lineCmd.ProductPresentationId,
                    StockDelta.SumaEnBodegaDestino(cmd.Type, lineCmd.Quantity), movement.Id, cmd.UserName);
                if (negDest) wasNegativeDetected = true;
                alertsToCreate.AddRange(alertsDest);
            }
            else
            {
                decimal delta = StockDelta.EnBodegaDelEncabezado(cmd.Type, lineCmd.Quantity);

                var (neg, alerts) = await UpdateSingleWarehouseStock(
                    cmd.TenantId, cmd.WarehouseId, lineCmd.ProductId, lineCmd.ProductPresentationId,
                    delta, movement.Id, cmd.UserName);
                if (neg) wasNegativeDetected = true;
                alertsToCreate.AddRange(alerts);
            }
        }

        if (wasNegativeDetected)
            movement.WasNegative = true;

        if (alertsToCreate.Count > 0)
            _db.StockAlerts.AddRange(alertsToCreate);

        // Auto-resolve open alerts when stock corrects the condition
        int alertsAutoResolved = await AutoResolveAlerts(cmd, effectiveWarehouseToId);

        // Compute stock status for affected product/warehouse pairs
        var stockStatus = await ComputeStockStatus(cmd, effectiveWarehouseToId);

        // El último costo de compra lo fija SOLO una entrada (IN), nunca una devolución.
        // (salvo que el caller ya lo registrara vía ICostResolutionService — 3b)
        //
        // 2026-10-22: antes RETURN también lo pisaba. Una devolución —de cliente, o la que
        // genera anular una venta— no es una compra: su costo no es información nueva sobre
        // lo que nos cuesta el producto, y tomarlo como tal corrompe el margen de todo lo que
        // venga después. La anulación de venta se libraba de milagro, porque el controlador
        // manda UnitCost = null; pero una devolución creada a mano SÍ admite costo (el
        // endpoint solo bloquea IN y OUT manuales), y ese sí lo pisaba. La regla va aquí, en
        // el servicio, y no en la buena voluntad de cada caller.
        if (!cmd.SkipCostUpdate && cmd.Type == InventoryMovementType.IN)
        {
            // 2026-10-22: si el MISMO producto+presentación viene en VARIAS líneas del movimiento con
            // costos distintos, el costo que queda es el PROMEDIO PONDERADO POR CANTIDAD de esta entrada
            // (antes se registraba línea por línea y ganaba la última procesada: dependía del orden y era
            // arbitrario). Se registra UNA sola vez por SKU.
            var porSku = cmd.Lines
                .Where(l => l.UnitCost.HasValue && l.UnitCost.Value > 0 && l.Quantity > 0)
                .GroupBy(l => new { l.ProductId, l.ProductPresentationId });

            foreach (var grupo in porSku)
            {
                var cantidadTotal = grupo.Sum(l => l.Quantity);
                var costoPonderado = grupo.Sum(l => l.Quantity * l.UnitCost!.Value) / cantidadTotal;
                await UpdateProductCost(cmd.TenantId, grupo.Key.ProductId, grupo.Key.ProductPresentationId,
                    costoPonderado, cmd.Date, cmd.UserName);
            }
        }

        return new CreateMovementResult
        {
            MovementId = movement.Id,
            WasNegative = wasNegativeDetected,
            AlertsGenerated = alertsToCreate.Count,
            AlertsAutoResolved = alertsAutoResolved,
            StockStatus = stockStatus
        };
    }

    private async Task<(bool wasNegative, List<StockAlert> alerts)> UpdateSingleWarehouseStock(
        string tenantId, Guid warehouseId, Guid productId, Guid productPresentationId,
        decimal delta, Guid movementId, string userName)
    {
        var alerts = new List<StockAlert>();
        bool wasNegative = false;

        for (int attempt = 0; attempt < MaxConcurrencyRetries; attempt++)
        {
            try
            {
                // 2026-10-22 (incidente PO-2026-000009): la búsqueda usa EXACTAMENTE la clave del índice
                // único IX_InventoryItems_SKU (TenantId, WarehouseId, ProductId, ProductPresentationId),
                // SIN filtro de IsDeleted, y mira PRIMERO lo que ya está en el contexto:
                //  - Con el mismo SKU en dos líneas del mismo movimiento (orden con el producto repetido),
                //    la segunda línea no veía la fila que acababa de agregar la primera (todavía sin
                //    guardar), insertaba una segunda y SQL Server rechazaba con 2601: fallaba la recepción
                //    completa.
                //  - Con la fila borrada lógicamente, el filtro global la ocultaba y pasaba lo mismo.
                // Si la fila existe pero está borrada, se RESTAURA en vez de insertar otra.
                // SIEMPRE se prefiere la fila VIVA. Con el índice filtrado por IsDeleted=0 pueden coexistir
                // una borrada y una viva del mismo SKU: si se tomara la borrada y se restaurara, quedarían
                // DOS vivas y volvería el 2601. Por eso:
                //  1) en el contexto se buscan SOLO vivas (la que agregó o restauró otra línea);
                //  2) si no hay, se va a la BD sin filtros y con la viva de primera (OrderBy IsDeleted).
                // Así una borrada solo se restaura cuando no existe ninguna viva.
                var inventoryItem =
                    _db.InventoryItems.Local.FirstOrDefault(i =>
                        !i.IsDeleted &&
                        i.TenantId == tenantId &&
                        i.WarehouseId == warehouseId &&
                        i.ProductId == productId &&
                        i.ProductPresentationId == productPresentationId)
                    ?? await _db.InventoryItems
                        .IgnoreQueryFilters()
                        .Where(i =>
                            i.TenantId == tenantId &&
                            i.WarehouseId == warehouseId &&
                            i.ProductId == productId &&
                            i.ProductPresentationId == productPresentationId)
                        .OrderBy(i => i.IsDeleted)
                        .FirstOrDefaultAsync();

                if (inventoryItem != null && inventoryItem.IsDeleted)
                {
                    // Existencia borrada lógicamente: es la MISMA fila del índice único, así que se
                    // reactiva. Arranca en 0 (y no con la cantidad vieja, que quedó obsoleta al borrarla)
                    // para que el resultado sea idéntico al de insertar una fila nueva, que es lo que el
                    // código intentaba hacer; enseguida se le aplica el delta del movimiento.
                    inventoryItem.IsDeleted = false;
                    inventoryItem.Quantity = 0;
                }

                if (inventoryItem == null)
                {
                    inventoryItem = new InventoryItem
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        WarehouseId = warehouseId,
                        ProductId = productId,
                        ProductPresentationId = productPresentationId,
                        Quantity = 0,
                        MinStock = 0,
                        MaxStock = 0,
                        LastUpdated = DateTime.UtcNow,
                        CreatedAt = DateTime.UtcNow,
                        CreatedBy = userName
                    };
                    _db.InventoryItems.Add(inventoryItem);
                }

                inventoryItem.Quantity += delta;
                inventoryItem.LastUpdated = DateTime.UtcNow;
                inventoryItem.UpdatedAt = DateTime.UtcNow;
                inventoryItem.UpdatedBy = userName;

                wasNegative = inventoryItem.Quantity < 0;
                if (wasNegative)
                {
                    alerts.Add(new StockAlert
                    {
                        Id = Guid.NewGuid(),
                        TenantId = tenantId,
                        Type = StockAlertType.NegativeStock,
                        WarehouseId = warehouseId,
                        ProductId = productId,
                        ProductPresentationId = productPresentationId,
                        TriggeredAt = DateTime.UtcNow,
                        ReferenceType = "InventoryMovement",
                        ReferenceId = movementId.ToString(),
                        Message = $"Stock negativo detectado: {inventoryItem.Quantity:0} unidades",
                        IsResolved = false
                    });
                }
                else
                {
                    var effectiveMin = inventoryItem.MinStock > 0
                        ? inventoryItem.MinStock
                        : (await _db.Warehouses.Where(w => w.Id == warehouseId).Select(w => w.DefaultMinStock).FirstOrDefaultAsync());

                    if (effectiveMin > 0 && inventoryItem.Quantity < effectiveMin)
                    {
                        alerts.Add(new StockAlert
                        {
                            Id = Guid.NewGuid(),
                            TenantId = tenantId,
                            Type = StockAlertType.LowStock,
                            WarehouseId = warehouseId,
                            ProductId = productId,
                            ProductPresentationId = productPresentationId,
                            TriggeredAt = DateTime.UtcNow,
                            ReferenceType = "InventoryMovement",
                            ReferenceId = movementId.ToString(),
                            Message = $"Stock bajo: {inventoryItem.Quantity:0} unidades (mínimo: {effectiveMin:0})",
                            IsResolved = false
                        });
                    }
                }

                return (wasNegative, alerts);
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxConcurrencyRetries - 1)
            {
                _logger.LogWarning("Concurrency conflict on InventoryItem ({Product}/{Warehouse}), retry {Attempt}",
                    productId, warehouseId, attempt + 1);
                alerts.Clear();
                // Detach conflicting entities so next iteration re-reads from DB
                foreach (var entry in _db.ChangeTracker.Entries<InventoryItem>()
                    .Where(e => e.State == EntityState.Modified || e.State == EntityState.Added))
                {
                    if (entry.Entity.ProductId == productId && entry.Entity.WarehouseId == warehouseId)
                        entry.State = EntityState.Detached;
                }
            }
        }

        throw new InvalidOperationException($"Failed to update stock after {MaxConcurrencyRetries} retries (Product={productId}, Warehouse={warehouseId}).");
    }

    private async Task<int> AutoResolveAlerts(CreateMovementCommand cmd, Guid? effectiveWarehouseToId)
    {
        int resolved = 0;
        var affectedPairs = cmd.Lines
            .Select(l => new { l.ProductId, cmd.WarehouseId })
            .Distinct()
            .ToList();

        if (cmd.Type == InventoryMovementType.TRANSFER && effectiveWarehouseToId.HasValue)
        {
            var destPairs = cmd.Lines
                .Select(l => new { l.ProductId, WarehouseId = effectiveWarehouseToId.Value })
                .Distinct();
            affectedPairs = affectedPairs.Concat(destPairs).Distinct().ToList();
        }

        foreach (var pair in affectedPairs)
        {
            var openAlerts = await _db.StockAlerts
                .Where(a => a.TenantId == cmd.TenantId
                    && !a.IsResolved
                    && a.WarehouseId == pair.WarehouseId
                    && a.ProductId == pair.ProductId)
                .ToListAsync();

            if (!openAlerts.Any()) continue;

            var totalStock = await _db.InventoryItems
                .Where(i => i.TenantId == cmd.TenantId
                    && i.WarehouseId == pair.WarehouseId
                    && i.ProductId == pair.ProductId)
                .SumAsync(i => (decimal?)i.Quantity) ?? 0m;

            var warehouseDefaultMin = await _db.Warehouses
                .Where(w => w.Id == pair.WarehouseId)
                .Select(w => w.DefaultMinStock)
                .FirstOrDefaultAsync();

            foreach (var a in openAlerts)
            {
                if (a.Type == StockAlertType.NegativeStock && totalStock >= 0)
                {
                    a.IsResolved = true;
                    resolved++;
                }
                else if (a.Type == StockAlertType.LowStock)
                {
                    var itemMin = await _db.InventoryItems
                        .Where(i => i.TenantId == cmd.TenantId
                            && i.WarehouseId == pair.WarehouseId
                            && i.ProductId == pair.ProductId)
                        .Select(i => i.MinStock > 0 ? i.MinStock : warehouseDefaultMin)
                        .FirstOrDefaultAsync();

                    if (totalStock >= itemMin)
                    {
                        a.IsResolved = true;
                        resolved++;
                    }
                }
            }
        }

        return resolved;
    }

    private async Task<List<StockStatusItem>> ComputeStockStatus(CreateMovementCommand cmd, Guid? effectiveWarehouseToId)
    {
        var result = new List<StockStatusItem>();
        var affectedPairs = cmd.Lines
            .Select(l => new { l.ProductId, cmd.WarehouseId })
            .Distinct()
            .ToList();

        if (cmd.Type == InventoryMovementType.TRANSFER && effectiveWarehouseToId.HasValue)
        {
            var destPairs = cmd.Lines
                .Select(l => new { l.ProductId, WarehouseId = effectiveWarehouseToId.Value })
                .Distinct();
            affectedPairs = affectedPairs.Concat(destPairs).Distinct().ToList();
        }

        foreach (var pair in affectedPairs)
        {
            var currentStock = await _db.InventoryItems
                .Where(i => i.TenantId == cmd.TenantId
                    && i.WarehouseId == pair.WarehouseId
                    && i.ProductId == pair.ProductId)
                .SumAsync(i => (decimal?)i.Quantity) ?? 0m;

            var effMin = await _db.InventoryItems
                .Where(i => i.TenantId == cmd.TenantId
                    && i.WarehouseId == pair.WarehouseId
                    && i.ProductId == pair.ProductId)
                .Select(i => i.MinStock > 0
                    ? i.MinStock
                    : _db.Warehouses.Where(w => w.Id == pair.WarehouseId).Select(w => w.DefaultMinStock).FirstOrDefault())
                .FirstOrDefaultAsync();

            result.Add(new StockStatusItem
            {
                ProductId = pair.ProductId,
                WarehouseId = pair.WarehouseId,
                CurrentStock = currentStock,
                EffectiveMinStock = effMin
            });
        }

        return result;
    }

    private async Task UpdateProductCost(string tenantId, Guid productId, Guid productPresentationId,
        decimal unitCost, DateTime date, string userName)
    {
        // Opera sobre la versión VIGENTE (ProductCosts es versionado desde F1)
        var costRecord = await _db.ProductCosts
            .FirstOrDefaultAsync(pc =>
                pc.TenantId == tenantId &&
                pc.ProductId == productId &&
                pc.ProductPresentationId == productPresentationId &&
                pc.IsCurrent);

        if (costRecord == null)
        {
            costRecord = new ProductCost
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                ProductId = productId,
                ProductPresentationId = productPresentationId,
                StandardCost = 0,
                LastPurchaseCost = unitCost,
                LastPurchaseDate = date,
                EffectiveDate = DateTime.UtcNow,
                IsCurrent = true,
                PvpSource = PvpSources.Derived, // sin PVP capturado por usuario
                CreatedAt = DateTime.UtcNow,
                CreatedBy = userName
            };
            _db.ProductCosts.Add(costRecord);
        }
        else
        {
            costRecord.LastPurchaseCost = unitCost;
            costRecord.LastPurchaseDate = date;
            costRecord.UpdatedAt = DateTime.UtcNow;
            costRecord.UpdatedBy = userName;
        }
    }
}
