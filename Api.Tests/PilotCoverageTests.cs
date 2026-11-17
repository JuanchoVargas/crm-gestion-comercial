using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Claims;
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
/// HOTFIX 2026-07-19 — "piloto-coverage": levanta la API REAL con
/// Pilot:Enabled=true (el gating de producción) y recorre los endpoints que
/// consume cada pantalla del piloto. Ninguno puede responder 403: un 403 aquí
/// significa que una pantalla entró al allowlist pero una de sus DEPENDENCIAS
/// no (exactamente el bug de Clientes → v1/Classifiers en producción).
/// Al agregar una pantalla al piloto, AGREGUE sus endpoints a la lista.
/// </summary>
// Misma colección que AuthPolicyTests: dos hosts en paralelo chocan con el bootstrap
// logger de Serilog ("The logger is already frozen"); en serie no.
[Collection("ApiHost")]
public class PilotCoverageTests : IClassFixture<PilotCoverageTests.PilotApiFactory> {
	private const string Tenant = "T-PILOT";

	// ── Lista mantenida POR PANTALLA del piloto ──
	private static readonly Dictionary<string, (string Method, string Url)[]> EndpointsPorPantalla = new() {
		["maestros (unidades/grupos/subgrupos/presentaciones)"] = new[] {
			("GET", "/api/v1/admin/units-of-measure?activeOnly=true"),
			("GET", "/api/v1/admin/product-groups"),
			("GET", "/api/v1/admin/product-subgroups"),
			("GET", "/api/v1/admin/presentations?activeOnly=true"),
		},
		["marcas (wizard)"] = new[] {
			("GET", "/api/v1/admin/Brands"),
		},
		["productos (form + plantilla + presentaciones)"] = new[] {
			("GET", "/api/v1/admin/Products?activeOnly=true"),
			("GET", $"/api/v1/admin/Products/{Guid.Empty}/presentations/lookup"),
		},
		["precios: listas + márgenes por marca + simulador"] = new[] {
			("GET", "/api/v1/admin/price-lists/lookup"),
			("GET", $"/api/v1/admin/price-lists/{Guid.Empty}/brand-margins"),
			("GET", $"/api/v1/admin/price-lists/{Guid.Empty}/resolve/{Guid.Empty}"),
		},
		["precios: overrides (Nuevo Precio) + costos"] = new[] {
			("GET", $"/api/v1/admin/price-list-items/lookup-price?productId={Guid.Empty}&productPresentationId={Guid.Empty}"),
			("GET", $"/api/v1/admin/product-costs/lookup?productId={Guid.Empty}&productPresentationId={Guid.Empty}"),
			// HOTFIX 2026-07-23: dependencias completas de la pantalla "Agregar precio"
			// (el bug reportado el 21/07 era de datos/UX, no de gating, pero la
			// cobertura queda explícita para que un cambio del allowlist no la rompa)
			("POST", "/api/v1/admin/price-list-items/dx"),
			("GET", $"/api/v1/admin/price-list-items/{Guid.Empty}"),
			("GET", "/api/v1/admin/Products?activeOnly=true"),
			("GET", $"/api/v1/admin/Products/{Guid.Empty}/presentations/lookup"),
			("GET", "/api/v1/admin/price-lists/lookup"),
		},
		["clientes (form completo + asignación por marca)"] = new[] {
			("GET", "/api/v1/admin/customers?activeOnly=false"),
			("GET", "/api/v1/admin/customers/localities"),
			("GET", $"/api/v1/admin/customers/{Guid.Empty}/brand-price-lists"),
			("GET", "/api/v1/admin/price-lists/lookup"),
			// El 403 que motivó este test: dropdowns departamento/ciudad
			("GET", "/api/v1/Classifiers?typeCode=departamento&activeOnly=true"),
			("GET", "/api/v1/Classifiers?typeCode=ciudad&activeOnly=true"),
		},
		// ── Bloque 5/6 — Compras + Entradas ──
		["proveedores (form + vínculo marcas)"] = new[] {
			("GET", "/api/v1/admin/Suppliers?activeOnly=false"),
			("GET", $"/api/v1/admin/Suppliers/{Guid.Empty}/brands"),
			("GET", "/api/v1/admin/Brands"), // selector de marcas del vínculo
		},
		["sugerido de compra + órdenes de compra"] = new[] {
			("GET", "/api/v1/admin/purchase-suggestions"),
			("GET", "/api/v1/admin/Warehouses?activeOnly=true"),
			("GET", $"/api/v1/admin/purchase-orders/{Guid.Empty}"),
			("GET", "/api/v1/admin/Suppliers?activeOnly=true"),
		},
		["inventario (existencias / entradas / ajustes)"] = new[] {
			("GET", $"/api/v1/admin/inventory-movements/entries/{Guid.Empty}"), // Entradas (detalle ENT-)
			("GET", "/api/v1/admin/Warehouses?activeOnly=true"),                // dropdown bodegas (Ajustes)
			("GET", "/api/v1/admin/Products?activeOnly=true"),                  // ProductPicker (cascada)
			("GET", $"/api/v1/admin/products/{Guid.Empty}/presentations/lookup"), // presentaciones del picker
			// FIX 2026-09-01: las pantallas de inventario (y Ventas/Pedidos/OC)
			// cargan bodegas desde el kardexStore → kardex/warehouses. Kardex NO
			// estaba en el allowlist y este endpoint daba 403 en producción
			// ("Error 403 en Movimientos de Inventario" del cliente).
			("GET", "/api/v1/admin/kardex/warehouses"),
			("POST", "/api/v1/admin/inventory-movements/history/dx"),           // consulta ingresos/salidas
			("GET", "/api/v1/admin/inventory-movements/creators"),              // filtro "creado por"
		},
		["kardex (consulta de movimientos)"] = new[] {
			("GET", $"/api/v1/admin/kardex?productId={Guid.Empty}&warehouseId={Guid.Empty}"),
			("GET", $"/api/v1/admin/kardex/last-unit-cost?productId={Guid.Empty}"),
			("GET", "/api/v1/admin/kardex/warehouses"),
		},
		// ── Bloque 2 — Ventas/Salidas de mostrador (venta directa) ──
		["ventas / salida directa (mostrador)"] = new[] {
			("GET", $"/api/v1/admin/sales/{Guid.Empty}"),                       // detalle de la salida
			("POST", "/api/v1/admin/sales/dx"),                                 // grid de ventas
			("GET", "/api/v1/admin/sellers"),                                   // dropdown vendedores
			("GET", "/api/v1/admin/customers?activeOnly=true"),                 // dropdown clientes
			("GET", "/api/v1/admin/Warehouses?activeOnly=true"),               // dropdown bodegas
			("GET", "/api/v1/admin/Products?activeOnly=true"),                  // ProductPicker (cascada)
			("GET", $"/api/v1/admin/products/{Guid.Empty}/presentations/lookup"), // presentaciones del picker
			("GET", $"/api/v1/admin/inventory-movements/availability?warehouseId={Guid.Empty}"), // stock por bodega
			("GET", "/api/v1/admin/kardex/warehouses"),                        // bodegas vía kardexStore
		},
		// ── Cierre de Ventas — todo el ciclo al piloto ──
		["cotizaciones (precio editable + lista cabecera)"] = new[] {
			("GET", $"/api/v1/admin/quotes/{Guid.Empty}"),
			("POST", "/api/v1/admin/quotes/dx"),
			("GET", "/api/v1/admin/customers?activeOnly=true"),
			("GET", "/api/v1/admin/price-lists/lookup"),          // selector de lista de cabecera (REQ2)
			("GET", "/api/v1/admin/products/search-presentations?q=ab"), // buscador único de líneas
			// 2026-09-01 (Bloque 4): la importación por Excel (import-template /
			// import-lines) se retiró del formulario y del API.
		},
		// 2026-09-01 (Bloque 7): resumen de documentos de prueba (solo lectura)
		["diagnóstico (documentos de prueba)"] = new[] {
			("GET", "/api/v1/admin/diagnostics/documents-summary"),
		},
		["pedidos (despacho)"] = new[] {
			("GET", $"/api/v1/admin/sales-orders/{Guid.Empty}"),
			("POST", "/api/v1/admin/sales-orders/dx"),
			("GET", "/api/v1/admin/Warehouses?activeOnly=true"),
			("GET", "/api/v1/admin/sellers"),
			("GET", "/api/v1/admin/kardex/warehouses"),                        // bodegas vía kardexStore
		},
		["cierre diario / resumen diario"] = new[] {
			("GET", "/api/v1/admin/cash-closing/summary"),
			("POST", "/api/v1/admin/cash-closing/detail/dx"),
			("GET", "/api/v1/admin/sellers"),
		},
		["cuentas (caja)"] = new[] {
			("GET", "/api/v1/admin/accounts"),
			("POST", "/api/v1/admin/accounts/dx"),
		},
		// ── 2026-09-17 (auditoría H1 / Bloque 2A): pantallas que estaban en el
		// piloto del front pero cuyo controlador no estaba en el allowlist → 403 en prod.
		["inventario valorizado (drill-down + bodega)"] = new[] {
			("GET", "/api/v1/admin/inventory/valuation?level=brand"),
			("GET", $"/api/v1/admin/inventory/valuation?level=group&brandId={Guid.Empty}"),
			("GET", $"/api/v1/admin/inventory/valuation?level=product&brandId={Guid.Empty}&groupId={Guid.Empty}&subgroupId={Guid.Empty}&warehouseId={Guid.Empty}"),
			("GET", "/api/v1/admin/Warehouses?activeOnly=true"),
		},
		["dashboard (Inicio: comercial + rentabilidad + valorización)"] = new[] {
			("GET", "/api/v1/admin/dashboard/commercial"),
			("GET", $"/api/v1/admin/dashboard/commercial?sellerId={Guid.Empty}&warehouseId={Guid.Empty}&brandId={Guid.Empty}"),
			("GET", "/api/v1/admin/dashboard/profitability"),
			("GET", "/api/v1/admin/dashboard/inventory-valuation"),
			("GET", "/api/v1/admin/dashboard/sellers"),
			("GET", "/api/v1/admin/accounts/reconciliation-summary"), // KPI de conciliación del dashboard
			("GET", "/api/v1/admin/Warehouses?activeOnly=true"),
			("GET", "/api/v1/admin/Brands"),
		},
	};

