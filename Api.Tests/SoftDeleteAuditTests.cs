using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>2026-09-18 (Bloque 8): DeletedAt/DeletedBy se sellan solos cuando IsDeleted pasa a true (propiedades sombra).</summary>
public class SoftDeleteAuditTests {
	private const string Tenant = "T-SOFTDEL";

	private static ApplicationDbContext Ctx(string? userEmail = null) {
		IHttpContextAccessor? http = null;
		if (userEmail != null) {
			var ctx = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Email, userEmail) }, "Test")) };
			http = new HttpContextAccessor { HttpContext = ctx };
		}
		return new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, new FakeTenantService(Tenant), http);
	}

	[Fact]
	public void TodaEntidadConIsDeleted_TieneSombrasDeletedAtYDeletedBy_MenosUser() {
		using var ctx = Ctx();
		var sinSombra = ctx.Model.GetEntityTypes()
			.Where(e => e.FindProperty("IsDeleted") != null && e.ClrType != typeof(User))
			.Where(e => e.FindProperty(ApplicationDbContext.DeletedAtProp) == null || e.FindProperty(ApplicationDbContext.DeletedByProp) == null)
			.Select(e => e.ClrType.Name).ToList();
		Assert.True(sinSombra.Count == 0, "Entidades con IsDeleted sin auditoría de borrado: " + string.Join(", ", sinSombra));
		Assert.True(ctx.Model.GetEntityTypes().Count(e => e.FindProperty(ApplicationDbContext.DeletedAtProp) != null) > 30);
	}

	[Fact]
	public async Task SoftDelete_SellaDeletedAtYDeletedBy_ConElUsuarioDelRequest() {
		using var ctx = Ctx("admin@test.local");
		var c = new Customer { TenantId = Tenant, Code = "CLI-1", Name = "Cliente", Locality = "SUBA", CreatedBy = "t" };
		ctx.Customers.Add(c); await ctx.SaveChangesAsync();
		Assert.Null(ctx.Entry(c).Property<DateTime?>(ApplicationDbContext.DeletedAtProp).CurrentValue);

		c.IsDeleted = true; c.UpdatedAt = DateTime.UtcNow; c.UpdatedBy = "admin@test.local";
		await ctx.SaveChangesAsync();

		var at = ctx.Entry(c).Property<DateTime?>(ApplicationDbContext.DeletedAtProp).CurrentValue;
		var by = ctx.Entry(c).Property<string>(ApplicationDbContext.DeletedByProp).CurrentValue;
		Assert.NotNull(at);
		Assert.True((DateTime.UtcNow - at!.Value).TotalSeconds < 30);
		Assert.Equal("admin@test.local", by);
		// consultable con EF.Property (ignorando el filtro global de borrados)
		var leido = await ctx.Customers.IgnoreQueryFilters().Where(x => x.Id == c.Id)
			.Select(x => new { At = EF.Property<DateTime?>(x, ApplicationDbContext.DeletedAtProp), By = EF.Property<string>(x, ApplicationDbContext.DeletedByProp) })
			.SingleAsync();
		Assert.Equal(at, leido.At); Assert.Equal("admin@test.local", leido.By);
	}

	[Fact]
	public async Task EditarSinBorrar_NoSella_YBorrarSinRequest_Sella_system() {
		using var ctx = Ctx(null);
		var c = new Customer { TenantId = Tenant, Code = "CLI-2", Name = "Cliente 2", Locality = "SUBA", CreatedBy = "t" };
		ctx.Customers.Add(c); await ctx.SaveChangesAsync();
		c.Name = "Cliente 2 editado"; await ctx.SaveChangesAsync();
		Assert.Null(ctx.Entry(c).Property<DateTime?>(ApplicationDbContext.DeletedAtProp).CurrentValue);
		c.IsDeleted = true; await ctx.SaveChangesAsync();
		Assert.Equal("system", ctx.Entry(c).Property<string>(ApplicationDbContext.DeletedByProp).CurrentValue);
	}
}
