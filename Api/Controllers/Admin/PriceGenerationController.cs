using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Infrastructure;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;

namespace Nemedi.CRM.Api.Controllers.Admin;

/// <summary>
/// Sprint 3 / 1c — "Generar Precios por Política Comercial", reconvertida:
/// la UX se conserva (lista destino + marca opcional + producto opcional +
/// vista previa + aplicar), pero TODO el cálculo viene de
/// IPriceResolutionService (la lógica de enero fue eliminada). Cada fila de
/// la vista previa trae el desglose del motor (nivel ganador, fórmula) con
/// ignoreFixedOverride=true para poder RE-generar filas ya congeladas. Al
/// confirmar, persiste overrides de precio FIJO en la lista. Las filas cuyo
/// nivel ganador es el override de % del PRODUCTO se respetan (no
/// seleccionables): congelarlas en fijo pisaría la parametrización más
/// específica del motor.
/// </summary>
[ApiController]
[Route("api/v1/admin/price-generation")]
[Authorize(Policy = "AdminOnly")]
public class PriceGenerationController : ControllerBase
{
	private readonly ApplicationDbContext _db;
	private readonly IPriceResolutionService _prices;
	public PriceGenerationController(ApplicationDbContext db, IPriceResolutionService prices) { _db = db; _prices = prices; }

	private string GetUserName() => User.GetUserName();

	// ── DTOs ──

	public record PreviewRequest(Guid PriceListId, Guid? BrandId = null, Guid? ProductId = null);

	public record ApplyRequest(Guid PriceListId, List<ApplyItem> Items);
	public record ApplyItem(Guid ProductId, Guid ProductPresentationId, decimal Price);

	public record PreviewItemDto(
		Guid ProductId,
		string ProductName,
		string ProductCode,
		Guid ProductPresentationId,
		string PresentationName,
		string? BrandName,
		string? Level,            // nivel ganador del motor (PRODUCT_OVERRIDE / BRAND_MARGIN / LIST_GENERAL)
		string? Formula,          // fórmula legible del motor
		decimal? Pct,
		string? Basis,            // COSTO_VIGENTE | PVP_FABRICANTE
		decimal? BasisValue,
		decimal? CurrentPrice,    // override fijo ya persistido en la lista
		decimal? SuggestedPrice,  // precio del motor (re-calculado, ignorando el fijo)
		decimal? Difference,
		decimal? DifferencePercent,
		string Status,            // ready | unchanged | pct_override | below_cost | error
		string? Warning
	);

	// ── Preview ──

	[HttpPost("preview")]
	public async Task<IActionResult> Preview([FromBody] PreviewRequest req)
	{
		// Query filters aplican tenant + soft delete
		var priceList = await _db.PriceLists.AsNoTracking()
			.FirstOrDefaultAsync(pl => pl.Id == req.PriceListId && pl.IsActive);
		if (priceList == null)
			return NotFound(new { error = "Lista de precios no encontrada o inactiva." });
		if (priceList.ListType == PriceListType.FIXED)
			return BadRequest(new { error = "Una lista de precio fijo se administra con precios especiales uno por uno, no por generación masiva." });

		var productsQuery = _db.Products.AsNoTracking()
			.Include(p => p.Brand)
			.Where(p => p.IsActive);
		if (req.BrandId.HasValue)
			productsQuery = productsQuery.Where(p => p.BrandId == req.BrandId.Value);
		if (req.ProductId.HasValue)
			productsQuery = productsQuery.Where(p => p.Id == req.ProductId.Value);

		var products = await productsQuery.OrderBy(p => p.Code).ToListAsync();
		var productIds = products.Select(p => p.Id).ToList();

		var presentations = await _db.ProductPresentations.AsNoTracking()
			.Include(pp => pp.BrandPresentation)
			.Where(pp => productIds.Contains(pp.ProductId) && pp.IsActive)
			.ToListAsync();

		// Overrides fijos ya persistidos en la lista destino (= "precio actual")
		var existingFixed = await _db.PriceListsItems.AsNoTracking()
			.Where(i => i.PriceListId == req.PriceListId && productIds.Contains(i.ProductId) && i.Price != null)
			.ToDictionaryAsync(i => i.ProductPresentationId, i => i.Price!.Value);

		var items = new List<PreviewItemDto>();
		foreach (var product in products)
		{
			foreach (var pres in presentations.Where(pp => pp.ProductId == product.Id))
			{
				items.Add(await BuildPreviewItemAsync(product, pres, req.PriceListId, existingFixed));
			}
		}

		return Ok(new
		{
			priceListId = priceList.Id,
			priceListName = priceList.Name,
			totalItems = items.Count,
			readyCount = items.Count(i => i.Status == "ready"),
			unchangedCount = items.Count(i => i.Status == "unchanged"),
			pctOverrideCount = items.Count(i => i.Status == "pct_override"),
			warningCount = items.Count(i => i.Status == "below_cost"),
			errorCount = items.Count(i => i.Status == "error"),
			items
		});
	}

	// ── Apply ──

