using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Infrastructure;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using DevExtreme.AspNet.Data;

namespace Nemedi.CRM.Api.Controllers.Admin;

/// <summary>
/// Sprint 2 — listas de precios del motor de resolución. La lista define CÓMO
/// se calcula el precio (MARGIN sobre costo / DISCOUNT sobre PVP fabricante /
/// FIXED solo overrides), su % general, el % por marca (sub-recurso
/// brand-margins) y la política de redondeo.
/// </summary>
[ApiController]
[Route("api/v1/admin/price-lists")]
[Authorize(Policy = "AdminOnly")]
public class PriceListsController : ControllerBase {
    private readonly ApplicationDbContext _db;
    private readonly IPriceResolutionService _prices;
    private readonly ICostResolutionService _costs;

    public PriceListsController(ApplicationDbContext db, IPriceResolutionService prices, ICostResolutionService costs) {
        _db = db;
        _prices = prices;
        _costs = costs;
    }

    private string GetUserName() => User.GetUserName();

    [HttpPost("dx")]
    public async Task<IActionResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions, [FromQuery] string? search = null) {
        var tenantId = User?.FindFirst("tenant_id")?.Value ?? string.Empty;
        var isSuperAdmin = User?.IsInRole("SuperAdmin") ?? false;

        IQueryable<PriceList> query = isSuperAdmin
            ? _db.PriceLists.IgnoreQueryFilters().Where(p => !p.IsDeleted)
            : _db.PriceLists.Where(p => !p.IsDeleted && p.TenantId == tenantId);

        if (!string.IsNullOrWhiteSpace(search)) {
            var s = search.ToLower();
            query = query.Where(p => p.Name.ToLower().Contains(s) || p.Description.ToLower().Contains(s));
        }

        var projected = query.AsNoTracking().Select(p => new {
            id = p.Id,
            tenantId = p.TenantId,
            shortCode = p.ShortCode,
            name = p.Name,
            description = p.Description,
            listType = p.ListType.ToString(),
            generalPct = p.GeneralPct,
            roundingMultiple = p.RoundingMultiple,
            isActive = p.IsActive,
            validFrom = p.ValidFrom,
            validTo = p.ValidTo,
            brandMarginsCount = p.BrandMargins.Count(bm => !bm.IsDeleted),
            createdAt = p.CreatedAt,
            updatedAt = p.UpdatedAt,
            // Orden por código server-side (criterio único, Docs/17)
            codeSort = p.ShortCode ?? "ZZZ"
        });

        DxDefaults.EnsureDefaultSort(loadOptions, "codeSort");
        loadOptions.RequireTotalCount = true;
        var result = await DataSourceLoader.LoadAsync(projected, loadOptions);
        return Ok(result);
    }

    [HttpGet("lookup")]
    public async Task<IActionResult> Lookup() {
        var items = await _db.PriceLists.AsNoTracking()
            .Where(p => p.IsActive)
            .Select(p => new { id = p.Id, name = p.Name, shortCode = p.ShortCode, listType = p.ListType.ToString() })
            .ToListAsync();
        return Ok(items.OrderBy(i => i.shortCode ?? "￿").ThenBy(i => i.name).ToList());
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById([FromRoute] Guid id) {
        var priceList = await _db.PriceLists.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
        if (priceList == null) return NotFound();

        return Ok(new {
            id = priceList.Id,
            tenantId = priceList.TenantId,
            shortCode = priceList.ShortCode,
            name = priceList.Name,
            description = priceList.Description,
            listType = priceList.ListType.ToString(),
            generalPct = priceList.GeneralPct,
            roundingMultiple = priceList.RoundingMultiple,
            isActive = priceList.IsActive,
            validFrom = priceList.ValidFrom,
            validTo = priceList.ValidTo
        });
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] UpsertPriceListRequest req) {
        var tenantId = User?.FindFirst("tenant_id")?.Value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(tenantId)) return Unauthorized();

        var error = ValidateRequest(req);
        if (error != null) return BadRequest(new { error });

        var name = req.Name.Trim();
        if (await _db.PriceLists.AnyAsync(p => p.Name == name))
            return Conflict(new { error = $"Ya existe una lista llamada '{name}'." });

        // Código corto (2 dígitos) AUTOMÁTICO en servidor, como el resto de maestros
        // (EntityCodes): el cliente ya NO lo digita — req.ShortCode se ignora a propósito,
        // así la colisión es imposible por diseño (el mayor del tenant + 1). Ancho fijo 2 →
        // tope 99 listas; si se agota, 409 con mensaje claro (no crece a 3 en silencio).
        var existingShort = await _db.PriceLists.IgnoreQueryFilters()
            .Where(p => p.TenantId == tenantId)
            .Select(p => p.ShortCode)
            .ToListAsync();
        var shortCode = Nemedi.CRM.Api.Infrastructure.EntityCodes.NextShortCode(existingShort, 2);
        if (shortCode == null)
            return Conflict(new { error = "No quedan códigos de lista disponibles (máximo 99: el código corto es de 2 dígitos)." });

        var entity = new PriceList {
            TenantId = tenantId,
            ShortCode = shortCode,
            Name = name,
            Description = req.Description?.Trim() ?? string.Empty,
            ListType = req.ListType,
            GeneralPct = req.GeneralPct,
            RoundingMultiple = req.RoundingMultiple ?? 100m,
            IsActive = req.IsActive,
            ValidFrom = req.ValidFrom ?? DateTime.UtcNow,
            ValidTo = req.ValidTo,
            CreatedBy = GetUserName()
        };

        _db.PriceLists.Add(entity);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(GetById), new { id = entity.Id }, new { id = entity.Id, shortCode = entity.ShortCode });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update([FromRoute] Guid id, [FromBody] UpsertPriceListRequest req) {
        var priceList = await _db.PriceLists.FirstOrDefaultAsync(p => p.Id == id);
        if (priceList == null) return NotFound();

        var error = ValidateRequest(req);
        if (error != null) return BadRequest(new { error });

        var name = req.Name.Trim();
        if (await _db.PriceLists.AnyAsync(p => p.Name == name && p.Id != id))
            return Conflict(new { error = $"Ya existe una lista llamada '{name}'." });

        priceList.Name = name;
        priceList.Description = req.Description?.Trim() ?? string.Empty;
        priceList.ListType = req.ListType;
        priceList.GeneralPct = req.GeneralPct;
        priceList.RoundingMultiple = req.RoundingMultiple ?? priceList.RoundingMultiple;
        priceList.IsActive = req.IsActive;
        priceList.ValidFrom = req.ValidFrom ?? priceList.ValidFrom;
        priceList.ValidTo = req.ValidTo;
        // Cinturón Sprint 1: un payload sin ShortCode nunca borra el existente
        if (!string.IsNullOrWhiteSpace(req.ShortCode)) priceList.ShortCode = Normalize(req.ShortCode);
        priceList.UpdatedAt = DateTime.UtcNow;
        priceList.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();

        return Ok(new { id = priceList.Id });
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete([FromRoute] Guid id) {
        var priceList = await _db.PriceLists.FirstOrDefaultAsync(p => p.Id == id);
        if (priceList == null) return NotFound();

        priceList.IsDeleted = true;
        priceList.UpdatedAt = DateTime.UtcNow;
        priceList.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();

        return Ok();
    }

    // ─────────────────────────────────────────────
    // Márgenes por marca (margenMarcas de la spec):
    // grid editable con TODAS las marcas del tenant; pct null = sin margen
    // (aplica el % general de la lista).
    // ─────────────────────────────────────────────

    [HttpGet("{id:guid}/brand-margins")]
    public async Task<IActionResult> GetBrandMargins([FromRoute] Guid id) {
        var exists = await _db.PriceLists.AnyAsync(p => p.Id == id);
        if (!exists) return NotFound();

        var margins = await _db.PriceListBrandMargins.AsNoTracking()
            .Where(bm => bm.PriceListId == id)
            .ToDictionaryAsync(bm => bm.BrandId, bm => bm.Pct);

        var brands = await _db.Brands.AsNoTracking()
            .Where(b => b.IsActive)
            .Select(b => new { b.Id, b.ShortCode, b.Code, b.Name })
            .ToListAsync();

        var rows = brands
            .OrderBy(b => b.ShortCode ?? "￿").ThenBy(b => b.Name)
            .Select(b => new {
                brandId = b.Id,
                shortCode = b.ShortCode,
                code = b.Code,
                name = b.Name,
                pct = margins.TryGetValue(b.Id, out var pct) ? (decimal?)pct : null
            })
            .ToList();

        return Ok(rows);
    }

    public record BrandMarginRow(Guid BrandId, decimal? Pct);

    [HttpPut("{id:guid}/brand-margins")]
    public async Task<IActionResult> SaveBrandMargins([FromRoute] Guid id, [FromBody] List<BrandMarginRow> rows) {
        var tenantId = User?.FindFirst("tenant_id")?.Value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(tenantId)) return Unauthorized();
        if (rows == null) return BadRequest(new { error = "Body requerido" });

        var priceList = await _db.PriceLists.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
        if (priceList == null) return NotFound();

        foreach (var row in rows) {
            if (row.Pct is decimal p && p < 0)
                return BadRequest(new { error = "El % por marca no puede ser negativo." });
            // Margen sobre venta (2026-07-21): en listas de margen el % debe ser < 100
            if (priceList.ListType == PriceListType.MARGIN && row.Pct is decimal mp && mp >= 100)
                return BadRequest(new { error = "El margen sobre venta debe ser menor a 100%." });
            if (priceList.ListType == PriceListType.DISCOUNT && row.Pct is decimal dp && dp > 100)
                return BadRequest(new { error = "En listas de descuento el % por marca no puede superar 100." });
        }

        var brandIds = rows.Select(r => r.BrandId).ToList();
        var validBrands = await _db.Brands.Where(b => brandIds.Contains(b.Id)).Select(b => b.Id).ToListAsync();
        if (validBrands.Count != brandIds.Distinct().Count())
            return BadRequest(new { error = "Alguna marca no existe o no pertenece al tenant." });

        var user = GetUserName();
        var now = DateTime.UtcNow;
        var existing = await _db.PriceListBrandMargins
            .Where(bm => bm.PriceListId == id && brandIds.Contains(bm.BrandId))
            .ToListAsync();

        var isRelational = _db.Database.IsRelational();
        await using var tx = isRelational ? await _db.Database.BeginTransactionAsync() : null;

        foreach (var row in rows) {
            var current = existing.FirstOrDefault(bm => bm.BrandId == row.BrandId);
            if (row.Pct is decimal pct) {
                if (current == null) {
                    _db.PriceListBrandMargins.Add(new PriceListBrandMargin {
                        TenantId = tenantId,
                        PriceListId = id,
                        BrandId = row.BrandId,
                        Pct = pct,
                        CreatedBy = user
                    });
                } else if (current.Pct != pct) {
                    current.Pct = pct;
                    current.UpdatedAt = now;
                    current.UpdatedBy = user;
                }
            } else if (current != null) {
                // pct null = quitar el margen de marca (vuelve a aplicar el general)
                current.IsDeleted = true;
                current.UpdatedAt = now;
                current.UpdatedBy = user;
            }
        }

        await _db.SaveChangesAsync();
        if (tx != null) await tx.CommitAsync();

        return Ok(new { saved = rows.Count });
    }

    // ─────────────────────────────────────────────
    // Simulador / resolución con desglose (la vitrina del motor)
    // ─────────────────────────────────────────────

    [HttpGet("{id:guid}/resolve/{productPresentationId:guid}")]
    public async Task<IActionResult> Resolve([FromRoute] Guid id, [FromRoute] Guid productPresentationId) {
        try {
            var r = await _prices.ResolveAsync(productPresentationId, id);
            return Ok(new {
                finalPrice = r.FinalPrice,
                rawPrice = r.RawPrice,
                level = r.Level.ToString(),
                basis = r.Basis,
                basisValue = r.BasisValue,
                pct = r.Pct,
                listType = r.ListType.ToString(),
                roundingMultiple = r.RoundingMultiple,
                formula = r.Formula,
                priceListId = r.PriceListId,
                priceListName = r.PriceListName,
                productPresentationId = r.ProductPresentationId
            });
        } catch (PriceResolutionException ex) {
            // Sin lista/costo/% no hay precio: error claro, jamás precio 0
            return UnprocessableEntity(new { error = ex.Message });
        }
    }

    // ─────────────────────────────────────────────
    // Consulta de precios (Bloque 5, 2026-09-01): TODOS los precios de venta de
    // una lista, calculados en el momento por el motor para cada presentación
    // activa del catálogo. Antes la "Consulta de precios" solo listaba los precios
    // especiales (PriceListsItems) y en producción no hay ninguno → salía vacía.
    // ─────────────────────────────────────────────

    /// <summary>
    /// POST price-lists/{id}/prices/dx — grid DevExtreme (paginación/orden server-side
    /// sobre el resultado en memoria). `search` filtra por código, SKU, nombre, marca
    /// o presentación; `brandId` acota a una marca; `onlyProblems` deja solo las
    /// presentaciones SIN precio (para corregir costo/PVP/márgenes).
    /// </summary>
    [HttpPost("{id:guid}/prices/dx")]
    public async Task<IActionResult> ResolvedPricesDx(
        [FromRoute] Guid id,
        [FromBody] DataSourceLoadOptionsBase loadOptions,
        [FromQuery] string? search = null,
        [FromQuery] Guid? brandId = null,
        [FromQuery] bool onlyProblems = false,
        CancellationToken ct = default) {
        var list = await _db.PriceLists.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (list == null) return NotFound(new { error = "La lista de precios no existe." });

        var query = _db.ProductPresentations.AsNoTracking()
            .Where(pp => pp.IsActive && pp.Product.IsActive);
        if (brandId is Guid bid) query = query.Where(pp => pp.Product.BrandId == bid);
        if (!string.IsNullOrWhiteSpace(search)) {
            var s = search.Trim().ToLower();
            query = query.Where(pp =>
                pp.Product.Code.ToLower().Contains(s) ||
                pp.Product.Name.ToLower().Contains(s) ||
                (pp.Product.Brand != null && pp.Product.Brand.Name.ToLower().Contains(s)) ||
                (pp.Sku != null && pp.Sku.ToLower().Contains(s)) ||
                pp.BrandPresentation.DisplayName.ToLower().Contains(s));
        }

        var presentations = await query
            .Select(pp => new {
                productPresentationId = pp.Id,
                productId = pp.ProductId,
                productCode = pp.Product.Code,
                sku = pp.Sku,
                productName = pp.Product.Name,
                brandId = pp.Product.BrandId,
                brandName = pp.Product.Brand != null ? pp.Product.Brand.Name : null,
                presentationName = pp.BrandPresentation.DisplayName
            })
            .ToListAsync(ct);

        var ids = presentations.Select(p => p.productPresentationId).ToList();
        var resolved = await _prices.ResolveManyAsync(ids, list.Id, ct);

        // Costo estándar vigente para el "margen real" (misma base que el semáforo
        // de la pestaña de precios especiales): vía ICostResolutionService.
        var costByPp = new Dictionary<Guid, decimal>();
        foreach (var chunk in ids.Chunk(1000)) {
            foreach (var c in await _costs.Current.AsNoTracking()
                .Where(c => chunk.Contains(c.ProductPresentationId))
                .Select(c => new { c.ProductPresentationId, c.StandardCost })
                .ToListAsync(ct))
                costByPp.TryAdd(c.ProductPresentationId, c.StandardCost);
        }

        var rows = presentations.Select(p => {
            resolved.TryGetValue(p.productPresentationId, out var outcome);
            var r = outcome?.Result;
            costByPp.TryGetValue(p.productPresentationId, out var stdCost);
            decimal? price = r?.FinalPrice;
            decimal? marginPct = price is decimal pr && pr > 0 && stdCost > 0 ? Math.Round((pr - stdCost) / pr * 100m, 1) : null;
            return new ResolvedPriceRow {
                ProductPresentationId = p.productPresentationId,
                ProductId = p.productId,
                ProductCode = p.productCode,
                Sku = p.sku,
                ProductName = p.productName,
                BrandId = p.brandId,
                BrandName = p.brandName,
                PresentationName = p.presentationName,
                StandardCost = stdCost > 0 ? stdCost : null,
                Price = price,
                Pct = r?.Pct,
                Level = r?.Level.ToString(),
                LevelLabel = r == null ? null : LevelLabel(r.Level, list.ListType),
                Basis = r?.Basis,
                BasisValue = r?.BasisValue,
                Formula = r?.Formula,
                MarginPct = marginPct,
                Found = r != null,
                Error = outcome?.Error,
                CodeSort = p.sku ?? p.productCode ?? "ZZZZZZZ"
            };
        });
        if (onlyProblems) rows = rows.Where(r => !r.Found);

        DxDefaults.EnsureDefaultSort(loadOptions, "CodeSort");
        loadOptions.RequireTotalCount = true;
        var result = DataSourceLoader.Load(rows.AsQueryable(), loadOptions);
        return Ok(result);
    }

    /// <summary>Lenguaje comercial del origen del precio (sin jerga: Docs/glosario UI de precios).</summary>
    private static string LevelLabel(PriceResolutionLevel level, PriceListType listType) {
        var pctWord = listType == PriceListType.DISCOUNT ? "Descuento" : "Margen";
        return level switch {
            PriceResolutionLevel.FIXED_OVERRIDE => "Precio especial fijo",
            PriceResolutionLevel.PRODUCT_OVERRIDE => $"{pctWord} propio del producto",
            PriceResolutionLevel.BRAND_MARGIN => $"{pctWord} de la marca",
            _ => $"{pctWord} general de la lista"
        };
    }

    public class ResolvedPriceRow {
        public Guid ProductPresentationId { get; set; }
        public Guid ProductId { get; set; }
        public string? ProductCode { get; set; }
        public string? Sku { get; set; }
        public string? ProductName { get; set; }
        public Guid? BrandId { get; set; }
        public string? BrandName { get; set; }
        public string? PresentationName { get; set; }
        public decimal? StandardCost { get; set; }
        public decimal? Price { get; set; }
        public decimal? Pct { get; set; }
        public string? Level { get; set; }
        public string? LevelLabel { get; set; }
        public string? Basis { get; set; }
        public decimal? BasisValue { get; set; }
        public string? Formula { get; set; }
        public decimal? MarginPct { get; set; }
        public bool Found { get; set; }
        public string? Error { get; set; }
        public string CodeSort { get; set; } = string.Empty;
    }

    private static string? Normalize(string? shortCode)
        => string.IsNullOrWhiteSpace(shortCode) ? null : shortCode.Trim();

    private static string? ValidateRequest(UpsertPriceListRequest req) {
        if (string.IsNullOrWhiteSpace(req.Name)) return "El nombre es requerido.";
        if (!Enum.IsDefined(req.ListType)) return "Tipo de lista inválido.";
        if (req.GeneralPct is decimal pct && pct < 0) return "El % general no puede ser negativo.";
        if (req.ListType == PriceListType.MARGIN && req.GeneralPct is decimal m && m >= 100)
            return "El margen sobre venta debe ser menor a 100%.";
        if (req.ListType == PriceListType.DISCOUNT && req.GeneralPct is decimal d && d > 100)
            return "En listas de descuento el % general no puede superar 100.";
        if (req.RoundingMultiple is decimal rm && rm < 0) return "El redondeo no puede ser negativo.";
        if (!string.IsNullOrWhiteSpace(req.ShortCode) && req.ShortCode.Trim().Length > 2)
            return "El código corto es de máximo 2 caracteres.";
        return null;
    }

    public record UpsertPriceListRequest(
        string Name,
        string? Description = null,
        string? ShortCode = null,
        PriceListType ListType = PriceListType.MARGIN,
        decimal? GeneralPct = null,
        decimal? RoundingMultiple = null,
        bool IsActive = true,
        DateTime? ValidFrom = null,
        DateTime? ValidTo = null);
}
