using System.Globalization;
using System.Text;

namespace Nemedi.CRM.Api.Infrastructure;

/// <summary>
/// Piezas comunes de los buscadores de grid (?search=) sin mayúsculas ni tildes.
/// La base es SQL_Latin1_General_CP1_CI_AS (sensible a tildes): en SQL Server cada
/// columna se compara con COLLATE <see cref="AccentInsensitiveCollation"/>; en otros
/// proveedores (tests in-memory) se pliega con <see cref="Fold"/>.
/// Ver ProductSearch y CustomerSearch.
/// </summary>
public static class TextSearch {
	public const int MinLength = 2;
	public const string AccentInsensitiveCollation = "Latin1_General_CI_AI";

	/// <summary>Término recortado, o null si está vacío o tiene menos de <see cref="MinLength"/> caracteres (= sin filtro).</summary>
	public static string? Term(string? search) {
		var term = search?.Trim();
		return string.IsNullOrEmpty(term) || term.Length < MinLength ? null : term;
	}

	/// <summary>Minúsculas y sin tildes ("GALÓN" → "galon"). Solo para el camino no-SQL Server.</summary>
	public static string Fold(string? s) {
		if (string.IsNullOrEmpty(s)) return string.Empty;
		var decomposed = s.Normalize(NormalizationForm.FormD);
		var sb = new StringBuilder(decomposed.Length);
		foreach (var ch in decomposed)
			if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
		return sb.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant();
	}
}
