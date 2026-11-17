using ClosedXML.Excel;

namespace Nemedi.CRM.Api.Infrastructure.Excel;

public record StockPresentationRef(string Code, string ProductName, string BrandName, string PresentationDisplayName);

/// <param name="Warehouses">Bodegas activas (nombre).</param>
/// <param name="Presentations">Producto×Presentación de UNA marca, ya ordenadas Producto→Presentación.</param>
/// <param name="BrandName">Marca elegida: va en la celda de encabezado sobre la tabla.</param>
public record StockTemplateInput(
	IReadOnlyList<string> Warehouses,
	IReadOnlyList<StockPresentationRef> Presentations,
	string BrandName);

/// <summary>
/// Plantilla Excel para carga de existencias, PRE-LLENADA con las combinaciones
/// Producto+Presentación (ProductPresentation) de UNA MARCA (Bloque 2, sep 2026:
/// el cliente elige la marca antes de descargar; antes salían todas las marcas
/// con separadores por grupo). El cliente solo diligencia Cantidad (y
/// opcionalmente Costo Unitario) para las filas que tienen stock; el resto las
/// deja en blanco. Cantidad = cantidad OBJETIVO por bodega+producto+presentación
/// (el import calcula la diferencia contra el stock actual y genera un ajuste).
///
/// Layout de la hoja "Existencias":
///   fila 1 = celda de encabezado fusionada con la marca ("Marca: X"),
///   fila 2 = títulos de columna (congelada, con AutoFiltro),
///   fila 3+ = datos. Columnas A-D (Código/Producto/Marca/Presentación) vienen
/// del sistema y quedan PROTEGIDAS; Bodega/Cantidad/Costo Unitario son
/// editables. Si solo hay una bodega activa, se pre-llena en todas las filas;
/// si hay varias, queda como desplegable. Costo Unitario es OPCIONAL: si se
/// diligencia, el import registra el costo real de esa presentación
/// (ICostResolutionService), igual que una entrada de bodega, sin exigir PVP.
///
/// El import localiza la fila de títulos por su contenido ("Código" en la
/// columna A), así que sigue aceptando tanto este layout como el anterior
/// (títulos en la fila 1 y separadores de marca, que descarta por SeparatorPrefix).
/// </summary>
public static class StockTemplateBuilder {
	public const string StockSheetName = "Existencias";
	public const string DataSheetName = "_Datos";
	public const string WarehousesRangeName = "Bodegas";
	/// <summary>Prefijo de las filas separadoras de marca de la plantilla ANTERIOR
	/// (multi-marca). Ya no se generan, pero el import las sigue descartando para
	/// que los archivos descargados antes del cambio sigan cargando.</summary>
	public const string SeparatorPrefix = "══";
	/// <summary>Fila donde van los títulos de columna (la 1 es la celda de marca).</summary>
	public const int HeaderRow = 2;
	/// <summary>Título de la primera columna: el import lo usa para ubicar la fila de títulos.</summary>
	public const string FirstHeader = "Código";
	/// <summary>Títulos de la plantilla, en orden (columnas A-G). El import solo acepta archivos
	/// con exactamente estos títulos: ver <see cref="HasTemplateHeaders"/>.</summary>
	public static readonly string[] Headers = { FirstHeader, "Producto", "Marca", "Presentación", "Bodega", "Cantidad", "Costo Unitario" };
	/// <summary>Respuesta del import cuando el archivo no es la plantilla (oct 2026).</summary>
	public const string NotTemplateMessage =
		"Este archivo no es la plantilla de existencias: sus columnas no son las de la plantilla. " +
		"Si es el Excel exportado de la lista de Existencias, no sirve para cargar. " +
		"Descargue la plantilla con el botón PLANTILLA y llénela.";
	private static readonly XLColor ReadOnlyFill = XLColor.FromHtml("#F5F5F5");
	private static readonly XLColor BrandFill = XLColor.FromHtml("#34495E");

