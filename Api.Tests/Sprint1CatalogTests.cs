using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Nemedi.CRM.Api.Controllers.Admin;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Sprint 1 — Bloque A (protección de datos del catálogo):
///  · Crear presentación EXIGE unidad de medida (pedido del cliente 16/07).
///  · Editar un maestro NUNCA borra su ShortCode aunque el payload no lo traiga
///    (así perdió el piloto el código de UNIDAD y nació FRASCO sin código).
///  · CreatedBy/UpdatedBy registran el usuario real del token, no "System".
/// </summary>
public class Sprint1CatalogTests {
	private const string Tenant = "T-S1";
	private const string UserEmail = "vendedor@demo.example.com";

	private static ApplicationDbContext CreateContext() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseInMemoryDatabase(Guid.NewGuid().ToString())
				.Options;
		return new ApplicationDbContext(options, new FakeTenantService(Tenant));
	}

	private static T WithUser<T>(T controller) where T : ControllerBase {
		// Claims reales del JWT de AuthController: Email/GivenName/Surname (URIs),
		// SIN ClaimTypes.Name ni claim corto "email" (la causa del bug "System").
		var identity = new ClaimsIdentity(new[] {
			new Claim("tenant_id", Tenant),
			new Claim(ClaimTypes.Email, UserEmail),
			new Claim(ClaimTypes.GivenName, "Vendedor"),
			new Claim(ClaimTypes.Surname, "Demo")
		}, "Test");
		controller.ControllerContext = new ControllerContext {
			HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
		};
		return controller;
	}

	private static async Task<UnitOfMeasure> SeedUomAsync(ApplicationDbContext ctx) {
		var uom = new UnitOfMeasure { TenantId = Tenant, Name = "LITROS", Abbreviation = "lt", ShortCode = "01" };
		ctx.Add(uom);
		await ctx.SaveChangesAsync();
		return uom;
	}

	// ─────────────────────────────────────────────
	// A1: crear presentación exige unidad de medida
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Presentations_Create_SinUnidad_Rechaza() {
		using var ctx = CreateContext();
		var controller = WithUser(new PresentationsAdminController(ctx, NullLogger<PresentationsAdminController>.Instance));

		var res = await controller.Create(new PresentationsAdminController.UpsertPresentationRequest(
			Name: "FRASCO 200 ml", ShortCode: "36", DefaultContent: 0.2m, DefaultUnitOfMeasureId: null));

		Assert.IsType<BadRequestObjectResult>(res);
		Assert.Empty(ctx.Presentations.ToList());
	}

	[Fact]
	public async Task Presentations_Create_ConUnidad_Ok_YAtribuyeUsuario() {
		using var ctx = CreateContext();
		var uom = await SeedUomAsync(ctx);
		var controller = WithUser(new PresentationsAdminController(ctx, NullLogger<PresentationsAdminController>.Instance));

		var res = await controller.Create(new PresentationsAdminController.UpsertPresentationRequest(
			Name: "FRASCO 200 ml", ShortCode: "36", DefaultContent: 0.2m, DefaultUnitOfMeasureId: uom.Id));

		Assert.IsType<CreatedAtActionResult>(res);
		var saved = Assert.Single(ctx.Presentations.ToList());
		Assert.Equal("36", saved.ShortCode);
		Assert.Equal(0.2m, saved.DefaultContent);
		Assert.Equal(uom.Id, saved.DefaultUnitOfMeasureId);
		// A3: el usuario real del token, no "System"
		Assert.Equal(UserEmail, saved.CreatedBy);
	}

	// ─────────────────────────────────────────────
	// A1: editar conserva el ShortCode (payload sin código)
	// ─────────────────────────────────────────────

	[Fact]
	public async Task Presentations_Update_SinShortCode_ConservaCodigoYUnidad() {
		using var ctx = CreateContext();
		var uom = await SeedUomAsync(ctx);
		var pres = new Presentation {
			TenantId = Tenant, Name = "GALON 3,785 lt", ShortCode = "02",
			DefaultContent = 3.785m, DefaultUnitOfMeasureId = uom.Id
		};
		ctx.Add(pres);
		await ctx.SaveChangesAsync();

		var controller = WithUser(new PresentationsAdminController(ctx, NullLogger<PresentationsAdminController>.Instance));
		// Payload estilo "form viejo": sin shortCode, sin contenido, sin unidad
		var res = await controller.Update(pres.Id, new PresentationsAdminController.UpsertPresentationRequest(
			Name: "GALON 3,785 lt", Description: "editada", ShortCode: null,
			DefaultContent: null, DefaultUnitOfMeasureId: null));

		Assert.IsType<OkObjectResult>(res);
		var saved = ctx.Presentations.Single(p => p.Id == pres.Id);
		Assert.Equal("02", saved.ShortCode);              // el código NO se borra
		Assert.Equal(3.785m, saved.DefaultContent);       // el contenido NO se borra
		Assert.Equal(uom.Id, saved.DefaultUnitOfMeasureId); // la unidad NO se borra
		Assert.Equal(UserEmail, saved.UpdatedBy);         // A3: atribución real
	}

	[Fact]
	public async Task UnitsOfMeasure_Update_SinShortCode_ConservaCodigo() {
		using var ctx = CreateContext();
		var uom = await SeedUomAsync(ctx);

		var controller = WithUser(new UnitsOfMeasureController(ctx, NullLogger<UnitsOfMeasureController>.Instance));
		var res = await controller.Update(uom.Id, new UnitsOfMeasureController.UpsertUnitOfMeasureRequest(
			Name: "LITROS", Abbreviation: "lt", ShortCode: null));

		Assert.IsType<OkObjectResult>(res);
		Assert.Equal("01", ctx.UnitOfMeasures.Single(u => u.Id == uom.Id).ShortCode);
	}

	[Fact]
	public async Task ProductGroups_Update_SinShortCode_ConservaCodigo() {
		using var ctx = CreateContext();
		var grp = new ProductGroup { TenantId = Tenant, Name = "VINILOS", ShortCode = "01" };
		ctx.Add(grp);
		await ctx.SaveChangesAsync();

		var controller = WithUser(new ProductGroupsController(ctx, NullLogger<ProductGroupsController>.Instance));
		var res = await controller.Update(grp.Id, new ProductGroupsController.UpsertProductGroupRequest(
			Name: "VINILOS", ShortCode: null));

		Assert.IsType<OkObjectResult>(res);
		Assert.Equal("01", ctx.ProductGroups.Single(g => g.Id == grp.Id).ShortCode);
	}

	[Fact]
	public async Task ProductSubgroups_Update_SinShortCode_ConservaCodigo() {
		using var ctx = CreateContext();
		var grp = new ProductGroup { TenantId = Tenant, Name = "VINILOS", ShortCode = "01" };
		var sub = new ProductSubgroup { TenantId = Tenant, Name = "EXTERIOR", ShortCode = "001", ProductGroupId = grp.Id };
		ctx.AddRange(grp, sub);
		await ctx.SaveChangesAsync();

		var controller = WithUser(new ProductSubgroupsController(ctx, NullLogger<ProductSubgroupsController>.Instance));
		var res = await controller.Update(sub.Id, new ProductSubgroupsController.UpsertProductSubgroupRequest(
			ProductGroupId: grp.Id, Name: "EXTERIOR", ShortCode: null));

		Assert.IsType<OkObjectResult>(res);
		Assert.Equal("001", ctx.ProductSubgroups.Single(s => s.Id == sub.Id).ShortCode);
	}

	// ─────────────────────────────────────────────
	// A1: el código sigue siendo editable cuando SÍ viaja
	// ─────────────────────────────────────────────

	[Fact]
	public async Task UnitsOfMeasure_Update_ConShortCodeNuevo_Actualiza() {
		using var ctx = CreateContext();
		var uom = await SeedUomAsync(ctx);

		var controller = WithUser(new UnitsOfMeasureController(ctx, NullLogger<UnitsOfMeasureController>.Instance));
		var res = await controller.Update(uom.Id, new UnitsOfMeasureController.UpsertUnitOfMeasureRequest(
			Name: "LITROS", Abbreviation: "lt", ShortCode: "07"));

		Assert.IsType<OkObjectResult>(res);
		Assert.Equal("07", ctx.UnitOfMeasures.Single(u => u.Id == uom.Id).ShortCode);
	}
}
