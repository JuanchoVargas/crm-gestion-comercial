using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Infrastructure.Excel;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Api.Infrastructure;

namespace Nemedi.CRM.Api.Controllers.Admin;

/// <summary>
/// Sprint 1 — Bloque C: plantilla Excel POR MARCA + importación validada
/// contra la parametrización de la marca (wizard). La generación pura del
/// XLSX vive en BrandProductTemplateBuilder (testeable sin BD).
/// </summary>
public partial class ProductsAdminController {

	/// <summary>
	/// GET /api/v1/admin/Products/template/brand/{brandId}
	/// Plantilla de captura para UNA marca: desplegables de Grupo/Subgrupo/
	/// Presentación solo con lo parametrizado (subgrupo dependiente del grupo).
	/// Marca sin parametrizar → 400 con mensaje claro.
	/// </summary>
	[HttpGet("template/brand/{brandId:guid}")]
	public async Task<IActionResult> DownloadBrandTemplate(Guid brandId) {
		var brand = await _db.Brands.AsNoTracking().FirstOrDefaultAsync(b => b.Id == brandId && !b.IsDeleted);
		if (brand == null) return NotFound(new { error = "Marca no encontrada" });

		var input = await BuildBrandTemplateInputAsync(brand);
		try {
			var bytes = BrandProductTemplateBuilder.Build(input);
			var fileName = $"plantilla_productos_{brand.Code}.xlsx";
			return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
		} catch (InvalidOperationException ex) {
			return BadRequest(new { error = ex.Message });
		}
	}

