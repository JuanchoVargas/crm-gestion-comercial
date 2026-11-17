namespace Nemedi.CRM.Domain;

/// <summary>
/// Sprint 3 / 2b — Mapa localidad de Bogotá → ruta de despacho (spec funcional
/// §5.11, RUTA_LOCALIDAD, copiado VERBATIM — incluye 'RAFAEL URIBE' tal cual).
/// Punto ÚNICO del mapa: la ruta del cliente es SIEMPRE derivada de la
/// localidad en el servidor (la spec no contempla editarla a mano).
/// </summary>
public static class BogotaRoutes {
	public const string MunicipioOtro = "MUNICIPIO / OTRO";

	/// <summary>Orden de la spec: NORTE, CENTRO, ORIENTE, OCCIDENTE, SUR, ESPECIAL.</summary>
	public static readonly IReadOnlyDictionary<string, string> RutaPorLocalidad = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
		["USAQUÉN"] = "NORTE",
		["CHAPINERO"] = "NORTE",
		["SUBA"] = "NORTE",
		["BARRIOS UNIDOS"] = "NORTE",
		["TEUSAQUILLO"] = "CENTRO",
		["LA CANDELARIA"] = "CENTRO",
		["LOS MÁRTIRES"] = "CENTRO",
		["SANTA FE"] = "CENTRO",
		["SAN CRISTÓBAL"] = "ORIENTE",
		["USME"] = "ORIENTE",
		["RAFAEL URIBE"] = "ORIENTE",
		["ANTONIO NARIÑO"] = "ORIENTE",
		["KENNEDY"] = "OCCIDENTE",
		["BOSA"] = "OCCIDENTE",
		["FONTIBÓN"] = "OCCIDENTE",
		["ENGATIVÁ"] = "OCCIDENTE",
		["PUENTE ARANDA"] = "OCCIDENTE",
		["TUNJUELITO"] = "SUR",
		["CIUDAD BOLÍVAR"] = "SUR",
		["SUMAPAZ"] = "SUR",
		[MunicipioOtro] = "ESPECIAL",
	};

	/// <summary>Ruta para una localidad, o null si la localidad no es válida.</summary>
	public static string? Resolve(string? locality) {
		if (string.IsNullOrWhiteSpace(locality)) return null;
		return RutaPorLocalidad.TryGetValue(locality.Trim(), out var route) ? route : null;
	}

	public static bool IsValid(string? locality) => Resolve(locality) != null;
}
