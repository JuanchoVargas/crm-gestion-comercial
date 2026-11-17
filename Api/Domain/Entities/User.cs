using Microsoft.AspNetCore.Identity;

namespace Nemedi.CRM.Domain.Entities;

public class User : IdentityUser {
	public string TenantId { get; set; } = string.Empty;
	public string FirstName { get; set; } = string.Empty;
	public string LastName { get; set; } = string.Empty;
	public bool IsActive { get; set; } = true;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? LastLoginAt { get; set; }

	/// <summary>Contraseña temporal: el usuario debe cambiarla en el primer login.
	/// Mientras esté en true, la API solo permite auth (login/me/change-password) —
	/// ver MustChangePasswordFilter. Se limpia al cambiar la contraseña.</summary>
	public bool MustChangePassword { get; set; } = false;

	/// <summary>2026-09-18 (H10 / Bloque 8): la "eliminación" de un usuario es DESACTIVACIÓN con
	/// auditoría (IsActive=false + estos dos campos + lockout). Borrar la fila rompía la trazabilidad
	/// (incidente H9) y el índice único de NormalizedEmail de Identity impide un soft delete que
	/// libere el correo. Un usuario con DeletedAt no puede iniciar sesión.</summary>
	public DateTime? DeletedAt { get; set; }
	public string? DeletedBy { get; set; }
}

public class Role : IdentityRole {
	// Roles globales: usar 'GLOBAL' como TenantId para compatibilidad
	public string TenantId { get; set; } = "GLOBAL";
	public string Description { get; set; } = string.Empty;
}