	private readonly PilotApiFactory _factory;
	public PilotCoverageTests(PilotApiFactory factory) => _factory = factory;

	[Fact]
	public async Task Piloto_TodasLasPantallas_SinDependencias403() {
		using var client = _factory.CreateClient();
		var fallas = new List<string>();

		foreach (var (pantalla, endpoints) in EndpointsPorPantalla) {
			foreach (var (method, url) in endpoints) {
				using var req = new HttpRequestMessage(new HttpMethod(method), url);
				using var res = await client.SendAsync(req);
				if (res.StatusCode == HttpStatusCode.Forbidden)
					fallas.Add($"[{pantalla}] {method} {url} → 403 (dependencia fuera del allowlist del piloto)");
				// 401 tampoco debería ocurrir: el cliente de test va autenticado
				if (res.StatusCode == HttpStatusCode.Unauthorized)
					fallas.Add($"[{pantalla}] {method} {url} → 401 (auth de test rota)");
			}
		}

		Assert.True(fallas.Count == 0,
			"Dependencias del piloto sin cubrir:\n" + string.Join("\n", fallas));
	}

	[Fact]
	public async Task Gating_SigueActivo_ParaModulosFueraDelPiloto() {
		using var client = _factory.CreateClient();
		// Control negativo: la administración de tenants NO está en el piloto → DEBE
		// dar 403. (El Dashboard, que era el control anterior, entró al piloto el
		// 2026-09-17.) Si esto falla, el gating no está activo y el test de arriba
		// no prueba nada.
		using var res = await client.GetAsync("/api/v1/admin/tenants");
		Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
	}