	private async Task<BrandTemplateInput> BuildBrandTemplateInputAsync(Brand brand) {
		// Todo ordenado por código de registro (Docs/17)
		var groups = await _db.BrandGroups.AsNoTracking()
			.Where(bg => bg.BrandId == brand.Id && !bg.IsDeleted && bg.ProductGroup.IsActive && !bg.ProductGroup.IsDeleted)
			.OrderBy(bg => bg.ProductGroup.ShortCode == null).ThenBy(bg => bg.ProductGroup.ShortCode).ThenBy(bg => bg.ProductGroup.Name)
			.Select(bg => bg.ProductGroup.Name)
			.ToListAsync();

		var subRows = await _db.BrandSubgroups.AsNoTracking()
			.Where(bs => bs.BrandId == brand.Id && !bs.IsDeleted && bs.ProductSubgroup.IsActive && !bs.ProductSubgroup.IsDeleted)
			.OrderBy(bs => bs.ProductSubgroup.ShortCode == null).ThenBy(bs => bs.ProductSubgroup.ShortCode).ThenBy(bs => bs.ProductSubgroup.Name)
			.Select(bs => new { GroupName = bs.ProductSubgroup.ProductGroup.Name, SubName = bs.ProductSubgroup.Name })
			.ToListAsync();
		var subsByGroup = subRows
			.GroupBy(x => x.GroupName)
			.ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.SubName).ToList());

		var presentations = await _db.BrandPresentations.AsNoTracking()
			.Where(bp => bp.BrandId == brand.Id && !bp.IsDeleted && bp.IsActive)
			.OrderBy(bp => bp.Presentation.ShortCode == null).ThenBy(bp => bp.Presentation.ShortCode).ThenBy(bp => bp.DisplayName)
			.Select(bp => bp.DisplayName)
			.ToListAsync();

		return new BrandTemplateInput(brand.Id, brand.Code, brand.Name, groups, subsByGroup, presentations);
	}

	// ─────────────────────────────────────────────
	// C2 — Import del formato "plantilla por marca"
	// ─────────────────────────────────────────────

	private static bool IsBrandTemplateWorkbook(XLWorkbook wb) =>
		wb.TryGetWorksheet(BrandProductTemplateBuilder.ProductsSheetName, out _) &&
		wb.TryGetWorksheet(BrandProductTemplateBuilder.ListsSheetName, out var listas) &&
		listas.Cell(1, 1).GetString().Trim() == "BrandId";

	private sealed class BrandImportRow {
		public int Row;
		public string Group = ""; public string Subgroup = ""; public string Presentation = "";
		public string Name = ""; public string ManufacturerRef = "";
		public decimal Pc; public decimal? Pvp;
		public string? SupplierCode; // código proveedor POR PRESENTACIÓN (col 8, opcional)
		public string? Error;
		public bool Ok => Error == null;
	}

	[NonAction] // público solo para los tests (no es una action ruteable)
	public async Task<IActionResult> ImportBrandProductsAsync(XLWorkbook wb, string tenantId, string userName, bool preview, string? format) {
		var listas = wb.Worksheet(BrandProductTemplateBuilder.ListsSheetName);
		if (!Guid.TryParse(listas.Cell(1, 2).GetString().Trim(), out var brandId))
			return BadRequest(new { error = "La plantilla no identifica la marca (hoja Listas dañada). Descargue una plantilla nueva." });

		var brand = await _db.Brands.AsNoTracking().FirstOrDefaultAsync(b => b.Id == brandId && !b.IsDeleted);
		if (brand == null)
			return BadRequest(new { error = "La marca de la plantilla ya no existe." });

		// Parametrización vigente de la marca (la verdad, no lo que diga el archivo)
		var param = await BuildBrandTemplateInputAsync(brand);
		if (param.Groups.Count == 0 || param.Presentations.Count == 0)
			return BadRequest(new { error = $"La marca '{brand.Name}' no tiene parametrización completa (grupos/presentaciones). Complete el wizard de marca." });

		var groupsByName = await _db.ProductGroups.AsNoTracking()
			.Where(g => !g.IsDeleted).ToDictionaryAsync(g => g.Name.ToUpperInvariant());
		var subsByName = (await _db.ProductSubgroups.AsNoTracking().Include(s => s.ProductGroup)
			.Where(s => !s.IsDeleted).ToListAsync());
		var brandPresentations = await _db.BrandPresentations.AsNoTracking()
			.Include(bp => bp.Presentation)
			.Where(bp => bp.BrandId == brand.Id && !bp.IsDeleted && bp.IsActive)
			.ToListAsync();
		var existingNames = await _db.Products.AsNoTracking()
			.Where(p => !p.IsDeleted && p.BrandId == brand.Id)
			.Select(p => p.Name.ToUpper())
			.ToListAsync();
		var existingNameSet = new HashSet<string>(existingNames);

		var paramGroupSet = new HashSet<string>(param.Groups.Select(g => g.ToUpperInvariant()));
		var paramSubSet = new HashSet<string>(param.SubgroupsByGroup
			.SelectMany(kv => kv.Value.Select(s => $"{kv.Key}|{s}".ToUpperInvariant())));
		var presByDisplay = brandPresentations
			.GroupBy(bp => bp.DisplayName.ToUpperInvariant())
			.ToDictionary(g => g.Key, g => g.First());

		// ── Parseo + validación fila a fila ──
		var ws = wb.Worksheet(BrandProductTemplateBuilder.ProductsSheetName);
		var rows = new List<BrandImportRow>();
		var missingGroups = new HashSet<string>(); var missingSubs = new HashSet<string>();
		var missingPres = new HashSet<string>();

		foreach (var row in ws.RowsUsed().Skip(1)) {
			string S(int c) => row.Cell(c).GetString().Trim();
			var r = new BrandImportRow {
				Row = row.RowNumber(),
				Group = S(1), Subgroup = S(2), Presentation = S(3),
				Name = S(4), ManufacturerRef = S(5),
				SupplierCode = string.IsNullOrWhiteSpace(S(8)) ? null : S(8),
			};
			if (string.IsNullOrWhiteSpace(r.Group) && string.IsNullOrWhiteSpace(r.Name) && string.IsNullOrWhiteSpace(r.Presentation))
				continue; // fila vacía

			if (string.IsNullOrWhiteSpace(r.Name)) r.Error = "Nombre requerido";
			else if (string.IsNullOrWhiteSpace(r.Group)) r.Error = "Grupo requerido";
			else if (!paramGroupSet.Contains(r.Group.ToUpperInvariant())) {
				r.Error = $"Grupo '{r.Group}' no está parametrizado para la marca {brand.Name}";
				missingGroups.Add(r.Group);
			} else if (!string.IsNullOrWhiteSpace(r.Subgroup) && !paramSubSet.Contains($"{r.Group}|{r.Subgroup}".ToUpperInvariant())) {
				r.Error = $"Subgrupo '{r.Subgroup}' no está parametrizado para la marca en el grupo '{r.Group}'";
				missingSubs.Add(r.Subgroup);
			} else if (string.IsNullOrWhiteSpace(r.Presentation)) r.Error = "Presentación requerida";
			else if (!presByDisplay.ContainsKey(r.Presentation.ToUpperInvariant())) {
				r.Error = $"Presentación '{r.Presentation}' no está parametrizada para la marca {brand.Name}";
				missingPres.Add(r.Presentation);
			}

			if (r.Error == null) {
				var pcCell = row.Cell(6);
				if (!pcCell.TryGetValue<decimal>(out var pc) || pc < 0)
					r.Error = "PC (precio de costo) requerido y >= 0";
				else {
					r.Pc = pc;
					var pvpCell = row.Cell(7);
					if (pvpCell.TryGetValue<decimal>(out var pvp) && pvpCell.GetString().Trim() != "")
						r.Pvp = pvp;
				}
			}
			rows.Add(r);
		}

		// ── Agrupar por producto (Nombre): fila = producto × presentación ──
		var products = rows.Where(r => r.Ok)
			.GroupBy(r => r.Name.ToUpperInvariant())
			.ToList();

		foreach (var grp in products) {
			var first = grp.First();
			// Consistencia de clasificación dentro del mismo producto
			if (grp.Select(r => r.Group.ToUpperInvariant()).Distinct().Count() > 1 ||
				grp.Select(r => r.Subgroup.ToUpperInvariant()).Distinct().Count() > 1) {
				foreach (var r in grp) r.Error = $"El producto '{first.Name}' tiene grupos/subgrupos distintos entre sus filas";
				continue;
			}
			// Presentación repetida para el mismo producto
			var dups = grp.GroupBy(r => r.Presentation.ToUpperInvariant()).Where(g => g.Count() > 1);
			foreach (var d in dups)
				foreach (var r in d.Skip(1)) r.Error = $"Presentación '{r.Presentation}' repetida para el producto '{first.Name}'";
			// Producto ya existente para la marca
			if (existingNameSet.Contains(first.Name.ToUpperInvariant()))
				foreach (var r in grp) r.Error = $"Ya existe un producto '{first.Name}' para la marca {brand.Name}";
			// PVP obligatorio si la política de la marca no lo deriva
			foreach (var r in grp.Where(r => r.Ok)) {
				if (r.Pvp == null && _costs.SuggestPvp(brand, new Product { TenantId = tenantId }, r.Pc) == null)
					r.Error = $"PVP fabricante requerido para '{r.Presentation}': la marca no tiene margen de pricing parametrizado (captura manual).";
			}
		}

		var validGroups = rows.Where(r => r.Ok)
			.GroupBy(r => r.Name.ToUpperInvariant())
			.Where(g => g.All(r => r.Ok))
			.ToList();
		var errorRows = rows.Count(r => !r.Ok);

		// ── Respuestas de preview (shape que la UI de producto.vue ya renderiza) ──
		object RowsPayload() => rows.Select(r => new {
			row = r.Row, code = brand.Code, name = r.Name, success = r.Ok, error = r.Error
		}).ToList();

		if (preview) {
			if (format == "excel") {
				using var ewb = new XLWorkbook();
				var ews = ewb.Worksheets.Add("Errores");
				ews.Cell(1, 1).Value = "Hoja"; ews.Cell(1, 2).Value = "Fila"; ews.Cell(1, 3).Value = "Error";
				ews.Range(1, 1, 1, 3).Style.Font.Bold = true;
				int er = 2;
				foreach (var r in rows.Where(x => !x.Ok)) {
					ews.Cell(er, 1).Value = BrandProductTemplateBuilder.ProductsSheetName;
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
				brand = new { id = brand.Id, code = brand.Code, name = brand.Name },
				validRows = validGroups.Count,
				errorRows,
				totalProcessed = rows.Count,
				missingReferences = new {
					brands = Array.Empty<string>(),
					groups = missingGroups.ToList(),
					subgroups = missingSubs.ToList(),
					units = Array.Empty<string>(),
					presentations = missingPres.ToList()
				},
				preview = validGroups.Select(g => new {
					row = g.First().Row,
					code = brand.Code,
					name = g.First().Name,
					brand = brand.Name,
					group = g.First().Group,
					subgroup = g.First().Subgroup,
					unit = "",
					presentations = g.Select(r => new { name = r.Presentation, quantity = 1 }).ToList()
				}).ToList(),
				rows = RowsPayload()
			});
		}

		// ── Importación real: producto + presentaciones + costos, transaccional ──
		var isRelational = _db.Database.IsRelational();
		await using var tx = isRelational ? await _db.Database.BeginTransactionAsync() : null;
		int created = 0;
		var warnings = new List<string>();
		try {
			foreach (var grp in validGroups) {
				var first = grp.First();
				var groupEntity = groupsByName[first.Group.ToUpperInvariant()];
				var subEntity = string.IsNullOrWhiteSpace(first.Subgroup)
					? null
					: subsByName.FirstOrDefault(s => s.ProductGroupId == groupEntity.Id &&
						s.Name.Equals(first.Subgroup, StringComparison.OrdinalIgnoreCase));

				var consecutive = await _sku.NextBrandConsecutiveAsync(tenantId, brand.Id);
				var product = new Product {
					TenantId = tenantId,
					// Código legible y único por marca: CODE-#### (consecutivo atómico)
					Code = $"{brand.Code}-{consecutive:D4}",
					Name = first.Name,
					ManufacturerRef = string.IsNullOrWhiteSpace(first.ManufacturerRef) ? null : first.ManufacturerRef,
					BrandConsecutive = consecutive,
					BrandId = brand.Id,
					ProductGroupId = groupEntity.Id,
					ProductSubgroupId = subEntity?.Id,
					IsActive = true,
					CreatedBy = userName
				};
				_db.Products.Add(product);

				foreach (var r in grp) {
					var bp = presByDisplay[r.Presentation.ToUpperInvariant()];
					var sku = TryBuildSku(brand, groupEntity, subEntity, consecutive, bp.Presentation?.ShortCode, warnings);
					var pp = new ProductPresentation {
						TenantId = tenantId,
						ProductId = product.Id,
						BrandPresentationId = bp.Id,
						Sku = sku,
						SupplierCode = r.SupplierCode,
						IsActive = true,
						CreatedBy = userName
					};
					_db.ProductPresentations.Add(pp);
					await _costs.UpsertCaptureAsync(tenantId, product.Id, pp.Id, r.Pc, r.Pvp, brand, product, userName);
				}
				created++;
			}

			await _db.SaveChangesAsync();
			if (tx != null) await tx.CommitAsync();

			return Ok(new {
				mode = "import",
				brand = new { id = brand.Id, code = brand.Code, name = brand.Name },
				created,
				failed = errorRows,
				warnings,
				rows = RowsPayload()
			});
		} catch (Exception ex) {
			if (tx != null) await tx.RollbackAsync();
			// Sin el mensaje de la excepción (texto de SQL Server): va al log con el código de seguimiento
			return ServerErrors.Result(this, ex, "No se pudo importar la plantilla de la marca.");
		}
	}
}
