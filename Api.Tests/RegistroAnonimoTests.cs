using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nemedi.CRM.Api.Infrastructure.Email;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// oct 2026 — POST v1/usuario/registrar es anónimo y está en el piloto. Antes asignaba el rol que
/// llegara en RoleId (buscado por Id o por NOMBRE: "Admin", "SuperAdmin"), así que cualquiera con un
/// buzón de los dominios de los tenants podía darse de alta como Admin. Ahora el registro anónimo
/// SIEMPRE asigna el rol básico "User". La API se levanta con el piloto encendido, como en producción.
/// </summary>
[Collection("ApiHost")]
public class RegistroAnonimoTests : IClassFixture<RegistroAnonimoTests.RegistroApiFactory> {
	private readonly RegistroApiFactory _factory;
	public RegistroAnonimoTests(RegistroApiFactory factory) => _factory = factory;

	[Theory]
	[InlineData("Admin")]
	[InlineData("SuperAdmin")]
	[InlineData("admin")]
	[InlineData("Vendedor")]
	[InlineData("1")]   // código numérico viejo de Admin
	[InlineData("")]
	[InlineData(null)]
	public async Task Registro_anonimo_siempre_asigna_el_rol_User(string? roleId) {
		await SembrarAsync();
		var email = $"registro.{Guid.NewGuid():N}@demo.example.com";
		var resp = await Registrar(new { roleId, firstName = "Prueba", lastName = "Registro", email });

		Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
		Assert.Equal(new[] { "User" }, await RolesDe(email));
	}

	[Fact]
	public async Task Registro_anonimo_con_el_Id_del_rol_Admin_tambien_queda_User() {
		await SembrarAsync();
		string adminId;
		using (var scope = _factory.Services.CreateScope()) {
			var roles = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
			adminId = (await roles.FindByNameAsync("Admin"))!.Id;
		}
		var email = $"registro.{Guid.NewGuid():N}@demo.example.com";
		var resp = await Registrar(new { roleId = adminId, firstName = "Prueba", lastName = "Registro", email });

		Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
		Assert.Equal(new[] { "User" }, await RolesDe(email));
	}

	[Fact]
	public async Task Registro_anonimo_sin_RoleId_queda_User() {
		await SembrarAsync();
		var email = $"registro.{Guid.NewGuid():N}@demo.example.com";
		var resp = await Registrar(new { firstName = "Prueba", lastName = "Registro", email });

		Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
		Assert.Equal(new[] { "User" }, await RolesDe(email));
	}

	private async Task<HttpResponseMessage> Registrar(object body) {
		using var client = _factory.CreateClient();
		return await client.PostAsJsonAsync("/v1/usuario/registrar", body);
	}

	private async Task<string[]> RolesDe(string email) {
		using var scope = _factory.Services.CreateScope();
		var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
		var user = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == email);
		var roleIds = await db.UserRoles.Where(ur => ur.UserId == user.Id).Select(ur => ur.RoleId).ToListAsync();
		return await db.Roles.IgnoreQueryFilters().Where(r => roleIds.Contains(r.Id)).Select(r => r.Name!).OrderBy(n => n).ToArrayAsync();
	}

	private static readonly SemaphoreSlim Siembra = new(1, 1);
	private async Task SembrarAsync() {
		await Siembra.WaitAsync();
		try {
			using var scope = _factory.Services.CreateScope();
			var roles = scope.ServiceProvider.GetRequiredService<RoleManager<Role>>();
			foreach (var nombre in new[] { "Admin", "SuperAdmin", "User", "Vendedor" }) {
				if (await roles.FindByNameAsync(nombre) == null)
					await roles.CreateAsync(new Role { Name = nombre });
			}
			var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
			if (!await db.Tenants.IgnoreQueryFilters().AnyAsync(t => t.Code == "DEMO")) {
				db.Tenants.Add(new Tenant { Id = Guid.NewGuid(), Code = "DEMO", BusinessName = "Demo (pruebas)" });
				await db.SaveChangesAsync();
			}
		} finally {
			Siembra.Release();
		}
	}

	/// <summary>API con el piloto ENCENDIDO (como producción), BD en memoria y correo de mentiras.</summary>
	public class RegistroApiFactory : WebApplicationFactory<Program> {
		protected override void ConfigureWebHost(IWebHostBuilder builder) {
			builder.UseEnvironment("Development");
			builder.UseSetting("Pilot:Enabled", "true");
			builder.UseSetting("Jwt:Key", "clave-de-pruebas-integracion-0123456789-abcdef");
			builder.UseSetting("ConnectionStrings:DefaultConnection", "Server=(none);Database=(none);");
			builder.ConfigureServices(services => {
				var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(DbContextOptions<ApplicationDbContext>));
				if (descriptor != null) services.Remove(descriptor);
				services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase("registro-anonimo"));
				services.RemoveAll<IEmailService>();
				services.AddSingleton<IEmailService, CorreoDePrueba>();
			});
		}
	}

	private sealed class CorreoDePrueba : IEmailService {
		public Task SendAsync(string toEmail, string subject, string bodyHtml, CancellationToken ct = default) => Task.CompletedTask;
		public Task SendUsingTemplateAsync(string toEmail, string subject, string bodyInnerHtml, string tenantName,
			string? tenantPhone = null, string? tenantAddress = null, string? tenantCity = null, string? tenantState = null,
			string? tenantCountry = null, string? tenantLogoUrl = null, string? tenantLogoAlt = null, CancellationToken ct = default) => Task.CompletedTask;
	}
}
