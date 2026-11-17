using Nemedi.CRM.Domain.Entities;

namespace Nemedi.CRM.Domain.Services;

/// <summary>
/// Shared service for creating inventory movements with stock updates, alerts, and cost tracking.
/// Does NOT manage transactions — caller must wrap in a transaction.
/// Does NOT call SaveChangesAsync — caller must call it.
/// </summary>
public interface IInventoryMovementService
{
    /// <summary>
    /// Creates an InventoryMovement with lines, updates stock (InventoryItems),
    /// generates/resolves alerts, and updates ProductCost for IN/RETURN movements.
    /// </summary>
    Task<CreateMovementResult> CreateMovementAsync(CreateMovementCommand cmd);
}

// ── Command / Result DTOs ──

public class CreateMovementCommand
{
    public string TenantId { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public DateTime Date { get; set; } = DateTime.UtcNow;
    public InventoryMovementType Type { get; set; }
    public Guid WarehouseId { get; set; }
    public Guid? WarehouseToId { get; set; }
    public Guid? SupplierId { get; set; }
    public string? Reason { get; set; }
    public string? Notes { get; set; }
    public string? ReferenceType { get; set; }
    public string? ReferenceId { get; set; }
    /// <summary>Bloque 5/6 — número del documento soporte de entrada (ENT-…) y
    /// número de factura del proveedor, para la recepción contra OC.</summary>
    public string? DocNumber { get; set; }
    public string? InvoiceNumber { get; set; }
    /// <summary>Sprint 3 / 3b — true cuando el caller ya registró el costo por
    /// ICostResolutionService.RegisterPurchaseCostAsync (recepción de OC): evita
    /// que este servicio pise la versión recién creada con su traza de última compra.</summary>
    public bool SkipCostUpdate { get; set; } = false;
    public List<CreateMovementLineCommand> Lines { get; set; } = new();
}

public class CreateMovementLineCommand
{
    public Guid ProductId { get; set; }
    public Guid ProductPresentationId { get; set; }
    public decimal Quantity { get; set; }
    public decimal? UnitCost { get; set; }
}

public class CreateMovementResult
{
    public Guid MovementId { get; set; }
    public bool WasNegative { get; set; }
    public int AlertsGenerated { get; set; }
    public int AlertsAutoResolved { get; set; }
    public List<StockStatusItem> StockStatus { get; set; } = new();
}

public class StockStatusItem
{
    public Guid ProductId { get; set; }
    public Guid WarehouseId { get; set; }
    public decimal CurrentStock { get; set; }
    public decimal EffectiveMinStock { get; set; }
}
