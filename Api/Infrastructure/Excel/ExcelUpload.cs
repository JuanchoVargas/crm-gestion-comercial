using ClosedXML.Excel;

namespace Nemedi.CRM.Api.Infrastructure.Excel;

/// <summary>
/// Apertura de los Excel que sube el usuario en los imports (oct 2026).
/// Antes, un archivo que no era .xlsx (un .xls de Excel 97-2003, un .csv renombrado o
/// un archivo dañado) hacía que ClosedXML lanzara al abrirlo y el import respondía 500
/// sin explicación. Ahora el import devuelve 400 con un motivo que el usuario entiende.
/// </summary>
public static class ExcelUpload {
	public const string InvalidFileMessage =
		"El archivo no es un Excel (.xlsx) válido. Ábralo en Excel y guárdelo como \"Libro de Excel (.xlsx)\"; los formatos .xls y .csv no se aceptan.";

	/// <summary>Abre el libro, o devuelve null si no es un .xlsx que ClosedXML pueda leer.</summary>
	public static XLWorkbook? TryOpen(Stream stream) {
		try {
			return new XLWorkbook(stream);
		} catch (Exception ex) when (ex is not OutOfMemoryException) {
			return null;
		}
	}
}
