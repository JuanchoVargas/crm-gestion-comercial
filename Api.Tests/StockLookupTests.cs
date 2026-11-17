using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.Tasks;
using DevExtreme.AspNet.Data;
using DevExtreme.AspNet.Data.ResponseModel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Nemedi.CRM.Api.Controllers.Admin;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Bloque 3 (sep 2026) — consulta rápida de existencias:
///  · stock/dx?search= filtra por código, nombre o marca (server-side, con paginación DX).
///  · stock-lookup?q= devuelve la lista liviana (mín. 2 caracteres, máx. 50, solo el tenant).
/// </summary>
public class StockLookupTests {
	private const string Tenant = "T-SLK";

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

	private static InventoryMovementsController Controller(ApplicationDbContext ctx, string tenant = Tenant) {
		var c = new InventoryMovementsController(ctx, null!, null!, NullLogger<InventoryMovementsController>.Instance, new FakeEnv());
		var identity = new ClaimsIdentity(new[] { new Claim("tenant_id", tenant), new Claim(ClaimTypes.Email, "t@t.com") }, "Test");
		c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
		return c;
	}

	private static JsonElement Body(IActionResult result) {
		var obj = Assert.IsAssignableFrom<ObjectResult>(result);
		return JsonSerializer.SerializeToElement(obj.Value, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
	}

	/// <summary>Existencias: PINTUCO-0003 Cuarto (43, mín 50 → bajo), PINTUCO-0004 Galón (89),
	/// WEG-0001 Cuarto (-6) y un ítem de OTRO tenant con código PINTUCO-9999.</summary>
	private static async Task SeedAsync(ApplicationDbContext ctx) {
		var pintuco = new Brand { TenantId = Tenant, Code = "PIN", Name = "PINTUCO", IsActive = true };
		var weg = new Brand { TenantId = Tenant, Code = "WEG", Name = "WEG", IsActive = true };
		var wh = new Warehouse { TenantId = Tenant, Code = "PRI", Name = "PRINCIPAL", IsActive = true, DefaultMinStock = 5, DefaultMaxStock = 500 };
		var p3 = new Product { TenantId = Tenant, Code = "PINTUCO-0003", Name = "MEG MASILLA POLIESTER BLANCA", BrandId = pintuco.Id, IsActive = true };
		var p4 = new Product { TenantId = Tenant, Code = "PINTUCO-0004", Name = "MEG MASILLA POLIESTER P1500", BrandId = pintuco.Id, IsActive = true };
		var w1 = new Product { TenantId = Tenant, Code = "WEG-0001", Name = "PL BARNIZ HT W-30", BrandId = weg.Id, IsActive = true };
		var bpCua = new BrandPresentation { TenantId = Tenant, BrandId = pintuco.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 1.1m, DisplayName = "CUARTO 1,1 kg" };
		var bpGal = new BrandPresentation { TenantId = Tenant, BrandId = pintuco.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 3.5m, DisplayName = "GALON 3,5 Kg" };
		var bpW = new BrandPresentation { TenantId = Tenant, BrandId = weg.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 0.9m, DisplayName = "CUARTO 0,9 lt" };
		var pp3 = new ProductPresentation { TenantId = Tenant, ProductId = p3.Id, BrandPresentationId = bpCua.Id, Sku = "P3", IsActive = true };
		var pp4 = new ProductPresentation { TenantId = Tenant, ProductId = p4.Id, BrandPresentationId = bpGal.Id, Sku = "P4", IsActive = true };
		var ppW = new ProductPresentation { TenantId = Tenant, ProductId = w1.Id, BrandPresentationId = bpW.Id, Sku = "W1", IsActive = true };

		// Otro tenant: mismo prefijo de código, no debe aparecer nunca
		const string other = "T-OTRO";
		var ob = new Brand { TenantId = other, Code = "PIN", Name = "PINTUCO", IsActive = true };
		var ow = new Warehouse { TenantId = other, Code = "PRI", Name = "PRINCIPAL", IsActive = true };
		var op = new Product { TenantId = other, Code = "PINTUCO-9999", Name = "AJENO", BrandId = ob.Id, IsActive = true };
		var obp = new BrandPresentation { TenantId = other, BrandId = ob.Id, PresentationId = Guid.NewGuid(), UnitOfMeasureId = Guid.NewGuid(), Content = 1, DisplayName = "UNIDAD" };
		var opp = new ProductPresentation { TenantId = other, ProductId = op.Id, BrandPresentationId = obp.Id, Sku = "O1", IsActive = true };

		ctx.Brands.AddRange(pintuco, weg, ob);
		ctx.Warehouses.AddRange(wh, ow);
		ctx.Products.AddRange(p3, p4, w1, op);
		ctx.BrandPresentations.AddRange(bpCua, bpGal, bpW, obp);
		ctx.ProductPresentations.AddRange(pp3, pp4, ppW, opp);
		ctx.InventoryItems.AddRange(
			new InventoryItem { TenantId = Tenant, ProductId = p3.Id, ProductPresentationId = pp3.Id, WarehouseId = wh.Id, Quantity = 43, MinStock = 50, MaxStock = 0, RowVersion = new byte[8] },
			new InventoryItem { TenantId = Tenant, ProductId = p4.Id, ProductPresentationId = pp4.Id, WarehouseId = wh.Id, Quantity = 89, MinStock = 0, MaxStock = 0, RowVersion = new byte[8] },
			new InventoryItem { TenantId = Tenant, ProductId = w1.Id, ProductPresentationId = ppW.Id, WarehouseId = wh.Id, Quantity = -6, MinStock = 0, MaxStock = 0, RowVersion = new byte[8] },
			new InventoryItem { TenantId = other, ProductId = op.Id, ProductPresentationId = opp.Id, WarehouseId = ow.Id, Quantity = 999, RowVersion = new byte[8] });
		await ctx.SaveChangesAsync();
	}

	private static List<StockDto> Rows(LoadResult r) =>
		r.data.Cast<object>().Select(o => Assert.IsType<StockDto>(o)).ToList();

	// ─────────────────────────────────────────────
	// stock/dx?search=
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Dx_SinSearch_TodoElTenant() {
		using var ctx = CreateContext();
		await SeedAsync(ctx);
		var r = await Controller(ctx).GetStockDx(new DataSourceLoadOptionsBase { RequireTotalCount = true });
		Assert.Equal(3, r.totalCount);
		Assert.DoesNotContain(Rows(r), x => x.ProductCode == "PINTUCO-9999");
	}

	[Theory]
	[InlineData("pintuco-0003", 1)]   // código (sin distinguir mayúsculas)
	[InlineData("MASILLA", 2)]        // nombre
	[InlineData("weg", 1)]            // marca
	[InlineData("  P1500  ", 1)]      // con espacios
	[InlineData("zzz", 0)]
	public async Task Dx_Search_FiltraPorCodigoNombreOMarca(string search, int esperado) {
		using var ctx = CreateContext();
		await SeedAsync(ctx);
		var r = await Controller(ctx).GetStockDx(new DataSourceLoadOptionsBase { RequireTotalCount = true }, search);
		Assert.Equal(esperado, r.totalCount);
	}

	[Fact]
	public async Task Dx_Search_RespetaPaginacion() {
		using var ctx = CreateContext();
		await SeedAsync(ctx);
		var r = await Controller(ctx).GetStockDx(new DataSourceLoadOptionsBase { RequireTotalCount = true, Take = 1, Skip = 0 }, "pintuco");
		Assert.Equal(2, r.totalCount);
		Assert.Single(Rows(r));
	}

	// ─────────────────────────────────────────────
	// stock-lookup?q=
	// ─────────────────────────────────────────────

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData(" ")]
	[InlineData("p")]
	public async Task Lookup_MenosDe2Caracteres_ListaVacia(string? q) {
		using var ctx = CreateContext();
		await SeedAsync(ctx);
		var body = Body(await Controller(ctx).StockLookup(q));
		Assert.Equal(0, body.GetArrayLength());
	}

