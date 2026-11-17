using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nemedi.CRM.Api.Infrastructure;
using Nemedi.CRM.Api.Infrastructure.Middleware;
using Nemedi.CRM.Infrastructure.Data;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// oct 2026 — los errores del servidor no mandan datos de la excepción al cliente: mensaje
/// genérico con el código de seguimiento, y la excepción solo al log. Se prueba el helper,
/// el código que manda el cliente y, con la API levantada en entorno Production, el
/// manejador de errores no controlados y el 400 de un JSON mal formado.
/// </summary>
[Collection("ApiHost")]
public class ServerErrorsTests : IClassFixture<ServerErrorsTests.ProductionApiFactory> {
	private const string DetalleSecreto = "detalle-interno-de-la-excepcion";
	private readonly ProductionApiFactory _factory;
	public ServerErrorsTests(ProductionApiFactory factory) => _factory = factory;

	[Fact]
	public void Mensaje_lleva_el_motivo_de_la_pantalla_y_el_codigo() {
		Assert.Equal("No se pudo guardar. Ocurrió un error en el servidor. Si continúa, avise a soporte con este código: abc-123",
			ServerErrors.Message("No se pudo guardar.", "abc-123"));
		Assert.Equal("Ocurrió un error en el servidor. Si continúa, avise a soporte con este código: abc-123",
			ServerErrors.Message(null, "abc-123"));
		Assert.Equal("Ocurrió un error en el servidor. Intente de nuevo.", ServerErrors.Message(null, ""));
	}

	[Theory]
	[InlineData("3f2b8c1e-9d4a-4f6b-8e2a-1c0d9b7a6e5f", true)] // UUID del front
	[InlineData("0123456789abcdef0123456789abcdef", true)]     // Guid "n" del middleware
	[InlineData("cod_prueba.1", true)]
	[InlineData("", false)]
	[InlineData("con espacio", false)]
	[InlineData("comilla\"", false)]
	[InlineData("{CorrelationId}", false)]
	public void Codigo_del_cliente_solo_se_acepta_con_forma_de_codigo(string valor, bool esperado) {
		Assert.Equal(esperado, CorrelationIdMiddleware.IsValid(valor));
	}

	[Fact]
	public void Codigo_del_cliente_de_mas_de_64_caracteres_no_se_acepta() {
		Assert.True(CorrelationIdMiddleware.IsValid(new string('a', 64)));
		Assert.False(CorrelationIdMiddleware.IsValid(new string('a', 65)));
	}

	[Fact]
	public async Task Middleware_reemplaza_un_codigo_no_valido_por_uno_generado() {
		var context = new DefaultHttpContext();
		context.Request.Headers[CorrelationIdMiddleware.HeaderName] = "no valido <script>";
		string? enLaPeticion = null;
		var middleware = new CorrelationIdMiddleware(ctx => { enLaPeticion = CorrelationIdMiddleware.Get(ctx); return Task.CompletedTask; });
		await middleware.InvokeAsync(context);
		Assert.Matches("^[0-9a-f]{32}$", enLaPeticion);

		var valido = new DefaultHttpContext();
		valido.Request.Headers[CorrelationIdMiddleware.HeaderName] = "codigo-del-front-1";
		await middleware.InvokeAsync(valido);
		Assert.Equal("codigo-del-front-1", enLaPeticion);
	}

	[Fact]
	public async Task Production_error_no_controlado_responde_generico_con_codigo_y_sin_la_excepcion() {
		using var client = _factory.CreateClient();
		using var req = new HttpRequestMessage(HttpMethod.Get, "/pruebas-errores/no-controlado");
		req.Headers.Add(CorrelationIdMiddleware.HeaderName, "codigo-de-prueba-500");
		var resp = await client.SendAsync(req);
		var body = await resp.Content.ReadAsStringAsync();

		Assert.Equal(HttpStatusCode.InternalServerError, resp.StatusCode);
		Assert.DoesNotContain(DetalleSecreto, body);
		Assert.DoesNotContain("InvalidOperationException", body);
		Assert.DoesNotContain(" at ", body);
		using var json = JsonDocument.Parse(body);
		Assert.Equal("codigo-de-prueba-500", json.RootElement.GetProperty("correlationId").GetString());
		Assert.Equal("Ocurrió un error en el servidor. Si continúa, avise a soporte con este código: codigo-de-prueba-500",
			json.RootElement.GetProperty("error").GetString());
		Assert.Equal("codigo-de-prueba-500", resp.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single());
	}

