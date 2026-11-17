using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Services;

namespace Nemedi.CRM.Infrastructure.Data.Services;

/// <summary>
/// Implementación de <see cref="IInventoryValuationService"/>. Carga los ítems con
/// cantidad ≠ 0 del tenant (con bodega opcional), resuelve el costo vigente vía
/// ICostResolutionService.Current y agrupa en memoria por el nivel pedido.
/// </summary>
public class InventoryValuationService : IInventoryValuationService {
	private readonly ApplicationDbContext _db;
	private readonly ICostResolutionService _costs;

	public InventoryValuationService(ApplicationDbContext db, ICostResolutionService costs) {
		_db = db;
		_costs = costs;
	}

	private const string UnassignedBrand = "(Sin marca)";
	private const string UnassignedGroup = "(Sin grupo)";
	private const string UnassignedSubgroup = "(Sin subgrupo)";

	private sealed class Item {
		public Guid ProductId;
		public Guid ProductPresentationId;
		public Guid WarehouseId;
		public decimal Quantity;
		public Guid? BrandId;
		public Guid? GroupId;
		public Guid? SubgroupId;
		public string ProductCode = "";
		public string ProductName = "";
		public string Presentation = "";
		public string Warehouse = "";
		public decimal UnitCost;
		public string CostSource = ValuationCostSources.None;
		public decimal Value;
	}

	/// <summary>Guid.Empty en el filtro = "sin asignar" (null en el producto).</summary>
	private static bool Matches(Guid? filter, Guid? value) {
		if (!filter.HasValue) return true;
		if (filter.Value == Guid.Empty) return !value.HasValue;
		return value == filter.Value;
	}

