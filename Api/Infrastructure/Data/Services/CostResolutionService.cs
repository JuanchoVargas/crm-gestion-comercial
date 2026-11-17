using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;

namespace Nemedi.CRM.Infrastructure.Data.Services;

public class CostResolutionService : ICostResolutionService {
	private readonly ApplicationDbContext _db;

	public CostResolutionService(ApplicationDbContext db) {
		_db = db;
	}

	public IQueryable<ProductCost> Current => _db.ProductCosts.Where(pc => pc.IsCurrent);

	public Task<ProductCost?> GetCurrentAsync(Guid productId, Guid productPresentationId, CancellationToken ct = default) {
		return Current.FirstOrDefaultAsync(pc => pc.ProductId == productId && pc.ProductPresentationId == productPresentationId, ct);
	}

	public async Task<ProductCost> UpsertCaptureAsync(string tenantId, Guid productId, Guid productPresentationId,
		decimal pc, decimal? pvpManual, Brand brand, Product product, string user, CancellationToken ct = default) {

		var current = await _db.ProductCosts
			.FirstOrDefaultAsync(c => c.ProductId == productId && c.ProductPresentationId == productPresentationId && c.IsCurrent, ct);

		var pvpSource = pvpManual.HasValue ? PvpSources.Manual : PvpSources.Derived;
		var pvp = pvpManual ?? SuggestPvp(brand, product, pc);
		if (pvp == null)
			throw new InvalidOperationException(
				"PVP requerido: la marca no tiene margen de pricing parametrizado, el PVP es de captura manual.");

		if (current != null && current.StandardCost == pc && current.SuggestedRetailPrice == pvp && current.PvpSource == pvpSource)
			return current; // sin cambios — no crear versión nueva

		if (current != null) {
			current.IsCurrent = false;
			current.UpdatedAt = DateTime.UtcNow;
			current.UpdatedBy = user;
		}

		var version = new ProductCost {
			TenantId = tenantId,
			ProductId = productId,
			ProductPresentationId = productPresentationId,
			StandardCost = pc,
			SuggestedRetailPrice = pvp,
			PvpSource = pvpSource,
			PvpStale = false,
			EffectiveDate = DateTime.UtcNow,
			IsCurrent = true,
			// La info de última compra viaja entre versiones (la escribe F4/entradas)
			LastPurchaseCost = current?.LastPurchaseCost,
			LastPurchaseDate = current?.LastPurchaseDate,
			CreatedBy = user
		};
		_db.ProductCosts.Add(version);
		return version;
	}

	public async Task<(ProductCost current, bool costChanged)> RegisterPurchaseCostAsync(
		string tenantId, Guid productId, Guid productPresentationId,
		decimal actualCost, DateTime purchaseDate, string user, CancellationToken ct = default) {

		if (actualCost <= 0)
			throw new InvalidOperationException("El costo real de la recepción debe ser mayor a 0.");

		var current = await _db.ProductCosts
			.FirstOrDefaultAsync(c => c.ProductId == productId && c.ProductPresentationId == productPresentationId && c.IsCurrent, ct);

		// Sin registro vigente (producto recibido sin captura previa): crear la
		// primera versión con el costo real; el PVP queda pendiente de captura.
		if (current == null) {
			var first = new ProductCost {
				TenantId = tenantId,
				ProductId = productId,
				ProductPresentationId = productPresentationId,
				StandardCost = actualCost,
				SuggestedRetailPrice = null,
				PvpSource = PvpSources.Derived,
				PvpStale = false,
				LastPurchaseCost = actualCost,
				LastPurchaseDate = purchaseDate,
				EffectiveDate = DateTime.UtcNow,
				IsCurrent = true,
				CreatedBy = user
			};
			_db.ProductCosts.Add(first);
			return (first, true);
		}

		if (current.StandardCost == actualCost) {
			// Costo sin cambio: solo la traza de última compra
			current.LastPurchaseCost = actualCost;
			current.LastPurchaseDate = purchaseDate;
			current.UpdatedAt = DateTime.UtcNow;
			current.UpdatedBy = user;
			return (current, false);
		}

		// Costo distinto: NUEVA versión (historial intacto); PVP se conserva
		// tal cual pero queda marcado desactualizado (jamás se pisa).
		current.IsCurrent = false;
		current.UpdatedAt = DateTime.UtcNow;
		current.UpdatedBy = user;

		var version = new ProductCost {
			TenantId = tenantId,
			ProductId = productId,
			ProductPresentationId = productPresentationId,
			StandardCost = actualCost,
			SuggestedRetailPrice = current.SuggestedRetailPrice,
			PvpSource = current.PvpSource,
			PvpStale = current.SuggestedRetailPrice != null,
			LastPurchaseCost = actualCost,
			LastPurchaseDate = purchaseDate,
			EffectiveDate = DateTime.UtcNow,
			IsCurrent = true,
			CreatedBy = user
		};
		_db.ProductCosts.Add(version);
		return (version, true);
	}

	// ÚNICO punto de la fórmula de PVP derivado (decisión de negocio 2026-07-21): margen
	// SOBRE LA VENTA, PVP = costo / (1 − margen/100). Ej. canónico del cliente:
	// costo 100.000, margen 20% → 125.000 (no 120.000). El margen debe ser < 100%.
	public decimal? SuggestPvp(Brand brand, Product product, decimal pc) {
		var mode = product.PricingModeOverride ?? brand.PricingMode;
		if (mode != PricingMode.COST_MARGIN) return null; // PVP_DISCOUNT no deriva de costo
		var marginPct = product.CustomMarginPct ?? brand.DefaultMarginPct;
		if (marginPct is null or <= 0) return null; // sin margen parametrizado → PVP manual obligatorio
		if (marginPct >= 100)
			throw new InvalidOperationException("El margen sobre venta debe ser menor a 100%.");
		return Math.Round(pc / (1 - marginPct.Value / 100m), 2);
	}
}
