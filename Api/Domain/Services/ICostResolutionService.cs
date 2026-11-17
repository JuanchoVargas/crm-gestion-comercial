using Nemedi.CRM.Domain.Entities;

namespace Nemedi.CRM.Domain.Services;

/// <summary>
/// EL punto único de resolución de costo/precio vigente (PC/PVP).
/// ProductCosts es versionado (EffectiveDate/IsCurrent): ninguna consulta del
/// sistema debe resolver "el costo actual" por su cuenta — siempre vía este servicio.
/// </summary>
public interface ICostResolutionService {
	/// <summary>
	/// Versiones vigentes (IsCurrent, no borradas). Los query filters globales
	/// aplican tenant y soft-delete. Componer sobre esto cualquier consulta de listado.
	/// </summary>
	IQueryable<ProductCost> Current { get; }

	/// <summary>Costo/precio vigente de una presentación de producto, o null si no hay.</summary>
	Task<ProductCost?> GetCurrentAsync(Guid productId, Guid productPresentationId, CancellationToken ct = default);

	/// <summary>
	/// Captura de PC/PVP (flujo de producto, spec funcional §3.2). Si los valores
	/// cambian, cierra la versión vigente y crea una nueva (historial); si no
	/// cambian, no hace nada. PVP capturado por el usuario → PvpSource=MANUAL;
	/// PVP nulo → se sugiere desde la política de la marca y queda PvpSource=DERIVED.
	/// Si tampoco hay margen parametrizado (marca sin margen y sin override) lanza
	/// InvalidOperationException: el PVP es de captura manual obligatoria — los
	/// controllers deben pre-validar con SuggestPvp y responder 400.
	/// NO llama SaveChanges: participa de la transacción/unidad de trabajo del caller.
	/// </summary>
	Task<ProductCost> UpsertCaptureAsync(string tenantId, Guid productId, Guid productPresentationId,
		decimal pc, decimal? pvpManual, Brand brand, Product product, string user, CancellationToken ct = default);

	/// <summary>
	/// PVP sugerido según política efectiva (override del producto o default de la marca).
	/// Solo deriva bajo COST_MARGIN con margen parametrizado. Margen SOBRE VENTA
	/// (decisión de negocio 2026-07-21): pvp = pc ÷ (1 − margen%), margen &lt; 100.
	/// Margen NULL/0 o PVP_DISCOUNT → null (el PVP se captura manual).
	/// </summary>
	decimal? SuggestPvp(Brand brand, Product product, decimal pc);

	/// <summary>
	/// Sprint 3 / 3b — Entrada de bodega (spec §5.6): registra el costo REAL de
	/// una recepción. Si difiere del costo vigente, cierra la versión actual y
	/// crea una NUEVA (no pisa historia) con el PVP fabricante INTACTO pero
	/// marcado PvpStale=true (regla F2: un recálculo automático jamás pisa un
	/// PVP — ni MANUAL ni DERIVED; queda como sugerencia pendiente). Si el costo
	/// no cambió, solo actualiza LastPurchaseCost/LastPurchaseDate en la vigente.
	/// Devuelve (versión vigente resultante, costoCambio). NO llama SaveChanges.
	/// </summary>
	Task<(ProductCost current, bool costChanged)> RegisterPurchaseCostAsync(
		string tenantId, Guid productId, Guid productPresentationId,
		decimal actualCost, DateTime purchaseDate, string user, CancellationToken ct = default);
}