	public async Task<ValuationResult> ComputeAsync(string tenantId, ValuationQuery query, CancellationToken ct = default) {
		var q = _db.InventoryItems.AsNoTracking()
			.Where(i => i.TenantId == tenantId && !i.IsDeleted && i.Quantity != 0 && !i.Product.IsDeleted);
		if (query.WarehouseId.HasValue && query.WarehouseId.Value != Guid.Empty)
			q = q.Where(i => i.WarehouseId == query.WarehouseId.Value);

		var raw = await q.Select(i => new {
				i.ProductId, i.ProductPresentationId, i.WarehouseId, i.Quantity,
				i.Product.BrandId, i.Product.ProductGroupId, i.Product.ProductSubgroupId,
				ProductCode = i.Product.Code, ProductName = i.Product.Name,
				Presentation = i.ProductPresentation.BrandPresentation.DisplayName,
				Warehouse = i.Warehouse.Name
			})
			.ToListAsync(ct);

		var items = raw
			.Where(r => Matches(query.BrandId, r.BrandId) && Matches(query.GroupId, r.ProductGroupId) && Matches(query.SubgroupId, r.ProductSubgroupId))
			.Select(r => new Item {
				ProductId = r.ProductId, ProductPresentationId = r.ProductPresentationId, WarehouseId = r.WarehouseId,
				Quantity = r.Quantity, BrandId = r.BrandId, GroupId = r.ProductGroupId, SubgroupId = r.ProductSubgroupId,
				ProductCode = r.ProductCode, ProductName = r.ProductName, Presentation = r.Presentation ?? "", Warehouse = r.Warehouse
			})
			.ToList();

		// Costo vigente: LastPurchaseCost > StandardCost > 0 (sin costo)
		if (items.Count > 0) {
			var productIds = items.Select(i => i.ProductId).Distinct().ToList();
			var costs = await _costs.Current.AsNoTracking()
				.Where(pc => pc.TenantId == tenantId && productIds.Contains(pc.ProductId))
				.Select(pc => new { pc.ProductId, pc.ProductPresentationId, pc.StandardCost, pc.LastPurchaseCost })
				.ToListAsync(ct);
			var costByKey = costs
				.GroupBy(c => (c.ProductId, c.ProductPresentationId))
				.ToDictionary(g => g.Key, g => g.First());

			foreach (var it in items) {
				if (costByKey.TryGetValue((it.ProductId, it.ProductPresentationId), out var c)) {
					if (c.LastPurchaseCost.HasValue && c.LastPurchaseCost.Value > 0) { it.UnitCost = c.LastPurchaseCost.Value; it.CostSource = ValuationCostSources.LastPurchase; }
					else if (c.StandardCost > 0) { it.UnitCost = c.StandardCost; it.CostSource = ValuationCostSources.Standard; }
				}
				it.Value = it.CostSource == ValuationCostSources.None ? 0m : it.Quantity * it.UnitCost;
			}
		}

		var result = new ValuationResult {
			Level = query.Level,
			TotalValue = items.Sum(i => i.Value),
			TotalUnits = items.Sum(i => i.Quantity),
			ItemCount = items.Count,
			ItemsWithCost = items.Count(i => i.CostSource != ValuationCostSources.None),
			ItemsWithoutCost = items.Count(i => i.CostSource == ValuationCostSources.None),
		};

		// Nombres de los filtros (migas de pan)
		if (query.BrandId.HasValue)
			result.BrandName = query.BrandId.Value == Guid.Empty ? UnassignedBrand
				: await _db.Brands.AsNoTracking().Where(b => b.Id == query.BrandId.Value && b.TenantId == tenantId).Select(b => b.Name).FirstOrDefaultAsync(ct);
		if (query.GroupId.HasValue)
			result.GroupName = query.GroupId.Value == Guid.Empty ? UnassignedGroup
				: await _db.ProductGroups.AsNoTracking().Where(g => g.Id == query.GroupId.Value && g.TenantId == tenantId).Select(g => g.Name).FirstOrDefaultAsync(ct);
		if (query.SubgroupId.HasValue)
			result.SubgroupName = query.SubgroupId.Value == Guid.Empty ? UnassignedSubgroup
				: await _db.ProductSubgroups.AsNoTracking().Where(s => s.Id == query.SubgroupId.Value && s.TenantId == tenantId).Select(s => s.Name).FirstOrDefaultAsync(ct);
		if (query.WarehouseId.HasValue && query.WarehouseId.Value != Guid.Empty)
			result.WarehouseName = await _db.Warehouses.AsNoTracking().Where(w => w.Id == query.WarehouseId.Value && w.TenantId == tenantId).Select(w => w.Name).FirstOrDefaultAsync(ct);

		if (items.Count == 0) return result;

		// Agrupación por nivel
		List<ValuationRow> rows;
		switch (query.Level) {
			case ValuationLevel.Brand: {
				var ids = items.Where(i => i.BrandId.HasValue).Select(i => i.BrandId!.Value).Distinct().ToList();
				var names = await _db.Brands.AsNoTracking().Where(b => ids.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Name, ct);
				rows = Group(items, i => i.BrandId, id => id.HasValue ? names.GetValueOrDefault(id.Value, "?") : UnassignedBrand);
				break;
			}
			case ValuationLevel.Group: {
				var ids = items.Where(i => i.GroupId.HasValue).Select(i => i.GroupId!.Value).Distinct().ToList();
				var names = await _db.ProductGroups.AsNoTracking().Where(g => ids.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Name, ct);
				rows = Group(items, i => i.GroupId, id => id.HasValue ? names.GetValueOrDefault(id.Value, "?") : UnassignedGroup);
				break;
			}
			case ValuationLevel.Subgroup: {
				var ids = items.Where(i => i.SubgroupId.HasValue).Select(i => i.SubgroupId!.Value).Distinct().ToList();
				var names = await _db.ProductSubgroups.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
				rows = Group(items, i => i.SubgroupId, id => id.HasValue ? names.GetValueOrDefault(id.Value, "?") : UnassignedSubgroup);
				break;
			}
			default: {
				rows = items
					.GroupBy(i => i.ProductId)
					.Select(g => {
						var first = g.First();
						var row = Build(g.Key, first.ProductName, g);
						row.Code = first.ProductCode;
						row.Details = g
							.OrderBy(i => i.Presentation).ThenBy(i => i.Warehouse)
							.Select(i => new ValuationDetail {
								ProductPresentationId = i.ProductPresentationId, WarehouseId = i.WarehouseId,
								Presentation = i.Presentation, Warehouse = i.Warehouse,
								Quantity = i.Quantity, UnitCost = i.UnitCost, CostSource = i.CostSource, Value = i.Value
							}).ToList();
						return row;
					}).ToList();
				break;
			}
		}

		// % sobre el total del nivel (solo tiene sentido con total positivo)
		var total = result.TotalValue;
		foreach (var r in rows)
			r.Percentage = total > 0 ? Math.Round(r.TotalValue * 100m / total, 1) : 0m;

		result.Rows = rows.OrderByDescending(r => r.TotalValue).ThenBy(r => r.Name).ToList();
		return result;
	}

	private static List<ValuationRow> Group(List<Item> items, Func<Item, Guid?> key, Func<Guid?, string> name) =>
		items.GroupBy(key).Select(g => Build(g.Key, name(g.Key), g)).ToList();

	private static ValuationRow Build(Guid? id, string name, IEnumerable<Item> g) {
		var list = g.ToList();
		return new ValuationRow {
			Id = id,
			Name = name,
			ItemCount = list.Count,
			TotalUnits = list.Sum(i => i.Quantity),
			TotalValue = list.Sum(i => i.Value),
			ItemsWithoutCost = list.Count(i => i.CostSource == ValuationCostSources.None),
		};
	}
}
