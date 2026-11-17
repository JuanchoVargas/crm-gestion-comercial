namespace Nemedi.CRM.Domain.Entities;

/// <summary>
/// Enum para tipos de movimiento de inventario.
/// </summary>
public enum InventoryMovementType {
    /// <summary>Entrada de inventario (compra, devolución de cliente, ajuste positivo)</summary>
    IN = 0,
    /// <summary>Salida de inventario (venta, consumo, ajuste negativo)</summary>
    OUT = 1,
    /// <summary>Ajuste manual de inventario</summary>
    ADJUST = 2,
    /// <summary>Transferencia entre bodegas</summary>
    TRANSFER = 3,
    /// <summary>Devolución de proveedor</summary>
    RETURN = 4
}

/// <summary>
/// Enum para tipos de alertas de stock.
/// </summary>
public enum StockAlertType {
    /// <summary>Stock negativo detectado</summary>
    NegativeStock = 0,
    /// <summary>Stock por debajo del mínimo permitido</summary>
    LowStock = 1
}

/// <summary>
/// Encabezado de movimiento de inventario. Registra cada transacción de entrada/salida/ajuste.
/// </summary>
public class InventoryMovement {
    /// <summary>Identificador único</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Identificador del tenant (multi-tenant)</summary>
    public string TenantId { get; set; } = string.Empty;

    /// <summary>Fecha del movimiento</summary>
    public DateTime Date { get; set; } = DateTime.UtcNow;

    /// <summary>Tipo de movimiento (IN, OUT, ADJUST, TRANSFER, RETURN)</summary>
    public InventoryMovementType Type { get; set; }

    /// <summary>Bodega origen del movimiento</summary>
    public Guid WarehouseId { get; set; }

    /// <summary>Bodega destino (para transferencias, nullable)</summary>
    public Guid? WarehouseToId { get; set; }

    /// <summary>Razón del movimiento (ej: "Venta PO-123", "Devolución cliente")</summary>
    public string? Reason { get; set; }

    /// <summary>Notas adicionales</summary>
    public string? Notes { get; set; }

    /// <summary>Tipo de referencia (ej: "PurchaseOrder", "SalesOrder", "Return")</summary>
    public string? ReferenceType { get; set; }

    /// <summary>ID de la referencia externa (ej: ID de PO, ID de venta)</summary>
    public string? ReferenceId { get; set; }

    /// <summary>Bloque 5/6 — número del documento soporte "ENTRADA"
    /// (ENT-año-######, vía DocNumbers). NULL para movimientos que no son
    /// una entrada numerada (ajustes, salidas, transferencias).</summary>
    public string? DocNumber { get; set; }

    /// <summary>Bloque 5/6 — número de la FACTURA del proveedor capturado en la
    /// recepción contra OC (obligatorio en ese flujo). Referencia para conciliar
    /// factura vs orden de compra.</summary>
    public string? InvoiceNumber { get; set; }

    /// <summary>Proveedor asociado (solo para IN con ReferenceType=PURCHASE)</summary>
    public Guid? SupplierId { get; set; }

    /// <summary>Indica si al momento del movimiento el stock estaba negativo</summary>
    public bool WasNegative { get; set; }

    /// <summary>Soft delete</summary>
    public bool IsDeleted { get; set; } = false;

    /// <summary>Fecha de creación (auditoría)</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Usuario que creó el movimiento (auditoría)</summary>
    public string CreatedBy { get; set; } = string.Empty;

    /// <summary>Última fecha de actualización (auditoría)</summary>
    public DateTime? UpdatedAt { get; set; }

    /// <summary>Usuario que actualizó el movimiento (auditoría)</summary>
    public string? UpdatedBy { get; set; }

    // Navigation properties
    public Warehouse Warehouse { get; set; } = null!;
    public Warehouse? WarehouseTo { get; set; }
    public Supplier? Supplier { get; set; }
    public ICollection<InventoryMovementLine> Lines { get; set; } = new List<InventoryMovementLine>();
}

/// <summary>
/// Detalle de línea de movimiento de inventario.
/// Cada línea representa un producto/presentación dentro de un movimiento.
/// </summary>
public class InventoryMovementLine {
    /// <summary>Identificador único</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Identificador del movimiento padre</summary>
    public Guid MovementId { get; set; }

    /// <summary>Identificador del producto</summary>
    public Guid ProductId { get; set; }

    /// <summary>Identificador de la presentación del producto</summary>
    public Guid ProductPresentationId { get; set; }

    /// <summary>Cantidad movida (con hasta 3 decimales para unidades fraccionadas)</summary>
    public decimal Quantity { get; set; }

    /// <summary>Costo unitario al momento del movimiento (nullable para salidas/ajustes)</summary>
    public decimal? UnitCost { get; set; }

    /// <summary>Factor de conversión a unidad base al momento del movimiento (snapshot de BrandPresentation.Content, 1 si base)</summary>
    public decimal ConversionFactor { get; set; } = 1;

    /// <summary>Soft delete</summary>
    public bool IsDeleted { get; set; } = false;

    // Navigation properties
    public InventoryMovement Movement { get; set; } = null!;
    public Product Product { get; set; } = null!;
    public ProductPresentation ProductPresentation { get; set; } = null!;
}

/// <summary>
/// Alertas de stock: detecta stock negativo o por debajo del mínimo.
/// Útil para notificaciones y reportes de problemas de inventario.
/// </summary>
public class StockAlert {
    /// <summary>Identificador único</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Identificador del tenant (multi-tenant)</summary>
    public string TenantId { get; set; } = string.Empty;

    /// <summary>Tipo de alerta (NegativeStock, LowStock)</summary>
    public StockAlertType Type { get; set; }

    /// <summary>Bodega donde se detectó la alerta</summary>
    public Guid WarehouseId { get; set; }

    /// <summary>Producto con problema de stock</summary>
    public Guid ProductId { get; set; }

    /// <summary>Presentación del producto</summary>
    public Guid ProductPresentationId { get; set; }

    /// <summary>Fecha en que se generó la alerta</summary>
    public DateTime TriggeredAt { get; set; } = DateTime.UtcNow;

    /// <summary>Tipo de referencia que generó la alerta (ej: "InventoryMovement")</summary>
    public string? ReferenceType { get; set; }

    /// <summary>ID de la referencia (ej: ID del movimiento)</summary>
    public string? ReferenceId { get; set; }

    /// <summary>Mensaje descriptivo de la alerta</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>Indica si la alerta ha sido resuelta</summary>
    public bool IsResolved { get; set; } = false;

    // Navigation properties
    public Warehouse Warehouse { get; set; } = null!;
    public Product Product { get; set; } = null!;
    public ProductPresentation ProductPresentation { get; set; } = null!;
}
