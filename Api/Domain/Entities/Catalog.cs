namespace Nemedi.CRM.Domain.Entities;

/// <summary>
/// Unidad de medida (ml, kg, L, UN, etc.). Tabla maestra por tenant.
/// </summary>
public class UnitOfMeasure
{
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public string Name { get; set; } = string.Empty;           // "Mililitro", "Kilogramo", "Litro", "Unidad"
	public string Abbreviation { get; set; } = string.Empty;   // "ml", "kg", "L", "UN"
	public string? ShortCode { get; set; }                     // 2 dígitos, único por tenant (spec funcional)
	public bool IsActive { get; set; } = true;
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation
	public ICollection<BrandPresentation> BrandPresentations { get; set; } = new List<BrandPresentation>();
	public ICollection<Product> Products { get; set; } = new List<Product>();
}

/// <summary>
/// Grupo de productos. Tabla maestra por tenant.
/// </summary>
public class ProductGroup
{
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public string Name { get; set; } = string.Empty;           // "ACRÍLICOS", "ABRASIVOS", "POLIURETANOS"
	public string? ShortCode { get; set; }                     // 2 dígitos, único por tenant — segmento GG del SKU
	public string? Description { get; set; }
	public bool IsActive { get; set; } = true;
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation
	public ICollection<ProductSubgroup> Subgroups { get; set; } = new List<ProductSubgroup>();
	public ICollection<BrandGroup> BrandGroups { get; set; } = new List<BrandGroup>();
	public ICollection<Product> Products { get; set; } = new List<Product>();
}

/// <summary>
/// Subgrupo de productos. Pertenece a un ProductGroup. Tabla maestra por tenant.
/// </summary>
public class ProductSubgroup
{
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public Guid ProductGroupId { get; set; }   // FK al grupo padre
	public string Name { get; set; } = string.Empty;           // "ANTICORROSIVOS", "3 EN 1"
	public string? ShortCode { get; set; }                     // 3 dígitos, único por tenant — segmento SSS del SKU
	public string? Description { get; set; }
	public bool IsActive { get; set; } = true;
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation
	public ProductGroup ProductGroup { get; set; } = null!;
	public ICollection<Product> Products { get; set; } = new List<Product>();
	public ICollection<BrandSubgroup> BrandSubgroups { get; set; } = new List<BrandSubgroup>();
}

/// <summary>
/// Tipo de envase/presentación (nombre genérico). Tabla maestra por tenant.
/// REEMPLAZA la Presentation vieja que vivía por producto.
/// </summary>
public class Presentation
{
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public string Name { get; set; } = string.Empty;           // "Cuñete", "Galón", "Bolsa", "Caja"
	public string? ShortCode { get; set; }                     // 2 dígitos, único por tenant — segmento EE del SKU
	public string? Description { get; set; }

	// Combo por defecto (modelo del cliente piloto: la presentación global trae
	// cantidad+unidad; el wizard de marca los usa al crear BrandPresentations)
	public decimal? DefaultContent { get; set; }
	public Guid? DefaultUnitOfMeasureId { get; set; }
	public UnitOfMeasure? DefaultUnitOfMeasure { get; set; }
	public bool IsActive { get; set; } = true;
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation
	public ICollection<BrandPresentation> BrandPresentations { get; set; } = new List<BrandPresentation>();
}

/// <summary>
/// Asociación marca ↔ grupo de producto. Tabla puente many-to-many por tenant.
/// </summary>
public class BrandGroup
{
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public Guid BrandId { get; set; }
	public Guid ProductGroupId { get; set; }
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation
	public Brand Brand { get; set; } = null!;
	public ProductGroup ProductGroup { get; set; } = null!;
}

/// <summary>
/// Asociación marca ↔ subgrupo de producto. Tabla puente many-to-many por tenant.
/// Junto con BrandGroups y BrandPresentations forma la parametrización de la marca
/// (spec funcional §3.3: wizard de marca).
/// </summary>
public class BrandSubgroup
{
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public Guid BrandId { get; set; }
	public Guid ProductSubgroupId { get; set; }
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation
	public Brand Brand { get; set; } = null!;
	public ProductSubgroup ProductSubgroup { get; set; } = null!;
}

