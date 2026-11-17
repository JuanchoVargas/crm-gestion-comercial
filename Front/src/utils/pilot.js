// Gating del piloto F2 en el FRONT (espejo del PilotScopeFilter del backend).
//
// La seguridad real vive en el backend (403 "Módulo no habilitado"); esto
// garantiza que la UI no OFREZCA lo que el backend va a rechazar: menús,
// botones y rutas de módulos fuera de alcance se ocultan, y una URL directa
// aterriza en la pantalla amable "disponible en la siguiente fase".
//
// Mantener alineado con Api/Filters/PilotScopeFilter.cs (allowlist fija):
//   Auth, Usuario, UnitsOfMeasure, ProductGroups, ProductSubgroups,
//   PresentationsAdmin, BrandsAdmin, ProductsAdmin, LegacyProducts,
//   PriceLists, PriceListItems, ProductCosts (Sprint 2 — motor de precios;
//   PriceGeneration queda fuera a propósito).
export const pilotF2 = import.meta.env.VITE_PILOT_F2 === "true";

// Nombres de RUTA del router permitidos durante el piloto.
const PILOT_ROUTES = new Set([
  // Auth / genéricas
  "ingreso",
  "login",
  "activar",
  "recuperar",
  "inicio",
  // 2026-09-17 (auditoría H1 / Bloque 2A): el Dashboard entra al piloto — es el
  // Inicio de todo usuario (inicio.vue → dashboard); sin esto el logo aterrizaba
  // en "Disponible en la siguiente fase". Backend: Dashboard en PilotScopeFilter.
  "dashboard",
  "cambiar-contrasena",
  "n/a",
  "fase-siguiente",
  // Catálogo (alcance F2)
  "producto",
  "productos",
  "marcas",
  "unidades-medida",
  "grupos-producto",
  "subgrupos-producto",
  "presentaciones",
  // Perfil de usuario (UsuarioController está en el allowlist)
  "admin-usuarios",
  // Módulo de precios (Sprint 2 — motor de listas de precios).
  "price-lists",
  "price-list-form",
  "price-list-items",
  "price-list-item-form",
  "product-costs",
  // Sprint 3: generador masivo reconvertido sobre el motor
  "price-generation",
  // Sprint 3: módulo de clientes (spec funcional: ruta por localidad,
  // listas cliente×marca)
  "clientes",
  // Bloque 5/6: Compras + Entradas (proveedores primero)
  "proveedor",
  "proveedores",
  "sugerido-compra",
  "purchase-orders",
  "purchase-pending",
  // Bloque 5/6: Inventario (flujo autoexplicativo)
  "inventory-stock", // Existencias (stock + mínimo editable)
  "inventory-valuation", // Inventario valorizado (drill-down marca → grupo → subgrupo → producto)
  "inventory-entries", // Entradas (ENT-)
  "inventory-salidas", // Salidas (documento de la venta)
  "inventory-adjustments", // Ajustes
  "inventory-movements", // Movimientos
  "kardex", // Consulta kardex (solo lectura; backend habilitado 2026-09-01)
  "warehouses", // Bodegas
  "inventory-alerts", // Alertas
  // Bloque 2: Ventas/Salidas de mostrador (venta directa).
  "ventas",
  // Cierre de Ventas: todo el ciclo entra al piloto.
  "cotizaciones",
  "pedidos",
  "cash-closing",
  "accounts",
  "account-movements",
]);

export const isPilotAllowed = (routeName) =>
  !pilotF2 || PILOT_ROUTES.has(routeName);