	/// <summary>
	/// 2026-09-17 (auditoría, Bloque 2A.2) — la suite unitaria era ciega al filtro
	/// del piloto: InventoryValuation y Dashboard tenían pantalla en el front y no
	/// estaban en el allowlist, y ningún test lo detectó. Este test recorre por
	/// reflexión TODOS los controllers del ensamblado de la API y exige que cada
	/// uno esté declarado explícitamente: en PilotScopeFilter.AllowedControllers
	/// (entra al piloto) o en PilotScopeFilter.ExcludedControllers (fuera, con su
	/// motivo). Un controller nuevo sin clasificar pone este test en rojo.
	/// </summary>
	[Fact]
	public void TodosLosControladores_EstanClasificados_EnAllowlistOExclusiones() {
		var controllers = typeof(Program).Assembly.GetTypes()
			.Where(t => t.IsClass && !t.IsAbstract && typeof(Microsoft.AspNetCore.Mvc.ControllerBase).IsAssignableFrom(t))
			.Select(t => t.Name.EndsWith("Controller", StringComparison.Ordinal) ? t.Name[..^"Controller".Length] : t.Name)
			.Distinct(StringComparer.OrdinalIgnoreCase)
			.OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
			.ToList();
		Assert.True(controllers.Count > 20, $"Reflexión sospechosa: solo {controllers.Count} controllers encontrados.");

		var allowed = new HashSet<string>(Nemedi.CRM.Api.Filters.PilotScopeFilter.AllowedControllers, StringComparer.OrdinalIgnoreCase);
		var excluded = Nemedi.CRM.Api.Filters.PilotScopeFilter.ExcludedControllers;
		var fallas = new List<string>();

		foreach (var name in controllers) {
			var inAllowed = allowed.Contains(name);
			var inExcluded = excluded.ContainsKey(name);
			if (!inAllowed && !inExcluded)
				fallas.Add($"{name}: SIN CLASIFICAR — agréguelo a Allowed (entra al piloto) o a Excluded con su motivo (PilotScopeFilter.cs)");
			if (inAllowed && inExcluded)
				fallas.Add($"{name}: está en Allowed Y en Excluded — decida una sola lista");
			if (inExcluded && string.IsNullOrWhiteSpace(excluded[name]))
				fallas.Add($"{name}: excluido sin motivo — escriba por qué queda fuera del piloto");
		}
		// Entradas muertas (controllers renombrados/borrados) también son un error:
		// mantienen abierta una puerta que ya no existe o documentan algo falso.
		foreach (var name in allowed.Concat(excluded.Keys))
			if (!controllers.Contains(name, StringComparer.OrdinalIgnoreCase))
				fallas.Add($"{name}: figura en Allowed/Excluded pero no existe ningún {name}Controller");

		Assert.True(fallas.Count == 0,
			"Clasificación del piloto incompleta:\n" + string.Join("\n", fallas));
	}

