using System.Security.Claims;

namespace Nemedi.CRM.Api.Infrastructure;

/// <summary>
/// Resolución del usuario para auditoría (CreatedBy/UpdatedBy).
/// El JWT emitido por AuthController trae ClaimTypes.Email / GivenName / Surname
/// (URIs largos); nunca un claim literal "email" ni ClaimTypes.Name. Los helpers
/// viejos buscaban "email"/Identity.Name y por eso TODO quedaba como "System".
/// Identidad canónica de auditoría: el email del usuario.
/// </summary>
public static class ClaimsPrincipalExtensions {
	public static string GetUserName(this ClaimsPrincipal? user) {
		if (user == null) return "System";

		// Email: URI estándar o nombre corto (por si MapInboundClaims está apagado)
		var email = user.FindFirst(ClaimTypes.Email)?.Value
			?? user.FindFirst("email")?.Value;
		if (!string.IsNullOrWhiteSpace(email)) return email;

		var fullName = $"{user.FindFirst(ClaimTypes.GivenName)?.Value} {user.FindFirst(ClaimTypes.Surname)?.Value}".Trim();
		if (!string.IsNullOrWhiteSpace(fullName)) return fullName;

		return user.Identity?.Name
			?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value
			?? "System";
	}
}
