using ClosedXML.Excel;

namespace Nemedi.CRM.Api.Infrastructure.Excel;

/// <summary>
/// Entrada del generador: la parametrización de UNA marca (wizard de marca),
/// con los listados YA ordenados por código de registro (Docs/17).
/// </summary>
public record BrandTemplateInput(
	Guid BrandId,
	string BrandCode,
	string BrandName,
	IReadOnlyList<string> Groups,
	IReadOnlyDictionary<string, IReadOnlyList<string>> SubgroupsByGroup,
	IReadOnlyList<string> Presentations);

/// <summary>
/// C1 (cliente 16/07): plantilla Excel POR MARCA generada en servidor.
/// Hoja "Productos" (fila = producto×presentación) con desplegables
/// (DataValidation) de Grupo/Subgrupo/Presentación limitados a lo
/// parametrizado para la marca; el Subgrupo depende del Grupo elegido
/// (rangos con nombre + INDIRECT). Hoja oculta "Listas" con los rangos
/// y la identidad de la marca (para que el import valide contra ella).
/// </summary>
public static class BrandProductTemplateBuilder {
	public const string ProductsSheetName = "Productos";
	public const string ListsSheetName = "Listas";
	public const string GroupsRangeName = "Grupos";
	public const string PresentationsRangeName = "Presentaciones";
	/// <summary>Filas con validación (capacidad de captura por archivo).</summary>
	public const int DataRows = 500;

