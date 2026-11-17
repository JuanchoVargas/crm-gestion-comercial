using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;

namespace Nemedi.CRM.Api.Infrastructure;

/// <summary>
/// Único lector de Jwt:Key. Sin respaldo: si la clave falta, está vacía, es un
/// marcador sin reemplazar o es demasiado corta para HS256, lanza y la API no
/// arranca (Program.cs la valida justo después de Build).
///
/// Una clave por defecto, o un marcador público que se cuela a producción,
/// permite forjar tokens de cualquier usuario y tenant.
///
/// Los mensajes nunca incluyen el valor recibido.
/// </summary>
public static class JwtKeyGuard {
	/// <summary>Valor de Jwt__Key en Api/web.config; el despliegue lo reemplaza por la clave real.</summary>
	public const string MarcadorWebConfig = "__LA_INYECTA_EL_DESPLIEGUE__";

	/// <summary>HS256 exige una clave de al menos 256 bits.</summary>
	public const int BytesMinimos = 32;

	private static readonly Regex PalabrasDeMarcador = new(
		"REPLACE|REEMPLAZ|CHANGE_?ME|PLACEHOLDER",
		RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

	public static string ObtenerClave(IConfiguration configuration) {
		var clave = configuration["Jwt:Key"];
		if (string.IsNullOrWhiteSpace(clave))
			throw new InvalidOperationException(
				"Jwt:Key no está configurada o está vacía. Defínala con user-secrets o en appsettings.Development.json (local) " +
				"o como variable de entorno Jwt__Key (producción: la inyecta el despliegue).");
		if (EsMarcador(clave))
			throw new InvalidOperationException(
				"Jwt:Key tiene un marcador sin reemplazar, no una clave. En producción la inyecta " +
				"el despliegue; en local, ponga una clave aleatoria propia.");
		if (Encoding.UTF8.GetByteCount(clave) < BytesMinimos)
			throw new InvalidOperationException(
				$"Jwt:Key es demasiado corta: HS256 exige al menos {BytesMinimos} bytes. Genere una clave aleatoria larga.");
		return clave;
	}

	private static bool EsMarcador(string clave) {
		var v = clave.Trim();
		return (v.StartsWith("__") && v.EndsWith("__"))
			|| (v.StartsWith('<') && v.EndsWith('>'))
			|| PalabrasDeMarcador.IsMatch(v);
	}
}
