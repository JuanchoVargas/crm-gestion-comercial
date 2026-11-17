namespace Nemedi.CRM.Domain.Entities;

/// <summary>
/// Modo de cálculo de precio para la marca/producto.
/// </summary>
public enum PricingMode {
    COST_MARGIN = 0,   // precio = StandardCost ÷ (1 - marginPct/100) — margen sobre venta (2026-07-21)
    PVP_DISCOUNT = 1   // precio = SuggestedRetailPrice × (1 - discountPct/100)
}

/// <summary>
/// Marca de productos. Define categoría superior de agrupación de productos.
/// Multi-tenant: cada tenant gestiona sus marcas.
/// </summary>
public class Brand {
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Identificador del tenant propietario.</summary>
    public string TenantId { get; set; } = string.Empty;

    /// <summary>Código único por tenant (ej. "COCA", "PEPSI").</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Código corto de 2 dígitos, único por tenant — segmento MM del SKU (spec funcional §3.1).</summary>
    public string? ShortCode { get; set; }

    /// <summary>Nombre descriptivo de la marca.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Descripción ampliada (opcional).</summary>
    public string? Description { get; set; }

    /// <summary>Modo de cálculo de precio: COST_MARGIN o PVP_DISCOUNT.</summary>
    public PricingMode PricingMode { get; set; } = PricingMode.COST_MARGIN;

    /// <summary>Descuento % por defecto sobre PVP (aplica cuando PricingMode = PVP_DISCOUNT).
    /// NULL = sin descuento de pricing parametrizado.</summary>
    public decimal? DefaultDiscountPct { get; set; }

    /// <summary>Margen % por defecto SOBRE VENTA (aplica cuando PricingMode = COST_MARGIN; debe ser &lt; 100).
    /// NULL = sin margen de pricing parametrizado: el PVP de cada producto es de captura manual
    /// obligatoria y el flujo DERIVED queda inactivo para la marca.</summary>
    public decimal? DefaultMarginPct { get; set; }

    /// <summary>¿Está activa?</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Soft delete.</summary>
    public bool IsDeleted { get; set; } = false;

    /// <summary>Auditoría: fecha creación.</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Auditoría: quién creó.</summary>
    public string CreatedBy { get; set; } = string.Empty;

    /// <summary>Auditoría: fecha actualización.</summary>
    public DateTime? UpdatedAt { get; set; }

    /// <summary>Auditoría: quién actualizó.</summary>
    public string? UpdatedBy { get; set; }

    /// <summary>Control de concurrencia: rowversion para ETag/If-Match.</summary>
    public byte[]? RowVersion { get; set; }

    // Navigation properties
    public ICollection<Product> Products { get; set; } = new List<Product>();
    public ICollection<BrandBudget> Budgets { get; set; } = new List<BrandBudget>();
    public ICollection<SellerTarget> SellerTargets { get; set; } = new List<SellerTarget>();
    public ICollection<BrandGroup> BrandGroups { get; set; } = new List<BrandGroup>();
    public ICollection<BrandSubgroup> BrandSubgroups { get; set; } = new List<BrandSubgroup>();
    public ICollection<BrandPresentation> BrandPresentations { get; set; } = new List<BrandPresentation>();
}