	/// <summary>
	/// Nombre de rango por grupo: "G_" + nombre con todo carácter no alfanumérico
	/// vuelto "_". DEBE ser reproducible desde Excel con SUBSTITUTE (ver
	/// BuildSubgroupFormula): mismo reemplazo a ambos lados o INDIRECT no resuelve.
	/// </summary>
	public static string GroupRangeName(string groupName) =>
		"G_" + string.Concat(groupName.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_'));

	/// <summary>
	/// Fórmula de la validación de Subgrupo: INDIRECT("G_" &amp; SUBSTITUTE(...anidado...)).
	/// Un SUBSTITUTE por cada carácter no alfanumérico presente en los nombres
	/// de grupo reales (así la fórmula replica GroupRangeName exactamente).
	/// </summary>
	public static string BuildSubgroupFormula(IEnumerable<string> groupNames, string cellRef = "$A2") {
		var specials = groupNames
			.SelectMany(g => g)
			.Where(c => !char.IsLetterOrDigit(c) && c != '"')
			.Distinct()
			.ToList();
		var expr = cellRef;
		foreach (var c in specials)
			expr = $"SUBSTITUTE({expr},\"{c}\",\"_\")";
		return $"INDIRECT(\"G_\"&{expr})";
	}

	public static byte[] Build(BrandTemplateInput input) {
		if (input.Groups.Count == 0)
			throw new InvalidOperationException(
				$"La marca '{input.BrandName}' no tiene GRUPOS parametrizados. Complete el wizard de marca (grupos/subgrupos/presentaciones) antes de generar la plantilla.");
		if (input.Presentations.Count == 0)
			throw new InvalidOperationException(
				$"La marca '{input.BrandName}' no tiene PRESENTACIONES parametrizadas. Complete el wizard de marca antes de generar la plantilla.");

		using var wb = new XLWorkbook();
		var headerColor = XLColor.FromHtml("#2C3E50");

		// ── Hoja oculta "Listas": identidad de marca + rangos de validación ──
		var listas = wb.Worksheets.Add(ListsSheetName);
		listas.Cell(1, 1).Value = "BrandId"; listas.Cell(1, 2).Value = input.BrandId.ToString();
		listas.Cell(2, 1).Value = "BrandCode"; listas.Cell(2, 2).Value = input.BrandCode;
		listas.Cell(3, 1).Value = "BrandName"; listas.Cell(3, 2).Value = input.BrandName;

		const int listStartRow = 6;
		// Columna A: grupos
		for (int i = 0; i < input.Groups.Count; i++)
			listas.Cell(listStartRow + i, 1).Value = input.Groups[i];
		wb.NamedRanges.Add(GroupsRangeName,
			listas.Range(listStartRow, 1, listStartRow + input.Groups.Count - 1, 1));

		// Columna B: presentaciones de la marca (DisplayName)
		for (int i = 0; i < input.Presentations.Count; i++)
			listas.Cell(listStartRow + i, 2).Value = input.Presentations[i];
		wb.NamedRanges.Add(PresentationsRangeName,
			listas.Range(listStartRow, 2, listStartRow + input.Presentations.Count - 1, 2));

		// Columnas C en adelante: subgrupos por grupo (rango con nombre por grupo)
		int col = 3;
		foreach (var groupName in input.Groups) {
			input.SubgroupsByGroup.TryGetValue(groupName, out var subs);
			subs ??= Array.Empty<string>();
			listas.Cell(listStartRow - 1, col).Value = groupName;
			for (int i = 0; i < subs.Count; i++)
				listas.Cell(listStartRow + i, col).Value = subs[i];
			// Rango aunque el grupo no tenga subgrupos (1 celda vacía):
			// INDIRECT siempre resuelve y el dropdown queda vacío, no en error.
			int lastRow = listStartRow + Math.Max(subs.Count - 1, 0);
			wb.NamedRanges.Add(GroupRangeName(groupName),
				listas.Range(listStartRow, col, lastRow, col));
			col++;
		}
		listas.Visibility = XLWorksheetVisibility.Hidden;

		// ── Hoja "Productos": fila = producto × presentación ──
		var ws = wb.Worksheets.Add(ProductsSheetName);
		string[] headers = {
			"Grupo", "Subgrupo", "Presentación", "Nombre",
			"Referencia fabricante", "PC", "PVP fabricante (referencia)",
			"Código proveedor (presentación)"
		};
		for (int i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
		var hdr = ws.Range(1, 1, 1, headers.Length);
		hdr.Style.Fill.BackgroundColor = headerColor;
		hdr.Style.Font.FontColor = XLColor.White;
		hdr.Style.Font.Bold = true;
		ws.SheetView.FreezeRows(1);

		int last = DataRows + 1;
		// Grupo: solo los de la marca
		var dvGroup = ws.Range(2, 1, last, 1).CreateDataValidation();
		dvGroup.List($"={GroupsRangeName}", true);
		dvGroup.ErrorTitle = "Grupo inválido";
		dvGroup.ErrorMessage = "Seleccione un grupo parametrizado para la marca.";

		// Subgrupo: dependiente del grupo elegido (INDIRECT sobre rango nombrado)
		var dvSub = ws.Range(2, 2, last, 2).CreateDataValidation();
		dvSub.List($"={BuildSubgroupFormula(input.Groups)}", true);
		dvSub.ErrorTitle = "Subgrupo inválido";
		dvSub.ErrorMessage = "Seleccione un subgrupo del grupo elegido (parametrizado para la marca).";

		// Presentación: solo las de la marca
		var dvPres = ws.Range(2, 3, last, 3).CreateDataValidation();
		dvPres.List($"={PresentationsRangeName}", true);
		dvPres.ErrorTitle = "Presentación inválida";
		dvPres.ErrorMessage = "Seleccione una presentación parametrizada para la marca.";

		// PC / PVP fabricante: decimales >= 0
		foreach (var c in new[] { 6, 7 }) {
			var dv = ws.Range(2, c, last, c).CreateDataValidation();
			dv.Decimal.EqualOrGreaterThan(0);
			dv.ErrorTitle = "Valor inválido";
			dv.ErrorMessage = "Debe ser un número mayor o igual a 0.";
		}

		ws.Column(1).Width = 22; ws.Column(2).Width = 24; ws.Column(3).Width = 24;
		ws.Column(4).Width = 34; ws.Column(5).Width = 22; ws.Column(6).Width = 14; ws.Column(7).Width = 26;
		ws.Column(8).Width = 26;

		using var ms = new MemoryStream();
		wb.SaveAs(ms);
		return ms.ToArray();
	}
}
