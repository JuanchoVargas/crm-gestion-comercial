namespace Nemedi.CRM.Domain.Entities;

/// <summary>
/// Presupuesto anual de una marca.
/// Permite definir monto anual con distribución mensual configurable.
/// </summary>
public class BrandBudget {
    public Guid Id { get; set; } = Guid.NewGuid();

    public string TenantId { get; set; } = string.Empty;

    /// <summary>FK a Brand.</summary>
    public Guid BrandId { get; set; }

    /// <summary>Año del presupuesto.</summary>
    public int Year { get; set; }

    /// <summary>Monto anual total.</summary>
    public decimal AnnualAmount { get; set; }

    /// <summary>
    /// Distribución mensual (JSON con 12 montos: ene-dic).
    /// Si es nulo, se distribuye uniformemente.
    /// Formato: "[10000, 10500, 11000, ...]"
    /// </summary>
    public string? MonthlyDistribution { get; set; }

    /// <summary>
    /// Factor de crecimiento mensual (ej. 1.05 = 5% crecimiento acumulativo).
    /// Si es null, distribución uniforme o la especificada en MonthlyDistribution.
    /// </summary>
    public decimal? GrowthRate { get; set; }

    /// <summary>Versión para concurrencia.</summary>
    public int Version { get; set; } = 1;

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

    // Navigation
    public Brand Brand { get; set; } = null!;
}
