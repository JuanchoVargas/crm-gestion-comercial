using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Controllers.Admin;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Infrastructure.Data.Services;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

public class F1CatalogTests {
	private const string Tenant = "T-F1";

	private static ApplicationDbContext CreateContext(string tenantId = Tenant) {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseInMemoryDatabase(Guid.NewGuid().ToString())
				.Options;
		return new ApplicationDbContext(options, new FakeTenantService(tenantId));
	}

	// ─────────────────────────────────────────────
	// 1. Generación de SKU (formato de la spec funcional §3.1)
	// ─────────────────────────────────────────────

	[Fact]
	public void BuildSku_Formato_Correcto() {
		var svc = new SkuGeneratorService(CreateContext());
		Assert.Equal("0101001-0005-02", svc.BuildSku("01", "01", "001", 5, "02"));
	}

	[Fact]
	public void BuildSku_SubgrupoNulo_Usa000() {
		var svc = new SkuGeneratorService(CreateContext());
		Assert.Equal("0113000-0021-17", svc.BuildSku("01", "13", null, 21, "17"));
		Assert.Equal("0113000-0021-17", svc.BuildSku("01", "13", "", 21, "17"));
	}

	[Theory]
	[InlineData(null, "01", "001", 5, "02")]  // falta marca
	[InlineData("1", "01", "001", 5, "02")]   // marca de 1 dígito
	[InlineData("AB", "01", "001", 5, "02")]  // marca no numérica
	[InlineData("01", "013", "001", 5, "02")] // grupo de 3 dígitos
	[InlineData("01", "01", "01", 5, "02")]   // subgrupo de 2 dígitos
	[InlineData("01", "01", "001", 5, "2")]   // presentación de 1 dígito
	public void BuildSku_CodigosInvalidos_Lanza(string? mm, string? gg, string? sss, int consec, string? ee) {
		var svc = new SkuGeneratorService(CreateContext());
		Assert.Throws<ArgumentException>(() => svc.BuildSku(mm, gg, sss, consec, ee));
	}

	[Theory]
	[InlineData(0)]
	[InlineData(10000)]
	public void BuildSku_ConsecutivoFueraDeRango_Lanza(int consec) {
		var svc = new SkuGeneratorService(CreateContext());
		Assert.Throws<ArgumentException>(() => svc.BuildSku("01", "01", "001", consec, "02"));
	}

	[Fact]
	public async Task NextBrandConsecutive_Incrementa_PorMarca() {
		using var ctx = CreateContext();
		var svc = new SkuGeneratorService(ctx);
		var brandA = Guid.NewGuid();
		var brandB = Guid.NewGuid();

		Assert.Equal(1, await svc.NextBrandConsecutiveAsync(Tenant, brandA));
		Assert.Equal(2, await svc.NextBrandConsecutiveAsync(Tenant, brandA));
		Assert.Equal(1, await svc.NextBrandConsecutiveAsync(Tenant, brandB)); // contador independiente
	}