	[Fact]
	public async Task Excluidos_RespondenForbidden_ConPilotoActivo() {
		// Cada controller excluido debe estar realmente bloqueado por el gating
		// (403), no solo documentado. Se prueba con GET a la raíz de su ruta: el
		// filtro actúa por nombre de controller antes del enrutamiento fino, así
		// que un 404/405 también significaría que el gating NO lo interceptó.
		using var client = _factory.CreateClient();
		var fallas = new List<string>();
		foreach (var (name, _) in Nemedi.CRM.Api.Filters.PilotScopeFilter.ExcludedControllers) {
			var type = typeof(Program).Assembly.GetTypes().First(t => t.Name.Equals(name + "Controller", StringComparison.OrdinalIgnoreCase));
			var route = type.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.RouteAttribute), true)
				.Cast<Microsoft.AspNetCore.Mvc.RouteAttribute>().Select(r => r.Template).FirstOrDefault();
			if (route == null) { fallas.Add($"{name}: sin [Route] a nivel de clase"); continue; }
			var url = "/" + route.Replace("[controller]", name);
			// Probar la primera acción GET declarada (con parámetros de ruta rellenados),
			// porque el filtro corre DESPUÉS del enrutamiento: una URL sin acción daría
			// 404/405 sin pasar por el gating.
			var firstGet = type.GetMethods()
				.Select(m => m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.HttpGetAttribute), true).Cast<Microsoft.AspNetCore.Mvc.HttpGetAttribute>().FirstOrDefault())
				.FirstOrDefault(a => a != null);
			if (firstGet != null && !string.IsNullOrEmpty(firstGet.Template))
				url += "/" + System.Text.RegularExpressions.Regex.Replace(firstGet.Template, @"\{[^}]*guid[^}]*\}", Guid.Empty.ToString())
					.Replace("{id:int}", "1").Replace("{id}", "1");
			using var res = await client.GetAsync(url);
			if (res.StatusCode != HttpStatusCode.Forbidden)
				fallas.Add($"{name}: GET {url} → {(int)res.StatusCode} (se esperaba 403 del PilotScopeFilter)");
		}
		Assert.True(fallas.Count == 0, "Exclusiones no bloqueadas por el gating:\n" + string.Join("\n", fallas));
	}

	// ── Infraestructura: API real + gating ON + auth de test + BD in-memory ──

	public class PilotApiFactory : WebApplicationFactory<Program> {
		protected override void ConfigureWebHost(IWebHostBuilder builder) {
			builder.UseEnvironment("Development");
			// Gating de PRODUCCIÓN activo — el punto de todo este test
			builder.UseSetting("Pilot:Enabled", "true");
			// Config mínima para que Program arranque sin appsettings locales
			builder.UseSetting("Jwt:Key", "clave-de-pruebas-integracion-0123456789-abcdef");
			builder.UseSetting("ConnectionStrings:DefaultConnection", "Server=(none);Database=(none);");

			builder.ConfigureServices(services => {
				// BD in-memory en lugar de SQL Server
				var descriptor = services.SingleOrDefault(d => d.ServiceType == typeof(DbContextOptions<ApplicationDbContext>));
				if (descriptor != null) services.Remove(descriptor);
				services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase("pilot-coverage"));

				// Autenticación de test: todas las requests van como Admin del
				// tenant de prueba (el gating actúa DESPUÉS de autenticar; con
				// anónimo todo daría 401 y el allowlist no se ejercitaría)
				services.AddAuthentication(o => {
					o.DefaultAuthenticateScheme = "Test";
					o.DefaultChallengeScheme = "Test";
				}).AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", _ => { });
			});
		}
	}

	private class TestAuthHandler : AuthenticationHandler<AuthenticationSchemeOptions> {
		public TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options,
			ILoggerFactory logger, UrlEncoder encoder)
			: base(options, logger, encoder) { }

		protected override Task<AuthenticateResult> HandleAuthenticateAsync() {
			var identity = new ClaimsIdentity(new[] {
				new Claim("tenant_id", Tenant),
				new Claim(ClaimTypes.Role, "Admin"),
				new Claim(ClaimTypes.Email, "pilot-coverage@test.local"),
				new Claim(ClaimTypes.GivenName, "Pilot"),
				new Claim(ClaimTypes.Surname, "Coverage"),
				new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
			}, "Test");
			var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), "Test");
			return Task.FromResult(AuthenticateResult.Success(ticket));
		}
	}
}
