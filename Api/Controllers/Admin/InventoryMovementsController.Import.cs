using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Infrastructure.Excel;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;

namespace Nemedi.CRM.Api.Controllers.Admin;

/// <summary>
/// Carga inicial de existencias por Excel, extrapolando el patrón de producto.vue
/// (C1/C2): plantilla plana + import con vista previa de errores + confirmación.
/// La "Cantidad" del archivo es la cantidad OBJETIVO (no un incremento): el
/// import calcula la diferencia contra el stock actual y genera UN ajuste
/// (ADJUST) por bodega con esas diferencias, vía el mismo IInventoryMovementService
/// que usa Ajustes de Inventario. "Costo Unitario" es OPCIONAL: si se diligencia,
/// registra el costo real de esa presentación (ICostResolutionService), igual
/// que una entrada de bodega — sin exigir PVP.
/// </summary>
public partial class InventoryMovementsController {

	/// <summary>
	/// Bloque 2 (sep 2026) — plantilla de existencias de UNA marca (brandId
	/// obligatorio): el cliente elige la marca en un modal y el Excel sale solo
	/// con los productos de esa marca, sin separadores. El import no distingue de
	/// qué marca viene el archivo.
	/// </summary>
	[HttpGet("stock/template")]
	public async Task<IActionResult> DownloadStockTemplate([FromQuery] Guid brandId) {
		var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

		if (brandId == Guid.Empty)
			return BadRequest(new { error = "Debe seleccionar una marca" });

		var brand = await _db.Brands.AsNoTracking()
			.FirstOrDefaultAsync(b => b.Id == brandId && b.TenantId == tenantId && !b.IsDeleted);
		if (brand == null)
			return NotFound(new { error = "Marca no encontrada" });

		var warehouses = await _db.Warehouses.AsNoTracking()
			.Where(w => w.TenantId == tenantId && w.IsActive && !w.IsDeleted)
			.OrderBy(w => w.Name)
			.Select(w => w.Name)
			.ToListAsync();

		// Solo la marca elegida, orden Producto → Presentación
		var presentations = await _db.ProductPresentations.AsNoTracking()
			.Where(pp => pp.TenantId == tenantId && !pp.IsDeleted && pp.IsActive &&
				!pp.Product.IsDeleted && pp.Product.IsActive &&
				pp.Product.BrandId == brandId)
			.Include(pp => pp.Product)
			.Include(pp => pp.BrandPresentation)
			.OrderBy(pp => pp.Product.Name)
			.ThenBy(pp => pp.BrandPresentation.DisplayName)
			.Select(pp => new StockPresentationRef(
				pp.Product.Code, pp.Product.Name, brand.Name,
				pp.BrandPresentation.DisplayName))
			.ToListAsync();

		if (presentations.Count == 0)
			return BadRequest(new { error = $"La marca {brand.Name} no tiene productos con presentaciones asignadas" });

		try {
			var bytes = StockTemplateBuilder.Build(new StockTemplateInput(warehouses, presentations, brand.Name));
			// Fecha en hora Colombia (UTC-5, sin horario de verano) para el nombre del archivo
			var fileName = StockTemplateBuilder.FileName(brand.Name, DateTime.UtcNow.AddHours(-5));
			return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
		} catch (InvalidOperationException ex) {
			return BadRequest(new { error = ex.Message });
		}
	}

	private sealed class StockImportRow {
		public int Row;
		public string ProductCode = "";
		public string Presentation = "";
		public string Warehouse = "";
		public decimal Quantity;
		public decimal? UnitCost;
		public Guid WarehouseId;
		public Guid ProductId;
		public Guid ProductPresentationId;
		public decimal CurrentQuantity;
		public decimal Delta;
		public string? Error;
		public bool Ok => Error == null;
	}

	/// <summary>Modos de importación de existencias (sep 2026).</summary>
	public static class StockImportModes {
		/// <summary>Conteo físico: la cantidad del archivo es la FINAL deseada; se ajusta la diferencia (puede restar). DEFAULT.</summary>
		public const string Target = "target";
		/// <summary>Carga inicial / entrada: la cantidad del archivo se SUMA al stock actual; nunca resta.</summary>
		public const string Add = "add";
	}

