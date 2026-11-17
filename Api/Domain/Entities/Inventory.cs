namespace Nemedi.CRM.Domain.Entities;

/// <summary>Valores válidos de ProductCost.PvpSource.</summary>
public static class PvpSources {
	public const string Manual = "MANUAL";
	public const string Derived = "DERIVED";
}

public class Product {
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public Guid? BrandId { get; set; }  // FK a Brand (nullable para compatibilidad con productos existentes)
	public string Code { get; set; } = string.Empty;
	public string Name { get; set; } = string.Empty;
	public string Description { get; set; } = string.Empty;

	/// <summary>Referencia/código del fabricante ("casa matriz" en la spec funcional).</summary>
	public string? ManufacturerRef { get; set; }

	/// <summary>Consecutivo del producto dentro de su marca (segmento PPPP del SKU). Asignado atómicamente en servidor.</summary>
	public int? BrandConsecutive { get; set; }

	// Catálogo — FKs a tablas maestras nuevas
	public Guid? ProductGroupId { get; set; }       // FK a ProductGroup
	public Guid? ProductSubgroupId { get; set; }    // FK a ProductSubgroup
	public Guid? UnitOfMeasureId { get; set; }      // FK a UnitOfMeasure

	// Pricing policy override (Phase 2) — nullable means "inherit from Brand"
	public PricingMode? PricingModeOverride { get; set; }
	public decimal? CustomDiscountPct { get; set; }
	public decimal? CustomMarginPct { get; set; }

	public bool IsActive { get; set; } = true;
	public bool IsDeleted { get; set; } = false; // Soft delete flag
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty; // Audit: user who created
	public string? UpdatedBy { get; set; } // Audit: last user who modified

	// Navigation properties
	public Brand? Brand { get; set; }
	public ProductGroup? ProductGroup { get; set; }
	public ProductSubgroup? ProductSubgroup { get; set; }
	public UnitOfMeasure? UnitOfMeasure { get; set; }
	public ICollection<ProductPresentation> ProductPresentations { get; set; } = new List<ProductPresentation>();
	public ICollection<InventoryItem> InventoryItems { get; set; } = new List<InventoryItem>();
	public ICollection<PriceListItem> PriceListItems { get; set; } = new List<PriceListItem>();
	public ICollection<InventoryMovementLine> InventoryMovementLines { get; set; } = new List<InventoryMovementLine>();
	public ICollection<StockAlert> StockAlerts { get; set; } = new List<StockAlert>();
}

public class InventoryItem {
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public Guid ProductId { get; set; }
	public Guid ProductPresentationId { get; set; }  // FK a ProductPresentation (NOT nullable — ya no hay "unidad base")
	public Guid WarehouseId { get; set; }
	public decimal Quantity { get; set; }
	public decimal MinStock { get; set; }
	public decimal MaxStock { get; set; }
	public DateTime LastUpdated { get; set; } = DateTime.UtcNow;
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }
	public byte[] RowVersion { get; set; } = null!;

	// Navigation properties
	public Product Product { get; set; } = null!;
	public ProductPresentation ProductPresentation { get; set; } = null!;
	public Warehouse Warehouse { get; set; } = null!;
}

public class Warehouse {
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public string Code { get; set; } = string.Empty;
	public string Name { get; set; } = string.Empty;
	public string Address { get; set; } = string.Empty;
	public decimal DefaultMinStock { get; set; } = 0;
	public decimal DefaultMaxStock { get; set; } = 0;
	public bool IsActive { get; set; } = true;
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation property
	public ICollection<InventoryItem> InventoryItems { get; set; } = new List<InventoryItem>();
	public ICollection<InventoryMovement> InventoryMovements { get; set; } = new List<InventoryMovement>();
	public ICollection<InventoryMovement> IncomingTransfers { get; set; } = new List<InventoryMovement>();
	public ICollection<StockAlert> StockAlerts { get; set; } = new List<StockAlert>();
}

