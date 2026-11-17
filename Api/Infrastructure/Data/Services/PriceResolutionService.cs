using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;

namespace Nemedi.CRM.Infrastructure.Data.Services;

public class PriceResolutionService : IPriceResolutionService {
	private static readonly CultureInfo Cop = CultureInfo.GetCultureInfo("es-CO");

	private readonly ApplicationDbContext _db;
	private readonly ICostResolutionService _costs;

	public PriceResolutionService(ApplicationDbContext db, ICostResolutionService costs) {
		_db = db;
		_costs = costs;
	}

	public async Task<PriceResolutionResult> ResolveForCustomerAsync(Guid productPresentationId, Guid customerId, CancellationToken ct = default) {
		var customer = await _db.Customers.AsNoTracking()
			.FirstOrDefaultAsync(c => c.Id == customerId, ct)
			?? throw new PriceResolutionException("El cliente no existe o no está disponible.");

		var pp = await _db.ProductPresentations.AsNoTracking()
			.Where(p => p.Id == productPresentationId)
			.Select(p => new { p.Id, p.Product.BrandId, BrandName = p.Product.Brand != null ? p.Product.Brand.Name : null })
			.FirstOrDefaultAsync(ct)
			?? throw new PriceResolutionException("La presentación del producto no existe o no está disponible.");

		if (pp.BrandId is not Guid brandId)
			throw new PriceResolutionException(
				"El producto no tiene marca: sin marca no hay asignación de lista para el cliente.");

		// Lista efectiva = override de la marca ?? lista GENERAL del cliente
		// (Sprint 3 / 2d). Sin ninguna de las dos NO hay precio (decisión
		// 16/07: asignación obligatoria, sin fallback a otras listas).
		var brandListId = await _db.CustomerBrandPriceLists.AsNoTracking()
			.Where(cb => cb.CustomerId == customerId && cb.BrandId == brandId)
			.Select(cb => (Guid?)cb.PriceListId)
			.FirstOrDefaultAsync(ct);

		var effectiveListId = brandListId ?? customer.DefaultPriceListId
			?? throw new PriceResolutionException(
				$"El cliente '{customer.Name}' no tiene lista de precios asignada para la marca '{pp.BrandName ?? brandId.ToString()}' (ni lista general).");

		return await ResolveAsync(productPresentationId, effectiveListId, ignoreFixedOverride: false, ct);
	}

	public async Task<PriceResolutionResult> ResolveAsync(Guid productPresentationId, Guid priceListId, bool ignoreFixedOverride = false, CancellationToken ct = default) {
		var list = await LoadValidListAsync(priceListId, ct);

		var pp = await _db.ProductPresentations.AsNoTracking()
			.Where(p => p.Id == productPresentationId)
			.Select(p => new { p.Id, p.ProductId, p.Product.BrandId })
			.FirstOrDefaultAsync(ct)
			?? throw new PriceResolutionException("La presentación del producto no existe o no está disponible.");

		// Nivel 1 — override por presentación (fijo o % de producto)
		var over = await _db.PriceListsItems.AsNoTracking()
			.FirstOrDefaultAsync(i => i.PriceListId == priceListId && i.ProductPresentationId == productPresentationId, ct);

		// Nivel 2 — % de la marca en la lista (solo si hace falta)
		decimal? brandPct = null;
		if (over?.MarginPct is null && pp.BrandId is Guid brandId) {
			brandPct = await _db.PriceListBrandMargins.AsNoTracking()
				.Where(bm => bm.PriceListId == priceListId && bm.BrandId == brandId)
				.Select(bm => (decimal?)bm.Pct)
				.FirstOrDefaultAsync(ct);
		}

		// Base de cálculo — SIEMPRE vía ICostResolutionService (punto único de costo/PVP)
		var cost = await _costs.GetCurrentAsync(pp.ProductId, productPresentationId, ct);

		return Compute(list, productPresentationId, over, brandPct, cost, ignoreFixedOverride);
	}

