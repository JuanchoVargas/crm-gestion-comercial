using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Infrastructure;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Domain.Entities;
using DevExtreme.AspNet.Data;

namespace Nemedi.CRM.Api.Controllers.Admin;

/// <summary>
/// Sprint 2 — overrides por presentación dentro de una lista ("Nuevo Precio").
/// Cada fila lleva EXACTAMENTE uno: Price (precio FIJO: gana sobre todo y no
/// se redondea) o MarginPct (override de % del producto: pisa el % de marca y
/// el general en la fórmula de la lista).
/// </summary>
[ApiController]
[Route("api/v1/admin/price-list-items")]
[Authorize(Policy = "AdminOnly")]
public class PriceListItemsController : ControllerBase {
    private readonly ApplicationDbContext _db;
    public PriceListItemsController(ApplicationDbContext db) { _db = db; }

    private string GetUserName() => User.GetUserName();

    [HttpPost("dx")]
    public async Task<IActionResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions, [FromQuery] Guid? priceListId = null, [FromQuery] Guid? productId = null) {
        var tenantId = User?.FindFirst("tenant_id")?.Value ?? string.Empty;
        var isSuperAdmin = User?.IsInRole("SuperAdmin") ?? false;

        IQueryable<PriceListItem> query = isSuperAdmin
            ? _db.PriceListsItems.IgnoreQueryFilters().Where(i => !i.IsDeleted)
            : _db.PriceListsItems.Where(i => i.PriceList.TenantId == tenantId);

        if (priceListId.HasValue && priceListId != Guid.Empty) {
            query = query.Where(i => i.PriceListId == priceListId);
        }
        if (productId.HasValue && productId != Guid.Empty) {
            query = query.Where(i => i.ProductId == productId);
        }

        var projected = query.AsNoTracking().Select(i => new {
            id = i.Id,
            priceListId = i.PriceListId,
            priceListName = i.PriceList.Name,
            listType = i.PriceList.ListType.ToString(),
            productId = i.ProductId,
            productPresentationId = i.ProductPresentationId,
            price = i.Price,
            marginPct = i.MarginPct,
            overrideType = i.Price != null ? "FIJO" : "PCT",
            productName = i.Product.Name,
            brandName = i.Product.Brand != null ? i.Product.Brand.Name : null,
            presentationName = i.ProductPresentation.BrandPresentation.DisplayName,
            sku = i.ProductPresentation.Sku,
            createdAt = i.CreatedAt,
            updatedAt = i.UpdatedAt,
            // Orden por código de registro = SKU de la presentación (Docs/17)
            codeSort = i.ProductPresentation.Sku ?? "ZZZZZZZ"
        });

        DxDefaults.EnsureDefaultSort(loadOptions, "codeSort");
        loadOptions.RequireTotalCount = true;
        var result = await DataSourceLoader.LoadAsync(projected, loadOptions);
        return Ok(result);
    }

    /// <summary>
    /// LEGACY (motor de enero): primera coincidencia de precio FIJO en listas
    /// vigentes. La resolución real del motor Sprint 2 es
    /// GET price-lists/{id}/resolve/{productPresentationId}.
    /// </summary>
    [HttpGet("lookup-price")]
    public async Task<IActionResult> LookupPrice(
        [FromQuery] Guid productId,
        [FromQuery] Guid productPresentationId
    ) {
        var now = DateTime.UtcNow;

        var result = await _db.PriceListsItems
            .AsNoTracking()
            .Where(i => i.ProductId == productId && i.ProductPresentationId == productPresentationId)
            .Where(i => i.Price != null)
            .Where(i => i.PriceList.IsActive)
            .Where(i => i.PriceList.ValidFrom <= now)
            .Where(i => i.PriceList.ValidTo == null || i.PriceList.ValidTo >= now)
            .OrderByDescending(i => i.PriceList.ValidFrom)
            .Select(i => new {
                priceListId = i.PriceListId,
                priceListName = i.PriceList.Name,
                price = i.Price,
                discountPercentage = i.DiscountPercentage,
                finalPrice = i.Price!.Value * (1 - i.DiscountPercentage / 100m)
            })
            .FirstOrDefaultAsync();

        if (result == null)
            return Ok(new { found = false, price = (decimal?)null });

        return Ok(new {
            found = true,
            priceListId = result.priceListId,
            priceListName = result.priceListName,
            price = result.price,
            discountPercentage = result.discountPercentage,
            finalPrice = result.finalPrice
        });
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById([FromRoute] Guid id) {
        var item = await _db.PriceListsItems
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == id);

        if (item == null) return NotFound();

        return Ok(new {
            id = item.Id,
            priceListId = item.PriceListId,
            productId = item.ProductId,
            productPresentationId = item.ProductPresentationId,
            price = item.Price,
            marginPct = item.MarginPct
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] UpsertPriceOverrideRequest req) {
        var tenantId = User?.FindFirst("tenant_id")?.Value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(tenantId)) return Unauthorized();

        var (priceList, product, error) = await ValidateAsync(req);
        if (error != null) return error;

        // Unicidad: un override por (lista, presentación) — espejo del índice único
        var exists = await _db.PriceListsItems.AnyAsync(i =>
            i.PriceListId == req.PriceListId &&
            i.ProductPresentationId == req.ProductPresentationId
        );
        if (exists)
            return Conflict(new { error = "Esta presentación ya tiene un precio especial en la lista. Edítelo en su lugar." });

        var entity = new PriceListItem {
            PriceListId = req.PriceListId,
            ProductId = req.ProductId,
            ProductPresentationId = req.ProductPresentationId,
            Price = req.Price,
            MarginPct = req.MarginPct,
            CreatedBy = GetUserName()
        };

        _db.PriceListsItems.Add(entity);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(GetById), new { id = entity.Id }, new { id = entity.Id });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update([FromRoute] Guid id, [FromBody] UpsertPriceOverrideRequest req) {
        var item = await _db.PriceListsItems.FirstOrDefaultAsync(i => i.Id == id);
        if (item == null) return NotFound();

        var (priceList, product, error) = await ValidateAsync(req);
        if (error != null) return error;

        var exists = await _db.PriceListsItems.AnyAsync(i =>
            i.Id != id &&
            i.PriceListId == req.PriceListId &&
            i.ProductPresentationId == req.ProductPresentationId
        );
        if (exists)
            return Conflict(new { error = "Esta presentación ya tiene un precio especial en la lista." });

        item.PriceListId = req.PriceListId;
        item.ProductId = req.ProductId;
        item.ProductPresentationId = req.ProductPresentationId;
        item.Price = req.Price;
        item.MarginPct = req.MarginPct;
        item.UpdatedAt = DateTime.UtcNow;
        item.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();

        return Ok(new { id = item.Id });
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete([FromRoute] Guid id) {
        var item = await _db.PriceListsItems.FirstOrDefaultAsync(i => i.Id == id);
        if (item == null) return NotFound();

        item.IsDeleted = true;
        item.UpdatedAt = DateTime.UtcNow;
        item.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();

        return Ok();
    }

    /// <summary>Valida lista (tenant vía query filter), producto, presentación y
    /// la regla "exactamente uno de Price / MarginPct".</summary>
    private async Task<(PriceList? priceList, Product? product, IActionResult? error)> ValidateAsync(UpsertPriceOverrideRequest req) {
        if (req.Price.HasValue == req.MarginPct.HasValue)
            return (null, null, BadRequest(new { error = "Indique precio fijo O margen propio del producto (exactamente uno)." }));
        if (req.Price is decimal price && price <= 0)
            return (null, null, BadRequest(new { error = "El precio fijo debe ser mayor a 0." }));
        if (req.MarginPct is decimal pct && pct < 0)
            return (null, null, BadRequest(new { error = "El porcentaje no puede ser negativo." }));

        var priceList = await _db.PriceLists.FirstOrDefaultAsync(p => p.Id == req.PriceListId);
        if (priceList == null)
            return (null, null, NotFound(new { error = "La lista de precios no existe." }));
        if (priceList.ListType == PriceListType.FIXED && req.MarginPct.HasValue)
            return (null, null, BadRequest(new { error = "Una lista de precio fijo solo acepta precios especiales de tipo precio fijo." }));
        // Margen sobre venta (2026-07-21): en listas de margen el % debe ser < 100
        if (priceList.ListType == PriceListType.MARGIN && req.MarginPct is decimal m && m >= 100)
            return (null, null, BadRequest(new { error = "El margen sobre venta debe ser menor a 100%." }));
        if (priceList.ListType == PriceListType.DISCOUNT && req.MarginPct is decimal d && d > 100)
            return (null, null, BadRequest(new { error = "En listas de descuento el % no puede superar 100." }));

        var product = await _db.Products.FirstOrDefaultAsync(p => p.Id == req.ProductId);
        if (product == null)
            return (null, null, NotFound(new { error = "El producto no existe." }));

        var pp = await _db.ProductPresentations.FirstOrDefaultAsync(p => p.Id == req.ProductPresentationId);
        if (pp == null)
            return (null, null, NotFound(new { error = "La presentación no existe." }));
        if (pp.ProductId != req.ProductId)
            return (null, null, BadRequest(new { error = "La presentación no pertenece al producto indicado." }));

        return (priceList, product, null);
    }

    public record UpsertPriceOverrideRequest(
        Guid PriceListId,
        Guid ProductId,
        Guid ProductPresentationId,
        decimal? Price = null,
        decimal? MarginPct = null);
}
