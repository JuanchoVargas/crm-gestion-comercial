using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using DevExtreme.AspNet.Data;
using DevExtreme.AspNet.Data.ResponseModel;

using Nemedi.CRM.Api.Infrastructure;

namespace Nemedi.CRM.Api.Controllers.Admin;

[Authorize(Roles = "SuperAdmin,Admin")]
[ApiController]
[Route("api/v1/admin/product-costs")]
public class ProductCostsController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly ILogger<ProductCostsController> _logger;
    private readonly Nemedi.CRM.Domain.Services.ICostResolutionService _costs;

    public ProductCostsController(ApplicationDbContext db, ILogger<ProductCostsController> logger, Nemedi.CRM.Domain.Services.ICostResolutionService costs)
    {
        _db = db;
        _logger = logger;
        _costs = costs;
    }

    // ── DTOs ──

    public record UpdateProductCostRequest(decimal StandardCost, decimal? SuggestedRetailPrice);
    public record CopyLastCostRequest(Guid Id);

    // ── Grid DevExtreme ──

    /// <summary>
    /// Grid de costos vigentes. `search` (Bloque 6, 2026-09-01) filtra server-side
    /// por código, SKU, nombre de producto, marca o presentación — es el buscador
    /// del panel de la grilla (mismo patrón que Brands/dx: `?search=` en query string).
    /// </summary>
    [HttpPost("dx")]
    public async Task<LoadResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions, [FromQuery] string? search = null)
    {
        // Solo versiones vigentes — resolución de costo/precio SIEMPRE vía ICostResolutionService
        var current = _costs.Current.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            current = current.Where(pc =>
                pc.Product.Code.ToLower().Contains(s) ||
                pc.Product.Name.ToLower().Contains(s) ||
                (pc.Product.Brand != null && pc.Product.Brand.Name.ToLower().Contains(s)) ||
                (pc.ProductPresentation.Sku != null && pc.ProductPresentation.Sku.ToLower().Contains(s)) ||
                pc.ProductPresentation.BrandPresentation.DisplayName.ToLower().Contains(s));
        }

        var query = current
            .Select(pc => new ProductCostDto
            {
                Id = pc.Id,
                ProductId = pc.ProductId,
                ProductCode = pc.Product.Code,
                ProductName = pc.Product.Name,
                BrandName = pc.Product.Brand != null ? pc.Product.Brand.Name : null,
                ProductPresentationId = pc.ProductPresentationId,
                PresentationName = pc.ProductPresentation.BrandPresentation.DisplayName,
                StandardCost = pc.StandardCost,
                LastPurchaseCost = pc.LastPurchaseCost,
                LastPurchaseDate = pc.LastPurchaseDate,
                SuggestedRetailPrice = pc.SuggestedRetailPrice,
                UpdatedAt = pc.UpdatedAt ?? pc.CreatedAt,
                UpdatedBy = pc.UpdatedBy ?? pc.CreatedBy
            });

        loadOptions.RequireTotalCount = true;
        return await DataSourceLoader.LoadAsync(query, loadOptions);
    }

    // ── Get by ID ──

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var pc = await _db.ProductCosts
            .AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new ProductCostDto
            {
                Id = c.Id,
                ProductId = c.ProductId,
                ProductCode = c.Product.Code,
                ProductName = c.Product.Name,
                BrandName = c.Product.Brand != null ? c.Product.Brand.Name : null,
                ProductPresentationId = c.ProductPresentationId,
                PresentationName = c.ProductPresentation.BrandPresentation.DisplayName,
                StandardCost = c.StandardCost,
                LastPurchaseCost = c.LastPurchaseCost,
                LastPurchaseDate = c.LastPurchaseDate,
                SuggestedRetailPrice = c.SuggestedRetailPrice,
                UpdatedAt = c.UpdatedAt ?? c.CreatedAt,
                UpdatedBy = c.UpdatedBy ?? c.CreatedBy
            })
            .FirstOrDefaultAsync();

        if (pc == null) return NotFound(new { error = "Registro de costo no encontrado." });
        return Ok(pc);
    }

    // ── Update StandardCost ──

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> UpdateProductCost(Guid id, [FromBody] UpdateProductCostRequest req)
    {
        if (req.StandardCost < 0)
            return BadRequest(new { error = "El costo estándar no puede ser negativo." });

        if (req.SuggestedRetailPrice.HasValue && req.SuggestedRetailPrice.Value < 0)
            return BadRequest(new { error = "El PVP no puede ser negativo." });

        var pc = await _db.ProductCosts.FirstOrDefaultAsync(c => c.Id == id);
        if (pc == null) return NotFound(new { error = "Registro de costo no encontrado." });

        pc.StandardCost = req.StandardCost;
        pc.SuggestedRetailPrice = req.SuggestedRetailPrice;
        pc.UpdatedAt = DateTime.UtcNow;
        pc.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();

        return Ok(new { id = pc.Id, standardCost = pc.StandardCost, suggestedRetailPrice = pc.SuggestedRetailPrice });
    }

    // ── Copy LastPurchaseCost → StandardCost ──

    [HttpPost("{id:guid}/copy-last-cost")]
    public async Task<IActionResult> CopyLastCost(Guid id)
    {
        var pc = await _db.ProductCosts.FirstOrDefaultAsync(c => c.Id == id);
        if (pc == null) return NotFound(new { error = "Registro de costo no encontrado." });

        if (pc.LastPurchaseCost == null)
            return BadRequest(new { error = "No existe un último costo de compra para copiar." });

        pc.StandardCost = pc.LastPurchaseCost.Value;
        pc.UpdatedAt = DateTime.UtcNow;
        pc.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();

        return Ok(new { id = pc.Id, standardCost = pc.StandardCost });
    }

    // ── Bulk copy LastPurchaseCost → StandardCost ──

    [HttpPost("copy-all-last-costs")]
    public async Task<IActionResult> CopyAllLastCosts()
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var userName = GetUserName();

        var costs = await _costs.Current
            .Where(c => c.LastPurchaseCost != null && c.LastPurchaseCost > 0)
            .ToListAsync();

        int updated = 0;
        foreach (var pc in costs)
        {
            pc.StandardCost = pc.LastPurchaseCost!.Value;
            pc.UpdatedAt = DateTime.UtcNow;
            pc.UpdatedBy = userName;
            updated++;
        }

        await _db.SaveChangesAsync();

        return Ok(new { updated });
    }

    // ── Lookup cost for a product+presentation (used by other controllers) ──

    [HttpGet("lookup")]
    public async Task<IActionResult> Lookup([FromQuery] Guid productId, [FromQuery] Guid productPresentationId)
    {
        var pc = await _costs.Current
            .AsNoTracking()
            .Where(c => c.ProductId == productId && c.ProductPresentationId == productPresentationId)
            .Select(c => new
            {
                standardCost = c.StandardCost,
                lastPurchaseCost = c.LastPurchaseCost,
                lastPurchaseDate = c.LastPurchaseDate,
                suggestedRetailPrice = c.SuggestedRetailPrice
            })
            .FirstOrDefaultAsync();

        if (pc == null) return Ok(new { standardCost = (decimal?)null, lastPurchaseCost = (decimal?)null, suggestedRetailPrice = (decimal?)null });
        return Ok(pc);
    }

    private string GetUserName() => User.GetUserName();
}

// ===================== DTOs =====================

public class ProductCostDto
{
    public Guid Id { get; set; }
    public Guid ProductId { get; set; }
    public string? ProductCode { get; set; }
    public string? ProductName { get; set; }
    public string? BrandName { get; set; }
    public Guid ProductPresentationId { get; set; }
    public string? PresentationName { get; set; }
    public decimal StandardCost { get; set; }
    public decimal? LastPurchaseCost { get; set; }
    public DateTime? LastPurchaseDate { get; set; }
    public decimal? SuggestedRetailPrice { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}
