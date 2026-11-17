using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nemedi.CRM.Infrastructure.Data;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// 2026-10-08 — /usuario/ed (crear/editar usuarios, roles y contraseñas) debe exigir Admin/SuperAdmin.
/// Antes solo pedía sesión (FallbackPolicy): un usuario con rol User —como los que crea el registro
/// anónimo— llegaba a la acción. Este test comprueba la COMPUERTA de autorización, no un abuso real:
/// con rol User la respuesta es 403; con rol Admin NO es 403 (llega a la acción y devuelve 400 por el
/// cuerpo vacío). Sin el [Authorize(Policy="AdminOnly")] el caso User no da 403 y el test falla.
/// </summary>
[Collection("ApiHost")]
public class UsuarioEdAuthorizationTests : IClassFixture<UsuarioEdAuthorizationTests.RoleHeaderApiFactory> {
	private readonly RoleHeaderApiFactory _factory;
	public UsuarioEdAuthorizationTests(RoleHeaderApiFactory factory) => _factory = factory;

	private async Task<HttpResponseMessage> PostEdAsync(string? role) {
		var client = _factory.CreateClient();
		using var req = new HttpRequestMessage(HttpMethod.Post, "/v1/usuario/ed") {
			Content = new StringContent("{}", Encoding.UTF8, "application/json"),
		};
		if (role != null) req.Headers.Add("X-Test-Role", role);
		return await client.SendAsync(req);
	}

	[Fact]
	public async Task Ed_ConRolUser_Responde403() {
		using var res = await PostEdAsync("User");
		Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
	}

	[Fact]
	public async Task Ed_ConRolVendedor_Responde403() {
		using var res = await PostEdAsync("Vendedor");
		Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
	}

	[Fact]
	public async Task Ed_SinSesion_Responde401() {
		using var res = await PostEdAsync(null);
		Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
	}

	[Fact]
	public async Task Ed_ConRolAdmin_NoEs403_LlegaALaAccion() {
		using var res = await PostEdAsync("Admin");
		Assert.NotEqual(HttpStatusCode.Forbidden, res.StatusCode);
		Assert.NotEqual(HttpStatusCode.Unauthorized, res.StatusCode);
		// Cuerpo vacío → la acción responde 400 "Email requerido" (prueba que la política la deja pasar)
		Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
	}

	// API real, piloto apagado; el rol lo fija el encabezado X-Test-Role (sin encabezado = anónimo)
	public class RoleHeaderApiFactory : WebApplicationFactory<Program> {
		protected override void ConfigureWebHost(IWebHostBuilder builder) {
			builder.UseEnvironment("Development");
			builder.UseSetting("Pilot:Enabled", "false");
			builder.UseSetting("Jwt:Key", "clave-de-pruebas-integracion-0123456789-abcdef");
			builder.UseSetting("ConnectionStrings:DefaultConnection", "Server=(none);Database=(none);");
			builder.ConfigureServices(services => {
				var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(DbContextOptions<ApplicationDbContext>));
				if (descriptor != null) services.Remove(descriptor);
				services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase("usuario-ed-authz"));
				services.AddAuthentication(o => {
					o.DefaultAuthenticateScheme = "Test";
					o.DefaultChallengeScheme = "Test";
				}).AddScheme<AuthenticationSchemeOptions, RoleHeaderAuthHandler>("Test", _ => { });
			});
		}
	}

	private class RoleHeaderAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions> {
		public RoleHeaderAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
			ILoggerFactory logger, UrlEncoder encoder) : base(options, logger, encoder) { }

		protected override Task<AuthenticateResult> HandleAuthenticateAsync() {
			if (!Request.Headers.TryGetValue("X-Test-Role", out var role) || string.IsNullOrWhiteSpace(role))
				return Task.FromResult(AuthenticateResult.NoResult()); // sin encabezado = anónimo → 401
			var identity = new ClaimsIdentity(new[] {
				new Claim("tenant_id", "550e8400-e29b-41d4-a716-446655440005"),
				new Claim(ClaimTypes.Role, role.ToString()),
				new Claim(ClaimTypes.NameIdentifier, "test-user"),
			}, "Test");
			var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), "Test");
			return Task.FromResult(AuthenticateResult.Success(ticket));
		}
	}
}