/// <summary>Cómo calcula precios una lista (Sprint 2, decisión cliente 16/07).</summary>
public enum PriceListType {
	/// <summary>precio = costo vigente ÷ (1 − pct%) — margen sobre venta (2026-07-21), pct &lt; 100</summary>
	MARGIN = 0,
	/// <summary>precio = PVP fabricante × (1 − pct%)</summary>
	DISCOUNT = 1,
	/// <summary>solo overrides de precio fijo por presentación</summary>
	FIXED = 2
}

public class PriceList {
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	/// <summary>Código corto para orden por código (criterio único, Docs/17).</summary>
	public string? ShortCode { get; set; }
	public string Name { get; set; } = string.Empty;
	public string Description { get; set; } = string.Empty;
	public PriceListType ListType { get; set; } = PriceListType.MARGIN;
	/// <summary>Margen (MARGIN) o descuento (DISCOUNT) general de la lista.
	/// NULL = no parametrizado (misma semántica que Brand.DefaultMarginPct); no equivale a 0.</summary>
	public decimal? GeneralPct { get; set; }
	/// <summary>El precio final se redondea al múltiplo más cercano (100 = a la centena). 0 = sin redondeo.
	/// Los overrides de precio FIJO no se redondean (son el valor explícito).</summary>
	public decimal RoundingMultiple { get; set; } = 100m;
	public bool IsActive { get; set; } = true;
	public DateTime ValidFrom { get; set; } = DateTime.UtcNow;
	public DateTime? ValidTo { get; set; }
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation properties
	public ICollection<PriceListItem> Items { get; set; } = new List<PriceListItem>();
	public ICollection<PriceListBrandMargin> BrandMargins { get; set; } = new List<PriceListBrandMargin>();
}

/// <summary>Override por presentación dentro de una lista. Exactamente uno de
/// Price (precio fijo, gana sobre todo y no se redondea) o MarginPct (pct del
/// producto: pisa el pct de marca y el general en la fórmula de la lista).</summary>
public class PriceListItem {
	public Guid Id { get; set; } = Guid.NewGuid();
	public Guid PriceListId { get; set; }
	public Guid ProductId { get; set; }
	public Guid ProductPresentationId { get; set; }  // FK a ProductPresentation (NOT nullable)
	/// <summary>Override de precio FIJO. NULL cuando el override es de porcentaje.</summary>
	public decimal? Price { get; set; }
	/// <summary>Override de % del producto (margen o descuento según ListType de la lista).</summary>
	public decimal? MarginPct { get; set; }
	/// <summary>Legacy (motor de enero): sin uso en el motor Sprint 2.</summary>
	public decimal DiscountPercentage { get; set; }
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation properties
	public PriceList PriceList { get; set; } = null!;
	public Product Product { get; set; } = null!;
	public ProductPresentation ProductPresentation { get; set; } = null!;
}

/// <summary>% por lista × marca (margenMarcas de la spec del cliente). Pisa el
/// GeneralPct de la lista para esa marca; lo pisa el override de producto.</summary>
public class PriceListBrandMargin {
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public Guid PriceListId { get; set; }
	public Guid BrandId { get; set; }
	public decimal Pct { get; set; }
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation properties
	public PriceList PriceList { get; set; } = null!;
	public Brand Brand { get; set; } = null!;
}

/// <summary>Asignación OBLIGATORIA de lista por cliente y POR MARCA (decisión
/// cliente 16/07: sin lista no hay precio; un cliente puede tener listas
/// distintas por marca). La UI llega con el módulo de clientes (Sprint 3).</summary>
public class CustomerBrandPriceList {
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public Guid CustomerId { get; set; }
	public Guid BrandId { get; set; }
	public Guid PriceListId { get; set; }
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation properties
	public Customer Customer { get; set; } = null!;
	public Brand Brand { get; set; } = null!;
	public PriceList PriceList { get; set; } = null!;
}

