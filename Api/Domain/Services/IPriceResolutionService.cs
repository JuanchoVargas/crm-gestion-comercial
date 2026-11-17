using Nemedi.CRM.Domain.Entities;

namespace Nemedi.CRM.Domain.Services;

/// <summary>Nivel de la jerarquía que determinó el precio (gana el más específico).</summary>
public enum PriceResolutionLevel {
	/// <summary>Override de precio FIJO por presentación (gana sobre todo; no se redondea).</summary>
	FIXED_OVERRIDE = 0,
	/// <summary>Override de % del producto (PriceListsItems.MarginPct).</summary>
	PRODUCT_OVERRIDE = 1,
	/// <summary>% de la marca dentro de la lista (PriceListBrandMargins).</summary>
	BRAND_MARGIN = 2,
	/// <summary>% general de la lista (PriceLists.GeneralPct).</summary>
	LIST_GENERAL = 3
}

/// <summary>Bases de cálculo posibles del precio.</summary>
public static class PriceBasis {
	public const string CostoVigente = "COSTO_VIGENTE";
	public const string PvpFabricante = "PVP_FABRICANTE";
	public const string PrecioFijo = "PRECIO_FIJO";
}

/// <summary>Precio final + desglose completo de cómo se calculó.</summary>
public record PriceResolutionResult {
	public decimal FinalPrice { get; init; }
	/// <summary>Precio antes del redondeo (igual a FinalPrice en overrides fijos).</summary>
	public decimal RawPrice { get; init; }
	public PriceResolutionLevel Level { get; init; }
	/// <summary>COSTO_VIGENTE | PVP_FABRICANTE | PRECIO_FIJO (ver PriceBasis).</summary>
	public string Basis { get; init; } = string.Empty;
	public decimal BasisValue { get; init; }
	/// <summary>% aplicado (margen o descuento según el tipo de lista); null en override fijo.</summary>
	public decimal? Pct { get; init; }
	public PriceListType ListType { get; init; }
	public decimal RoundingMultiple { get; init; }
	/// <summary>Fórmula legible para la UI, p.ej. "$ 100.000 ÷ (1 − 20 %) = $ 125.000 → redondeo a $ 100 → $ 125.000".</summary>
	public string Formula { get; init; } = string.Empty;
	public Guid PriceListId { get; init; }
	public string PriceListName { get; init; } = string.Empty;
	public Guid ProductPresentationId { get; init; }
}

/// <summary>El precio no puede resolverse (sin lista, sin costo vigente, sin %
/// parametrizado...). El mensaje es apto para mostrarse al usuario; NUNCA se
/// responde precio 0 (decisión cliente 16/07: sin lista no hay precio).</summary>
public class PriceResolutionException : InvalidOperationException {
	public PriceResolutionException(string message) : base(message) { }
}

/// <summary>Resultado por presentación de una resolución EN LOTE: el precio con su
/// desglose, o el motivo (mensaje apto para el usuario) por el que no hay precio.</summary>
public record PriceResolutionOutcome(PriceResolutionResult? Result, string? Error) {
	public bool Found => Result != null;
}

/// <summary>
/// Punto ÚNICO de resolución de precio de venta (mismo principio que
/// ISkuGeneratorService / ICostResolutionService): el precio real SIEMPRE sale
/// de una lista; el PVP del producto es solo la referencia del fabricante.
/// Jerarquía: override de PRODUCTO > % de MARCA en la lista > % GENERAL.
/// Fórmulas: MARGIN = costo vigente ÷ (1−pct%) — margen SOBRE VENTA, decisión de
/// negocio 2026-07-21, pct &lt; 100; DISCOUNT = PVP fabricante × (1−pct%);
/// FIXED/override fijo = el valor tal cual. El costo y el PVP fabricante se
/// obtienen de ICostResolutionService (nunca consulta propia a ProductCosts).
/// </summary>
public interface IPriceResolutionService {
	/// <param name="ignoreFixedOverride">true = ignora el override de precio FIJO de la
	/// presentación y calcula por la jerarquía de % (lo usa el generador masivo para
	/// RE-calcular filas ya congeladas; los overrides de % sí se respetan).</param>
	/// <exception cref="PriceResolutionException">cuando el precio no puede resolverse; mensaje claro, jamás precio 0.</exception>
	Task<PriceResolutionResult> ResolveAsync(Guid productPresentationId, Guid priceListId, bool ignoreFixedOverride = false, CancellationToken ct = default);

	/// <summary>
	/// Resuelve el precio para un CLIENTE: busca la lista efectiva del cliente para
	/// la MARCA del producto (CustomerBrandPriceLists; decisión 16/07: asignación
	/// obligatoria por cliente×marca, SIN fallback) y delega en ResolveAsync.
	/// </summary>
	/// <exception cref="PriceResolutionException">sin asignación de lista para la marca → error claro, jamás precio 0.</exception>
	Task<PriceResolutionResult> ResolveForCustomerAsync(Guid productPresentationId, Guid customerId, CancellationToken ct = default);

	/// <summary>
	/// Resuelve MUCHAS presentaciones contra UNA lista con exactamente las mismas
	/// reglas que <see cref="ResolveAsync"/>, pero leyendo en lote (lista, precios
	/// especiales, márgenes de marca y costos vigentes: una consulta cada uno).
	/// Nunca lanza por una presentación: cada entrada devuelve su precio o su motivo.
	/// Es la base de "Consulta de precios" (Bloque 5, 2026-09-01).
	/// </summary>
	Task<IReadOnlyDictionary<Guid, PriceResolutionOutcome>> ResolveManyAsync(
		IReadOnlyCollection<Guid> productPresentationIds, Guid priceListId, CancellationToken ct = default);
}
