namespace Nemedi.CRM.Domain.Entities;

/// <summary>
/// Meta de vendedor por marca y mes.
/// Incluye cálculo automático de días hábiles y meta diaria.
/// </summary>
public class SellerTarget {
    public Guid Id { get; set; } = Guid.NewGuid();

    public string TenantId { get; set; } = string.Empty;

    /// <summary>ID del vendedor (Usuario).</summary>
    public string SellerId { get; set; } = string.Empty;

    /// <summary>FK a Brand.</summary>
    public Guid BrandId { get; set; }

    /// <summary>Mes (1-12).</summary>
    public int Month { get; set; }

    /// <summary>Año.</summary>
    public int Year { get; set; }

    /// <summary>Meta total para el mes.</summary>
    public decimal TargetAmount { get; set; }

    /// <summary>Días hábiles en el mes (excluye fin de semana + festivos).</summary>
    public int WorkingDays { get; set; }

    /// <summary>Meta diaria calculada = TargetAmount / WorkingDays.</summary>
    public decimal DailyTarget { get; set; }

    /// <summary>Ventas reales acumuladas (se actualiza vía transacciones).</summary>
    public decimal ActualSales { get; set; } = 0;

    /// <summary>% de cumplimiento = ActualSales / TargetAmount * 100.</summary>
    public decimal CompletionPercentage { get; set; } = 0;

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
