namespace Nemedi.CRM.Domain.Entities;

public enum SalesDocumentStatus {
	DRAFT = 0,
	CONFIRMED = 1,
	VOIDED = 2
}

public enum PaymentStatus {
	PENDING = 0,
	PARTIAL = 1,
	PAID = 2
}

public enum PaymentMethod {
	CASH = 0,
	NEQUI = 1,
	DAVIPLATA = 2,
	BANK_TRANSFER = 3
}

public class Customer {
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public string Code { get; set; } = string.Empty;
	public string Name { get; set; } = string.Empty;
	public string ContactName { get; set; } = string.Empty;
	public string DocumentType { get; set; } = string.Empty;
	public string DocumentNumber { get; set; } = string.Empty;
	/// <summary>Nombre canónico del departamento (copiado del clasificador; H4 Bloque 6).</summary>
	public string Department { get; set; } = string.Empty;
	/// <summary>Nombre canónico de la ciudad (copiado del clasificador; H4 Bloque 6).</summary>
	public string City { get; set; } = string.Empty;
	/// <summary>FK al clasificador tipo <c>departamento</c> (H4 Bloque 6, 2026-09-18). Fuente de verdad; el texto es derivado.</summary>
	public int? DepartmentClassifierId { get; set; }
	/// <summary>FK al clasificador tipo <c>ciudad</c> (hijo del departamento).</summary>
	public int? CityClassifierId { get; set; }
	public string Address { get; set; } = string.Empty;
	public string Phone { get; set; } = string.Empty;
	public string? Phone2 { get; set; }
	public string Email { get; set; } = string.Empty;
	public int? ZoneClassifierId { get; set; }

	// Sprint 3 / 2a — spec funcional §5.11
	/// <summary>Barrio.</summary>
	public string? Neighborhood { get; set; }
	/// <summary>Localidad de Bogotá (una de BogotaRoutes.RutaPorLocalidad).</summary>
	public string? Locality { get; set; }
	/// <summary>Ruta de despacho — SIEMPRE derivada de Locality en el servidor (BogotaRoutes).</summary>
	public string? Route { get; set; }
	/// <summary>Días de crédito (dc de la spec).</summary>
	public int CreditDays { get; set; }
	/// <summary>Observaciones.</summary>
	public string? Notes { get; set; }
	/// <summary>Lista de precios GENERAL del cliente (lpId de la spec). Los
	/// overrides por marca viven en CustomerBrandPriceLists; la lista efectiva
	/// por marca = override de marca ?? esta. Sin ninguna → no hay precio.</summary>
	public Guid? DefaultPriceListId { get; set; }

	public bool IsActive { get; set; } = true;
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation properties
	public Classifier? ZoneClassifier { get; set; }
	public Classifier? DepartmentClassifier { get; set; }
	public Classifier? CityClassifier { get; set; }
	public PriceList? DefaultPriceList { get; set; }
	public ICollection<SalesDocument> SalesDocuments { get; set; } = new List<SalesDocument>();
	public ICollection<CustomerBrandPriceList> BrandPriceLists { get; set; } = new List<CustomerBrandPriceList>();
}

public class DocumentSequence {
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public string DocType { get; set; } = string.Empty;
	public int Year { get; set; }
	public int LastNumber { get; set; }
}

public class SalesDocument {
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public string? DocNumber { get; set; }
	public Guid CustomerId { get; set; }
	public Guid WarehouseId { get; set; }
	/// <summary>Vendedor de la salida (spec §5.9). FK a Seller — reemplaza el texto
	/// libre que se tomaba del login. Obligatorio en la SALIDA (validado al
	/// confirmar/despachar); nullable en BD para el borrador y la migración de
	/// filas legacy sin vendedor mapeable.</summary>
	public Guid? SellerId { get; set; }
	/// <summary>Snapshot del nombre del vendedor al momento de la salida (grid e
	/// impresión sin join). Derivado de Seller, nunca digitado por el usuario.</summary>
	public string SellerName { get; set; } = string.Empty;
	public SalesDocumentStatus Status { get; set; } = SalesDocumentStatus.DRAFT;
	public DateTime Date { get; set; } = DateTime.UtcNow;
	public decimal Subtotal { get; set; }
	public decimal Tax { get; set; }
	public decimal Total { get; set; }
	public PaymentStatus PaymentStatus { get; set; } = PaymentStatus.PENDING;
	// Sprint 4 — la SALIDA de la spec (§5.9): pedido de origen y tipo de entrega.
	// NULL en ambas = venta directa legacy (flujo Confirm sin cadena).
	public Guid? OrderId { get; set; }
	public DeliveryType? DeliveryType { get; set; }
	public string? Notes { get; set; }
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation properties
	public Customer Customer { get; set; } = null!;
	public Warehouse Warehouse { get; set; } = null!;
	public SalesOrder? Order { get; set; }
	public Seller? Seller { get; set; }
	public ICollection<SalesDocumentLine> Lines { get; set; } = new List<SalesDocumentLine>();
	public ICollection<SalesPayment> Payments { get; set; } = new List<SalesPayment>();
}

