using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nemedi.CRM.Infrastructure.Data;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// 2026-09-17 (auditoría H9 / Bloque 2C) — la política de fallback de Program.cs
/// (RequireAuthenticatedUser) es lo que protege el ensamblado cuando el piloto
/// se apague. Este test levanta la API con Pilot:Enabled=FALSE y SIN ningún
/// token, y recorre por reflexión todas las acciones GET/POST de todos los
/// controllers: las que no llevan [AllowAnonymous] deben responder 401; las que
/// sí lo llevan deben ser exactamente las públicas conocidas (login, validate-email,
/// activar/recuperar, ping/health). Un endpoint nuevo anónimo por descuido
/// aparece aquí, no en producción.
/// </summary>
[Collection("ApiHost")]
public class AuthPolicyTests : IClassFixture<AuthPolicyTests.NoPilotAnonymousApiFactory> {
	private readonly NoPilotAnonymousApiFactory _factory;
	public AuthPolicyTests(NoPilotAnonymousApiFactory factory) => _factory = factory;

	// Endpoints públicos por diseño (sin token). Cualquier otro [AllowAnonymous]
	// es una decisión nueva que debe agregarse aquí a propósito.
	private static readonly HashSet<string> PublicosEsperados = new(StringComparer.OrdinalIgnoreCase) {
		"Auth.Ping", "Auth.Login", "Auth.ValidateEmail", "Auth.Logout",
		"Usuario.Email", "Usuario.Registrar", "Usuario.Recuperar", "Usuario.Reenviar", "Usuario.Activar", "Usuario.Resetear",
		"Test.Ping", "Test.Health",
		// Diagnostics: [AllowAnonymous] pero cada acción rechaza fuera de Development (código propio)
		"Diagnostics.MailTest", "Diagnostics.TenantFilters", "Diagnostics.EmailConfig", "Diagnostics.SmtpProbe",
	};

	private static IEnumerable<(string Controller, string Action, string Method, string Url, bool Anonymous)> Acciones() {
		var controllers = typeof(Program).Assembly.GetTypes()
			.Where(t => t.IsClass && !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t));
		foreach (var type in controllers) {
			var name = type.Name.EndsWith("Controller") ? type.Name[..^"Controller".Length] : type.Name;
			var route = type.GetCustomAttributes<RouteAttribute>(true).Select(r => r.Template).FirstOrDefault();
			if (route == null) continue;
			var classAnon = type.GetCustomAttributes<AllowAnonymousAttribute>(true).Any();
			foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)) {
				var http = m.GetCustomAttributes<HttpMethodAttribute>(true).FirstOrDefault();
				if (http == null) continue;
				var verb = http.HttpMethods.First();
				if (verb != "GET" && verb != "POST") continue;
				var template = http.Template ?? "";
				// Parámetros de ruta: rellenar para que el enrutamiento resuelva la acción
				template = Regex.Replace(template, @"\{[^}]*guid[^}]*\}", Guid.Empty.ToString());
				template = Regex.Replace(template, @"\{[^}]*int[^}]*\}", "1");
				template = Regex.Replace(template, @"\{[^}]+\}", "x");
				var url = "/" + route.Replace("[controller]", name).TrimEnd('/') + (template.Length > 0 ? "/" + template : "");
				var anon = classAnon || m.GetCustomAttributes<AllowAnonymousAttribute>(true).Any();
				yield return (name, m.Name, verb, url, anon);
			}
		}
	}

	[Fact]
	public async Task SinToken_ConPilotoApagado_TodoLoNoPublicoResponde401() {
		using var client = _factory.CreateClient();
		var fallas = new List<string>();
		int probadas = 0;
		foreach (var (controller, action, method, url, anonymous) in Acciones()) {
			if (anonymous) continue;
			probadas++;
			using var req = new HttpRequestMessage(new HttpMethod(method), url);
			if (method == "POST") req.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
			using var res = await client.SendAsync(req);
			if (res.StatusCode != HttpStatusCode.Unauthorized)
				fallas.Add($"{controller}.{action}: {method} {url} → {(int)res.StatusCode} sin token (se esperaba 401)");
		}
		Assert.True(probadas > 100, $"Reflexión sospechosa: solo {probadas} acciones probadas.");
		Assert.True(fallas.Count == 0,
			"Endpoints alcanzables SIN token con el piloto apagado (la FallbackPolicy no los cubre):\n" + string.Join("\n", fallas));
	}

	[Fact]
	public void AllowAnonymous_SoloEnLosEndpointsPublicosConocidos() {
		var anonimos = Acciones().Where(a => a.Anonymous).Select(a => $"{a.Controller}.{a.Action}").Distinct().ToList();
		var inesperados = anonimos.Where(a => !PublicosEsperados.Contains(a)).ToList();
		var faltantes = PublicosEsperados.Where(p => !anonimos.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();
		Assert.True(inesperados.Count == 0 && faltantes.Count == 0,
			(inesperados.Count > 0 ? "[AllowAnonymous] NO previsto (decida si debe ser público y agréguelo a PublicosEsperados):\n  " + string.Join("\n  ", inesperados) + "\n" : "") +
			(faltantes.Count > 0 ? "Públicos esperados que ya no llevan [AllowAnonymous] (¿se rompió el login/activación?):\n  " + string.Join("\n  ", faltantes) : ""));
	}

	[Fact]
	public async Task SinToken_LosPublicos_NoDan401() {
		using var client = _factory.CreateClient();
		using var ping = await client.GetAsync("/v1/test/ping");
		using var health = await client.GetAsync("/v1/test/health");
		using var login = await client.PostAsync("/api/v1/auth/login", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
		Assert.Equal(HttpStatusCode.OK, ping.StatusCode);
		Assert.Equal(HttpStatusCode.OK, health.StatusCode);
		// login con cuerpo vacío: llega a la acción (400 de validación), no lo frena la política
		Assert.Equal(HttpStatusCode.BadRequest, login.StatusCode);
	}

	// ── API real, piloto APAGADO, autenticación JWT real (sin handler de prueba) ──
	public class NoPilotAnonymousApiFactory : WebApplicationFactory<Program> {
		protected override void ConfigureWebHost(IWebHostBuilder builder) {
			builder.UseEnvironment("Development");
			builder.UseSetting("Pilot:Enabled", "false");
			builder.UseSetting("Jwt:Key", "clave-de-pruebas-integracion-0123456789-abcdef");
			builder.UseSetting("ConnectionStrings:DefaultConnection", "Server=(none);Database=(none);");
			builder.ConfigureServices(services => {
				var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(DbContextOptions<ApplicationDbContext>));
				if (descriptor != null) services.Remove(descriptor);
				services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase("auth-policy"));
			});
		}
	}
}
