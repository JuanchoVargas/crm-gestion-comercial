namespace Nemedi.CRM.Domain.Entities;

/// <summary>
/// Cache de festivos por país y año.
/// Permite calcular días hábiles de forma eficiente.
/// Global por defecto, sin filtro tenant (pero podría ser tenant-específico si se requiere).
/// </summary>
public class HolidaysCache {
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Código de país (ej. "CO" para Colombia).</summary>
    public string Country { get; set; } = "CO";

    /// <summary>Año del calendario.</summary>
    public int Year { get; set; }

    /// <summary>Fecha del festivo.</summary>
    public DateTime HolidayDate { get; set; }

    /// <summary>Nombre del festivo (ej. "Navidad", "Año Nuevo").</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>¿Es festivo nacional? (true = aplica a todo el país, false = regional/local).</summary>
    public bool IsNational { get; set; } = true;

    /// <summary>Fecha de caché (cuándo se cargó esta información).</summary>
    public DateTime CachedAt { get; set; } = DateTime.UtcNow;
}