	[Fact]
	public async Task Lookup_PorCodigo_DevuelveSaldoConMinimoEfectivo() {
		using var ctx = CreateContext();
		await SeedAsync(ctx);
		var body = Body(await Controller(ctx).StockLookup("PINTUCO-0004"));
		Assert.Equal(1, body.GetArrayLength());
		var row = body[0];
		Assert.Equal("PINTUCO-0004", row.GetProperty("codigo").GetString());
		Assert.Equal("PINTUCO", row.GetProperty("marca").GetString());
		Assert.Equal("GALON 3,5 Kg", row.GetProperty("presentacion").GetString());
		Assert.Equal("PRINCIPAL", row.GetProperty("bodega").GetString());
		Assert.Equal(89, row.GetProperty("cantidad").GetDecimal());
		Assert.Equal(5, row.GetProperty("minimo").GetDecimal());    // MinStock 0 → por defecto de la bodega
		Assert.Equal(500, row.GetProperty("maximo").GetDecimal());
	}

	[Fact]
	public async Task Lookup_PorMarca_OrdenadoPorCodigo_SoloElTenant() {
		using var ctx = CreateContext();
		await SeedAsync(ctx);
		var body = Body(await Controller(ctx).StockLookup("pintuco"));
		var codes = body.EnumerateArray().Select(x => x.GetProperty("codigo").GetString()).ToList();
		Assert.Equal(new[] { "PINTUCO-0003", "PINTUCO-0004" }, codes);
		Assert.Equal(50, body[0].GetProperty("minimo").GetDecimal()); // MinStock propio de la fila
	}

	[Fact]
	public async Task Lookup_OtroTenant_NoVeNada() {
		using var ctx = CreateContext();
		await SeedAsync(ctx);
		// El controlador filtra por el claim; el query filter global va por el tenant del contexto.
		var body = Body(await Controller(ctx, "T-NADIE").StockLookup("pintuco"));
		Assert.Equal(0, body.GetArrayLength());
	}
}