public class SalesDocumentLine {
	public Guid Id { get; set; } = Guid.NewGuid();
	public Guid SalesDocumentId { get; set; }
	public Guid ProductId { get; set; }
	public Guid ProductPresentationId { get; set; }  // FK a ProductPresentation (NOT nullable)
	public decimal Quantity { get; set; }
	/// <summary>Precio COBRADO (editable en la línea). Puede ser menor al de lista
	/// si el vendedor otorga descuento; nunca menor al costo (regla dura). Se
	/// congela al confirmar la salida.</summary>
	public decimal UnitPrice { get; set; }
	/// <summary>Precio de LISTA resuelto por el motor con la lista efectiva del
	/// cliente para la marca (snapshot al confirmar). Se guarda junto al cobrado
	/// para mostrar el descuento otorgado (UnitPrice ≤ ListUnitPrice). Lo consume
	/// el Resumen Diario (Bloque 3).</summary>
	public decimal ListUnitPrice { get; set; }
	public decimal UnitCost { get; set; }
	public decimal LineTotal { get; set; }
	public Guid? PriceListId { get; set; }
	public bool IsDeleted { get; set; } = false;

	// Navigation properties
	public SalesDocument SalesDocument { get; set; } = null!;
	public Product Product { get; set; } = null!;
	public ProductPresentation ProductPresentation { get; set; } = null!;
	public PriceList? PriceList { get; set; }
}

public class SalesPayment {
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public Guid SalesDocumentId { get; set; }
	public DateTime PaymentDate { get; set; }
	public decimal Amount { get; set; }
	public PaymentMethod Method { get; set; }
	public string? Reference { get; set; }
	public string? Notes { get; set; }
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public string CreatedBy { get; set; } = string.Empty;
	public DateTime? UpdatedAt { get; set; }
	public string? UpdatedBy { get; set; }

	// Navigation properties
	public SalesDocument SalesDocument { get; set; } = null!;
}

// ═══════════════════════════════════════════════════════════════════
// Sprint 4 — Cadena de ventas de la spec funcional (§5.7-5.9):
// COTIZACIÓN → PEDIDO → SALIDA (SalesDocument existente).
// Decisión: entidades nuevas encadenadas, NO DocType en SalesDocuments
// (módulo desplegado; sus métricas no deben filtrar tipos nuevos).
// ═══════════════════════════════════════════════════════════════════

/// <summary>Estados de cotización (spec: BORRADOR→ENVIADA→APROBADA→PEDIDO,
/// +RECHAZADA). APPROVED congela los precios y GENERA el pedido — el estado
/// "PEDIDO" de la spec queda representado por APPROVED + OrderId.</summary>
public enum QuoteStatus {
	DRAFT = 0,      // BORRADOR
	SENT = 1,       // ENVIADA
	APPROVED = 2,   // APROBADA (precios congelados; pedido generado → OrderId)
	REJECTED = 3    // RECHAZADA
}

/// <summary>Estados de pedido (spec: PENDIENTE→DESPACHADO→ENTREGADO→CERRADO,
/// +ANULADO — solo desde PENDIENTE, un despacho ya movió inventario).</summary>
public enum SalesOrderStatus {
	PENDING = 0,     // PENDIENTE
	DISPATCHED = 1,  // DESPACHADO (salida generada → SalesDocumentId)
	DELIVERED = 2,   // ENTREGADO
	CLOSED = 3,      // CERRADO
	CANCELLED = 4    // ANULADO
}

/// <summary>Tipo de entrega de la salida (spec §5.9). Textos UI: MOSTRADOR =
/// "Retira en tienda", DOMICILIO = "Domicilio", APP_EXTERNA = "Pedido por app
/// externa" (Rappi/iFood/etc — Bloque 2, pedido del cliente).</summary>
public enum DeliveryType {
	MOSTRADOR = 0,
	DOMICILIO = 1,
	APP_EXTERNA = 2
}

