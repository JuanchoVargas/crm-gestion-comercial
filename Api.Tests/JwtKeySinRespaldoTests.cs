using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nemedi.CRM.Infrastructure.Data;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// La API NO puede firmar ni validar tokens con una clave de respaldo: sin Jwt:Key, con una clave
/// vacía, con el marcador que viaja en Api/web.config o en appsettings.example.json,
/// o con una clave demasiado corta para HS256, la aplicación no arranca.
/// Si alguien reintroduce un "?? clave-por-defecto" o vuelve a leer Jwt:Key por
/// fuera de JwtKeyGuard, estos tests se ponen en rojo.
/// </summary>
[Collection("ApiHost")]
public class JwtKeySinRespaldoTests {
	private const string ClaveValida = "clave-de-pruebas-integracion-0123456789-abcdef";

	public static IEnumerable<object?[]> ClavesInvalidas() => new[] {
		new object?[] { null },                       // falta
		new object?[] { "" },                         // vacía
		new object?[] { "   " },                      // solo espacios
		new object?[] { "__LA_INYECTA_EL_DESPLIEGUE__" }, // marcador de Api/web.config sin reemplazar
		new object?[] { "REPLACE_WITH_A_STRONG_RANDOM_SECRET_AT_LEAST_64_CHARS_LONG_XXXXXXXX" }, // appsettings.example.json
		new object?[] { "<clave larga aleatoria>" },  // marcador con forma de ejemplo
		new object?[] { "corta-123" },                // < 32 bytes: HS256 la rechaza al firmar
	};

	[Theory]
	[MemberData(nameof(ClavesInvalidas))]
	public void SinClaveValida_LaApiNoArranca(string? clave) {
		using var factory = new JwtKeyFactory(clave);
		var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
		var mensajes = Mensajes(ex);
		Assert.True(mensajes.Contains("Jwt:Key"),
			$"La API debió negarse a arrancar por Jwt:Key; falló por otra cosa:\n{mensajes}");
	}

	[Theory]
	[MemberData(nameof(ClavesInvalidas))]
	public void SinClaveValida_ElGuardLaRechaza(string? clave) {
		var config = new ConfigurationBuilder()
			.AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Key"] = clave })
			.Build();
		var ex = Assert.Throws<InvalidOperationException>(() => Nemedi.CRM.Api.Infrastructure.JwtKeyGuard.ObtenerClave(config));
		Assert.Contains("Jwt:Key", ex.Message);
		// El mensaje nunca repite el valor recibido (podría ser una clave real mal puesta).
		if (!string.IsNullOrWhiteSpace(clave)) Assert.DoesNotContain(clave, ex.Message);
	}

	[Fact]
	public async Task ConClaveValida_LaApiArrancaYResponde() {
		using var factory = new JwtKeyFactory(ClaveValida);
		using var client = factory.CreateClient();
		using var ping = await client.GetAsync("/v1/test/ping");
		Assert.Equal(HttpStatusCode.OK, ping.StatusCode);
	}

	/// <summary>
	/// Un solo punto lee Jwt:Key: JwtKeyGuard. Cualquier otro lector (Program.cs,
	/// AuthController, un controller nuevo) podría traer su propio respaldo.
	/// </summary>
	[Fact]
	public void SoloJwtKeyGuardLeeLaClave() {
		var apiDir = Path.Combine(RepoRoot(), "Api");
		var lectores = Directory.EnumerateFiles(apiDir, "*.cs", SearchOption.AllDirectories)
			.Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
				&& !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
			// "Jwt:Key" / "Jwt__Key" directos, o la sección completa (GetSection("Jwt")["Key"], Bind…)
			.Where(f => Regex.IsMatch(File.ReadAllText(f), @"[""']Jwt(:|__)Key[""']|GetSection\(\s*[""']Jwt[""']\s*\)"))
			.Select(f => Path.GetRelativePath(apiDir, f).Replace('\\', '/'))
			.ToList();
		Assert.Equal(new[] { "Infrastructure/JwtKeyGuard.cs" }, lectores);
	}

	/// <summary>
	/// Api/web.config viaja en el repo: su Jwt__Key solo puede ser el marcador que
	/// reemplaza el despliegue.
	/// </summary>
	[Fact]
	public void WebConfigVersionado_SoloLlevaElMarcador() {
		var webConfig = File.ReadAllText(Path.Combine(RepoRoot(), "Api", "web.config"));
		var m = Regex.Match(webConfig, @"name=""Jwt__Key""\s+value=""(?<v>[^""]*)""");
		Assert.True(m.Success, "Api/web.config debe declarar Jwt__Key (con el marcador) para que el despliegue la llene.");
		Assert.True(m.Groups["v"].Value == "__LA_INYECTA_EL_DESPLIEGUE__",
			"Api/web.config tiene un valor de Jwt__Key distinto del marcador: una clave no puede vivir en el repo.");
	}

	private static string Mensajes(Exception ex) {
		var partes = new List<string>();
		for (var e = ex; e != null; e = e.InnerException) partes.Add($"{e.GetType().Name}: {e.Message}");
		if (ex is AggregateException agg) partes.AddRange(agg.Flatten().InnerExceptions.Select(e => $"{e.GetType().Name}: {e.Message}"));
		return string.Join("\n", partes);
	}

	private static string RepoRoot() {
		var d = new DirectoryInfo(AppContext.BaseDirectory);
		while (d != null && !(Directory.Exists(Path.Combine(d.FullName, "Api")) && Directory.Exists(Path.Combine(d.FullName, "Api.Tests"))))
			d = d.Parent;
		return d?.FullName ?? throw new InvalidOperationException("No se encontró la raíz del repo desde " + AppContext.BaseDirectory);
	}

	// ── API real con la clave indicada. La fuente en memoria va al final: gana sobre
	// cualquier appsettings local o variable de entorno, y un null "borra" la clave.
	private sealed class JwtKeyFactory : WebApplicationFactory<Program> {
		private readonly string? _clave;
		public JwtKeyFactory(string? clave) => _clave = clave;
		protected override void ConfigureWebHost(IWebHostBuilder builder) {
			builder.UseEnvironment("Development");
			builder.UseSetting("Pilot:Enabled", "false");
			builder.UseSetting("ConnectionStrings:DefaultConnection", "Server=(none);Database=(none);");
			builder.ConfigureAppConfiguration((_, cfg) =>
				cfg.AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Key"] = _clave }));
			builder.ConfigureServices(services => {
				var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(DbContextOptions<ApplicationDbContext>));
				if (descriptor != null) services.Remove(descriptor);
				services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase("jwt-key-" + Guid.NewGuid()));
			});
		}
	}
}