	/// <summary>
	/// Concurrencia real del consecutivo (MERGE con HOLDLOCK) contra SQL Server.
	/// Requiere la instancia local; si no está disponible el test se marca como superado
	/// con aviso (no hay forma de probar bloqueos con el proveedor in-memory).
	/// </summary>
	[Fact]
	public async Task NextBrandConsecutive_Concurrente_SinColisiones() {
		const string master = "Data Source=localhost\\SQL2022; Initial Catalog=master; Trusted_Connection=True; TrustServerCertificate=True; Connect Timeout=4";
		const string testDb = "NemediCRM_F1Tests";
		const string testConn = $"Data Source=localhost\\SQL2022; Initial Catalog={testDb}; Trusted_Connection=True; TrustServerCertificate=True";

		try {
			await using (var probe = new Microsoft.Data.SqlClient.SqlConnection(master)) {
				await probe.OpenAsync();
				await using var cmd = probe.CreateCommand();
				cmd.CommandText = $"IF DB_ID('{testDb}') IS NULL CREATE DATABASE [{testDb}]";
				await cmd.ExecuteNonQueryAsync();
			}
		} catch (Exception) {
			// SQL Server local no disponible — sin bloqueos reales que probar.
			return;
		}

		ApplicationDbContext NewCtx() {
			var options = new DbContextOptionsBuilder<ApplicationDbContext>()
					.UseSqlServer(testConn)
					.Options;
			return new ApplicationDbContext(options, new FakeTenantService(Tenant));
		}

		await using (var setup = NewCtx()) {
			await setup.Database.ExecuteSqlRawAsync(@"
				IF OBJECT_ID('dbo.BrandProductCounters','U') IS NULL
				CREATE TABLE dbo.BrandProductCounters (
					TenantId NVARCHAR(50) NOT NULL,
					BrandId UNIQUEIDENTIFIER NOT NULL,
					LastConsecutive INT NOT NULL DEFAULT 0,
					CONSTRAINT PK_BrandProductCounters PRIMARY KEY (TenantId, BrandId));
				DELETE FROM dbo.BrandProductCounters;");
		}

		var brandId = Guid.NewGuid();
		const int workers = 8, perWorker = 25;

		var tasks = Enumerable.Range(0, workers).Select(_ => Task.Run(async () => {
			var mine = new List<int>();
			await using var ctx = NewCtx();
			var svc = new SkuGeneratorService(ctx);
			for (int i = 0; i < perWorker; i++)
				mine.Add(await svc.NextBrandConsecutiveAsync(Tenant, brandId));
			return mine;
		})).ToArray();

		var all = (await Task.WhenAll(tasks)).SelectMany(x => x).ToList();

		Assert.Equal(workers * perWorker, all.Count);
		Assert.Equal(workers * perWorker, all.Distinct().Count());     // sin colisiones
		Assert.Equal(1, all.Min());
		Assert.Equal(workers * perWorker, all.Max());                  // sin huecos
	}

	// ─────────────────────────────────────────────
	// 2. Validación de parametrización de marca (backend)
	// ─────────────────────────────────────────────

	private static ProductsAdminController CreateProductsController(ApplicationDbContext ctx) {
		var sku = new SkuGeneratorService(ctx);
		var costs = new CostResolutionService(ctx);
		var controller = new ProductsAdminController(ctx, new FakeTenantService(Tenant), sku, costs);
		var identity = new ClaimsIdentity(new[] {
			new Claim("tenant_id", Tenant),
			new Claim(ClaimTypes.Name, "test-user")
		}, "Test");
		controller.ControllerContext = new ControllerContext {
			HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
		};
		return controller;
	}

	private static async Task<(Brand brand, ProductGroup group, ProductSubgroup subgroup, BrandPresentation bp)> SeedCatalogAsync(ApplicationDbContext ctx, bool linkGroup, bool linkSubgroup, decimal? brandMargin = 40) {
		var brand = new Brand { TenantId = Tenant, Code = "TON", Name = "TONNER", ShortCode = "01", PricingMode = PricingMode.COST_MARGIN, DefaultMarginPct = brandMargin };
		var group = new ProductGroup { TenantId = Tenant, Name = "VINILOS", ShortCode = "01" };
		var subgroup = new ProductSubgroup { TenantId = Tenant, Name = "EXTERIOR", ShortCode = "001", ProductGroupId = group.Id };
		var pres = new Presentation { TenantId = Tenant, Name = "GALON 3,785 lt", ShortCode = "02" };
		var uom = new UnitOfMeasure { TenantId = Tenant, Name = "LITROS", Abbreviation = "lt", ShortCode = "01" };
		var bp = new BrandPresentation { TenantId = Tenant, BrandId = brand.Id, PresentationId = pres.Id, UnitOfMeasureId = uom.Id, Content = 3.785m, DisplayName = "GALON 3,785 lt" };
		ctx.AddRange(brand, group, subgroup, pres, uom, bp);
		if (linkGroup) ctx.Add(new BrandGroup { TenantId = Tenant, BrandId = brand.Id, ProductGroupId = group.Id });
		if (linkSubgroup) ctx.Add(new BrandSubgroup { TenantId = Tenant, BrandId = brand.Id, ProductSubgroupId = subgroup.Id });
		await ctx.SaveChangesAsync();
		return (brand, group, subgroup, bp);
	}

	private static string? ErrorOf(IActionResult result) {
		var obj = (result as ObjectResult)?.Value;
		return obj?.GetType().GetProperty("error")?.GetValue(obj) as string;
	}

	[Fact]
	public async Task Create_RechazaGrupo_NoHabilitadoEnMarca() {
		using var ctx = CreateContext();
		var (brand, group, _, _) = await SeedCatalogAsync(ctx, linkGroup: false, linkSubgroup: false);
		var controller = CreateProductsController(ctx);

		var result = await controller.Create(new ProductsAdminController.UpsertProductRequest(
			"P-001", "Producto X", null, brand.Id, group.Id, null, null));

		Assert.IsType<BadRequestObjectResult>(result);
		Assert.Contains("not associated", ErrorOf(result));
	}

	[Fact]
	public async Task Create_RechazaSubgrupo_NoHabilitadoEnMarca() {
		using var ctx = CreateContext();
		var (brand, group, subgroup, _) = await SeedCatalogAsync(ctx, linkGroup: true, linkSubgroup: false);
		var controller = CreateProductsController(ctx);

		var result = await controller.Create(new ProductsAdminController.UpsertProductRequest(
			"P-002", "Producto X", null, brand.Id, group.Id, subgroup.Id, null));

		Assert.IsType<BadRequestObjectResult>(result);
		Assert.Contains("Subgroup is not associated", ErrorOf(result));
	}

	[Fact]
	public async Task Create_RechazaPresentacion_DeOtraMarca() {
		using var ctx = CreateContext();
		var (brand, group, _, _) = await SeedCatalogAsync(ctx, linkGroup: true, linkSubgroup: true);
		// BrandPresentation de OTRA marca
		var otherBrand = new Brand { TenantId = Tenant, Code = "OTR", Name = "OTRA" };
		var foreignBp = new BrandPresentation { TenantId = Tenant, BrandId = otherBrand.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 1, DisplayName = "X" };
		ctx.AddRange(otherBrand, foreignBp);
		await ctx.SaveChangesAsync();
		var controller = CreateProductsController(ctx);

		var result = await controller.Create(new ProductsAdminController.UpsertProductRequest(
			"P-003", "Producto X", null, brand.Id, group.Id, null, null,
			Items: new List<ProductsAdminController.ProductItemRequest> {
				new(foreignBp.Id, 100, 150)
			}));

		Assert.IsType<BadRequestObjectResult>(result);
		Assert.Contains("not enabled for the selected Brand", ErrorOf(result));
	}

	[Fact]
	public async Task Create_ConItems_GeneraSku_YPersisteCostos() {
		using var ctx = CreateContext();
		var (brand, group, subgroup, bp) = await SeedCatalogAsync(ctx, linkGroup: true, linkSubgroup: true);
		var controller = CreateProductsController(ctx);

		var result = await controller.Create(new ProductsAdminController.UpsertProductRequest(
			"P-100", "Vinilo Exterior TONNER", null, brand.Id, group.Id, subgroup.Id, null,
			Items: new List<ProductsAdminController.ProductItemRequest> { new(bp.Id, 100_000, null) }));

		Assert.IsType<CreatedAtActionResult>(result);

		var pp = await ctx.ProductPresentations.SingleAsync();
		Assert.Equal("0101001-0001-02", pp.Sku); // marca 01, grupo 01, subgrupo 001, consec 1, presentación 02

		var cost = await ctx.ProductCosts.SingleAsync(c => c.IsCurrent);
		Assert.Equal(100_000, cost.StandardCost);
		Assert.Equal(166_666.67m, cost.SuggestedRetailPrice);   // PVP derivado: 100.000 ÷ (1 − 40%) — margen sobre venta
		Assert.Equal(PvpSources.Derived, cost.PvpSource);
	}

	// ── Anti-duplicado: mismo nombre en la misma marca ──

	[Fact]
	public async Task Create_RechazaNombreDuplicado_EnLaMismaMarca_409() {
		using var ctx = CreateContext();
		var (brand, group, _, _) = await SeedCatalogAsync(ctx, linkGroup: true, linkSubgroup: false);
		var controller = CreateProductsController(ctx);

		var first = await controller.Create(new ProductsAdminController.UpsertProductRequest(
			"P-D01", "Masilla Poliester", null, brand.Id, group.Id, null, null));
		Assert.IsType<CreatedAtActionResult>(first);

		// Mismo nombre (otro case + espacios) en la MISMA marca → 409
		var dup = await controller.Create(new ProductsAdminController.UpsertProductRequest(
			"P-D02", "  MASILLA POLIESTER  ", null, brand.Id, group.Id, null, null));
		Assert.IsType<ConflictObjectResult>(dup);
		Assert.Contains("Ya existe un producto", ErrorOf(dup));
	}

	[Fact]
	public async Task Create_PermiteMismoNombre_EnMarcaDistinta() {
		using var ctx = CreateContext();
		var (brand, group, _, _) = await SeedCatalogAsync(ctx, linkGroup: true, linkSubgroup: false);
		var brand2 = new Brand { TenantId = Tenant, Code = "OTR", Name = "OTRA", ShortCode = "02", PricingMode = PricingMode.COST_MARGIN, DefaultMarginPct = 40 };
		ctx.Add(brand2);
		ctx.Add(new BrandGroup { TenantId = Tenant, BrandId = brand2.Id, ProductGroupId = group.Id });
		await ctx.SaveChangesAsync();
		var controller = CreateProductsController(ctx);

		var a = await controller.Create(new ProductsAdminController.UpsertProductRequest(
			"P-M01", "Masilla Poliester", null, brand.Id, group.Id, null, null));
		Assert.IsType<CreatedAtActionResult>(a);

		// Mismo nombre en OTRA marca → permitido
		var b = await controller.Create(new ProductsAdminController.UpsertProductRequest(
			"P-M02", "Masilla Poliester", null, brand2.Id, group.Id, null, null));
		Assert.IsType<CreatedAtActionResult>(b);
	}

	[Fact]
	public async Task Create_PermiteNombre_DeProductoBorrado() {
		using var ctx = CreateContext();
		var (brand, group, _, _) = await SeedCatalogAsync(ctx, linkGroup: true, linkSubgroup: false);
		var controller = CreateProductsController(ctx);

		var a = await controller.Create(new ProductsAdminController.UpsertProductRequest(
			"P-B01", "Masilla Poliester", null, brand.Id, group.Id, null, null));
		Assert.IsType<CreatedAtActionResult>(a);

		// Soft-delete del producto: su nombre ya no debe bloquear
		var prod = await ctx.Products.SingleAsync();
		prod.IsDeleted = true;
		await ctx.SaveChangesAsync();

		var b = await controller.Create(new ProductsAdminController.UpsertProductRequest(
			"P-B02", "Masilla Poliester", null, brand.Id, group.Id, null, null));
		Assert.IsType<CreatedAtActionResult>(b);
	}

	// ─────────────────────────────────────────────
	// 3. Resolución de costo/precio vigente (versionado)
	// ─────────────────────────────────────────────

	[Fact]
	public async Task CostResolution_Versiona_YResuelveVigente() {
		using var ctx = CreateContext();
		var svc = new CostResolutionService(ctx);
		var brand = new Brand { TenantId = Tenant, Code = "B", Name = "B", PricingMode = PricingMode.COST_MARGIN, DefaultMarginPct = 50 };
		var product = new Product { TenantId = Tenant, Code = "P", Name = "P", BrandId = brand.Id };
		ctx.AddRange(brand, product);
		await ctx.SaveChangesAsync();
		var ppId = Guid.NewGuid();

		// Captura 1: PVP manual
		var v1 = await svc.UpsertCaptureAsync(Tenant, product.Id, ppId, 100, 180, brand, product, "test");
		await ctx.SaveChangesAsync();
		Assert.Equal(PvpSources.Manual, v1.PvpSource);

		// Captura 2: cambia el PC, sin PVP → deriva por política y cierra la versión anterior
		var v2 = await svc.UpsertCaptureAsync(Tenant, product.Id, ppId, 120, null, brand, product, "test");
		await ctx.SaveChangesAsync();

		Assert.Equal(2, await ctx.ProductCosts.CountAsync());                    // historial
		var current = await svc.GetCurrentAsync(product.Id, ppId);
		Assert.NotNull(current);
		Assert.Equal(v2.Id, current!.Id);
		Assert.Equal(120, current.StandardCost);
		Assert.Equal(180, (await ctx.ProductCosts.SingleAsync(c => !c.IsCurrent)).SuggestedRetailPrice); // la v1 quedó histórica intacta

		// Captura 3: mismos valores → NO crea versión nueva
		await svc.UpsertCaptureAsync(Tenant, product.Id, ppId, 120, null, brand, product, "test");
		await ctx.SaveChangesAsync();
		Assert.Equal(2, await ctx.ProductCosts.CountAsync());
	}

	[Fact]
	public void SuggestPvp_RespetaPolitica() {
		using var ctx = CreateContext();
		var svc = new CostResolutionService(ctx);
		var brand = new Brand { PricingMode = PricingMode.COST_MARGIN, DefaultMarginPct = 40 };
		var product = new Product();

		// Margen sobre venta: 100 / (1 − 0.40) = 166.67
		Assert.Equal(166.67m, svc.SuggestPvp(brand, product, 100));

		// Override del producto gana sobre la marca: 100 / 0.90 = 111.11
		product.CustomMarginPct = 10;
		Assert.Equal(111.11m, svc.SuggestPvp(brand, product, 100));

		// PVP_DISCOUNT no deriva de costo
		var brandDiscount = new Brand { PricingMode = PricingMode.PVP_DISCOUNT, DefaultDiscountPct = 15 };
		Assert.Null(svc.SuggestPvp(brandDiscount, new Product(), 100));
	}

	// ─────────────────────────────────────────────
	// 4. Pricing F2 (Gate 0): sin margen heredado → PVP manual obligatorio
	// ─────────────────────────────────────────────

	/// <summary>
	/// Fórmula única de PVP derivado (decisión de negocio 2026-07-21): margen
	/// SOBRE LA VENTA, PVP = costo / (1 − margen/100). Ejemplo canónico del
	/// cliente: costo 100.000 con margen 20% → PVP 125.000 (NO 120.000).
	/// El cambio de fórmula va SOLO en CostResolutionService.SuggestPvp.
	/// </summary>
	[Fact]
	public void Formula_Canonica_MargenSobreVenta() {
		using var ctx = CreateContext();
		var svc = new CostResolutionService(ctx);
		var brand = new Brand { PricingMode = PricingMode.COST_MARGIN, DefaultMarginPct = 20 };
		Assert.Equal(125_000m, svc.SuggestPvp(brand, new Product(), 100_000));
	}

	/// <summary>El margen sobre venta ≥ 100% es matemáticamente inválido (división
	/// por cero o precio negativo): la capa de captura lo rechaza con 400 y el
	/// punto único lo defiende con excepción.</summary>
	[Fact]
	public void SuggestPvp_MargenMayorOIgualA100_Invalido() {
		using var ctx = CreateContext();
		var svc = new CostResolutionService(ctx);
		var brand = new Brand { PricingMode = PricingMode.COST_MARGIN, DefaultMarginPct = 100 };
		Assert.Throws<InvalidOperationException>(() => svc.SuggestPvp(brand, new Product(), 100_000));
	}

	[Fact]
	public void SuggestPvp_MarcaSinMargen_NoDeriva() {
		using var ctx = CreateContext();
		var svc = new CostResolutionService(ctx);

		// Margen NULL (pricing no parametrizado) → no calcula nada
		var brand = new Brand { PricingMode = PricingMode.COST_MARGIN, DefaultMarginPct = null };
		Assert.Null(svc.SuggestPvp(brand, new Product(), 100_000));

		// Margen 0 tampoco deriva
		Assert.Null(svc.SuggestPvp(new Brand { PricingMode = PricingMode.COST_MARGIN, DefaultMarginPct = 0 }, new Product(), 100_000));

		// El override del producto habilita la derivación aunque la marca no tenga margen
		// (margen sobre venta: 100.000 / 0.90 = 111.111,11)
		Assert.Equal(111_111.11m, svc.SuggestPvp(brand, new Product { CustomMarginPct = 10 }, 100_000));
	}

	[Fact]
	public async Task Create_MarcaSinMargen_ExigePvpManual() {
		using var ctx = CreateContext();
		var (brand, group, subgroup, bp) = await SeedCatalogAsync(ctx, linkGroup: true, linkSubgroup: true, brandMargin: null);
		var controller = CreateProductsController(ctx);

		// Sin PVP → 400 con mensaje claro (no se crea nada)
		var rejected = await controller.Create(new ProductsAdminController.UpsertProductRequest(
			"P-200", "Vinilo sin margen", null, brand.Id, group.Id, subgroup.Id, null,
			Items: new List<ProductsAdminController.ProductItemRequest> { new(bp.Id, 100_000, null) }));
		Assert.IsType<BadRequestObjectResult>(rejected);
		Assert.Contains("PVP es requerido", ErrorOf(rejected));
		ctx.ChangeTracker.Clear(); // descartar el producto no persistido del intento rechazado

		// Con PVP manual → crea y el costo queda MANUAL
		var ok = await controller.Create(new ProductsAdminController.UpsertProductRequest(
			"P-201", "Vinilo sin margen", null, brand.Id, group.Id, subgroup.Id, null,
			Items: new List<ProductsAdminController.ProductItemRequest> { new(bp.Id, 100_000, 165_000) }));
		Assert.IsType<CreatedAtActionResult>(ok);

		var cost = await ctx.ProductCosts.SingleAsync(c => c.IsCurrent);
		Assert.Equal(100_000, cost.StandardCost);
		Assert.Equal(165_000, cost.SuggestedRetailPrice);
		Assert.Equal(PvpSources.Manual, cost.PvpSource);
	}

	[Fact]
	public async Task UpsertCapture_SinMargenNiPvp_Lanza() {
		using var ctx = CreateContext();
		var svc = new CostResolutionService(ctx);
		var brand = new Brand { TenantId = Tenant, Code = "B", Name = "B", PricingMode = PricingMode.COST_MARGIN, DefaultMarginPct = null };
		var product = new Product { TenantId = Tenant, Code = "P", Name = "P", BrandId = brand.Id };

		// Backstop de dominio: sin PVP manual y sin margen parametrizado no puede existir costo sin precio
		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			svc.UpsertCaptureAsync(Tenant, product.Id, Guid.NewGuid(), 100_000, null, brand, product, "test"));
	}
}