	public async Task<IReadOnlyDictionary<Guid, PriceResolutionOutcome>> ResolveManyAsync(
		IReadOnlyCollection<Guid> productPresentationIds, Guid priceListId, CancellationToken ct = default) {
		var ids = productPresentationIds.Distinct().ToList();
		var result = new Dictionary<Guid, PriceResolutionOutcome>(ids.Count);
		if (ids.Count == 0) return result;

		PriceList list;
		try {
			list = await LoadValidListAsync(priceListId, ct);
		} catch (PriceResolutionException ex) {
			foreach (var id in ids) result[id] = new PriceResolutionOutcome(null, ex.Message);
			return result;
		}

		// Lecturas en lote (por tandas para no exceder el límite de parámetros de SQL Server)
		var pps = new Dictionary<Guid, (Guid ProductId, Guid? BrandId)>(ids.Count);
		var overs = new Dictionary<Guid, PriceListItem>();
		var costs = new Dictionary<Guid, ProductCost>();
		foreach (var chunk in Chunks(ids, 1000)) {
			foreach (var p in await _db.ProductPresentations.AsNoTracking()
				.Where(p => chunk.Contains(p.Id))
				.Select(p => new { p.Id, p.ProductId, p.Product.BrandId })
				.ToListAsync(ct))
				pps[p.Id] = (p.ProductId, p.BrandId);

			foreach (var o in await _db.PriceListsItems.AsNoTracking()
				.Where(i => i.PriceListId == priceListId && chunk.Contains(i.ProductPresentationId))
				.ToListAsync(ct))
				overs.TryAdd(o.ProductPresentationId, o);

			// Costo/PVP vigentes: mismo origen que GetCurrentAsync (ICostResolutionService.Current)
			foreach (var c in await _costs.Current.AsNoTracking()
				.Where(c => chunk.Contains(c.ProductPresentationId))
				.ToListAsync(ct))
				costs.TryAdd(c.ProductPresentationId, c);
		}

		var brandIds = pps.Values.Where(v => v.BrandId.HasValue).Select(v => v.BrandId!.Value).Distinct().ToList();
		var brandPcts = brandIds.Count == 0
			? new Dictionary<Guid, decimal>()
			: await _db.PriceListBrandMargins.AsNoTracking()
				.Where(bm => bm.PriceListId == priceListId && brandIds.Contains(bm.BrandId))
				.ToDictionaryAsync(bm => bm.BrandId, bm => bm.Pct, ct);

		foreach (var id in ids) {
			if (!pps.TryGetValue(id, out var pp)) {
				result[id] = new PriceResolutionOutcome(null, "La presentación del producto no existe o no está disponible.");
				continue;
			}
			overs.TryGetValue(id, out var over);
			decimal? brandPct = pp.BrandId is Guid bid && brandPcts.TryGetValue(bid, out var bp) ? bp : null;
			costs.TryGetValue(id, out var cost);
			try {
				result[id] = new PriceResolutionOutcome(Compute(list, id, over, brandPct, cost, ignoreFixedOverride: false), null);
			} catch (PriceResolutionException ex) {
				result[id] = new PriceResolutionOutcome(null, ex.Message);
			}
		}
		return result;
	}

	// Lista: debe existir, estar activa y vigente (query filter aplica tenant + soft delete)
	private async Task<PriceList> LoadValidListAsync(Guid priceListId, CancellationToken ct) {
		var list = await _db.PriceLists.AsNoTracking()
			.FirstOrDefaultAsync(pl => pl.Id == priceListId, ct)
			?? throw new PriceResolutionException("La lista de precios no existe o no está disponible.");
		if (!list.IsActive)
			throw new PriceResolutionException($"La lista '{list.Name}' está inactiva.");
		var now = DateTime.UtcNow;
		if (list.ValidFrom > now || (list.ValidTo.HasValue && list.ValidTo.Value < now))
			throw new PriceResolutionException($"La lista '{list.Name}' no está vigente.");
		return list;
	}

