using System;
using System.Collections.Generic;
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
using Nemedi.CRM.Domain.Services;
using Nemedi.CRM.Infrastructure.Data;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Bloque 2 (sep 2026) — plantilla de existencias filtrada por marca:
///  · brandId obligatorio (400), marca inexistente (404), marca sin presentaciones (400).
///  · El Excel sale con la marca en la fila 1, títulos en la fila 2, SIN separadores,
///    columnas A-D bloqueadas, AutoFiltro y nombre existencias_{Marca}_{yyyyMMdd}.xlsx.
///  · El import sigue leyendo tanto el layout nuevo como el anterior (títulos en fila 1).
/// </summary>
public class StockTemplateBrandTests {
	private const string Tenant = "T-STB";

	private static ApplicationDbContext CreateContext() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseInMemoryDatabase(Guid.NewGuid().ToString())
				.Options;
		return new ApplicationDbContext(options, new FakeTenantService(Tenant));
	}

	private sealed class FakeEnv : IWebHostEnvironment {
		public string EnvironmentName { get; set; } = "Test";
		public string ApplicationName { get; set; } = "Api.Tests";
		public string WebRootPath { get; set; } = "";
		public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
		public string ContentRootPath { get; set; } = "";
		public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
	}

	private static InventoryMovementsController Controller(ApplicationDbContext ctx) {
		// Los flujos probados aquí (plantilla + import en modo preview) no llegan a los servicios.
		var c = new InventoryMovementsController(ctx, null!, null!, NullLogger<InventoryMovementsController>.Instance, new FakeEnv());
		var identity = new ClaimsIdentity(new[] { new Claim("tenant_id", Tenant), new Claim(ClaimTypes.Email, "t@t.com") }, "Test");
		c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
		return c;
	}

	private static JsonElement Body(IActionResult result) {
		var obj = Assert.IsAssignableFrom<ObjectResult>(result);
		return JsonSerializer.SerializeToElement(obj.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
	}

	/// <summary>Dos marcas: TONNER (2 productos, 3 presentaciones) y PINTUCO (1 producto,
	/// 1 presentación); una marca VACIA sin productos; una sola bodega activa.</summary>
	private static async Task<(Brand tonner, Brand pintuco, Brand vacia, Warehouse wh)> SeedAsync(ApplicationDbContext ctx) {
		var tonner = new Brand { TenantId = Tenant, Code = "TON", Name = "TONNER", IsActive = true };
		var pintuco = new Brand { TenantId = Tenant, Code = "PIN", Name = "PINTUCO", IsActive = true };
		var vacia = new Brand { TenantId = Tenant, Code = "VAC", Name = "VACIA", IsActive = true };
		var wh = new Warehouse { TenantId = Tenant, Code = "PRI", Name = "PRINCIPAL", IsActive = true };

		var t1 = new Product { TenantId = Tenant, Code = "TON-0001", Name = "VINILO TONNER", BrandId = tonner.Id, IsActive = true };
		var t2 = new Product { TenantId = Tenant, Code = "TON-0002", Name = "ESMALTE TONNER", BrandId = tonner.Id, IsActive = true };
		var p1 = new Product { TenantId = Tenant, Code = "PIN-0001", Name = "MASILLA PINTUCO", BrandId = pintuco.Id, IsActive = true };

		var bpGal = new BrandPresentation { TenantId = Tenant, BrandId = tonner.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 3.785m, DisplayName = "GALON 3,785 lt" };
		var bpCua = new BrandPresentation { TenantId = Tenant, BrandId = tonner.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 0.9m, DisplayName = "CUARTO 0,9 lt" };
		var bpKg = new BrandPresentation { TenantId = Tenant, BrandId = pintuco.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 1.1m, DisplayName = "CUARTO 1,1 kg" };

		ctx.Brands.AddRange(tonner, pintuco, vacia);
		ctx.Warehouses.Add(wh);
		ctx.Products.AddRange(t1, t2, p1);
		ctx.BrandPresentations.AddRange(bpGal, bpCua, bpKg);
		ctx.ProductPresentations.AddRange(
			new ProductPresentation { TenantId = Tenant, ProductId = t1.Id, BrandPresentationId = bpGal.Id, Sku = "T1-GAL", IsActive = true },
			new ProductPresentation { TenantId = Tenant, ProductId = t1.Id, BrandPresentationId = bpCua.Id, Sku = "T1-CUA", IsActive = true },
			new ProductPresentation { TenantId = Tenant, ProductId = t2.Id, BrandPresentationId = bpGal.Id, Sku = "T2-GAL", IsActive = true },
			new ProductPresentation { TenantId = Tenant, ProductId = p1.Id, BrandPresentationId = bpKg.Id, Sku = "P1-KG", IsActive = true });
		await ctx.SaveChangesAsync();
		return (tonner, pintuco, vacia, wh);
	}

	private static XLWorkbook Open(byte[] bytes) => new(new MemoryStream(bytes));

	// ─────────────────────────────────────────────
	// Builder
	// ─────────────────────────────────────────────

	[Fact]
	public void Builder_Layout_MarcaEnFila1_TitulosEnFila2_SinSeparadores() {
		var input = new StockTemplateInput(
			new List<string> { "PRINCIPAL" },
			new List<StockPresentationRef> {
				new("TON-0001", "VINILO TONNER", "TONNER", "GALON 3,785 lt"),
				new("TON-0001", "VINILO TONNER", "TONNER", "CUARTO 0,9 lt"),
				new("TON-0002", "ESMALTE TONNER", "TONNER", "GALON 3,785 lt"),
			},
			"TONNER");

		using var wb = Open(StockTemplateBuilder.Build(input));
		var ws = wb.Worksheet(StockTemplateBuilder.StockSheetName);

		Assert.Equal("Marca: TONNER", ws.Cell(1, 1).GetString());
		Assert.True(ws.Cell(1, 1).IsMerged());
		Assert.Equal("Código", ws.Cell(StockTemplateBuilder.HeaderRow, 1).GetString());
		Assert.Equal("Costo Unitario", ws.Cell(StockTemplateBuilder.HeaderRow, 7).GetString());

		// 3 filas de datos a partir de la 3, ninguna separadora
		var dataRows = ws.RowsUsed().Where(r => r.RowNumber() > StockTemplateBuilder.HeaderRow).ToList();
		Assert.Equal(3, dataRows.Count);
		Assert.DoesNotContain(dataRows, r => r.Cell(1).GetString().StartsWith(StockTemplateBuilder.SeparatorPrefix));
		Assert.Equal("TON-0001", ws.Cell(3, 1).GetString());
		Assert.Equal("TONNER", ws.Cell(3, 3).GetString());
		Assert.Equal("PRINCIPAL", ws.Cell(3, 5).GetString()); // bodega única pre-llenada

		// A-D bloqueadas, E-G editables; fila de títulos congelada; AutoFiltro activo; hoja protegida
		Assert.True(ws.Cell(3, 1).Style.Protection.Locked);
		Assert.True(ws.Cell(5, 4).Style.Protection.Locked);
		Assert.False(ws.Cell(3, 5).Style.Protection.Locked);
		Assert.False(ws.Cell(5, 7).Style.Protection.Locked);
		Assert.Equal(StockTemplateBuilder.HeaderRow, ws.SheetView.SplitRow);
		Assert.True(ws.AutoFilter.IsEnabled);
		Assert.Equal(StockTemplateBuilder.HeaderRow, ws.AutoFilter.Range.FirstRow().RowNumber());
		Assert.True(ws.Protection.IsProtected);
	}

	[Fact]
	public void Builder_VariasBodegas_DesplegableEnColumnaE() {
		var input = new StockTemplateInput(
			new List<string> { "LABORATORIO", "PRINCIPAL" },
			new List<StockPresentationRef> { new("TON-0001", "VINILO TONNER", "TONNER", "GALON 3,785 lt") },
			"TONNER");
		using var wb = Open(StockTemplateBuilder.Build(input));
		var ws = wb.Worksheet(StockTemplateBuilder.StockSheetName);
		Assert.True(string.IsNullOrEmpty(ws.Cell(3, 5).GetString()));
		Assert.True(wb.Worksheet(StockTemplateBuilder.DataSheetName).Visibility == XLWorksheetVisibility.Hidden);
		Assert.Contains(ws.DataValidations, dv => dv.AllowedValues == XLAllowedValues.List && dv.Value.Contains(StockTemplateBuilder.WarehousesRangeName));
	}

	[Fact]
	public void Builder_SinPresentaciones_ErrorClaro() {
		var input = new StockTemplateInput(new List<string> { "PRINCIPAL" }, new List<StockPresentationRef>(), "VACIA");
		var ex = Assert.Throws<InvalidOperationException>(() => StockTemplateBuilder.Build(input));
		Assert.Contains("VACIA", ex.Message);
	}

	[Theory]
	[InlineData("TONNER", "existencias_TONNER_20260902.xlsx")]
	[InlineData("Pinturas Demo / Sur", "existencias_Pinturas_Demo___Sur_20260902.xlsx")]
	[InlineData("  ", "existencias_marca_20260902.xlsx")]
	public void FileName_SinCaracteresInvalidosNiEspacios(string brand, string expected) {
		Assert.Equal(expected, StockTemplateBuilder.FileName(brand, new DateTime(2026, 9, 2)));
	}

	// ─────────────────────────────────────────────
	// Endpoint stock/template?brandId=
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Template_SinMarca_400() {
		using var ctx = CreateContext();
		await SeedAsync(ctx);
		var result = await Controller(ctx).DownloadStockTemplate(Guid.Empty);
		Assert.IsType<BadRequestObjectResult>(result);
		Assert.Equal("Debe seleccionar una marca", Body(result).GetProperty("error").GetString());
	}

	[Fact]
	public async Task Template_MarcaInexistente_404() {
		using var ctx = CreateContext();
		await SeedAsync(ctx);
		var result = await Controller(ctx).DownloadStockTemplate(Guid.NewGuid());
		Assert.IsType<NotFoundObjectResult>(result);
	}

	[Fact]
	public async Task Template_MarcaDeOtroTenant_404() {
		using var ctx = CreateContext();
		await SeedAsync(ctx);
		var ajena = new Brand { TenantId = "OTRO", Code = "AJE", Name = "AJENA", IsActive = true };
		ctx.Brands.Add(ajena);
		await ctx.SaveChangesAsync();
		var result = await Controller(ctx).DownloadStockTemplate(ajena.Id);
		Assert.IsType<NotFoundObjectResult>(result);
	}

	[Fact]
	public async Task Template_MarcaSinProductos_400() {
		using var ctx = CreateContext();
		var (_, _, vacia, _) = await SeedAsync(ctx);
		var result = await Controller(ctx).DownloadStockTemplate(vacia.Id);
		Assert.IsType<BadRequestObjectResult>(result);
		Assert.Contains("VACIA", Body(result).GetProperty("error").GetString());
	}

	[Fact]
	public async Task Template_SoloProductosDeLaMarca_NombreConMarcaYFecha() {
		using var ctx = CreateContext();
		var (tonner, _, _, _) = await SeedAsync(ctx);

		var result = await Controller(ctx).DownloadStockTemplate(tonner.Id);
		var file = Assert.IsType<FileContentResult>(result);
		Assert.StartsWith("existencias_TONNER_", file.FileDownloadName);
		Assert.EndsWith(".xlsx", file.FileDownloadName);

		using var wb = Open(file.FileContents);
		var ws = wb.Worksheet(StockTemplateBuilder.StockSheetName);
		var codes = ws.RowsUsed().Where(r => r.RowNumber() > StockTemplateBuilder.HeaderRow).Select(r => r.Cell(1).GetString()).ToList();
		Assert.Equal(3, codes.Count);
		Assert.All(codes, c => Assert.StartsWith("TON-", c));
		Assert.DoesNotContain(codes, c => c.StartsWith("PIN-"));
		Assert.Equal("Marca: TONNER", ws.Cell(1, 1).GetString());
		// Orden Producto → Presentación
		Assert.Equal(new[] { "ESMALTE TONNER", "VINILO TONNER", "VINILO TONNER" },
			ws.RowsUsed().Where(r => r.RowNumber() > StockTemplateBuilder.HeaderRow).Select(r => r.Cell(2).GetString()).ToArray());
	}

	// ─────────────────────────────────────────────
	// Import: lee el layout nuevo (títulos en fila 2) y el anterior (títulos en fila 1)
	// ─────────────────────────────────────────────

	private static IFormFile ToFormFile(XLWorkbook wb) {
		var ms = new MemoryStream();
		wb.SaveAs(ms);
		ms.Position = 0;
		return new FormFile(ms, 0, ms.Length, "file", "existencias.xlsx");
	}

	[Fact]
	public async Task Import_LayoutPorMarca_LeeFilasDespuesDeLaFilaDeTitulos() {
		using var ctx = CreateContext();
		var (tonner, _, _, _) = await SeedAsync(ctx);
		var controller = Controller(ctx);

		var file = Assert.IsType<FileContentResult>(await controller.DownloadStockTemplate(tonner.Id));
		using var wb = Open(file.FileContents);
		var ws = wb.Worksheet(StockTemplateBuilder.StockSheetName);
		ws.Cell(3, 6).Value = 10; // primera fila de datos: cantidad objetivo
		ws.Cell(4, 6).Value = 5;

		var preview = Body(await controller.ImportStock(ToFormFile(wb), preview: true));
		Assert.Equal("preview", preview.GetProperty("mode").GetString());
		Assert.Equal(2, preview.GetProperty("validRows").GetInt32());
		Assert.Equal(0, preview.GetProperty("errorRows").GetInt32()); // ni "Marca: TONNER" ni "Código" se leyeron como productos
		Assert.Equal(1, preview.GetProperty("skipped").GetInt32());   // la 3ª fila sin cantidad
	}

	[Fact]
	public async Task Import_LayoutAnterior_TitulosEnFila1_YSeparadores_SigueCargando() {
		using var ctx = CreateContext();
		await SeedAsync(ctx);
		var controller = Controller(ctx);

		using var wb = new XLWorkbook();
		var ws = wb.Worksheets.Add(StockTemplateBuilder.StockSheetName);
		string[] headers = { "Código", "Producto", "Marca", "Presentación", "Bodega", "Cantidad", "Costo Unitario" };
		for (int i = 0; i < headers.Length; i++) ws.Cell(1, i + 1).Value = headers[i];
		ws.Cell(2, 1).Value = $"{StockTemplateBuilder.SeparatorPrefix} TONNER {StockTemplateBuilder.SeparatorPrefix}";
		ws.Cell(3, 1).Value = "TON-0001"; ws.Cell(3, 4).Value = "GALON 3,785 lt"; ws.Cell(3, 5).Value = "PRINCIPAL"; ws.Cell(3, 6).Value = 7;

		var preview = Body(await controller.ImportStock(ToFormFile(wb), preview: true));
		Assert.Equal(1, preview.GetProperty("validRows").GetInt32());
		Assert.Equal(0, preview.GetProperty("errorRows").GetInt32());
	}
}
