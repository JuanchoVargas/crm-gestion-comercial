using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Infrastructure;
using Nemedi.CRM.Api.Infrastructure.Excel;
using Nemedi.CRM.Domain;
using Nemedi.CRM.Domain.Entities;

namespace Nemedi.CRM.Api.Controllers.Admin;

/// <summary>
/// Carga masiva de clientes por Excel, extrapolando el patrón de producto.vue
/// (C1/C2): plantilla plana (sin dependencia de marca) + import con vista previa
/// de errores + confirmación que solo crea las filas válidas. Reutiliza
/// ValidateAsync/BrandsWithoutExplicitListAsync y el consecutivo de servidor
/// (EntityCodes) EXACTAMENTE como el alta manual (Create), fila por fila.
/// </summary>
public partial class CustomersAdminController {

	[HttpGet("template")]
	public async Task<IActionResult> DownloadTemplate() {
		var documentTypes = new List<string> { "NIT", "CC", "CE", "TI", "PASS" };
		var localities = BogotaRoutes.RutaPorLocalidad.Keys.OrderBy(k => k).ToList();
		var creditTerms = CreditTerms.Allowed.ToList();
		var priceListNames = await _db.PriceLists.AsNoTracking()
			.Where(p => p.IsActive)
			.OrderBy(p => p.Name)
			.Select(p => p.Name)
			.ToListAsync();

		// H4 (Bloque 6): departamento/ciudad se validan contra clasificadores → van como desplegable
		var geoTypes = await _db.ClassifierTypes.AsNoTracking().Where(t => t.Code == "departamento" || t.Code == "ciudad").Select(t => new { t.Code, t.Id }).ToListAsync();
		var tdId = geoTypes.FirstOrDefault(t => t.Code == "departamento")?.Id; var tcId = geoTypes.FirstOrDefault(t => t.Code == "ciudad")?.Id;
		var departments = tdId == null ? new List<string>() : await _db.Classifiers.AsNoTracking().Where(c => c.TypeId == tdId && c.IsActive).OrderBy(c => c.Name).Select(c => c.Name).ToListAsync();
		var cities = tcId == null ? new List<string>() : await _db.Classifiers.AsNoTracking().Where(c => c.TypeId == tcId && c.IsActive).OrderBy(c => c.Name).Select(c => c.Name).Distinct().ToListAsync();

		var bytes = CustomerTemplateBuilder.Build(new CustomerTemplateInput(documentTypes, localities, creditTerms, priceListNames, departments, cities));
		return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "plantilla_clientes.xlsx");
	}

	private sealed class CustomerImportRow {
		public int Row;
		public string Name = "";
		public string? DocumentType;
		public string? DocumentNumber;
		public string? Department;
		public string? City;
		public string? ContactName;
		public string? Address;
		public string? Neighborhood;
		public string? Locality;
		public string? Phone;
		public string? Phone2;
		public string? Email;
		public int CreditDays;
		public string? Notes;
		public string? PriceListName;
		public Guid? PriceListId;
		public bool IsActive = true;
		public string? Code; // asignado en la importación real (commit)
		public string? Error;
		public bool Ok => Error == null;
	}

	[HttpPost("import")]
	[RequestSizeLimit(10_000_000)]
	public async Task<IActionResult> Import(IFormFile file, [FromQuery] bool preview = false, [FromQuery] string? format = null) {
		if (file == null || file.Length == 0) return BadRequest(new { error = "Archivo requerido" });
		var tenantId = User?.FindFirst("tenant_id")?.Value ?? string.Empty;
		if (string.IsNullOrWhiteSpace(tenantId)) return Unauthorized(new { error = "Tenant no encontrado en el token" });
		var userName = GetUserName();

		using var stream = new MemoryStream();
		await file.CopyToAsync(stream);
		stream.Position = 0;
		using var wb = ExcelUpload.TryOpen(stream);
		if (wb == null) return BadRequest(new { error = ExcelUpload.InvalidFileMessage });

		if (!wb.TryGetWorksheet(CustomerTemplateBuilder.CustomersSheetName, out var ws))
			return BadRequest(new { error = "El archivo no tiene el formato esperado (hoja 'Clientes' no encontrada). Descargue la plantilla nueva." });

		var priceListsByName = await _db.PriceLists.AsNoTracking()
			.Where(p => p.IsActive)
			.ToListAsync();
		var priceListsByNameMap = priceListsByName
			.GroupBy(p => p.Name.Trim().ToUpperInvariant())
			.ToDictionary(g => g.Key, g => g.First());

		var existingNames = await _db.Customers.AsNoTracking()
			.Where(c => !c.IsDeleted)
			.Select(c => c.Name.ToUpper())
			.ToListAsync();
		var existingNameSet = new HashSet<string>(existingNames);
		var seenNames = new HashSet<string>();

		var rows = new List<CustomerImportRow>();
		var missingLocalities = new HashSet<string>();
		var missingPriceLists = new HashSet<string>();

		foreach (var row in ws.RowsUsed().Skip(1)) {
			string S(int c) => row.Cell(c).GetString().Trim();
			var r = new CustomerImportRow {
				Row = row.RowNumber(),
				Name = S(1),
				DocumentType = string.IsNullOrWhiteSpace(S(2)) ? "NIT" : S(2),
				DocumentNumber = S(3),
				Department = S(4),
				City = S(5),
				ContactName = S(6),
				Address = S(7),
				Neighborhood = S(8),
				Locality = S(9),
				Phone = S(10),
				Phone2 = S(11),
				Email = S(12),
				PriceListName = S(14),
				Notes = S(15),
			};
			if (string.IsNullOrWhiteSpace(r.Name) && string.IsNullOrWhiteSpace(r.DocumentNumber) && string.IsNullOrWhiteSpace(r.Locality))
				continue; // fila vacía

			var creditStr = S(13);
			if (string.IsNullOrWhiteSpace(creditStr)) r.CreditDays = 0;
			else if (!int.TryParse(creditStr, out var credit)) r.Error = "Plazo de crédito inválido (use 0, 8, 10, 15 o 30).";
			else r.CreditDays = credit;

			var activeStr = S(16);
			r.IsActive = string.IsNullOrWhiteSpace(activeStr) ||
				activeStr.Equals("Sí", StringComparison.OrdinalIgnoreCase) ||
				activeStr.Equals("Si", StringComparison.OrdinalIgnoreCase);

			// Localidad: se valida temprano para poder reportarla en missingReferences
			if (r.Error == null && !string.IsNullOrWhiteSpace(r.Locality) && !BogotaRoutes.IsValid(r.Locality))
				missingLocalities.Add(r.Locality);

			// Lista de precios: resolver nombre -> Id
			if (r.Error == null && !string.IsNullOrWhiteSpace(r.PriceListName)) {
				if (priceListsByNameMap.TryGetValue(r.PriceListName.ToUpperInvariant(), out var pl))
					r.PriceListId = pl.Id;
				else {
					r.Error = $"Lista de precios '{r.PriceListName}' no existe o está inactiva.";
					missingPriceLists.Add(r.PriceListName);
				}
			}

			// Duplicados: en BD y dentro del mismo archivo
			if (r.Error == null && !string.IsNullOrWhiteSpace(r.Name)) {
				if (existingNameSet.Contains(r.Name.ToUpperInvariant()))
					r.Error = $"Ya existe un cliente con el nombre '{r.Name}'.";
				else if (!seenNames.Add(r.Name.ToUpperInvariant()))
					r.Error = $"Nombre '{r.Name}' repetido en el archivo.";
			}

			// Resto de validaciones: EXACTAMENTE las del alta manual (Name/Locality/
			// CreditDays/Lista general + REGLA DURA de cobertura por marca)
			if (r.Error == null) {
				var req = new UpsertCustomerRequest(
					null, r.Name, r.DocumentType, r.DocumentNumber, r.Department, r.City,
					r.ContactName, r.Address, r.Phone, r.Phone2, r.Email,
					r.Neighborhood, r.Locality, r.CreditDays, r.Notes, r.PriceListId, null, r.IsActive);
				r.Error = await ValidateAsync(req, existingId: null);
			}

			rows.Add(r);
		}

		var errorRows = rows.Count(r => !r.Ok);

		object RowsPayload() => rows.Select(r => new {
			row = r.Row, name = r.Name, code = r.Code ?? "", success = r.Ok, error = r.Error
		}).ToList();

		if (preview) {
			if (format == "excel") {
				using var ewb = new XLWorkbook();
				var ews = ewb.Worksheets.Add("Errores");
				ews.Cell(1, 1).Value = "Hoja"; ews.Cell(1, 2).Value = "Fila"; ews.Cell(1, 3).Value = "Error";
				ews.Range(1, 1, 1, 3).Style.Font.Bold = true;
				int er = 2;
				foreach (var r in rows.Where(x => !x.Ok)) {
					ews.Cell(er, 1).Value = CustomerTemplateBuilder.CustomersSheetName;
					ews.Cell(er, 2).Value = r.Row; ews.Cell(er, 3).Value = r.Error;
					er++;
				}
				ews.Columns().AdjustToContents();
				using var ems = new MemoryStream();
				ewb.SaveAs(ems);
				return File(ems.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "errores_importacion.xlsx");
			}

			return Ok(new {
				mode = "preview",
				validRows = rows.Count(r => r.Ok),
				errorRows,
				totalProcessed = rows.Count,
				missingReferences = new {
					localities = missingLocalities.ToList(),
					priceLists = missingPriceLists.ToList()
				},
				preview = rows.Where(r => r.Ok).Select(r => new {
					row = r.Row,
					name = r.Name,
					documentNumber = r.DocumentNumber,
					locality = r.Locality,
					route = BogotaRoutes.Resolve(r.Locality),
					creditDays = r.CreditDays,
					priceList = string.IsNullOrWhiteSpace(r.PriceListName) ? "(usa la lista general)" : r.PriceListName
				}).ToList(),
				rows = RowsPayload()
			});
		}

		// ── Importación real: un Customer por fila válida, transaccional ──
		var isRelational = _db.Database.IsRelational();
		await using var tx = isRelational ? await _db.Database.BeginTransactionAsync() : null;
		int created = 0;
		try {
			foreach (var r in rows.Where(r => r.Ok)) {
				var code = await EntityCodes.NextAsync(_db, tenantId, EntityCodes.Customers, async () => {
					var codes = await _db.Customers.IgnoreQueryFilters()
						.Where(c => c.TenantId == tenantId).Select(c => c.Code).ToListAsync();
					return EntityCodes.MaxExistingConsecutive(codes, EntityCodes.Customers);
				});
				while (await _db.Customers.IgnoreQueryFilters().AnyAsync(c => c.TenantId == tenantId && c.Code == code))
					code = await EntityCodes.NextAsync(_db, tenantId, EntityCodes.Customers, () => Task.FromResult(0));

				var locality = r.Locality!.Trim();
				var entity = new Customer {
					TenantId = tenantId,
					Code = code,
					Name = r.Name.Trim(),
					DocumentType = r.DocumentType?.Trim().ToUpperInvariant() ?? "NIT",
					DocumentNumber = r.DocumentNumber?.Trim() ?? string.Empty,
					ContactName = r.ContactName?.Trim() ?? string.Empty,
					Address = r.Address?.Trim() ?? string.Empty,
					Phone = r.Phone?.Replace(" ", "").Trim() ?? string.Empty,
					Phone2 = string.IsNullOrWhiteSpace(r.Phone2) ? null : r.Phone2.Replace(" ", "").Trim(),
					Email = r.Email?.Trim() ?? string.Empty,
					Neighborhood = r.Neighborhood?.Trim(),
					Locality = locality,
					Route = BogotaRoutes.Resolve(locality),
					CreditDays = r.CreditDays,
					Notes = r.Notes?.Trim(),
					DefaultPriceListId = r.PriceListId,
					IsActive = r.IsActive,
					CreatedBy = userName
				};
				// H4 (Bloque 6): texto del Excel → FK de clasificador + nombre canónico (ya validado por fila)
				await ApplyGeoAsync(entity, new UpsertCustomerRequest(null, r.Name, null, null, r.Department, r.City, null, null, null, null, null));
				_db.Customers.Add(entity);
				await _db.SaveChangesAsync(); // por fila: el consecutivo de la siguiente necesita ver este código
				r.Code = code;
				created++;
			}

			if (tx != null) await tx.CommitAsync();

			return Ok(new {
				mode = "import",
				created,
				failed = errorRows,
				totalProcessed = rows.Count,
				rows = RowsPayload()
			});
		} catch (Exception ex) {
			if (tx != null) await tx.RollbackAsync();
			// Sin el mensaje de la excepción (texto de SQL Server): va al log con el código de seguimiento
			return ServerErrors.Result(this, ex, "No se pudo importar el archivo de clientes.");
		}
	}
}
