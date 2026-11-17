import { useAuthStore } from "@/stores";
import { isPilotAllowed } from "@/utils/pilot";
import { createWebHistory, createRouter } from "vue-router";
// Default route must reference an existing route name. Our login route is named 'ingreso'.
const DEFAULT_ROUTE = "ingreso";
const DEFAULT_TITLE = "NEMEDI CRM v1.0";
const BASE_URL = import.meta.env.BASE_URL;
// Public routes that do NOT require authentication (auth-related only)
const PUBLIC_ROUTES = new Set(["ingreso", "activar", "recuperar"]);
export const router = createRouter({
  linkActiveClass: "active",
  linkExactActiveClass: "exact-active",
  history: createWebHistory(BASE_URL),
  routes: [
    // Root: send unauthenticated users to login; authenticated users can navigate explicitly elsewhere
    { path: "/", redirect: { name: DEFAULT_ROUTE } },
    // Back-compat: /login path redirects to our named login route 'ingreso'
    { name: "login", path: "/login", redirect: { name: "ingreso" } },
    {
      name: "n/a",
      path: "/:catchAll(.*)",
      redirect: { name: DEFAULT_ROUTE, requiresAuth: false },
    },
    {
      name: "ingreso",
      path: "/ingreso",
      meta: { title: "Ingresar", requiresAuth: false },
      component: () => import("@/pages/auth/login.vue"),
    },
    // Removed unsupported profile/registration pages (depend on legacy stores)
    {
      name: "activar",
      path: "/activar",
      meta: { title: "Activar cuenta", requiresAuth: false },
      component: () => import("@/pages/auth/login.vue"),
    },
    {
      name: "recuperar",
      path: "/recuperar",
      meta: { title: "Recuperar clave", requiresAuth: false },
      component: () => import("@/pages/auth/login.vue"),
    },
    {
      name: "inicio",
      path: "/inicio",
      meta: { title: "Inicio", requiresAuth: false },
      component: () => import("@/pages/inicio.vue"),
    },
    {
      name: "cambiar-contrasena",
      path: "/cambiar-contrasena",
      meta: { title: "Cambiar contraseña", requiresAuth: true, roles: "*" },
      component: () => import("@/pages/auth/cambiarContrasena.vue"),
    },
    {
      // Aterrizaje amable para módulos fuera del alcance del piloto
      // (URL directa a una ruta bloqueada; ver utils/pilot.js)
      name: "fase-siguiente",
      path: "/fase-siguiente",
      meta: { title: "Disponible próximamente", requiresAuth: true, roles: "*" },
      component: () => import("@/pages/fase.vue"),
    },
    {
      name: "dashboard",
      path: "/admin/dashboard",
      meta: {
        title: "Panel de Control",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/dashboard.vue"),
    },
    // Removed legacy public pages without backend support: certificado, encuesta, oferta, tablero
    // Keep modern classifiers page (no direct route with :id to legacy territorial)
    // Removed territorial admin page (no backend)
    // Removed geo admin pages (no backend)
    // Removed legacy banco-programas
    // Removed legacy curso wizard and related pages
    // Removed participantes/inscritos pages (legacy)
    // Removed public inscripcion page
    // Removed admin cursos list (legacy)
    {
      name: "producto",
      path: "/admin/producto",
      meta: {
        title: "Productos",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/producto.vue"),
    },
    // Back-compat: plural path redirect to singular route
    {
      name: "productos",
      path: "/admin/productos",
      redirect: { name: "producto" },
      meta: { requiresAuth: true, roles: ["SuperAdmin", "Admin", "Vendedor"] },
    },
    {
      name: "proveedor",
      path: "/admin/proveedor",
      meta: {
        title: "Proveedores",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/proveedor.vue"),
    },
    // Back-compat: plural suppliers path
    {
      name: "proveedores",
      path: "/admin/proveedores",
      redirect: { name: "proveedor" },
      meta: { requiresAuth: true, roles: ["SuperAdmin", "Admin"] },
    },
    {
      name: "marcas",
      path: "/admin/marcas",
      meta: {
        title: "Marcas",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/marcas.vue"),
    },
    {
      name: "price-lists",
      path: "/admin/price-lists",
      meta: {
        title: "Listas de Precios",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/priceList.vue"),
    },
    {
      name: "price-list-form",
      path: "/admin/price-lists/:id",
      meta: {
        title: "Lista de Precios",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/priceListForm.vue"),
    },
    {
      name: "price-list-items",
      path: "/admin/price-list-items",
      meta: {
        title: "Consulta de precios",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/priceQuery.vue"), // 2026-09-01 (Bloque 5): consulta de precios RESUELTOS por lista; priceListItems.vue queda como pestaña de precios especiales del hub
    },
    {
      name: "price-list-item-form",
      path: "/admin/price-list-items/:id",
      meta: {
        title: "Precio",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/priceListItemForm.vue"),
    },
    // Price Generation
    {
      name: "price-generation",
      path: "/admin/price-generation",
      meta: {
        title: "Actualización masiva de precios",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/priceGeneration.vue"),
    },
    // Product Costs
    {
      name: "product-costs",
      path: "/admin/product-costs",
      meta: {
        title: "Costos de compra",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/productCosts.vue"),
    },
    // Kardex (read-only inventory ledger)
    {
      name: "kardex",
      path: "/admin/kardex",
      meta: {
        title: "Kardex",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/kardex.vue"),
    },
    // Inventory Movements
    {
      name: "inventory-movements",
      path: "/admin/inventory-movements",
      meta: {
        title: "Movimientos de Inventario",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/inventoryMovements.vue"),
    },
    // Inventory Stock
    {
      name: "inventory-stock",
      path: "/admin/inventory-stock",
      meta: {
        title: "Stock",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/inventoryStock.vue"),
    },
    // Bloque 3 (sep 2026) — Inventario valorizado con drill-down Marca → Grupo → Subgrupo → Producto
    {
      name: "inventory-valuation",
      path: "/admin/inventory-valuation",
      meta: {
        title: "Inventario Valorizado",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/inventoryValorizado.vue"),
    },
    // Inventory Alerts
    {
      name: "inventory-alerts",
      path: "/admin/inventory-alerts",
      meta: {
        title: "Alertas de Inventario",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/inventoryAlerts.vue"),
    },
    // Inventory Adjustments
    {
      name: "inventory-adjustments",
      path: "/admin/inventory-adjustments",
      meta: {
        title: "Ajustes de Inventario",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/inventoryAdjustments.vue"),
    },
    // Bloque 5/6 — Entradas (comprobantes ENT- de recepciones)
    {
      name: "inventory-entries",
      path: "/admin/inventory-entries",
      meta: {
        title: "Entradas",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/inventoryEntries.vue"),
    },
    // Bloque 5/6 — Salidas (estado vacío; llega con Ventas en el Bloque 2)
    {
      name: "inventory-salidas",
      path: "/admin/inventory-salidas",
      meta: {
        title: "Salidas",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/inventorySalidas.vue"),
    },
    // Warehouses
    {
      name: "warehouses",
      path: "/admin/warehouses",
      meta: {
        title: "Bodegas",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/warehouses.vue"),
    },
    // Purchase Orders
    {
      name: "purchase-orders",
      path: "/admin/purchase-orders",
      meta: {
        title: "Ordenes de Compra",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/purchaseOrders.vue"),
    },
    // Bloque 5/6 — Sugerido de compra (faltantes → OC borrador)
    {
      name: "sugerido-compra",
      path: "/admin/sugerido-compra",
      meta: {
        title: "Sugerido de Compra",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/sugeridoCompra.vue"),
    },
    // Bloque 5/6 — Pendientes por ingresar (backorder de OC)
    {
      name: "purchase-pending",
      path: "/admin/purchase-pending",
      meta: {
        title: "Pendientes por ingresar",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/purchasePending.vue"),
    },
    // Accounts (Cash/Bank/Wallet)
    {
      name: "accounts",
      path: "/admin/accounts",
      meta: {
        title: "Cuentas",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/accounts.vue"),
    },
    {
      name: "account-movements",
      path: "/admin/accounts/:id/movements",
      meta: {
        title: "Movimientos de Cuenta",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/accountMovements.vue"),
    },
    // Sales - Customers
    {
      name: "clientes",
      path: "/admin/clientes",
      meta: {
        title: "Clientes",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/clientes.vue"),
    },
    // Cash Closing / Daily Report
    {
      name: "cash-closing",
      path: "/admin/cash-closing",
      meta: {
        title: "Cierre Diario",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/cashClosing.vue"),
    },
    // Sprint 4 — cadena de ventas (cotización → pedido → salida). FUERA del piloto.
    {
      name: "cotizaciones",
      path: "/admin/cotizaciones",
      meta: {
        title: "Cotizaciones",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/cotizaciones.vue"),
    },
    {
      name: "pedidos",
      path: "/admin/pedidos",
      meta: {
        title: "Pedidos",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/pedidos.vue"),
    },
    // Sales - Documents
    {
      name: "ventas",
      path: "/admin/ventas",
      meta: {
        title: "Ventas",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/ventas.vue"),
    },
    // Removed many legacy admin pages (escuela, nivel, encuesta-admin, pregunta, indicador, nucleos, areas, programa-capacitacion, curso-nombre, temas, modulos)
    {
      name: "admin-usuarios",
      path: "/admin/usuarios",
      meta: {
        title: "Usuarios",
        requiresAuth: true,
        roles: ["Admin", "GestorUsuarios"],
      },
      component: () => import("@/pages/admin/usuario.vue"),
    },
    // Catalog master data
    {
      name: "unidades-medida",
      path: "/admin/unidades-medida",
      meta: { title: "Unidades de Medida", requiresAuth: true, roles: ["SuperAdmin", "Admin"] },
      component: () => import("@/pages/admin/unidadesMedida.vue"),
    },
    {
      name: "grupos-producto",
      path: "/admin/grupos-producto",
      meta: { title: "Grupos de Producto", requiresAuth: true, roles: ["SuperAdmin", "Admin"] },
      component: () => import("@/pages/admin/gruposProducto.vue"),
    },
    {
      name: "subgrupos-producto",
      path: "/admin/subgrupos-producto",
      meta: { title: "Subgrupos de Producto", requiresAuth: true, roles: ["SuperAdmin", "Admin"] },
      component: () => import("@/pages/admin/subgruposProducto.vue"),
    },
    {
      name: "presentaciones",
      path: "/admin/presentaciones",
      meta: { title: "Presentaciones", requiresAuth: true, roles: ["SuperAdmin", "Admin"] },
      component: () => import("@/pages/admin/presentaciones.vue"),
    },
    {
      name: "admin-clasificador",
      path: "/admin/clasificador",
      meta: { title: "Clasificadores", requiresAuth: true, roles: ["SuperAdmin", "Admin"] },
      component: () => import("@/pages/admin/clasificador.vue"),
    },
    {
      name: "admin-clasificador-tipo",
      path: "/admin/clasificador-tipo",
      meta: {
        title: "Tipos Clasificadores",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/clasificador-tipo.vue"),
    },
    {
      name: "admin-presentacion",
      path: "/admin/presentacion",
      meta: {
        title: "Presentaciones",
        requiresAuth: true,
        roles: ["SuperAdmin", "Admin"],
      },
      component: () => import("@/pages/admin/presentacion.vue"),
      // NOTE: Disabled in favor of managing presentations within ProductForm
      visible: false,
    },
    {
      name: "admin-employees",
      path: "/admin/employees",
      meta: { title: "Empleados", requiresAuth: true, roles: ["Admin"] },
      component: () => import("@/pages/admin/employees.vue"),
    },
    {
      name: "admin-tenants",
      path: "/admin/tenants",
      meta: { title: "Tenants", requiresAuth: true, roles: ["SuperAdmin"] },
      component: () => import("@/pages/admin/tenant.vue"),
    },
    {
      name: "admin-tenant-dashboard",
      path: "/admin/tenants/dashboard",
      meta: {
        title: "Dashboard de Tenants",
        requiresAuth: true,
        roles: ["SuperAdmin"],
      },
      component: () => import("@/pages/admin/tenant-dashboard.vue"),
    },
    {
      name: "admin-tenant-users",
      path: "/admin/tenants/:tenantId/users",
      meta: {
        title: "Usuarios del Tenant",
        requiresAuth: true,
        roles: ["SuperAdmin"],
      },
      component: () => import("@/pages/admin/tenant-users.vue"),
      props: true,
    },
    // Removed legacy archivos pages
    // Removed legacy admin logs page
    // Removed report pages (legacy)
  ],
});

router.beforeEach((to, from, next) => {
  const auth = useAuthStore();
  // // 202403120857: Error doble slash
  // const {
  // 	meta: { authorize: authorize },
  // 	name,
  // } = to;
  // console.clear();
  to.fullPath = to.fullPath.replaceAll("//", "/").replace(":/", "://");
  var rf = to.redirectedFrom;
  if (
    typeof rf != "undefined" &&
    (rf.path.includes("//recuperar") || rf.path.includes("//activar"))
  ) {
    let fp = BASE_URL + rf.fullPath.replaceAll("//", "");
    window.location = fp;
  }
  // Contraseña temporal pendiente: solo se permite la página de cambio
  // (el backend además bloquea todo excepto auth — MustChangePasswordFilter)
  if (
    auth.user &&
    (auth.user.mustChangePassword || auth.user.MustChangePassword) &&
    to.name !== "cambiar-contrasena"
  ) {
    return next({ name: "cambiar-contrasena" });
  }
  // If already authenticated, do not allow access to login route
  if (auth.user && (to.name === "ingreso" || to.name === "login")) {
    return next({ name: "inicio" });
  }
  // Global gate: if not authenticated, only allow access to PUBLIC_ROUTES
  if (!auth.user) {
    const targetName = to.name;
    if (!PUBLIC_ROUTES.has(targetName)) {
      return next({ name: DEFAULT_ROUTE });
    }
  }
  // Piloto F2: rutas de módulos que el backend bloquea (PilotScopeFilter)
  // aterrizan en la pantalla "disponible en la siguiente fase", no en un error.
  if (auth.user && !isPilotAllowed(to.name)) {
    return next({ name: "fase-siguiente" });
  }

  if (to.meta && to.meta.requiresAuth) {
    // User is authenticated
    if (auth.user) {
      const userRoles = auth.user.roles || auth.user.Roles || [];
      const required = to.meta.roles;
      const allowed =
        required === "*" ||
        (Array.isArray(required) &&
          (required.length === 0 ||
            required.some(
              (r) =>
                userRoles.includes(r) ||
                (r === "Admin" && userRoles.includes("SuperAdmin")),
            )));
      if (allowed) next();
      else {
        next({ name: DEFAULT_ROUTE });
      }
    } else {
      next({ name: DEFAULT_ROUTE });
    }
  } else {
    // Non-protected route, allow access
    next();
  }
});

router.afterEach((to, from) => {
  let t = DEFAULT_TITLE;
  if (to.meta && typeof to.meta.title !== "undefined")
    t = DEFAULT_TITLE + " » " + to.meta.title;
  document.title = t;
  // Collapse mobile main menu on route change (if visible)
  try {
    // Only try on narrow viewports where the collapsed menu may be open
    if (typeof window !== "undefined" && window.innerWidth <= 1024) {
      // Prefer jQuery + Bootstrap collapse if available
      if (
        typeof $ !== "undefined" &&
        $.fn &&
        typeof $.fn.collapse === "function"
      ) {
        const $nav = $(".header-nav-main nav.collapse");
        if ($nav.length && $nav.hasClass("show")) {
          $nav.collapse("hide");
        }
      } else {
        // Fallback: remove `.show` and reset height/aria attributes
        const nav = document.querySelector(
          ".header-nav-main nav.collapse.show",
        );
        if (nav) {
          nav.classList.remove("show");
          nav.style.height = null;
          nav.setAttribute("aria-expanded", "false");
        }
      }
    }
  } catch (err) {
    // Do not interrupt navigation for UI collapse errors
    console.warn("Error collapsing mobile menu after route change:", err);
  }
});
