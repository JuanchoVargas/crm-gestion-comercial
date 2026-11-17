namespace Nemedi.CRM.Domain.Entities;

/// <summary>
/// Vendedor de la salida (spec funcional §5.9). Antes era texto libre tomado del
/// login; ahora es una entidad de primera clase: el vendedor PUEDE o NO tener
/// usuario del sistema (UserId nullable — hay vendedores que venden sin login;
/// otros son además usuarios). Código automático VEN-###### asignado
/// por el servidor (EntityCodes).
///
/// Es también la BASE del módulo de Presupuesto (metas por vendedor/marca/mes):
/// SellerTarget referenciará este Id — por eso se modela como party de primera
/// clase y no como un simple lookup de la venta.
/// </summary>
public class Seller {
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	/// <summary>Código automático VEN-###### (EntityCodes, sin reinicio anual).</summary>
	public string Code { get; set; } = string.Empty;
	public string Name { get; set; } = string.Empty;
	/// <summary>Vínculo OPCIONAL al usuario del sistema (AspNetUsers.Id). NULL para
	/// vendedores sin login. Los tipos coinciden: User.Id es string (IdentityUser).</summary>
	public string? UserId { get; set; }
	public bool IsActive { get; set; } = true;
	public bool IsDeleted { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation properties
	public User? User { get; set; }
	public ICollection<SalesDocument> SalesDocuments { get; set; } = new List<SalesDocument>();
}