	[Fact]
	public async Task Production_error_controlado_usa_el_codigo_generado_si_el_del_cliente_no_es_valido() {
		using var client = _factory.CreateClient();
		using var req = new HttpRequestMessage(HttpMethod.Get, "/pruebas-errores/controlado");
		req.Headers.TryAddWithoutValidation(CorrelationIdMiddleware.HeaderName, "codigo con espacios");
		var resp = await client.SendAsync(req);
		var body = await resp.Content.ReadAsStringAsync();

		Assert.Equal(HttpStatusCode.InternalServerError, resp.StatusCode);
		Assert.DoesNotContain(DetalleSecreto, body);
		using var json = JsonDocument.Parse(body);
		var codigo = json.RootElement.GetProperty("correlationId").GetString();
		Assert.Matches("^[0-9a-f]{32}$", codigo);
		Assert.StartsWith("No se pudo hacer la prueba. Ocurrió un error en el servidor.", json.RootElement.GetProperty("error").GetString());
		// La cabecera trae el mismo código que el cuerpo y que el log
		Assert.Equal(codigo, resp.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single());
	}

	[Fact]
	public async Task Json_mal_formado_responde_400_sin_el_mensaje_de_System_Text_Json() {
		using var client = _factory.CreateClient();
		// email numérico donde se espera texto: antes el 400 decía "The JSON value could not be
		// converted to System.String. Path: $.email | LineNumber: 0 | BytePositionInLine: …"
		using var content = new StringContent("{\"email\": 123, \"password\": \"x\"}", Encoding.UTF8, "application/json");
		var resp = await client.PostAsync("/v1/auth/login", content);
		var body = await resp.Content.ReadAsStringAsync();

		Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
		// Es el 400 de validación del JSON (no otro 400): trae el campo con el error
		Assert.Contains("\"$.email\"", body);
		Assert.DoesNotContain("System.", body);
		Assert.DoesNotContain("could not be converted", body);
		Assert.DoesNotContain("BytePositionInLine", body);
	}

	/// <summary>API en entorno Production (sin piloto), con un controller de prueba que lanza excepciones.</summary>
	public class ProductionApiFactory : WebApplicationFactory<Program> {
		protected override void ConfigureWebHost(IWebHostBuilder builder) {
			builder.UseEnvironment("Production");
			builder.UseSetting("Pilot:Enabled", "false");
			// El appsettings.json local restringe AllowedHosts al dominio real: el host de pruebas es localhost
			builder.UseSetting("AllowedHosts", "*");
			// En Production la API exige Cors:AllowedOrigins; sin appsettings.json local hay que darla aquí
			builder.UseSetting("Cors:AllowedOrigins:0", "http://localhost:3000");
			builder.UseSetting("Jwt:Key", "clave-de-pruebas-integracion-0123456789-abcdef");
			builder.UseSetting("ConnectionStrings:DefaultConnection", "Server=(none);Database=(none);");
			builder.ConfigureServices(services => {
				var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(DbContextOptions<ApplicationDbContext>));
				if (descriptor != null) services.Remove(descriptor);
				services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase("server-errors"));
				services.AddControllers().AddApplicationPart(typeof(PruebasErroresController).Assembly);
			});
		}
	}
}

/// <summary>Solo para ServerErrorsTests: un error no controlado y uno controlado con ServerErrors.</summary>
[ApiController]
[AllowAnonymous]
[Route("pruebas-errores")]
public class PruebasErroresController : ControllerBase {
	[HttpGet("no-controlado")]
	public IActionResult NoControlado() => throw new InvalidOperationException("detalle-interno-de-la-excepcion");

	[HttpGet("controlado")]
	public IActionResult Controlado() {
		try {
			throw new InvalidOperationException("detalle-interno-de-la-excepcion");
		} catch (Exception ex) {
			return ServerErrors.Result(this, ex, "No se pudo hacer la prueba.");
		}
	}
}
