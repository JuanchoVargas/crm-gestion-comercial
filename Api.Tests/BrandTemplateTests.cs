using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Controllers.Admin;
using Nemedi.CRM.Api.Infrastructure.Excel;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Infrastructure.Data.Services;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Sprint 1 — Bloque C: generador de plantilla Excel por marca + import.
///  · Las validaciones (DataValidation) quedan en el XML de la hoja.
///  · El subgrupo depende del grupo (rangos con nombre + INDIRECT).
///  · Marca sin parametrizar → error claro (no un Excel vacío).
/// </summary>
public class BrandTemplateTests {
	private const string Tenant = "T-C1";

	private static BrandTemplateInput SampleInput() => new(
		Guid.NewGuid(), "TON", "TONNER",
		Groups: new List<string> { "VINILOS", "ESMALTES AGUA" },
		SubgroupsByGroup: new Dictionary<string, IReadOnlyList<string>> {
			["VINILOS"] = new List<string> { "EXTERIOR", "VINILO T1" },
			["ESMALTES AGUA"] = new List<string> { "BRILLANTE" },
		},
		Presentations: new List<string> { "GALON 3,785 lt", "CUÑETE 18,925 lt" });

	// ─────────────────────────────────────────────
	// Generación
	// ─────────────────────────────────────────────

	[Fact]
	public void Build_MarcaSinGrupos_Lanza() {
		var input = SampleInput() with { Groups = new List<string>() };
		var ex = Assert.Throws<InvalidOperationException>(() => BrandProductTemplateBuilder.Build(input));
		Assert.Contains("GRUPOS", ex.Message);
		Assert.Contains("wizard", ex.Message, StringComparison.OrdinalIgnoreCase);
	}

	[Fact]
	public void Build_MarcaSinPresentaciones_Lanza() {
		var input = SampleInput() with { Presentations = new List<string>() };
		var ex = Assert.Throws<InvalidOperationException>(() => BrandProductTemplateBuilder.Build(input));
		Assert.Contains("PRESENTACIONES", ex.Message);
	}

	[Fact]
	public void Build_ValidacionesPresentesEnElXml() {
		var bytes = BrandProductTemplateBuilder.Build(SampleInput());
		using var wb = new XLWorkbook(new MemoryStream(bytes));

		var ws = wb.Worksheet(BrandProductTemplateBuilder.ProductsSheetName);
		var dvs = ws.DataValidations.ToList();

		var listValues = dvs
			.Where(dv => dv.AllowedValues == XLAllowedValues.List)
			.Select(dv => dv.Value)
			.ToList();
		Assert.Equal(3, listValues.Count);
		Assert.Contains(listValues, v => v.Contains(BrandProductTemplateBuilder.GroupsRangeName));
		Assert.Contains(listValues, v => v.Contains(BrandProductTemplateBuilder.PresentationsRangeName));
		// Dependencia grupo→subgrupo vía INDIRECT
		Assert.Contains(listValues, v => v.Contains("INDIRECT"));

		// Decimales >= 0 cubriendo PC (col F) y PVP fabricante (col G).
		// ClosedXML puede consolidar validaciones idénticas en una con varios
		// rangos, así que se verifica COBERTURA de columnas, no el conteo.
		var decimalCols = dvs
			.Where(dv => dv.AllowedValues == XLAllowedValues.Decimal)
			.SelectMany(dv => dv.Ranges)
			.SelectMany(r => Enumerable.Range(
				r.RangeAddress.FirstAddress.ColumnNumber,
				r.RangeAddress.LastAddress.ColumnNumber - r.RangeAddress.FirstAddress.ColumnNumber + 1))
			.ToHashSet();
		Assert.Contains(6, decimalCols);
		Assert.Contains(7, decimalCols);
	}

