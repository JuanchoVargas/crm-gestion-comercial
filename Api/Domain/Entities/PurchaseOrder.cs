namespace Nemedi.CRM.Domain.Entities;

/// <summary>
/// Sprint 3 / 3a — Equivalencia con los estados de la spec funcional (§5.5
/// BORRADOR→APROBADA→RECIBIDA→CERRADA, +ANULADA):
///   DRAFT     = BORRADOR
///   ISSUED    = APROBADA (emitir aprueba y genera el consecutivo PO-año-######)
///   PARTIAL   = recepción parcial (estado intermedio nuestro, no está en la spec)
///   RECEIVED  = RECIBIDA
///   CANCELLED = ANULADA (solo desde BORRADOR/APROBADA)
///   CLOSED    = CERRADA (cierre administrativo tras RECIBIDA)
/// </summary>
public enum PurchaseOrderStatus
{
    DRAFT = 0,
    ISSUED = 1,
    PARTIAL = 2,
    RECEIVED = 3,
    CANCELLED = 4,
    CLOSED = 5
}

public class PurchaseOrder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TenantId { get; set; } = string.Empty;
    public string? DocNumber { get; set; }
    public Guid SupplierId { get; set; }
    /// <summary>Sprint 3 / 3a — la spec §5.5: las OC se generan a proveedores y
    /// POR MARCA. Opcional; si está, todas las líneas deben ser de esa marca.</summary>
    public Guid? BrandId { get; set; }
    public Guid WarehouseId { get; set; }
    public PurchaseOrderStatus Status { get; set; } = PurchaseOrderStatus.DRAFT;
    public DateTime Date { get; set; } = DateTime.UtcNow;
    public DateTime? ExpectedDate { get; set; }
    public string? Notes { get; set; }
    public Guid? LastMovementId { get; set; }
    public bool IsDeleted { get; set; } = false;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string? UpdatedBy { get; set; }

    // Navigation properties
    public Supplier Supplier { get; set; } = null!;
    public Brand? Brand { get; set; }
    public Warehouse Warehouse { get; set; } = null!;
    public InventoryMovement? LastMovement { get; set; }
    public ICollection<PurchaseOrderLine> Lines { get; set; } = new List<PurchaseOrderLine>();
}

public class PurchaseOrderLine
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PurchaseOrderId { get; set; }
    public Guid ProductId { get; set; }
    public Guid ProductPresentationId { get; set; }  // FK a ProductPresentation (NOT nullable)
    public decimal OrderedQuantity { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal UnitCost { get; set; }
    public bool IsDeleted { get; set; } = false;

    // Navigation properties
    public PurchaseOrder PurchaseOrder { get; set; } = null!;
    public Product Product { get; set; } = null!;
    public ProductPresentation ProductPresentation { get; set; } = null!;
}