	public static byte[] Build(StockTemplateInput input) {
		if (input.Warehouses.Count == 0)
			throw new InvalidOperationException(
				"No hay bodegas activas registradas. Cree al menos una bodega en Inventario → Bodegas antes de generar la plantilla.");
		if (input.Presentations.Count == 0)
			throw new InvalidOperationException(
				$"La marca {input.BrandName} no tiene productos con presentaciones asignadas.");

		using var wb = new XLWorkbook();
		var headerColor = XLColor.FromHtml("#2C3E50");
		var singleWarehouse = input.Warehouses.Count == 1 ? input.Warehouses[0] : null;

		// ── Hoja oculta "_Datos": rango con nombre para el desplegable de Bodega ──
		if (singleWarehouse == null) {
			var datos = wb.Worksheets.Add(DataSheetName);
			datos.Cell(1, 1).Value = "Bodega";
			for (int i = 0; i < input.Warehouses.Count; i++) datos.Cell(2 + i, 1).Value = input.Warehouses[i];
			wb.NamedRanges.Add(WarehousesRangeName, datos.Range(2, 1, 1 + input.Warehouses.Count, 1));
			datos.Visibility = XLWorksheetVisibility.Hidden;
		}

		// ── Hoja "Existencias" ──
		var ws = wb.Worksheets.Add(StockSheetName);
		var headers = Headers;

		// Fila 1: la marca elegida, fusionada sobre toda la tabla
		var brandRange = ws.Range(1, 1, 1, headers.Length);
		brandRange.Merge();
		ws.Cell(1, 1).Value = $"Marca: {input.BrandName}";
		brandRange.Style.Fill.BackgroundColor = BrandFill;
		brandRange.Style.Font.FontColor = XLColor.White;
		brandRange.Style.Font.Bold = true;
		brandRange.Style.Font.FontSize = 12;
		brandRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;

		// Fila 2: títulos de columna
		for (int i = 0; i < headers.Length; i++) ws.Cell(HeaderRow, i + 1).Value = headers[i];
		var hdr = ws.Range(HeaderRow, 1, HeaderRow, headers.Length);
		hdr.Style.Fill.BackgroundColor = headerColor;
		hdr.Style.Font.FontColor = XLColor.White;
		hdr.Style.Font.Bold = true;
		ws.SheetView.FreezeRows(HeaderRow);

		// Fila 3+: una fila por Producto×Presentación de la marca (sin separadores)
		int row = HeaderRow + 1;
		foreach (var p in input.Presentations) {
			ws.Cell(row, 1).Value = p.Code;
			ws.Cell(row, 2).Value = p.ProductName;
			ws.Cell(row, 3).Value = string.IsNullOrWhiteSpace(p.BrandName) ? input.BrandName : p.BrandName;
			ws.Cell(row, 4).Value = p.PresentationDisplayName;
			if (singleWarehouse != null) ws.Cell(row, 5).Value = singleWarehouse;
			row++;
		}
		int first = HeaderRow + 1;
		int last = row - 1;

		// Columnas A-D: vienen del sistema, protegidas y con fondo gris ("no las edite")
		var readOnlyRange = ws.Range(first, 1, last, 4);
		readOnlyRange.Style.Fill.BackgroundColor = ReadOnlyFill;
		readOnlyRange.Style.Protection.SetLocked(true);

		// Columnas E-G: las llena el cliente, desbloqueadas
		ws.Range(first, 5, last, 7).Style.Protection.SetLocked(false);

		if (singleWarehouse == null) {
			var dvWh = ws.Range(first, 5, last, 5).CreateDataValidation();
			dvWh.List($"={WarehousesRangeName}", true);
			dvWh.ErrorTitle = "Bodega inválida";
			dvWh.ErrorMessage = "Seleccione una bodega activa.";
		}

		var dvQty = ws.Range(first, 6, last, 6).CreateDataValidation();
		dvQty.Decimal.EqualOrGreaterThan(0);
		dvQty.ErrorTitle = "Cantidad inválida";
		dvQty.ErrorMessage = "Debe ser un número mayor o igual a 0 (cantidad final deseada). Déjelo en blanco si no tiene stock de este ítem.";

		var dvCost = ws.Range(first, 7, last, 7).CreateDataValidation();
		dvCost.Decimal.EqualOrGreaterThan(0);
		dvCost.ErrorTitle = "Costo inválido";
		dvCost.ErrorMessage = "Debe ser un número mayor o igual a 0. Déjelo en blanco si no va a actualizar el costo.";

		ws.Column(1).Width = 18; ws.Column(2).Width = 30; ws.Column(3).Width = 20;
		ws.Column(4).Width = 26; ws.Column(5).Width = 22; ws.Column(6).Width = 14; ws.Column(7).Width = 16;

		// AutoFiltro nativo de Excel en la fila de títulos (sin VBA)
		ws.Range(HeaderRow, 1, last, headers.Length).SetAutoFilter();

		ws.Protect(XLSheetProtectionElements.SelectLockedCells | XLSheetProtectionElements.SelectUnlockedCells
			| XLSheetProtectionElements.AutoFilter | XLSheetProtectionElements.Sort);

		using var ms = new MemoryStream();
		wb.SaveAs(ms);
		return ms.ToArray();
	}

	/// <summary>
	/// true si la fila trae los títulos de la plantilla en A-G (sin distinguir mayúsculas,
	/// tildes ni espacios sobrantes). Oct 2026: el Excel que exporta la grilla de Existencias
	/// tiene la misma hoja y los mismos títulos en A-F, pero en G va «Mínimo (editable)»; antes
	/// el import lo aceptaba y leía el mínimo como Costo Unitario, cambiando costos sin aviso.
	/// </summary>
	public static bool HasTemplateHeaders(IXLRow row) {
		for (int i = 0; i < Headers.Length; i++) {
			if (Normalize(row.Cell(i + 1).GetString()) != Normalize(Headers[i])) return false;
		}
		return true;
	}

	private static string Normalize(string s) {
		var d = (s ?? string.Empty).Trim().Normalize(System.Text.NormalizationForm.FormD);
		var sb = new System.Text.StringBuilder(d.Length);
		foreach (var c in d) {
			if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark) sb.Append(c);
		}
		return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ").ToUpperInvariant();
	}

	/// <summary>Nombre de archivo seguro: existencias_{Marca}_{yyyyMMdd}.xlsx (sin
	/// caracteres inválidos ni espacios en el nombre de la marca).</summary>
	public static string FileName(string brandName, DateTime date) {
		var invalid = Path.GetInvalidFileNameChars();
		var safe = new string(brandName.Trim().Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray());
		if (string.IsNullOrWhiteSpace(safe)) safe = "marca";
		return $"existencias_{safe}_{date:yyyyMMdd}.xlsx";
	}
}