public class Quote {
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public string? DocNumber { get; set; }          // COT-año-###### al enviar
	public Guid CustomerId { get; set; }
	/// <summary>Bloque 2/cierre — lista de precios ELEGIDA para toda la cotización
	/// (REQ Andrés). NULL = usar la lista efectiva del cliente por marca (defecto).
	/// Si se elige, TODAS las líneas se resuelven con esta lista. Se persiste para
	/// trazabilidad ("esta cotización se hizo con lista X, no la del cliente").</summary>
	public Guid? PriceListId { get; set; }
	public QuoteStatus Status { get; set; } = QuoteStatus.DRAFT;
	public DateTime Date { get; set; } = DateTime.UtcNow;
	public DateTime? ValidUntil { get; set; }
	public decimal Subtotal { get; set; }
	public decimal Total { get; set; }
	public string? Notes { get; set; }
	/// <summary>Pedido generado al aprobar.</summary>
	public Guid? OrderId { get; set; }
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation properties
	public Customer Customer { get; set; } = null!;
	public PriceList? PriceList { get; set; }
	public SalesOrder? Order { get; set; }
	public ICollection<QuoteLine> Lines { get; set; } = new List<QuoteLine>();
}

/// <summary>Línea de cotización. El precio queda CONGELADO al aprobar
/// (snapshot del motor con desglose); NULL mientras es borrador/enviada —
/// la vista previa se resuelve al vuelo sin persistir.</summary>
public class QuoteLine {
	public Guid Id { get; set; } = Guid.NewGuid();
	public Guid QuoteId { get; set; }
	public Guid ProductId { get; set; }
	public Guid ProductPresentationId { get; set; }
	public decimal Quantity { get; set; }
	/// <summary>Precio COTIZADO (cobrado). Editable en el borrador (REQ Andrés);
	/// se congela al aprobar. NULL mientras es borrador sin precio calculado.</summary>
	public decimal? UnitPrice { get; set; }
	/// <summary>Precio de LISTA resuelto (lista de cabecera o del cliente) — snapshot
	/// para el rastro del descuento otorgado (lista vs cotizado).</summary>
	public decimal? ListUnitPrice { get; set; }
	/// <summary>El usuario editó manualmente el precio de esta línea: al aprobar se
	/// respeta UnitPrice en vez de re-resolver por la lista.</summary>
	public bool IsPriceEdited { get; set; }
	public decimal? LineTotal { get; set; }
	public Guid? PriceListId { get; set; }
	/// <summary>Nivel ganador del motor (FIXED_OVERRIDE/PRODUCT_OVERRIDE/BRAND_MARGIN/LIST_GENERAL).</summary>
	public string? PriceLevel { get; set; }
	/// <summary>Fórmula legible del motor (desglose del cálculo).</summary>
	public string? PriceFormula { get; set; }
	public bool IsDeleted { get; set; } = false;

	// Navigation properties
	public Quote Quote { get; set; } = null!;
	public Product Product { get; set; } = null!;
	public ProductPresentation ProductPresentation { get; set; } = null!;
}

public class SalesOrder {
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public string? DocNumber { get; set; }          // PED-año-###### al crear
	public Guid QuoteId { get; set; }
	public Guid CustomerId { get; set; }
	public SalesOrderStatus Status { get; set; } = SalesOrderStatus.PENDING;
	public DateTime Date { get; set; } = DateTime.UtcNow;
	/// <summary>Ruta de despacho HEREDADA del cliente al crear el pedido
	/// (futuro agrupamiento por ruta de la spec; solo el dato).</summary>
	public string? Route { get; set; }
	public decimal Subtotal { get; set; }
	public decimal Total { get; set; }
	public string? Notes { get; set; }
	/// <summary>Salida de bodega generada al despachar.</summary>
	public Guid? SalesDocumentId { get; set; }
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation properties
	public Quote Quote { get; set; } = null!;
	public Customer Customer { get; set; } = null!;
	public SalesDocument? SalesDocument { get; set; }
	public ICollection<SalesOrderLine> Lines { get; set; } = new List<SalesOrderLine>();
}

/// <summary>Línea de pedido: COPIA del snapshot congelado de la cotización.
/// El precio NO se re-resuelve nunca; el costo se resuelve al DESPACHAR
/// (vigente en ese momento, vía ICostResolutionService) sobre la salida.</summary>
public class SalesOrderLine {
	public Guid Id { get; set; } = Guid.NewGuid();
	public Guid SalesOrderId { get; set; }
	public Guid ProductId { get; set; }
	public Guid ProductPresentationId { get; set; }
	public decimal Quantity { get; set; }
	public decimal UnitPrice { get; set; }
	/// <summary>Precio de lista resuelto en la cotización (rastro del descuento);
	/// se copia a la salida al despachar para el Resumen Diario.</summary>
	public decimal? ListUnitPrice { get; set; }
	public decimal LineTotal { get; set; }
	public Guid? PriceListId { get; set; }
	public string? PriceLevel { get; set; }
	public string? PriceFormula { get; set; }
	public bool IsDeleted { get; set; } = false;

	// Navigation properties
	public SalesOrder SalesOrder { get; set; } = null!;
	public Product Product { get; set; } = null!;
	public ProductPresentation ProductPresentation { get; set; } = null!;
}
