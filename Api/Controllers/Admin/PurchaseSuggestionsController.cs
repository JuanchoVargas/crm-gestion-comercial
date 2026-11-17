using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Api.Infrastructure;

namespace Nemedi.CRM.Api.Controllers.Admin;

/// <summary>
/// Bloque 5/6 — SUGERIDO DE COMPRA. "El sistema debería decir qué comprar":
/// parte de los faltantes (stock actual &lt; mínimo efectivo, reutiliza
/// InventoryItems) y sugiere cuánto pedir (objetivo − actual). Agrupa POR
/// PROVEEDOR a través de la marca del producto (vínculo SupplierBrand), con
/// regla HÍBRIDA multi-proveedor:
///   (1) marca con proveedor PRINCIPAL → agrupa ahí   (flag pendiente 4a);
///   (2) marca con un solo proveedor    → usa ese;
///   (3) marca con varios, ninguno principal → grupo "Elegir proveedor"
///       (el usuario asigna por línea);
///   (0) marca sin proveedor → "Sin proveedor asignado" (vincular primero).
/// Cada línea trae los proveedores candidatos para poder reasignarla.
/// Regla del cliente: un producto SIN stock mínimo definido no se sugiere.
/// </summary>
[Authorize(Roles = "SuperAdmin,Admin")]
[ApiController]
[Route("api/v1/admin/purchase-suggestions")]
public class PurchaseSuggestionsController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly ILogger<PurchaseSuggestionsController> _logger;

    public PurchaseSuggestionsController(ApplicationDbContext db, ILogger<PurchaseSuggestionsController> logger)
    {
        _db = db;
        _logger = logger;
    }

    // ── GET: sugerido con grupos por proveedor + "Elegir proveedor" + "Sin asignar" ──
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] Guid? warehouseId = null)
    {
        // 1. Proyección SIMPLE (idéntica a GetStockDx, que sí resuelve la
        //    presentación) — el mínimo efectivo se calcula en memoria para NO
        //    meter navegaciones en el WHERE (eso rompía el join de presentación).
        var raw = await _db.InventoryItems
            .Select(i => new
            {
                i.ProductId,
                i.ProductPresentationId,
                i.WarehouseId,
                warehouseName = i.Warehouse.Name,
                productName = i.Product.Name,
                productCode = i.Product.Code,
                brandId = i.Product.BrandId,
                brandName = i.Product.Brand != null ? i.Product.Brand.Name : null,
                supplierCode = i.ProductPresentation.SupplierCode,
                presentationName = i.ProductPresentation.BrandPresentation.DisplayName,
                currentStock = i.Quantity,
                rawMin = i.MinStock,
                rawMax = i.MaxStock,
                whMin = i.Warehouse.DefaultMinStock,
                whMax = i.Warehouse.DefaultMaxStock
            })
            .ToListAsync();

        var withEff = raw
            .Select(x => new
            {
                x.ProductId, x.ProductPresentationId, x.WarehouseId, x.warehouseName,
                x.productName, x.productCode, x.brandId, x.brandName, x.supplierCode,
                x.presentationName, x.currentStock,
                minStock = x.rawMin > 0 ? x.rawMin : x.whMin,
                maxStock = x.rawMax > 0 ? x.rawMax : x.whMax
            })
            .ToList();

        var sinMinimo = withEff.Count(x => x.minStock <= 0);

        var faltantes = withEff
            .Where(x => x.minStock > 0 && x.currentStock < x.minStock)
            .Where(x => warehouseId == null || x.WarehouseId == warehouseId)
            .ToList();

        // 2. Proveedores activos por marca (candidatos). Un mismo brand puede
        //    tener varios. (El flag "principal" llega con 4a; por ahora null.)
        var brandSuppliers = await _db.SupplierBrands
            .Join(_db.Suppliers.Where(s => s.IsActive), sb => sb.SupplierId, s => s.Id,
                (sb, s) => new { sb.BrandId, SupplierId = s.Id, SupplierName = s.Name, IsPrimary = sb.IsPrimary ?? false })
            .OrderBy(x => x.SupplierName)
            .ToListAsync();
        var candidatesByBrand = brandSuppliers
            .GroupBy(x => x.BrandId)
            .ToDictionary(g => g.Key, g => g.Select(x => new SupplierRef(x.SupplierId, x.SupplierName)).ToList());
        // #4a — proveedor PRINCIPAL por marca (regla 1): si la marca lo tiene, ahí agrupa.
        var primaryByBrand = brandSuppliers
            .Where(x => x.IsPrimary)
            .GroupBy(x => x.BrandId)
            .ToDictionary(g => g.Key, g => new SupplierRef(g.First().SupplierId, g.First().SupplierName));

        // 3. Costo vigente por (producto, presentación) para prefill.
        var currentCosts = await _db.ProductCosts
            .Where(c => c.IsCurrent)
            .Select(c => new { c.ProductId, c.ProductPresentationId, c.StandardCost })
            .ToListAsync();
        var costMap = currentCosts
            .GroupBy(c => (c.ProductId, c.ProductPresentationId))
            .ToDictionary(g => g.Key, g => g.First().StandardCost);

        // 4. Productos ya presentes en OC BORRADOR (para marcar posible duplicado).
        var draftKeys = await _db.PurchaseOrderLines
            .Where(l => !l.IsDeleted && l.PurchaseOrder.Status == PurchaseOrderStatus.DRAFT && !l.PurchaseOrder.IsDeleted)
            .Select(l => new { l.ProductId, l.ProductPresentationId })
            .Distinct()
            .ToListAsync();
        var inDraft = draftKeys.Select(k => (k.ProductId, k.ProductPresentationId)).ToHashSet();

        // 5. Armar líneas y repartir en buckets.
        var supplierGroups = new Dictionary<Guid, SuggestionGroupBuilder>();
        var chooseLines = new List<object>();     // varios candidatos, ninguno principal
        var unassignedLines = new List<object>(); // cero candidatos

        foreach (var f in faltantes)
        {
            var target = f.maxStock > f.currentStock ? f.maxStock : f.minStock;
            var suggested = target - f.currentStock;
            if (suggested <= 0) continue;

            costMap.TryGetValue((f.ProductId, f.ProductPresentationId), out var unitCost);
            var candidates = (f.brandId is Guid bId && candidatesByBrand.TryGetValue(bId, out var c)) ? c : new List<SupplierRef>();

            // Proveedor efectivo (regla híbrida):
            //   (1) marca con principal → ese; (2) un solo candidato → ese;
            //   (3) varios sin principal → null (grupo "Elegir proveedor").
            SupplierRef? effective = null;
            if (f.brandId is Guid pbId && primaryByBrand.TryGetValue(pbId, out var prim)) effective = prim;
            else if (candidates.Count == 1) effective = candidates[0];

            var line = new
            {
                productId = f.ProductId,
                productPresentationId = f.ProductPresentationId,
                productName = f.productName,
                productCode = f.productCode,
                presentationName = f.presentationName,
                supplierCode = f.supplierCode,
                brandId = f.brandId,
                brandName = f.brandName,
                warehouseId = f.WarehouseId,
                warehouseName = f.warehouseName,
                currentStock = f.currentStock,
                minStock = f.minStock,
                maxStock = f.maxStock,
                suggestedQty = suggested,
                unitCost,
                inDraftOc = inDraft.Contains((f.ProductId, f.ProductPresentationId)),
                candidateSuppliers = candidates
            };

            if (effective is SupplierRef eff)
            {
                if (!supplierGroups.TryGetValue(eff.Id, out var g))
                {
                    g = new SuggestionGroupBuilder { SupplierId = eff.Id, SupplierName = eff.Name };
                    supplierGroups[eff.Id] = g;
                }
                g.Lines.Add(line);
            }
            else if (candidates.Count > 1)
            {
                chooseLines.Add(line); // el usuario elige entre los candidatos
            }
            else
            {
                unassignedLines.Add(line); // marca sin proveedor
            }
        }

        return Ok(new
        {
            generatedAt = DateTime.UtcNow,
            groups = supplierGroups.Values
                .OrderBy(g => g.SupplierName)
                .Select(g => new { supplierId = g.SupplierId, supplierName = g.SupplierName, lines = g.Lines }),
            chooseSupplier = new { lines = chooseLines },
            unassigned = new { lines = unassignedLines },
            skippedNoMinStock = sinMinimo
        });
    }

    private record SupplierRef(Guid Id, string Name);

    private class SuggestionGroupBuilder
    {
        public Guid SupplierId { get; set; }
        public string SupplierName { get; set; } = string.Empty;
        public List<object> Lines { get; } = new();
    }

    // ── POST: generar OC en BORRADOR (una por grupo/proveedor) ─────────────
    public record GenerateLine(Guid ProductId, Guid ProductPresentationId, decimal Quantity, decimal UnitCost);
    public record GenerateGroup(Guid SupplierId, Guid WarehouseId, DateTime? ExpectedDate, List<GenerateLine> Lines);
    // force = generar aunque haya solapamiento con una OC borrador existente.
    public record GenerateRequest(List<GenerateGroup> Groups, bool Force = false);

    [HttpPost("generate")]
    public async Task<IActionResult> Generate([FromBody] GenerateRequest req)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var userName = User.GetUserName();

        if (req.Groups == null || req.Groups.Count == 0)
            return BadRequest(new { error = "Seleccione al menos un proveedor con líneas para generar la orden." });

        // Validación previa por grupo.
        foreach (var grp in req.Groups)
        {
            if (grp.Lines == null || grp.Lines.Count == 0)
                return BadRequest(new { error = "Cada proveedor debe tener al menos una línea." });
            if (grp.Lines.Any(l => l.Quantity <= 0))
                return BadRequest(new { error = "Todas las cantidades deben ser mayores a 0." });
            if (grp.Lines.Any(l => l.UnitCost < 0))
                return BadRequest(new { error = "El costo unitario no puede ser negativo." });
        }

        // #3 — Anti-duplicado: si NO viene force, detectar solapamiento con OC
        // BORRADOR existentes del mismo proveedor (mismos producto+presentación).
        if (!req.Force)
        {
            var conflicts = new List<object>();
            foreach (var grp in req.Groups)
            {
                var keys = grp.Lines.Select(l => new { l.ProductId, l.ProductPresentationId }).ToList();
                var overlap = await _db.PurchaseOrderLines
                    .Where(l => !l.IsDeleted
                        && l.PurchaseOrder.Status == PurchaseOrderStatus.DRAFT
                        && !l.PurchaseOrder.IsDeleted
                        && l.PurchaseOrder.SupplierId == grp.SupplierId)
                    .Select(l => new { l.ProductId, l.ProductPresentationId, productName = l.Product.Name, docNumber = l.PurchaseOrder.DocNumber })
                    .ToListAsync();
                var dupProducts = overlap
                    .Where(o => keys.Any(k => k.ProductId == o.ProductId && k.ProductPresentationId == o.ProductPresentationId))
                    .Select(o => o.productName)
                    .Distinct()
                    .ToList();
                if (dupProducts.Count > 0)
                {
                    var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == grp.SupplierId);
                    conflicts.Add(new { supplierId = grp.SupplierId, supplierName = supplier?.Name ?? "", products = dupProducts });
                }
            }
            if (conflicts.Count > 0)
                return Conflict(new { warning = "duplicate", message = "Ya existe una orden en borrador para uno o más proveedores con algunos de estos productos.", conflicts });
        }

        var created = new List<object>();
        var isRelational = _db.Database.IsRelational();
        await using var tx = isRelational ? await _db.Database.BeginTransactionAsync() : null;
        try
        {
            foreach (var grp in req.Groups)
            {
                var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == grp.SupplierId && s.IsActive);
                if (supplier == null) return BadRequest(new { error = "Proveedor no encontrado o inactivo." });
                var warehouse = await _db.Warehouses.FirstOrDefaultAsync(wh => wh.Id == grp.WarehouseId);
                if (warehouse == null) return BadRequest(new { error = "Bodega no encontrada." });

                var po = new PurchaseOrder
                {
                    TenantId = tenantId,
                    Date = DateTime.UtcNow,
                    SupplierId = grp.SupplierId,
                    BrandId = null,
                    WarehouseId = grp.WarehouseId,
                    ExpectedDate = grp.ExpectedDate,
                    Notes = "Generada desde Sugerido de compra",
                    Status = PurchaseOrderStatus.DRAFT,
                    CreatedBy = userName
                };
                foreach (var l in grp.Lines)
                {
                    po.Lines.Add(new PurchaseOrderLine
                    {
                        ProductId = l.ProductId,
                        ProductPresentationId = l.ProductPresentationId,
                        OrderedQuantity = l.Quantity,
                        ReceivedQuantity = 0,
                        UnitCost = l.UnitCost
                    });
                }
                _db.PurchaseOrders.Add(po);
                created.Add(new { id = po.Id, supplierId = supplier.Id, supplierName = supplier.Name, lineCount = grp.Lines.Count });
            }

            await _db.SaveChangesAsync();
            if (tx != null) await tx.CommitAsync();
            return Ok(new { created });
        }
        catch (Exception ex)
        {
            if (tx != null) await tx.RollbackAsync();
            _logger.LogError(ex, "Error al generar OC desde sugerido");
            return StatusCode(500, new { error = "No se pudieron generar las órdenes de compra." });
        }
    }
}