	[HttpPost("apply")]
	public async Task<IActionResult> Apply([FromBody] ApplyRequest req)
	{
		var priceList = await _db.PriceLists.AsNoTracking()
			.FirstOrDefaultAsync(pl => pl.Id == req.PriceListId && pl.IsActive);
		if (priceList == null)
			return NotFound(new { error = "Lista de precios no encontrada o inactiva." });
		if (priceList.ListType == PriceListType.FIXED)
			return BadRequest(new { error = "Una lista de precio fijo se administra con precios especiales uno por uno, no por generación masiva." });
		if (req.Items == null || req.Items.Count == 0)
			return BadRequest(new { error = "No se enviaron items para aplicar." });

		var user = GetUserName();
		var now = DateTime.UtcNow;
		int created = 0, updated = 0;
		var errors = new List<object>();

		var ppIds = req.Items.Select(i => i.ProductPresentationId).Distinct().ToList();
		var existingItems = await _db.PriceListsItems
			.Where(i => i.PriceListId == req.PriceListId && ppIds.Contains(i.ProductPresentationId))
			.ToListAsync();

		var isRelational = _db.Database.IsRelational();
		await using var tx = isRelational ? await _db.Database.BeginTransactionAsync() : null;

		foreach (var applyItem in req.Items)
		{
			// Revalidar SIEMPRE contra el motor (punto único de cálculo)
			PriceResolutionResult r;
			try
			{
				r = await _prices.ResolveAsync(applyItem.ProductPresentationId, req.PriceListId, ignoreFixedOverride: true);
			}
			catch (PriceResolutionException ex)
			{
				errors.Add(new { applyItem.ProductId, applyItem.ProductPresentationId, error = ex.Message });
				continue;
			}

			if (r.Level == PriceResolutionLevel.PRODUCT_OVERRIDE)
			{
				errors.Add(new { applyItem.ProductId, applyItem.ProductPresentationId, error = "La presentación tiene margen propio del producto: se respeta, no se congela en precio fijo." });
				continue;
			}
			if (r.Basis == PriceBasis.CostoVigente && r.FinalPrice < r.BasisValue)
			{
				errors.Add(new { applyItem.ProductId, applyItem.ProductPresentationId, error = $"Precio calculado ({r.FinalPrice:N0}) por debajo del costo ({r.BasisValue:N0}). No se aplica." });
				continue;
			}
			// El precio confirmado por el usuario debe coincidir con el motor (tolerancia $1)
			if (Math.Abs(applyItem.Price - r.FinalPrice) > 1m)
			{
				errors.Add(new { applyItem.ProductId, applyItem.ProductPresentationId, error = $"El precio enviado ({applyItem.Price}) no coincide con el precio calculado ({r.FinalPrice}). Refresque la vista previa." });
				continue;
			}

			var existing = existingItems.FirstOrDefault(e => e.ProductPresentationId == applyItem.ProductPresentationId);
			if (existing != null)
			{
				if (existing.MarginPct != null)
				{
					errors.Add(new { applyItem.ProductId, applyItem.ProductPresentationId, error = "La presentación tiene margen propio del producto: se respeta, no se congela en precio fijo." });
					continue;
				}
				existing.Price = r.FinalPrice;
				existing.UpdatedAt = now;
				existing.UpdatedBy = user;
				updated++;
			}
			else
			{
				_db.PriceListsItems.Add(new PriceListItem
				{
					PriceListId = req.PriceListId,
					ProductId = applyItem.ProductId,
					ProductPresentationId = applyItem.ProductPresentationId,
					Price = r.FinalPrice,
					CreatedBy = user
				});
				created++;
			}
		}

		await _db.SaveChangesAsync();
		if (tx != null) await tx.CommitAsync();

		return Ok(new { created, updated, errors });
	}

	// ── Helpers ──

	private async Task<PreviewItemDto> BuildPreviewItemAsync(
		Product product, ProductPresentation pres, Guid priceListId,
		Dictionary<Guid, decimal> existingFixed)
	{
		existingFixed.TryGetValue(pres.Id, out var current);
		decimal? currentPrice = existingFixed.ContainsKey(pres.Id) ? current : null;

		PriceResolutionResult r;
		try
		{
			r = await _prices.ResolveAsync(pres.Id, priceListId, ignoreFixedOverride: true);
		}
		catch (PriceResolutionException ex)
		{
			return MakeDto(product, pres, currentPrice, null, "error", ex.Message);
		}

		string status;
		string? warning = null;
		if (r.Level == PriceResolutionLevel.PRODUCT_OVERRIDE)
		{
			status = "pct_override";
			warning = "Margen propio del producto: ya se aplica automáticamente; no se congela en precio fijo.";
		}
		else if (r.Basis == PriceBasis.CostoVigente && r.FinalPrice < r.BasisValue)
		{
			status = "below_cost";
			warning = $"Precio calculado ({r.FinalPrice:N0}) por debajo del costo ({r.BasisValue:N0}).";
		}
		else if (currentPrice.HasValue && Math.Abs(r.FinalPrice - currentPrice.Value) < 0.01m)
		{
			status = "unchanged";
		}
		else
		{
			status = "ready";
		}

		return MakeDto(product, pres, currentPrice, r, status, warning);
	}

	private static PreviewItemDto MakeDto(
		Product product, ProductPresentation pres, decimal? currentPrice,
		PriceResolutionResult? r, string status, string? warning)
	{
		decimal? difference = null, differencePercent = null;
		if (r != null && currentPrice.HasValue)
		{
			difference = r.FinalPrice - currentPrice.Value;
			differencePercent = currentPrice.Value != 0
				? Math.Round(difference.Value / currentPrice.Value * 100, 2)
				: null;
		}

		return new PreviewItemDto(
			ProductId: product.Id,
			ProductName: product.Name,
			ProductCode: product.Code,
			ProductPresentationId: pres.Id,
			PresentationName: pres.BrandPresentation.DisplayName,
			BrandName: product.Brand?.Name,
			Level: r?.Level.ToString(),
			Formula: r?.Formula,
			Pct: r?.Pct,
			Basis: r?.Basis,
			BasisValue: r?.BasisValue,
			CurrentPrice: currentPrice,
			SuggestedPrice: r?.FinalPrice,
			Difference: difference,
			DifferencePercent: differencePercent,
			Status: status,
			Warning: warning
		);
	}
}