	[Fact]
	public void Build_DependenciaGrupoSubgrupo_RangosPorGrupo() {
		var bytes = BrandProductTemplateBuilder.Build(SampleInput());
		using var wb = new XLWorkbook(new MemoryStream(bytes));

		// Rangos con nombre: Grupos, Presentaciones y uno por grupo
		Assert.True(wb.NamedRanges.TryGetValue(BrandProductTemplateBuilder.GroupsRangeName, out _));
		Assert.True(wb.NamedRanges.TryGetValue(BrandProductTemplateBuilder.PresentationsRangeName, out _));
		Assert.True(wb.NamedRanges.TryGetValue("G_VINILOS", out var vinilos));
		Assert.True(wb.NamedRanges.TryGetValue("G_ESMALTES_AGUA", out var esmaltes));

		// Cada rango contiene SOLO los subgrupos de su grupo
		var vals = vinilos!.Ranges.First().Cells().Select(c => c.GetString()).Where(s => s != "").ToList();
		Assert.Equal(new[] { "EXTERIOR", "VINILO T1" }, vals);
		var vals2 = esmaltes!.Ranges.First().Cells().Select(c => c.GetString()).Where(s => s != "").ToList();
		Assert.Equal(new[] { "BRILLANTE" }, vals2);

		// La fórmula del subgrupo reproduce el nombre del rango (espacio → _)
		var formula = BrandProductTemplateBuilder.BuildSubgroupFormula(new[] { "ESMALTES AGUA" });
		Assert.Contains("INDIRECT", formula);
		Assert.Contains("SUBSTITUTE", formula);
	}

	[Fact]
	public void GroupRangeName_SanitizaIgualQueLaFormula() {
		// El nombre del rango y lo que INDIRECT computa desde la celda deben coincidir
		Assert.Equal("G_ESMALTES_AGUA", BrandProductTemplateBuilder.GroupRangeName("ESMALTES AGUA"));
		Assert.Equal("G_VINILOS", BrandProductTemplateBuilder.GroupRangeName("VINILOS"));
		Assert.Equal("G_TIPO_3_EN_1", BrandProductTemplateBuilder.GroupRangeName("TIPO 3 EN 1"));
	}

	[Fact]
	public void Build_HojaListas_IdentificaLaMarca() {
		var input = SampleInput();
		var bytes = BrandProductTemplateBuilder.Build(input);
		using var wb = new XLWorkbook(new MemoryStream(bytes));
		var listas = wb.Worksheet(BrandProductTemplateBuilder.ListsSheetName);
		Assert.Equal("BrandId", listas.Cell(1, 1).GetString());
		Assert.Equal(input.BrandId.ToString(), listas.Cell(1, 2).GetString());
		Assert.Equal(XLWorksheetVisibility.Hidden, listas.Visibility);
	}

	// ─────────────────────────────────────────────
	// Import (end-to-end con EF in-memory)
	// ─────────────────────────────────────────────

