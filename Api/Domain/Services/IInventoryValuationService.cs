namespace Nemedi.CRM.Domain.Services;

/// <summary>
/// Inventario valorizado (sep 2026): "dónde está la plata invertida", navegable
/// Marca → Grupo → Subgrupo → Producto. Por cada InventoryItem con cantidad
/// distinta de cero: valor = Quantity × costo unitario, con precedencia
/// LastPurchaseCost &gt; StandardCost &gt; 0 (y la fila se cuenta como "sin costo").
/// Los ítems sin costo se reportan aparte: nunca suman cero en silencio.
/// Punto único de cálculo: lo usan el tablero Inventario Valorizado y el KPI
/// del dashboard.
/// </summary>
public interface IInventoryValuationService {
	Task<ValuationResult> ComputeAsync(string tenantId, ValuationQuery query, CancellationToken ct = default);
}

public enum ValuationLevel { Brand, Group, Subgroup, Product }

/// <summary>Origen del costo unitario usado en la valorización.</summary>
public static class ValuationCostSources {
	public const string LastPurchase = "LAST_PURCHASE";
	public const string Standard = "STANDARD";
	public const string None = "NONE";
}

public class ValuationQuery {
	public ValuationLevel Level { get; set; } = ValuationLevel.Brand;
	/// <summary>Filtros de drill-down. Guid.Empty = "sin asignar" (productos sin marca/grupo/subgrupo).</summary>
	public Guid? BrandId { get; set; }
	public Guid? GroupId { get; set; }
	public Guid? SubgroupId { get; set; }
	/// <summary>Filtro opcional de bodega, en todos los niveles.</summary>
	public Guid? WarehouseId { get; set; }
}

public class ValuationDetail {
	public Guid ProductPresentationId { get; set; }
	public Guid WarehouseId { get; set; }
	public string Presentation { get; set; } = string.Empty;
	public string Warehouse { get; set; } = string.Empty;
	public decimal Quantity { get; set; }
	public decimal UnitCost { get; set; }
	public string CostSource { get; set; } = ValuationCostSources.None;
	public decimal Value { get; set; }
}

public class ValuationRow {
	/// <summary>Id de la marca/grupo/subgrupo/producto; null = sin asignar (se filtra con Guid.Empty).</summary>
	public Guid? Id { get; set; }
	public string Name { get; set; } = string.Empty;
	/// <summary>Código del producto (solo nivel producto).</summary>
	public string? Code { get; set; }
	/// <summary>Ítems de inventario (producto × presentación × bodega) con cantidad ≠ 0.</summary>
	public int ItemCount { get; set; }
	public decimal TotalUnits { get; set; }
	public decimal TotalValue { get; set; }
	/// <summary>% sobre el total del nivel (concentración), 1 decimal.</summary>
	public decimal Percentage { get; set; }
	public int ItemsWithoutCost { get; set; }
	/// <summary>Detalle por presentación × bodega (solo nivel producto).</summary>
	public List<ValuationDetail>? Details { get; set; }
}

public class ValuationResult {
	public ValuationLevel Level { get; set; }
	public decimal TotalValue { get; set; }
	public decimal TotalUnits { get; set; }
	public int ItemCount { get; set; }
	public int ItemsWithCost { get; set; }
	public int ItemsWithoutCost { get; set; }
	/// <summary>Nombres de los filtros aplicados (para las migas de pan).</summary>
	public string? BrandName { get; set; }
	public string? GroupName { get; set; }
	public string? SubgroupName { get; set; }
	public string? WarehouseName { get; set; }
	public List<ValuationRow> Rows { get; set; } = new();
}