	/// <summary>
	/// Importación de existencias. <paramref name="mode"/>:
	///  · <c>target</c> (default, sin parámetro): cantidad final deseada → diferencia contra
	///    el stock actual, un ADJUST por bodega (comportamiento original).
	///  · <c>add</c>: la cantidad se suma a lo existente → un IN por bodega. Nunca genera
	///    salidas. Cantidad negativa = error de fila; vacía = ignorada (igual que target).
	/// En ambos modos el movimiento sale de IInventoryMovementService (kardex, ConversionFactor,
	/// alertas). El costo unitario opcional se registra aparte vía ICostResolutionService, por
	/// lo que el IN del modo add NO toca LastPurchaseCost por sí mismo (SkipCostUpdate).
	/// </summary>
	[HttpPost("stock/import")]
	[RequestSizeLimit(10_000_000)]
	public async Task<IActionResult> ImportStock(IFormFile file, [FromQuery] bool preview = false, [FromQuery] string? format = null, [FromQuery] string? mode = null) {
		if (file == null || file.Length == 0) return BadRequest(new { error = "Archivo requerido" });
		var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
		if (string.IsNullOrWhiteSpace(tenantId)) return Unauthorized(new { error = "Tenant no encontrado" });
		var userName = GetUserName();

		var importMode = string.IsNullOrWhiteSpace(mode) ? StockImportModes.Target : mode.Trim().ToLowerInvariant();
		if (importMode != StockImportModes.Target && importMode != StockImportModes.Add)
			return BadRequest(new { error = $"Modo de importación inválido: '{mode}'. Use 'target' (cantidad final) o 'add' (sumar a lo existente)." });
		bool isAdd = importMode == StockImportModes.Add;

		using var stream = new MemoryStream();
		await file.CopyToAsync(stream);
		stream.Position = 0;
		using var wb = ExcelUpload.TryOpen(stream);
		if (wb == null) return BadRequest(new { error = ExcelUpload.InvalidFileMessage });

		if (!wb.TryGetWorksheet(StockTemplateBuilder.StockSheetName, out var ws))
			return BadRequest(new { error = "El archivo no tiene el formato esperado (hoja 'Existencias' no encontrada). Descargue la plantilla nueva." });

		// La fila de títulos se ubica por contenido ("Código" en la columna A): en la plantilla
		// por marca va en la fila 2 (la 1 es la celda de marca); en la plantilla anterior iba en
		// la fila 1. Oct 2026: además tiene que traer EXACTAMENTE los títulos de la plantilla. El
		// Excel exportado de la grilla de Existencias tiene la misma hoja y la misma columna A,
		// pero en G va el Mínimo, que se leía como Costo Unitario y cambiaba costos sin aviso.
		var usedRows = ws.RowsUsed().ToList();
		var headerRow = usedRows.FirstOrDefault(r =>
			r.Cell(1).GetString().Trim().Equals(StockTemplateBuilder.FirstHeader, StringComparison.OrdinalIgnoreCase));
		if (headerRow == null || !StockTemplateBuilder.HasTemplateHeaders(headerRow))
			return BadRequest(new { error = StockTemplateBuilder.NotTemplateMessage });
		int headerRowNumber = headerRow.RowNumber();

		var warehouses = await _db.Warehouses.AsNoTracking()
			.Where(w => w.TenantId == tenantId && !w.IsDeleted)
			.ToListAsync();
		var warehousesByName = warehouses
			.GroupBy(w => w.Name.Trim().ToUpperInvariant())
			.ToDictionary(g => g.Key, g => g.First());

		var products = await _db.Products.AsNoTracking()
			.Where(p => p.TenantId == tenantId && !p.IsDeleted)
			.Include(p => p.ProductPresentations).ThenInclude(pp => pp.BrandPresentation)
			.ToListAsync();
		var productsByCode = products
			.GroupBy(p => p.Code.Trim().ToUpperInvariant())
			.ToDictionary(g => g.Key, g => g.First());

		var rows = new List<StockImportRow>();
		var missingWarehouses = new HashSet<string>();
		var missingProducts = new HashSet<string>();
		var missingPresentations = new HashSet<string>();
		var seenKeys = new HashSet<string>();
		int skipped = 0;

		foreach (var row in usedRows.Where(r => r.RowNumber() > headerRowNumber)) {
			string S(int c) => row.Cell(c).GetString().Trim();
			// Columnas: 1 Código, 2 Producto, 3 Marca, 4 Presentación, 5 Bodega,
			// 6 Cantidad, 7 Costo Unitario (opcional). La plantilla viene PRE-LLENADA
			// (una fila por Producto×Presentación existente): Cantidad vacía o 0 =
			// el cliente no tiene ese ítem, se ignora sin error (no la escribió él).
			var code = S(1);
			if (code.StartsWith(StockTemplateBuilder.SeparatorPrefix)) continue; // fila separadora de marca (plantilla anterior)

			var r = new StockImportRow { Row = row.RowNumber(), ProductCode = code, Presentation = S(4), Warehouse = S(5) };
			if (string.IsNullOrWhiteSpace(r.Warehouse) && string.IsNullOrWhiteSpace(r.ProductCode) && string.IsNullOrWhiteSpace(r.Presentation))
				continue; // fila vacía

			var qtyCell = row.Cell(6);
			decimal quantity;
			if (qtyCell.IsEmpty()) { skipped++; continue; } // sin cantidad = el cliente no tiene stock de este ítem (ambos modos)
			if (!qtyCell.TryGetValue<decimal>(out quantity)) { r.Error = "Cantidad inválida (debe ser un número)"; rows.Add(r); continue; }
			if (quantity == 0) { skipped++; continue; } // objetivo 0 / suma 0 = tampoco lo diligenció
			// Negativa: en target no tiene sentido (stock final < 0); en add es un error de fila
			// explícito — el modo suma NUNCA resta.
			if (quantity < 0) {
				r.Error = isAdd
					? "Cantidad inválida: en modo 'Sumar a lo existente' debe ser mayor a 0 (no se permiten restas)"
					: "Cantidad inválida (debe ser mayor a 0)";
				rows.Add(r); continue;
			}
			r.Quantity = quantity;

			if (string.IsNullOrWhiteSpace(r.Warehouse)) r.Error = "Bodega requerida";
			else if (!warehousesByName.TryGetValue(r.Warehouse.ToUpperInvariant(), out var wh)) {
				r.Error = $"Bodega '{r.Warehouse}' no existe";
				missingWarehouses.Add(r.Warehouse);
			} else if (!wh.IsActive) r.Error = $"Bodega '{r.Warehouse}' está inactiva";
			else r.WarehouseId = wh.Id;

			if (r.Error == null) {
				if (string.IsNullOrWhiteSpace(r.ProductCode)) r.Error = "Código de producto requerido";
				else if (!productsByCode.TryGetValue(r.ProductCode.ToUpperInvariant(), out var product)) {
					r.Error = $"Producto '{r.ProductCode}' no existe";
					missingProducts.Add(r.ProductCode);
				} else if (!product.IsActive) r.Error = $"Producto '{r.ProductCode}' está inactivo";
				else {
					r.ProductId = product.Id;
					if (string.IsNullOrWhiteSpace(r.Presentation)) r.Error = "Presentación requerida";
					else {
						var pp = product.ProductPresentations.FirstOrDefault(x =>
							!x.IsDeleted && x.IsActive &&
							x.BrandPresentation.DisplayName.Equals(r.Presentation, StringComparison.OrdinalIgnoreCase));
						if (pp == null) {
							r.Error = $"Presentación '{r.Presentation}' no existe para el producto '{r.ProductCode}'";
							missingPresentations.Add($"{r.ProductCode}: {r.Presentation}");
						} else r.ProductPresentationId = pp.Id;
					}
				}
			}

			if (r.Error == null) {
				var costCell = row.Cell(7);
				var costStr = costCell.GetString().Trim();
				if (!string.IsNullOrWhiteSpace(costStr)) {
					if (!costCell.TryGetValue<decimal>(out var cost) || cost < 0) r.Error = "Costo Unitario debe ser un número mayor o igual a 0 (o dejarse en blanco)";
					else r.UnitCost = cost;
				}
			}

			if (r.Error == null) {
				var key = $"{r.WarehouseId}|{r.ProductId}|{r.ProductPresentationId}";
				if (!seenKeys.Add(key)) r.Error = "Fila repetida (misma bodega + producto + presentación) en el archivo";
			}

			rows.Add(r);
		}

		// Cantidad actual y diferencia contra el stock vigente
		if (rows.Any(r => r.Ok)) {
			var items = await _db.InventoryItems.AsNoTracking()
				.Where(i => i.TenantId == tenantId)
				.ToListAsync();
			var byKey = items.ToDictionary(i => $"{i.WarehouseId}|{i.ProductId}|{i.ProductPresentationId}", i => i.Quantity);
			foreach (var r in rows.Where(r => r.Ok)) {
				var key = $"{r.WarehouseId}|{r.ProductId}|{r.ProductPresentationId}";
				r.CurrentQuantity = byKey.GetValueOrDefault(key, 0m);
				// target: diferencia contra el stock (puede ser negativa). add: siempre +cantidad.
				r.Delta = isAdd ? r.Quantity : r.Quantity - r.CurrentQuantity;
			}
		}

		var errorRows = rows.Count(r => !r.Ok);

		// Resumen del efecto (Bloque 2: la advertencia de la vista previa y el texto del
		// botón de confirmar se arman con esto). En add nunca hay bajas.
		var okRows = rows.Where(r => r.Ok).ToList();
		int increases = okRows.Count(r => r.Delta > 0);
		int decreases = okRows.Count(r => r.Delta < 0);
		int unchanged = okRows.Count(r => r.Delta == 0);
		decimal totalDecrease = okRows.Where(r => r.Delta < 0).Sum(r => -r.Delta);
		decimal totalIncrease = okRows.Where(r => r.Delta > 0).Sum(r => r.Delta);

		object RowsPayload() => rows.Select(r => new {
			row = r.Row, warehouse = r.Warehouse, productCode = r.ProductCode, presentation = r.Presentation,
			quantity = r.Quantity, unitCost = r.UnitCost, success = r.Ok, error = r.Error
		}).ToList();

		if (preview) {
			if (format == "excel") {
				using var ewb = new XLWorkbook();
				var ews = ewb.Worksheets.Add("Errores");
				ews.Cell(1, 1).Value = "Hoja"; ews.Cell(1, 2).Value = "Fila"; ews.Cell(1, 3).Value = "Error";
				ews.Range(1, 1, 1, 3).Style.Font.Bold = true;
				int er = 2;
				foreach (var r in rows.Where(x => !x.Ok)) {
					ews.Cell(er, 1).Value = StockTemplateBuilder.StockSheetName;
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
				importMode,
				validRows = rows.Count(r => r.Ok),
				errorRows,
				skipped,
				totalProcessed = rows.Count,
				increases,
				decreases,
				unchanged,
				totalIncrease,
				totalDecrease,
				missingReferences = new {
					warehouses = missingWarehouses.ToList(),
					products = missingProducts.ToList(),
					presentations = missingPresentations.ToList()
				},
				preview = rows.Where(r => r.Ok).Select(r => new {
					row = r.Row,
					warehouse = r.Warehouse,
					productCode = r.ProductCode,
					presentation = r.Presentation,
					currentQuantity = r.CurrentQuantity,
					targetQuantity = r.Quantity,
					delta = r.Delta,
					unitCost = r.UnitCost
				}).ToList(),
				rows = RowsPayload()
			});
		}

		// ── Importación real: un movimiento por bodega con las líneas cuya diferencia != 0.
		//    target → ADJUST con la diferencia (±); add → IN con la cantidad del archivo (+). ──
		var validRows = okRows;
		var byWarehouse = validRows.GroupBy(r => r.WarehouseId).ToList();
		int created = 0;
		int costsUpdated = 0;
		var warnings = new List<string>();

		// Transacción solo en proveedor relacional (in-memory no la soporta; mismo
		// patrón que SalesDocumentsController.Confirm).
		var isRelational = _db.Database.IsRelational();
		await using var tx = isRelational ? await _db.Database.BeginTransactionAsync() : null;
		try {
			foreach (var grp in byWarehouse) {
				var lines = grp.Where(r => r.Delta != 0).Select(r => new CreateMovementLineCommand {
					ProductId = r.ProductId,
					ProductPresentationId = r.ProductPresentationId,
					Quantity = r.Delta,
					UnitCost = null
				}).ToList();

				if (lines.Count == 0) {
					warnings.Add($"Bodega '{grp.First().Warehouse}': sin cambios (las cantidades ya coinciden con el stock actual).");
					continue;
				}

				await _movementService.CreateMovementAsync(new CreateMovementCommand {
					TenantId = tenantId,
					UserName = userName,
					Date = DateTime.UtcNow,
					Type = isAdd ? InventoryMovementType.IN : InventoryMovementType.ADJUST,
					WarehouseId = grp.Key,
					Reason = isAdd
						? "Carga inicial de existencias (import Excel, suma a lo existente)"
						: "Carga inicial de existencias (import Excel)",
					ReferenceType = "STOCK_IMPORT",
					// El IN del modo add no lleva costo por línea; el costo opcional del archivo
					// se registra abajo vía ICostResolutionService (igual que target). Así el
					// import NUNCA altera LastPurchaseCost por su cuenta.
					SkipCostUpdate = true,
					Lines = lines
				});
				created += lines.Count;
			}

			// Costo Unitario (opcional): registra el costo real por producto+presentación,
			// igual que una entrada de bodega — no exige PVP (ICostResolutionService).
			foreach (var r in validRows.Where(r => r.UnitCost.HasValue && r.UnitCost.Value > 0)) {
				await _costs.RegisterPurchaseCostAsync(tenantId, r.ProductId, r.ProductPresentationId, r.UnitCost!.Value, DateTime.UtcNow, userName);
				costsUpdated++;
			}

			await _db.SaveChangesAsync();
			if (tx != null) await tx.CommitAsync();

			return Ok(new {
				mode = "import",
				importMode,
				created,
				increases,
				decreases,
				unchanged,
				costsUpdated,
				failed = errorRows,
				skipped,
				totalProcessed = rows.Count,
				warnings,
				rows = RowsPayload()
			});
		} catch (Exception ex) {
			if (tx != null) await tx.RollbackAsync();
			_logger.LogError(ex, "Error al importar existencias");
			if (_env.IsDevelopment())
				return StatusCode(500, new { error = "Error al importar", detail = ex.InnerException?.Message ?? ex.Message });
			return StatusCode(500, new { error = "Error interno al importar existencias." });
		}
	}
}