	/// <summary>
	/// El cálculo en sí (jerarquía producto &gt; marca &gt; general, fórmula por tipo de
	/// lista y redondeo), compartido por ResolveAsync y ResolveManyAsync para que
	/// nunca existan dos versiones de la regla.
	/// </summary>
	private static PriceResolutionResult Compute(
		PriceList list, Guid productPresentationId, PriceListItem? over, decimal? brandPct, ProductCost? cost, bool ignoreFixedOverride) {

		if (!ignoreFixedOverride && over?.Price is decimal fixedPrice) {
			// Precio FIJO: el valor explícito, sin fórmula ni redondeo
			return new PriceResolutionResult {
				FinalPrice = fixedPrice,
				RawPrice = fixedPrice,
				Level = PriceResolutionLevel.FIXED_OVERRIDE,
				Basis = PriceBasis.PrecioFijo,
				BasisValue = fixedPrice,
				Pct = null,
				ListType = list.ListType,
				RoundingMultiple = list.RoundingMultiple,
				Formula = $"Precio especial fijo: {Money(fixedPrice)}",
				PriceListId = list.Id,
				PriceListName = list.Name,
				ProductPresentationId = productPresentationId
			};
		}

		if (list.ListType == PriceListType.FIXED)
			throw new PriceResolutionException(
				$"La lista '{list.Name}' es de precio fijo y esta presentación no tiene precio asignado.");

		// Jerarquía de %: producto > marca en la lista > general de la lista
		decimal pct;
		PriceResolutionLevel level;
		if (over?.MarginPct is decimal productPct) {
			pct = productPct;
			level = PriceResolutionLevel.PRODUCT_OVERRIDE;
		} else if (brandPct.HasValue) {
			pct = brandPct.Value;
			level = PriceResolutionLevel.BRAND_MARGIN;
		} else if (list.GeneralPct.HasValue) {
			pct = list.GeneralPct.Value;
			level = PriceResolutionLevel.LIST_GENERAL;
		} else {
			throw new PriceResolutionException(
				$"La lista '{list.Name}' no tiene margen general definido, y ni la marca ni el producto tienen uno.");
		}

		decimal basisValue;
		string basis;
		decimal raw;
		string op;
		if (list.ListType == PriceListType.MARGIN) {
			if (cost is null || cost.StandardCost <= 0)
				throw new PriceResolutionException(
					"Sin costo vigente para esta presentación: capture el costo (PC) antes de resolver el precio.");
			// Margen SOBRE LA VENTA (decisión de negocio 2026-07-21): precio = costo / (1 − margen)
			if (pct >= 100)
				throw new PriceResolutionException(
					"El margen sobre venta debe ser menor a 100%.");
			basisValue = cost.StandardCost;
			basis = PriceBasis.CostoVigente;
			raw = basisValue / (1 - pct / 100m);
			op = $"{Money(basisValue)} ÷ (1 − {Pct(pct)})";
		} else { // DISCOUNT
			if (cost?.SuggestedRetailPrice is not decimal pvp || pvp <= 0)
				throw new PriceResolutionException(
					"Sin PVP de fabricante vigente para esta presentación: capture el PVP antes de resolver el precio.");
			basisValue = pvp;
			basis = PriceBasis.PvpFabricante;
			raw = basisValue * (1 - pct / 100m);
			op = $"{Money(basisValue)} × (1 − {Pct(pct)})";
		}
		raw = Math.Round(raw, 2);

		var final = ApplyRounding(raw, list.RoundingMultiple);
		var formula = list.RoundingMultiple > 0
			? $"{op} = {Money(raw)} → redondeo a {Money(list.RoundingMultiple)} → {Money(final)}"
			: $"{op} = {Money(final)}";

		return new PriceResolutionResult {
			FinalPrice = final,
			RawPrice = raw,
			Level = level,
			Basis = basis,
			BasisValue = basisValue,
			Pct = pct,
			ListType = list.ListType,
			RoundingMultiple = list.RoundingMultiple,
			Formula = formula,
			PriceListId = list.Id,
			PriceListName = list.Name,
			ProductPresentationId = productPresentationId
		};
	}

	private static IEnumerable<List<Guid>> Chunks(List<Guid> source, int size) {
		for (var i = 0; i < source.Count; i += size)
			yield return source.GetRange(i, Math.Min(size, source.Count - i));
	}

	// Política de redondeo (Sprint 2): al múltiplo más cercano, mitades hacia
	// arriba (AwayFromZero). Default por lista = 100 (a la centena); 0 = sin redondeo.
	internal static decimal ApplyRounding(decimal raw, decimal multiple) {
		if (multiple <= 0) return raw;
		return Math.Round(raw / multiple, 0, MidpointRounding.AwayFromZero) * multiple;
	}

	private static string Money(decimal v) => v.ToString("$ #,##0.##", Cop);
	private static string Pct(decimal v) => v.ToString("0.##", Cop) + " %";
}
