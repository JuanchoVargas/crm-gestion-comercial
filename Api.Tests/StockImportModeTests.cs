using System;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Nemedi.CRM.Api.Controllers.Admin;
using Nemedi.CRM.Api.Infrastructure.Excel;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Infrastructure.Data.Services;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Sep 2026 — modo de importación de existencias (stock/import?mode=):
///  · target (default, sin parámetro): cantidad FINAL → ADJUST con la diferencia (puede restar).
///  · add: la cantidad se SUMA → IN con la cantidad del archivo; nunca resta; negativa = error
///    de fila; vacía = ignorada; ConversionFactor snapshot de la presentación; NO toca el costo.
/// Estos tests usan el InventoryMovementService real (in-memory) para verificar el kardex.
/// </summary>
public class StockImportModeTests {
	private const string Tenant = "T-SIM";

	private static ApplicationDbContext CreateContext() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseInMemoryDatabase(Guid.NewGuid().ToString())
				.Options;
		return new ApplicationDbContext(options, new FakeTenantService(Tenant));
	}

	private sealed class FakeEnv : IWebHostEnvironment {
		public string EnvironmentName { get; set; } = "Development";
		public string ApplicationName { get; set; } = "Api.Tests";
		public string WebRootPath { get; set; } = "";
		public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
		public string ContentRootPath { get; set; } = "";
		public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
	}

	private static InventoryMovementsController Controller(ApplicationDbContext ctx) {
		var c = new InventoryMovementsController(ctx,
			new InventoryMovementService(ctx, NullLogger<InventoryMovementService>.Instance),
			new CostResolutionService(ctx),
			NullLogger<InventoryMovementsController>.Instance, new FakeEnv());
		var identity = new ClaimsIdentity(new[] { new Claim("tenant_id", Tenant), new Claim(ClaimTypes.Email, "t@t.com") }, "Test");
		c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
		return c;
	}

	private static JsonElement Body(IActionResult result) {
		var obj = Assert.IsAssignableFrom<ObjectResult>(result);
		return JsonSerializer.SerializeToElement(obj.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
	}

	/// <summary>ROBERLO ROB-0001 con presentación "GALON 3,785 lt" (Content 3.785) y stock 100 en PRINCIPAL;
	/// costo vigente LastPurchaseCost 50.000 / StandardCost 48.000 (el que salen sus precios).</summary>
	private sealed record Seed(Product Product, ProductPresentation Pp, Warehouse Wh, ProductCost Cost);

	private static async Task<Seed> SeedAsync(ApplicationDbContext ctx, decimal stock = 100m) {
		var brand = new Brand { TenantId = Tenant, Code = "ROB", Name = "ROBERLO", IsActive = true };
		var wh = new Warehouse { TenantId = Tenant, Code = "PRI", Name = "PRINCIPAL", IsActive = true };
		var p = new Product { TenantId = Tenant, Code = "ROB-0001", Name = "MASILLA ROBERLO", BrandId = brand.Id, IsActive = true };
		var bp = new BrandPresentation { TenantId = Tenant, BrandId = brand.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 3.785m, DisplayName = "GALON 3,785 lt" };
		var pp = new ProductPresentation { TenantId = Tenant, ProductId = p.Id, BrandPresentationId = bp.Id, Sku = "ROB-GAL", IsActive = true };
		var cost = new ProductCost { TenantId = Tenant, ProductId = p.Id, ProductPresentationId = pp.Id, StandardCost = 48000m, LastPurchaseCost = 50000m, LastPurchaseDate = new DateTime(2026, 9, 3), IsCurrent = true };

		ctx.Brands.Add(brand);
		ctx.Warehouses.Add(wh);
		ctx.Products.Add(p);
		ctx.BrandPresentations.Add(bp);
		ctx.ProductPresentations.Add(pp);
		ctx.ProductCosts.Add(cost);
		ctx.InventoryItems.Add(new InventoryItem { TenantId = Tenant, ProductId = p.Id, ProductPresentationId = pp.Id, WarehouseId = wh.Id, Quantity = stock, RowVersion = new byte[8] });
		await ctx.SaveChangesAsync();
		return new Seed(p, pp, wh, cost);
	}

	/// <summary>Archivo con el layout por marca (títulos en fila 2) y UNA fila de datos.
	/// quantity null = celda vacía.</summary>
	private static IFormFile File(decimal? quantity, string code = "ROB-0001", string presentation = "GALON 3,785 lt", string warehouse = "PRINCIPAL") {
		var wb = new XLWorkbook();
		var ws = wb.Worksheets.Add(StockTemplateBuilder.StockSheetName);
		ws.Cell(1, 1).Value = "Marca: ROBERLO";
		string[] headers = { "Código", "Producto", "Marca", "Presentación", "Bodega", "Cantidad", "Costo Unitario" };
		for (int i = 0; i < headers.Length; i++) ws.Cell(2, i + 1).Value = headers[i];
		ws.Cell(3, 1).Value = code; ws.Cell(3, 2).Value = "MASILLA ROBERLO"; ws.Cell(3, 3).Value = "ROBERLO";
		ws.Cell(3, 4).Value = presentation; ws.Cell(3, 5).Value = warehouse;
		if (quantity.HasValue) ws.Cell(3, 6).Value = quantity.Value;
		var ms = new MemoryStream();
		wb.SaveAs(ms);
		ms.Position = 0;
		return new FormFile(ms, 0, ms.Length, "file", "existencias.xlsx");
	}

	private static async Task<decimal> StockAsync(ApplicationDbContext ctx, Seed s) =>
		await ctx.InventoryItems.Where(i => i.ProductPresentationId == s.Pp.Id && i.WarehouseId == s.Wh.Id).Select(i => i.Quantity).SingleAsync();

	// ─────────────────────────────────────────────
	// Modo add
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Add_Preview_DiferenciaEsLaCantidadDelArchivo_NuncaNegativa() {
		using var ctx = CreateContext();
		await SeedAsync(ctx, stock: 100);

		var body = Body(await Controller(ctx).ImportStock(File(10), preview: true, mode: "add"));

		Assert.Equal("add", body.GetProperty("importMode").GetString());
		Assert.Equal(1, body.GetProperty("validRows").GetInt32());
		var row = body.GetProperty("preview")[0];
		Assert.Equal(100, row.GetProperty("currentQuantity").GetDecimal());
		Assert.Equal(10, row.GetProperty("targetQuantity").GetDecimal());
		Assert.Equal(10, row.GetProperty("delta").GetDecimal());    // target habría dado -90
		Assert.Equal(1, body.GetProperty("increases").GetInt32());
		Assert.Equal(0, body.GetProperty("decreases").GetInt32());
		Assert.Equal(0, body.GetProperty("totalDecrease").GetDecimal());
	}

	[Fact]
	public async Task Add_SumaAlStockExistente_YGeneraEntradaConConversionFactor() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx, stock: 100);

		var body = Body(await Controller(ctx).ImportStock(File(10), preview: false, mode: "add"));

		Assert.Equal("import", body.GetProperty("mode").GetString());
		Assert.Equal("add", body.GetProperty("importMode").GetString());
		Assert.Equal(1, body.GetProperty("created").GetInt32());
		Assert.Equal(110, await StockAsync(ctx, s));                 // 100 + 10, no 10

		// Movimiento vía InventoryMovementService: IN (no ADJUST), con su línea y el snapshot del factor
		var mov = await ctx.InventoryMovements.SingleAsync();
		Assert.Equal(InventoryMovementType.IN, mov.Type);
		Assert.Equal("STOCK_IMPORT", mov.ReferenceType);
		Assert.Equal(s.Wh.Id, mov.WarehouseId);
		var line = await ctx.InventoryMovementLines.SingleAsync(l => l.MovementId == mov.Id);
		Assert.Equal(10, line.Quantity);
		Assert.Equal(s.Pp.Id, line.ProductPresentationId);
		Assert.Equal(3.785m, line.ConversionFactor);                 // BrandPresentation.Content
		Assert.Null(line.UnitCost);
	}

	[Fact]
	public async Task Add_NoAlteraElCostoVigente() {
		// La razón del modo: el cliente metía la carga inicial como OC falsas y le movía
		// LastPurchaseCost (de donde salen sus precios). El IN del import no lo toca.
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx, stock: 100);

		await Controller(ctx).ImportStock(File(10), preview: false, mode: "add");

		var costs = await ctx.ProductCosts.Where(c => c.ProductPresentationId == s.Pp.Id).ToListAsync();
		var current = Assert.Single(costs);                          // ninguna versión nueva
		Assert.Equal(50000m, current.LastPurchaseCost);
		Assert.Equal(48000m, current.StandardCost);
		Assert.Equal(new DateTime(2026, 9, 3), current.LastPurchaseDate);
	}

	[Fact]
	public async Task Add_StockCero_QuedaConLaCantidad() {
		// (El caso "sin InventoryItem" lo crea el servicio con RowVersion generada por SQL Server;
		// el proveedor in-memory no genera rowversion, así que aquí se parte de un ítem en 0.)
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx, stock: 0);

		var body = Body(await Controller(ctx).ImportStock(File(25), preview: false, mode: "add"));
		Assert.True(body.TryGetProperty("created", out var created), body.GetRawText());
		Assert.Equal(1, created.GetInt32());

		Assert.Equal(25, await StockAsync(ctx, s));
	}

	[Fact]
	public async Task Add_CantidadNegativa_EsErrorDeFila_YNoSeAplica() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx, stock: 100);

		var preview = Body(await Controller(ctx).ImportStock(File(-5), preview: true, mode: "add"));
		Assert.Equal(0, preview.GetProperty("validRows").GetInt32());
		Assert.Equal(1, preview.GetProperty("errorRows").GetInt32());
		var err = preview.GetProperty("rows")[0];
		Assert.False(err.GetProperty("success").GetBoolean());
		Assert.Contains("Sumar a lo existente", err.GetProperty("error").GetString());

		var import = Body(await Controller(ctx).ImportStock(File(-5), preview: false, mode: "add"));
		Assert.Equal(0, import.GetProperty("created").GetInt32());
		Assert.Equal(1, import.GetProperty("failed").GetInt32());
		Assert.Equal(100, await StockAsync(ctx, s));                 // intacto
		Assert.Empty(await ctx.InventoryMovements.ToListAsync());
	}

	[Fact]
	public async Task Add_CantidadVacia_SeIgnoraSinError() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx, stock: 100);

		var preview = Body(await Controller(ctx).ImportStock(File(null), preview: true, mode: "add"));
		Assert.Equal(0, preview.GetProperty("validRows").GetInt32());
		Assert.Equal(0, preview.GetProperty("errorRows").GetInt32());
		Assert.Equal(1, preview.GetProperty("skipped").GetInt32());

		await Controller(ctx).ImportStock(File(null), preview: false, mode: "add");
		Assert.Equal(100, await StockAsync(ctx, s));
		Assert.Empty(await ctx.InventoryMovements.ToListAsync());
	}

	[Fact]
	public async Task Add_MayusculasYEspacios_SeAceptan() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx, stock: 100);
		await Controller(ctx).ImportStock(File(1), preview: false, mode: " ADD ");
		Assert.Equal(101, await StockAsync(ctx, s));
	}

	// ─────────────────────────────────────────────
	// Modo target (default) — compatibilidad
	// ─────────────────────────────────────────────

	[Fact]
	public async Task SinModo_SeComportaComoTarget_AjustaLaDiferencia() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx, stock: 100);

		var preview = Body(await Controller(ctx).ImportStock(File(10), preview: true));
		Assert.Equal("target", preview.GetProperty("importMode").GetString());
		Assert.Equal(-90, preview.GetProperty("preview")[0].GetProperty("delta").GetDecimal());
		Assert.Equal(1, preview.GetProperty("decreases").GetInt32());
		Assert.Equal(90, preview.GetProperty("totalDecrease").GetDecimal());

		await Controller(ctx).ImportStock(File(10), preview: false);
		Assert.Equal(10, await StockAsync(ctx, s));
		var mov = await ctx.InventoryMovements.SingleAsync();
		Assert.Equal(InventoryMovementType.ADJUST, mov.Type);
		Assert.Equal(-90, (await ctx.InventoryMovementLines.SingleAsync()).Quantity);
	}

	[Fact]
	public async Task Target_Explicito_EquivaleAlDefault() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx, stock: 100);
		await Controller(ctx).ImportStock(File(10), preview: false, mode: "target");
		Assert.Equal(10, await StockAsync(ctx, s));
	}

	[Fact]
	public async Task Target_CantidadIgualAlStock_SinCambios() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx, stock: 100);
		var body = Body(await Controller(ctx).ImportStock(File(100), preview: false));
		Assert.Equal(0, body.GetProperty("created").GetInt32());
		Assert.Equal(1, body.GetProperty("unchanged").GetInt32());
		Assert.Equal(100, await StockAsync(ctx, s));
		Assert.Empty(await ctx.InventoryMovements.ToListAsync());
	}

	[Fact]
	public async Task ModoInvalido_400() {
		using var ctx = CreateContext();
		await SeedAsync(ctx);
		var result = await Controller(ctx).ImportStock(File(10), preview: true, mode: "replace");
		Assert.IsType<BadRequestObjectResult>(result);
		Assert.Contains("Modo de importación inválido", Body(result).GetProperty("error").GetString());
	}

	// ── Oct 2026: un archivo que no es .xlsx (un .xls, un .csv renombrado o un archivo
	// dañado) respondía 500 sin explicación; ahora es 400 con un motivo claro. ──

	[Fact]
	public async Task Archivo_que_no_es_xlsx_responde_400_con_motivo_claro() {
		using var ctx = CreateContext();
		await SeedAsync(ctx);
		var ms = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("Codigo;Cantidad\nROB-0001;10"));
		IFormFile csvRenombrado = new FormFile(ms, 0, ms.Length, "file", "existencias.xlsx");

		var result = await Controller(ctx).ImportStock(csvRenombrado, preview: true, mode: "add");

		Assert.IsType<BadRequestObjectResult>(result);
		Assert.Equal(ExcelUpload.InvalidFileMessage, Body(result).GetProperty("error").GetString());
	}

	[Fact]
	public void ExcelUpload_TryOpen_devuelve_null_si_no_es_xlsx_y_el_libro_si_lo_es() {
		using (var basura = new MemoryStream(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 1, 2, 3 })) // firma de un .xls
			Assert.Null(ExcelUpload.TryOpen(basura));

		using var valido = new MemoryStream();
		using (var wb = new XLWorkbook()) {
			wb.AddWorksheet("Hoja1").Cell(1, 1).Value = "ok";
			wb.SaveAs(valido);
		}
		valido.Position = 0;
		using var abierto = ExcelUpload.TryOpen(valido);
		Assert.NotNull(abierto);
		Assert.Equal("ok", abierto!.Worksheet("Hoja1").Cell(1, 1).GetString());
	}

	// ─────────────────────────────────────────────
	// Solo la plantilla (oct 2026)
	// ─────────────────────────────────────────────

	/// <summary>El Excel que exporta la grilla de Existencias: misma hoja y mismos títulos en A-F,
	/// pero en G va «Mínimo (editable)». Antes el import lo aceptaba y registraba el mínimo como
	/// costo de compra.</summary>
	private static IFormFile ArchivoExportadoDeExistencias(decimal cantidad, decimal minimo) {
		var wb = new XLWorkbook();
		var ws = wb.Worksheets.Add("Existencias");
		string[] titulos = { "Código", "Producto", "Marca", "Presentación", "Bodega", "Cantidad", "Mínimo (editable)", "Máximo (editable)", "Últ. Actualización" };
		for (int i = 0; i < titulos.Length; i++) ws.Cell(1, i + 1).Value = titulos[i];
		ws.Cell(2, 1).Value = "ROB-0001"; ws.Cell(2, 2).Value = "MASILLA ROBERLO"; ws.Cell(2, 3).Value = "ROBERLO";
		ws.Cell(2, 4).Value = "GALON 3,785 lt"; ws.Cell(2, 5).Value = "PRINCIPAL"; ws.Cell(2, 6).Value = cantidad;
		ws.Cell(2, 7).Value = minimo; ws.Cell(2, 8).Value = 0; ws.Cell(2, 9).Value = "07/10/2026 10:25";
		var ms = new MemoryStream();
		wb.SaveAs(ms);
		ms.Position = 0;
		return new FormFile(ms, 0, ms.Length, "file", "existencias.xlsx");
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public async Task ExcelExportadoDeExistencias_SeRechaza_SinTocarStockNiCostos(bool preview) {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx, stock: 100);

		var result = await Controller(ctx).ImportStock(ArchivoExportadoDeExistencias(cantidad: 120, minimo: 25), preview: preview, mode: "target");

		Assert.IsType<BadRequestObjectResult>(result);
		Assert.Equal(StockTemplateBuilder.NotTemplateMessage, Body(result).GetProperty("error").GetString());
		Assert.Equal(100m, await StockAsync(ctx, s));
		Assert.Empty(await ctx.InventoryMovements.ToListAsync());
		var costos = await ctx.ProductCosts.Where(c => c.ProductPresentationId == s.Pp.Id).ToListAsync();
		var vigente = Assert.Single(costos);
		Assert.Equal(48000m, vigente.StandardCost);
		Assert.Equal(50000m, vigente.LastPurchaseCost);
	}

	[Fact]
	public async Task ArchivoSinFilaDeTitulosDeLaPlantilla_SeRechaza() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx, stock: 100);
		var wb = new XLWorkbook();
		var ws = wb.Worksheets.Add("Existencias");
		ws.Cell(1, 1).Value = "ROB-0001"; ws.Cell(1, 4).Value = "GALON 3,785 lt"; ws.Cell(1, 5).Value = "PRINCIPAL"; ws.Cell(1, 6).Value = 120;
		var ms = new MemoryStream();
		wb.SaveAs(ms);
		ms.Position = 0;

		var result = await Controller(ctx).ImportStock(new FormFile(ms, 0, ms.Length, "file", "existencias.xlsx"), preview: false, mode: "target");

		Assert.IsType<BadRequestObjectResult>(result);
		Assert.Equal(StockTemplateBuilder.NotTemplateMessage, Body(result).GetProperty("error").GetString());
		Assert.Equal(100m, await StockAsync(ctx, s));
	}

	[Fact]
	public async Task PlantillaAnteriorMultimarca_ConTitulosEnFila1YSeparadores_SigueCargando() {
		using var ctx = CreateContext();
		var s = await SeedAsync(ctx, stock: 100);
		var wb = new XLWorkbook();
		var ws = wb.Worksheets.Add("Existencias");
		for (int i = 0; i < StockTemplateBuilder.Headers.Length; i++) ws.Cell(1, i + 1).Value = StockTemplateBuilder.Headers[i];
		ws.Cell(2, 1).Value = StockTemplateBuilder.SeparatorPrefix + " ROBERLO";
		ws.Cell(3, 1).Value = "ROB-0001"; ws.Cell(3, 4).Value = "GALON 3,785 lt"; ws.Cell(3, 5).Value = "PRINCIPAL"; ws.Cell(3, 6).Value = 120;
		var ms = new MemoryStream();
		wb.SaveAs(ms);
		ms.Position = 0;

		var body = Body(await Controller(ctx).ImportStock(new FormFile(ms, 0, ms.Length, "file", "existencias.xlsx"), preview: false, mode: "target"));

		Assert.Equal(1, body.GetProperty("created").GetInt32());
		Assert.Equal(120m, await StockAsync(ctx, s));
	}

	[Fact]
	public void PlantillaGenerada_TraeLosTitulosQueElImportExige() {
		var bytes = StockTemplateBuilder.Build(new StockTemplateInput(
			new[] { "PRINCIPAL" },
			new[] { new StockPresentationRef("ROB-0001", "MASILLA ROBERLO", "ROBERLO", "GALON 3,785 lt") },
			"ROBERLO"));
		using var wb = new XLWorkbook(new MemoryStream(bytes));
		var ws = wb.Worksheet(StockTemplateBuilder.StockSheetName);
		Assert.True(StockTemplateBuilder.HasTemplateHeaders(ws.Row(StockTemplateBuilder.HeaderRow)));
	}
}