/// <summary>
/// Contador atómico del consecutivo de producto por tenant+marca (segmento PPPP del SKU).
/// Se incrementa con UPDLOCK dentro de la transacción de creación del producto — nunca MAX()+1.
/// </summary>
public class BrandProductCounter
{
	public string TenantId { get; set; } = string.Empty;
	public Guid BrandId { get; set; }
	public int LastConsecutive { get; set; }
}

/// <summary>
/// Presentación específica por marca: envase + contenido + unidad de medida.
/// Ej: Marca "Pintuco", Presentación "Cuñete", UoM "ml", Content 900 → DisplayName "Cuñete 900ml"
/// </summary>
public class BrandPresentation
{
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public Guid BrandId { get; set; }
	public Guid PresentationId { get; set; }       // FK a Presentation (nombre del envase)
	public Guid UnitOfMeasureId { get; set; }      // FK a UnitOfMeasure
	public decimal Content { get; set; }           // 900, 100, 3800 (cantidad del contenido)
	public string DisplayName { get; set; } = string.Empty;  // Auto-generado: "Cuñete 900ml"
	public bool IsActive { get; set; } = true;
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation
	public Brand Brand { get; set; } = null!;
	public Presentation Presentation { get; set; } = null!;
	public UnitOfMeasure UnitOfMeasure { get; set; } = null!;
	public ICollection<ProductPresentation> ProductPresentations { get; set; } = new List<ProductPresentation>();
}

/// <summary>
/// Asociación producto ↔ BrandPresentation. Define qué presentaciones usa cada producto.
/// ProductPresentation.Id es la FK que usan InventoryItem, SalesDocumentLine, PurchaseOrderLine,
/// PriceListItem, ProductCost, InventoryMovementLine, StockAlert.
/// </summary>
public class ProductPresentation
{
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public Guid ProductId { get; set; }
	public Guid BrandPresentationId { get; set; }  // FK a BrandPresentation

	/// <summary>
	/// SKU único por tenant, inmutable tras creación. Generado SIEMPRE en servidor:
	/// {BrandShort2}{GroupShort2}{SubgroupShort3|'000'}-{BrandConsecutive:D4}-{PresentationShort2}
	/// Ej: 0101001-0005-02
	/// </summary>
	public string? Sku { get; set; }

	/// <summary>
	/// Código del proveedor/fabricante PARA ESTA PRESENTACIÓN (opcional). El cliente
	/// maneja un código distinto por tamaño de empaque; se muestra como "Código
	/// proveedor" en las líneas de la orden de compra, además del SKU. Distinto de
	/// Product.ManufacturerRef ("casa matriz"), que es a nivel de producto.
	/// </summary>
	public string? SupplierCode { get; set; }

	public bool IsActive { get; set; } = true;
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation
	public Product Product { get; set; } = null!;
	public BrandPresentation BrandPresentation { get; set; } = null!;

	// Downstream FKs (estas entidades apuntan a ProductPresentation.Id)
	public ICollection<InventoryItem> InventoryItems { get; set; } = new List<InventoryItem>();
	public ICollection<InventoryMovementLine> InventoryMovementLines { get; set; } = new List<InventoryMovementLine>();
	public ICollection<SalesDocumentLine> SalesDocumentLines { get; set; } = new List<SalesDocumentLine>();
	public ICollection<PurchaseOrderLine> PurchaseOrderLines { get; set; } = new List<PurchaseOrderLine>();
	public ICollection<PriceListItem> PriceListItems { get; set; } = new List<PriceListItem>();
	public ICollection<ProductCost> ProductCosts { get; set; } = new List<ProductCost>();
	public ICollection<StockAlert> StockAlerts { get; set; } = new List<StockAlert>();
}
