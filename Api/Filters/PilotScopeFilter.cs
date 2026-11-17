using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Nemedi.CRM.Api.Filters;

/// <summary>
/// Feature gating del piloto F2 (alcance: catálogo + login).
/// Con Pilot:Enabled=true (producción), SOLO los controllers del allowlist
/// responden; el resto devuelve 403 para cualquier usuario y verbo. Esta es
/// la barrera de seguridad — el menú del front solo esconde los accesos
/// (VITE_PILOT_F2), ocultar el botón no es seguridad.
/// El allowlist es fijo en código a propósito: ampliar el alcance del piloto
/// debe pasar por un release, no por un cambio de configuración en caliente.
/// </summary>
public class PilotScopeFilter : IAuthorizationFilter {
    private readonly IConfiguration _config;

    // Nombres de controller (sin sufijo "Controller") habilitados en F2
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase) {
        "Auth",               // login / me / logout / change-password
        "Usuario",            // perfil del usuario autenticado
        "UnitsOfMeasure",     // maestros
        "ProductGroups",
        "ProductSubgroups",
        "PresentationsAdmin",
        "BrandsAdmin",        // marcas + wizard (groups/subgroups/presentations)
        "ProductsAdmin",      // productos + presentaciones + captura PC/PVP
        "LegacyProducts",     // grid de producto.vue (producto/dx) — pendiente migrar al endpoint moderno
        // Sprint 2: motor de listas de precios
        "PriceLists",         // listas + márgenes por marca + resolve/simulador
        "PriceListItems",     // overrides por presentación ("Nuevo Precio")
        "ProductCosts",       // costos PC/último de compra (lookup que usa Nuevo Precio)
        // Sprint 3 / 1c: generador masivo RECONVERTIDO sobre IPriceResolutionService
        // (la lógica de cálculo de enero fue eliminada)
        "PriceGeneration",
        // Sprint 3 / 2: clientes spec funcional (ruta por localidad, listas
        // cliente×marca). El resto de Ventas sigue fuera.
        "CustomersAdmin",
        // HOTFIX 2026-07-19: dependencia de la pantalla de Clientes — los
        // dropdowns departamento/ciudad leen v1/Classifiers. Este controller
        // es SOLO LECTURA (GET/query/GetById); el CRUD vive en
        // ClassifiersAdmin, que sigue fuera del piloto.
        "Classifiers",
        // ── Bloque 5/6 — Compras + Entradas ────────────────────────────────
        "SuppliersAdmin",       // proveedores + vínculo proveedor↔marcas
        "PurchaseSuggestions",  // sugerido de compra (faltantes → OC borrador)
        "PurchaseOrders",       // OC + emisión + recepción contra factura
        "Warehouses",           // bodegas (selector en sugerido/OC/recepción)
        "InventoryMovements",   // Existencias (stock+mín editable), Entradas (ENT-), Movimientos, Ajustes
        // FIX 2026-09-01: Kardex es SOLO LECTURA (kardex/consulta, last-unit-cost,
        // warehouses). Su endpoint /warehouses alimenta los selectores de bodega de
        // Movimientos/Ajustes/Ventas/Pedidos/OC — sin él, esas pantallas daban 403
        // en producción con el piloto activo.
        "Kardex",
        // ── Bloque 2 — Ventas/Salidas de mostrador (venta directa) ─────────────
        "SalesDocuments",       // venta directa: crear/confirmar (SAL-)/pagos/anular/imprimir
        "Sellers",              // vendedores (selector de la venta)
        // ── Cierre de Ventas — todo el ciclo entra al piloto ───────────────────
        "Quotes",               // cotizaciones (precio editable, lista de cabecera, import Excel)
        "SalesOrders",          // pedidos + despacho (genera la salida)
        "CashClosing",          // cierre diario / resumen diario (ventas/costo/utilidad/vendedor/marca)
        "Accounts",             // cuentas de dinero (caja) por método de pago
        "AccountMovements",     // libro de movimientos de cuentas
        // 2026-09-01 (Bloque 7): resumen SOLO LECTURA de documentos transaccionales
        // del tenant, para que el equipo técnico limpie datos de prueba por SQL.
        // No expone borrado alguno.
        "DiagnosticsAdmin",
        // ── 2026-09-17 (auditoría H1 / Bloque 2A) ─────────────────────────────
        // Inventario Valorizado (drill-down marca→grupo→subgrupo→producto) y el
        // Dashboard (Inicio de todo usuario: comercial + rentabilidad + KPI de
        // valorización). Ambos tenían pantalla y ruta en el piloto pero no estaban
        // aquí → 403 en producción con la v1.0.20260904.1.
        "InventoryValuation",
        "Dashboard",
    };

    // ── Controladores FUERA del piloto, declarados a propósito con su motivo ──
    // PilotCoverageTests.TodosLosControladores_EstanClasificados recorre por
    // reflexión todos los controllers del ensamblado y exige que cada uno esté
    // en Allowed o aquí. Un controller nuevo sin clasificar pone el test en rojo:
    // la decisión "entra / no entra al piloto" tiene que ser explícita.
    private static readonly Dictionary<string, string> Excluded = new(StringComparer.OrdinalIgnoreCase) {
        ["ClassifiersAdmin"]      = "CRUD de clasificadores (pantalla Administración » Clasificadores, oculta en el piloto). El piloto solo lee vía Classifiers.",
        ["ClassifierTypesAdmin"]  = "CRUD de tipos de clasificador (SuperAdmin), pantalla oculta en el piloto.",
        ["ClassifierTypes"]       = "Lectura legacy de tipos (v1/ClassifierTypes); ninguna pantalla del piloto lo consume.",
        ["LegacyClassifier"]      = "Compatibilidad con el front viejo (clasificador/obtener); sin uso en el piloto.",
        ["Tenants"]               = "Administración multi-tenant (SuperAdmin). usuario.vue lo llamaba sin necesidad → H7 (Bloque 7).",
        ["Employees"]             = "Módulo de nómina (api/v1/payroll) con datos mock y sin [Authorize]; fuera del alcance del piloto.",
        ["Subscriptions"]         = "Suscripciones del tenant; usa la política 'UserOnly' que no existe en Program.cs. Fuera del alcance.",
        ["Diagnostics"]           = "Utilitario técnico (v1/diag: mail-test, tenant-filters, email-config), AllowAnonymous solo en Development. No es el DiagnosticsAdmin del piloto.",
        ["Test"]                  = "v1/test/ping y /health, sin [Authorize]. Si se necesita health-check en producción, decidirlo explícitamente.",
    };

    /// <summary>Allowlist (solo lectura) — usada por PilotCoverageTests.</summary>
    public static IReadOnlyCollection<string> AllowedControllers => Allowed;

    /// <summary>Exclusiones declaradas con motivo (solo lectura) — usadas por PilotCoverageTests.</summary>
    public static IReadOnlyDictionary<string, string> ExcludedControllers => Excluded;

    public PilotScopeFilter(IConfiguration config) {
        _config = config;
    }

    public void OnAuthorization(AuthorizationFilterContext context) {
        if (!_config.GetValue<bool>("Pilot:Enabled")) return;

        if (context.ActionDescriptor is not ControllerActionDescriptor descriptor) return;

        if (!Allowed.Contains(descriptor.ControllerName)) {
            context.Result = new ObjectResult(new {
                error = "Módulo no habilitado en esta fase del piloto (F2: catálogo)."
            }) { StatusCode = StatusCodes.Status403Forbidden };
        }
    }
}
