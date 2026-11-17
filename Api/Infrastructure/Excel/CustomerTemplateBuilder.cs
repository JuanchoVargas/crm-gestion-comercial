using ClosedXML.Excel;

namespace Nemedi.CRM.Api.Infrastructure.Excel;

/// <summary>Entrada del generador: catálogos vigentes para los desplegables de la plantilla.</summary>
public record CustomerTemplateInput(
	IReadOnlyList<string> DocumentTypes,
	IReadOnlyList<string> Localities,
	IReadOnlyList<int> CreditTerms,
	IReadOnlyList<string> PriceListNames,
	// H4 (Bloque 6): departamento/ciudad deben existir en clasificadores → desplegables en la plantilla
	IReadOnlyList<string>? Departments = null,
	IReadOnlyList<string>? Cities = null);

/// <summary>
/// Plantilla Excel PLANA (sin dependencia de marca) para carga masiva de clientes,
/// extrapolando el patrón de producto.vue (C1): hoja "Clientes" con desplegables
/// (DataValidation) de Tipo Documento/Localidad/Plazo/Lista de precios, hoja oculta
/// "Listas" con los rangos con nombre.
/// </summary>
public static class CustomerTemplateBuilder {
	public const string CustomersSheetName = "Clientes";
	public const string ListsSheetName = "Listas";
	public const string DocumentTypesRangeName = "TiposDocumento";
	public const string LocalitiesRangeName = "Localidades";
	public const string CreditTermsRangeName = "PlazosCredito";
	public const string PriceListsRangeName = "ListasPrecios";
	public const string ActiveRangeName = "ActivoSiNo";
	public const string DepartmentsRangeName = "Departamentos";
	public const string CitiesRangeName = "Ciudades";
	/// <summary>Filas con validación (capacidad de captura por archivo).</summary>
	public const int DataRows = 500;

	public static byte[] Build(CustomerTemplateInput input) {
		using var wb = new XLWorkbook();
		var headerColor = XLColor.FromHtml("#2C3E50");

		// ── Hoja oculta "Listas": rangos de validación ──
		var listas = wb.Worksheets.Add(ListsSheetName);
		listas.Cell(1, 1).Value = "Marker"; listas.Cell(1, 2).Value = "CustomerTemplate";

		const int start = 3;
		void NamedColumn(int col, string rangeName, IReadOnlyList<string> values) {
			var vals = values.Count > 0 ? values : new List<string> { "" };
			for (int i = 0; i < vals.Count; i++) listas.Cell(start + i, col).Value = vals[i];
			wb.NamedRanges.Add(rangeName, listas.Range(start, col, start + vals.Count - 1, col));
		}

		NamedColumn(1, DocumentTypesRangeName, input.DocumentTypes);
		NamedColumn(2, LocalitiesRangeName, input.Localities);
		NamedColumn(3, CreditTermsRangeName, input.CreditTerms.Select(c => c.ToString()).ToList());
		NamedColumn(4, PriceListsRangeName, input.PriceListNames);
		listas.Cell(start, 5).Value = "Sí"; listas.Cell(start + 1, 5).Value = "No";
		wb.NamedRanges.Add(ActiveRangeName, listas.Range(start, 5, start + 1, 5));
		NamedColumn(6, DepartmentsRangeName, input.Departments ?? new List<string>());
		NamedColumn(7, CitiesRangeName, input.Cities ?? new List<string>());

		listas.Visibility = XLWorksheetVisibility.Hidden;

		// ── Hoja "Clientes": fila = cliente ──
		var ws = wb.Worksheets.Add(CustomersSheetName);
		string[] headers = {
			"Nombre", "Tipo Documento", "Documento", "Departamento", "Ciudad",
			"Contacto", "Dirección", "Barrio", "Localidad (Bogotá)", "Teléfono", "Teléfono 2",
			"Email", "Plazo de crédito (días)", "Lista de precios general", "Observaciones", "Activo"
		};
		for (int i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
		var hdr = ws.Range(1, 1, 1, headers.Length);
		hdr.Style.Fill.BackgroundColor = headerColor;
		hdr.Style.Font.FontColor = XLColor.White;
		hdr.Style.Font.Bold = true;
		ws.SheetView.FreezeRows(1);

		int last = DataRows + 1;
		void Dropdown(int col, string rangeName, string errorTitle, string errorMsg) {
			var dv = ws.Range(2, col, last, col).CreateDataValidation();
			dv.List($"={rangeName}", true);
			dv.ErrorTitle = errorTitle;
			dv.ErrorMessage = errorMsg;
		}
		Dropdown(2, DocumentTypesRangeName, "Tipo de documento inválido", "Seleccione un tipo de documento de la lista.");
		if (input.Departments is { Count: > 0 }) Dropdown(4, DepartmentsRangeName, "Departamento inválido", "Seleccione un departamento de la lista.");
		if (input.Cities is { Count: > 0 }) Dropdown(5, CitiesRangeName, "Ciudad inválida", "Seleccione una ciudad de la lista (debe pertenecer al departamento).");
		Dropdown(9, LocalitiesRangeName, "Localidad inválida", "Seleccione una localidad de Bogotá (o 'MUNICIPIO / OTRO').");
		Dropdown(13, CreditTermsRangeName, "Plazo inválido", "Seleccione un plazo de crédito permitido (0 = contado).");
		Dropdown(14, PriceListsRangeName, "Lista inválida", "Seleccione una lista de precios activa (vacío = sin lista general).");
		Dropdown(16, ActiveRangeName, "Valor inválido", "Seleccione Sí o No.");

		ws.Column(1).Width = 30; ws.Column(2).Width = 14; ws.Column(3).Width = 16; ws.Column(4).Width = 16;
		ws.Column(5).Width = 16; ws.Column(6).Width = 20; ws.Column(7).Width = 26; ws.Column(8).Width = 16;
		ws.Column(9).Width = 24; ws.Column(10).Width = 14; ws.Column(11).Width = 14; ws.Column(12).Width = 24;
		ws.Column(13).Width = 18; ws.Column(14).Width = 26; ws.Column(15).Width = 30; ws.Column(16).Width = 10;

		using var ms = new MemoryStream();
		wb.SaveAs(ms);
		return ms.ToArray();
	}
}