	private static ApplicationDbContext CreateContext() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseInMemoryDatabase(Guid.NewGuid().ToString())
				.Options;
		return new ApplicationDbContext(options, new FakeTenantService(Tenant));
	}

	private static ProductsAdminController CreateController(ApplicationDbContext ctx) {
		var controller = new ProductsAdminController(ctx, new FakeTenantService(Tenant),
			new SkuGeneratorService(ctx), new CostResolutionService(ctx));
		var identity = new ClaimsIdentity(new[] {
			new Claim("tenant_id", Tenant),
			new Claim(ClaimTypes.Email, "vendedor@demo.example.com")
		}, "Test");
		controller.ControllerContext = new ControllerContext {
			HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
		};
		return controller;
	}

	private static async Task<(Brand brand, BrandPresentation bp)> SeedBrandAsync(ApplicationDbContext ctx, decimal? margin = 40) {
		var brand = new Brand { TenantId = Tenant, Code = "TON", Name = "TONNER", ShortCode = "01", PricingMode = PricingMode.COST_MARGIN, DefaultMarginPct = margin };
		var group = new ProductGroup { TenantId = Tenant, Name = "VINILOS", ShortCode = "01" };
		var sub = new ProductSubgroup { TenantId = Tenant, Name = "EXTERIOR", ShortCode = "001", ProductGroupId = group.Id };
		var pres = new Presentation { TenantId = Tenant, Name = "GALON 3,785 lt", ShortCode = "02" };
		var uom = new UnitOfMeasure { TenantId = Tenant, Name = "LITROS", Abbreviation = "lt", ShortCode = "01" };
		var bp = new BrandPresentation { TenantId = Tenant, BrandId = brand.Id, PresentationId = pres.Id, UnitOfMeasureId = uom.Id, Content = 3.785m, DisplayName = "GALON 3,785 lt", IsActive = true };
		ctx.AddRange(brand, group, sub, pres, uom, bp,
			new BrandGroup { TenantId = Tenant, BrandId = brand.Id, ProductGroupId = group.Id },
			new BrandSubgroup { TenantId = Tenant, BrandId = brand.Id, ProductSubgroupId = sub.Id });
		await ctx.SaveChangesAsync();
		return (brand, bp);
	}

	private static XLWorkbook FillTemplate(Guid brandId, params (string grupo, string sub, string pres, string nombre, decimal pc, decimal? pvp)[] filas) {
		var input = new BrandTemplateInput(brandId, "TON", "TONNER",
			new List<string> { "VINILOS" },
			new Dictionary<string, IReadOnlyList<string>> { ["VINILOS"] = new List<string> { "EXTERIOR" } },
			new List<string> { "GALON 3,785 lt" });
		var wb = new XLWorkbook(new MemoryStream(BrandProductTemplateBuilder.Build(input)));
		var ws = wb.Worksheet(BrandProductTemplateBuilder.ProductsSheetName);
		for (int i = 0; i < filas.Length; i++) {
			var (grupo, sub, pres, nombre, pc, pvp) = filas[i];
			ws.Cell(i + 2, 1).Value = grupo; ws.Cell(i + 2, 2).Value = sub; ws.Cell(i + 2, 3).Value = pres;
			ws.Cell(i + 2, 4).Value = nombre; ws.Cell(i + 2, 6).Value = pc;
			if (pvp.HasValue) ws.Cell(i + 2, 7).Value = pvp.Value;
		}
		return wb;
	}

	[Fact]
	public async Task Import_PlantillaDeMarca_CreaProductoConSkuYCosto() {
		using var ctx = CreateContext();
		var (brand, _) = await SeedBrandAsync(ctx);
		var controller = CreateController(ctx);

		using var wb = FillTemplate(brand.Id,
			("VINILOS", "EXTERIOR", "GALON 3,785 lt", "VINILO BLANCO IMPORT", 100000m, null));

		var res = await controller.ImportBrandProductsAsync(wb, Tenant, "test@import", preview: false, format: null);
		Assert.IsType<OkObjectResult>(res);

		var product = Assert.Single(ctx.Products.ToList());
		Assert.Equal("VINILO BLANCO IMPORT", product.Name);
		Assert.Equal("TON-0001", product.Code);
		Assert.Equal(brand.Id, product.BrandId);
		var pp = Assert.Single(ctx.ProductPresentations.ToList());
		Assert.Equal("0101001-0001-02", pp.Sku);          // SKU generado server-side
		var cost = Assert.Single(ctx.ProductCosts.ToList());
		Assert.Equal(100000m, cost.StandardCost);
		Assert.Equal(166666.67m, cost.SuggestedRetailPrice); // margen 40% sobre venta: 100.000/0,6
	}

	[Fact]
	public async Task Import_RechazaGrupoNoParametrizado_PorFila() {
		using var ctx = CreateContext();
		var (brand, _) = await SeedBrandAsync(ctx);
		// Grupo existente pero NO asociado a la marca
		ctx.Add(new ProductGroup { TenantId = Tenant, Name = "AJENO", ShortCode = "09" });
		await ctx.SaveChangesAsync();
		var controller = CreateController(ctx);

		using var wb = FillTemplate(brand.Id,
			("AJENO", "", "GALON 3,785 lt", "PRODUCTO MALO", 1000m, 2000m),
			("VINILOS", "EXTERIOR", "GALON 3,785 lt", "PRODUCTO BUENO", 1000m, 2000m));

		var res = await controller.ImportBrandProductsAsync(wb, Tenant, "test@import", preview: false, format: null);
		Assert.IsType<OkObjectResult>(res);

		var product = Assert.Single(ctx.Products.ToList());   // solo el bueno
		Assert.Equal("PRODUCTO BUENO", product.Name);
	}

	[Fact]
	public async Task Import_Preview_NoPersisteYReportaFilas() {
		using var ctx = CreateContext();
		var (brand, _) = await SeedBrandAsync(ctx, margin: null); // sin margen → PVP manual
		var controller = CreateController(ctx);

		using var wb = FillTemplate(brand.Id,
			("VINILOS", "EXTERIOR", "GALON 3,785 lt", "SIN PVP", 1000m, null),      // falla: PVP requerido
			("VINILOS", "EXTERIOR", "GALON 3,785 lt", "CON PVP", 1000m, 5000m));    // ok

		var res = await controller.ImportBrandProductsAsync(wb, Tenant, "test@import", preview: true, format: null);
		var ok = Assert.IsType<OkObjectResult>(res);
		Assert.Empty(ctx.Products.ToList());                  // preview no persiste

		// Shape del preview: validRows / errorRows accesibles por reflexión anónima
		var payload = ok.Value!;
		var t = payload.GetType();
		Assert.Equal(1, (int)t.GetProperty("validRows")!.GetValue(payload)!);
		Assert.Equal(1, (int)t.GetProperty("errorRows")!.GetValue(payload)!);
	}
}