public class ProductCost {
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public Guid ProductId { get; set; }
	public Guid ProductPresentationId { get; set; }  // FK a ProductPresentation (NOT nullable — ya no hay "base unit null")
	public decimal StandardCost { get; set; }
	public decimal? LastPurchaseCost { get; set; }
	public DateTime? LastPurchaseDate { get; set; }
	public decimal? SuggestedRetailPrice { get; set; }

	// Vigencia: cada captura crea una versión nueva; solo una IsCurrent=1
	// por (tenant, producto, presentación). Resolver SIEMPRE vía ICostResolutionService.
	public DateTime EffectiveDate { get; set; } = DateTime.UtcNow;
	public bool IsCurrent { get; set; } = true;

	/// <summary>Origen del PVP: MANUAL (capturado por el usuario) o DERIVED (calculado por política de marca).</summary>
	public string PvpSource { get; set; } = PvpSources.Manual;

	/// <summary>Un recálculo automático nunca sobreescribe un PVP MANUAL: lo marca desactualizado (sugerencia pendiente, F4).</summary>
	public bool PvpStale { get; set; } = false;

	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation properties
	public Product Product { get; set; } = null!;
	public ProductPresentation ProductPresentation { get; set; } = null!;
}

public class Supplier {
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public string Code { get; set; } = string.Empty;
	public string Name { get; set; } = string.Empty;
	public string ContactName { get; set; } = string.Empty;
	public string DocumentType { get; set; } = string.Empty; // e.g. NIT, CC, CE
	public string DocumentNumber { get; set; } = string.Empty;
	/// <summary>Nombre canónico del departamento (copiado del clasificador; H4 Bloque 9).</summary>
	public string Department { get; set; } = string.Empty;
	/// <summary>Nombre canónico de la ciudad (copiado del clasificador; H4 Bloque 9).</summary>
	public string City { get; set; } = string.Empty;
	/// <summary>FK al clasificador tipo <c>departamento</c> (H4 Bloque 9, 2026-09-18; mismo patrón que Customer).</summary>
	public int? DepartmentClassifierId { get; set; }
	/// <summary>FK al clasificador tipo <c>ciudad</c> (hijo del departamento).</summary>
	public int? CityClassifierId { get; set; }
	public string Address { get; set; } = string.Empty;
	public string Phone { get; set; } = string.Empty;
	public string? Phone2 { get; set; }
	public string Email { get; set; } = string.Empty;
	public bool IsActive { get; set; } = true;
	public bool IsDeleted { get; set; } = false; // Soft delete flag
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; } // Add UpdatedAt for symmetry
	public string CreatedBy { get; set; } = string.Empty; // Audit: user who created
	public string? UpdatedBy { get; set; } // Audit: last user who modified

	// Navigation
	public ICollection<SupplierBrand> SupplierBrands { get; set; } = new List<SupplierBrand>();
	public Classifier? DepartmentClassifier { get; set; }
	public Classifier? CityClassifier { get; set; }
}

/// <summary>
/// Bloque 5/6 — vínculo N:M editable proveedor↔marca ("¿qué marcas le compro a
/// este proveedor?", pedido del cliente). Alimenta el Sugerido de compra (agrupa los
/// faltantes por proveedor a través de la marca del producto) y precarga el
/// proveedor al generar la OC. Único por (tenant, proveedor, marca) entre los
/// vigentes (índice filtrado WHERE IsDeleted = 0).
/// </summary>
public class SupplierBrand {
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public Guid SupplierId { get; set; }
	public Guid BrandId { get; set; }
	/// <summary>Bloque 5/6 (#4a) — este proveedor es el PRINCIPAL para esta marca.
	/// Nullable (los vínculos existentes quedan sin definir). Índice único filtrado:
	/// a lo sumo un principal por (tenant, marca). El sugerido agrupa en el principal.</summary>
	public bool? IsPrimary { get; set; }
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation properties
	public Supplier Supplier { get; set; } = null!;
	public Brand Brand { get; set; } = null!;
}