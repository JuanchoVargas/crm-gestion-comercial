<script setup>
import { ref, computed, onMounted, getCurrentInstance } from "vue";
import { RouterLink } from "vue-router";
import { useAuthStore } from "@/stores";
const app = getCurrentInstance();
const bUrl = import.meta.env.BASE_URL;
// Piloto F2 (catálogo + login): esconde del menú los módulos fuera de alcance.
// La seguridad real es el PilotScopeFilter del backend (403); esto es solo UX.
const pilotF2 = import.meta.env.VITE_PILOT_F2 === "true";
const props = app.appContext.config.globalProperties;
const name = ref(null),
  un = ref(null),
  adminMenu = ref(false),
  auth = useAuthStore(),
  logout = () => {
    msg.confirm({
      // title: "otro",
      textCancel: "CANCELAR",
      textOk: "CERRAR SESIÓN",
      text: "¿Realmente desea cerrar sesión?",
      onConfirm: async () => {
        auth.logout();
      },
      onCancel: () => {},
    });
  },
  check = () => {
    // Verifica expiración del token y cierra sesión si corresponde
    if (auth.isTokenExpired) {
      if (window._int) window.clearInterval(window._int);
      auth.logout();
    }
  },
  homeRoute = computed(() => {
    // 2026-09-17 (auditoría, Bloque 2A): el Dashboard entró al piloto — es el
    // Inicio del admin con o sin piloto (antes en piloto el home era el catálogo).
    return auth.esAdmin || auth.esSuperAdmin ? { name: "dashboard" } : { name: "inicio" };
  }),
  getName = () => {
    // 202408221909: Obtiene el primer nombre y el primer apellido
    let n = "";
    if (auth.user != null) {
      const fnRaw = auth.user.firstName || auth.user.FirstName || "";
      const lnRaw = auth.user.lastName || auth.user.LastName || "";
      const fn = (fnRaw || "").toString().split(/\s+/)[0] || "";
      const ln = (lnRaw || "").toString().split(/\s+/)[0] || "";
      n = `${fn} ${ln}`.trim();
    }
    if (auth.user && auth.user.role) {
      n += ` (${auth.user.role.toUpperCase()})`;
    }
    return n ? n : "";
  };

// getRep (reportes heredados) eliminado: llamaba a /reporte/... sin prefijo /api
// contra un endpoint que ya no existe en esta API, y nada lo invocaba.

onMounted(() => {
  if (auth.user) {
    check();
    adminMenu.value = auth.esAdmin || auth.esGestor || auth.esGestorNacional;
    un.value = getName();
    window._int = setInterval(() => check(), 10000);
  } else if (window._int) {
    window.clearInterval(window._int);
  }
});
</script>

<template>
  <div class="header-column bt">
    <div class="header-row">
      <div
        class="header-nav header-nav-line w-100 d-flex justify-content-center justify-content-lg-start"
      >
        <div class="header-nav-main w-100">
          <nav class="collapse w-100">
            <!-- Barra reorganizada por lo que el usuario HACE (no por cómo se
                 construyó): Inicio · Catálogo · Compras · Ventas · Inventario ·
                 Reportes · Administración · [Usuario]. Las rutas/componentes NO
                 cambian; solo su ubicación en el menú. Gating del piloto: cada
                 ítem ya estaba en el allowlist (pilot.js); el único grupo fuera
                 del piloto es Administración → se oculta completo con pilotF2. -->
            <ul class="nav nav-pills w-100" id="mainNav">
              <li class="dropdown">
                <router-link
                  class="dropdown-item dropdown-toggle"
                  :to="homeRoute"
                  ><i class="fa-solid fa-home me-2"></i>Inicio</router-link
                >
              </li>

              <!-- ══ CATÁLOGO ══ (Marcas · Maestros · Productos · Precios · Costos) -->
              <li
                v-if="auth.esAdmin || auth.esUsuario"
                class="dropdown ms-lg-auto dropdown-menu-end"
              >
                <a class="dropdown-item dropdown-toggle" href="#">
                  <i class="fa-solid fa-box me-2"></i>Catálogo
                  <i class="ms-2 fa-solid fa-angle-down"></i>
                </a>
                <ul class="dropdown-menu">
                  <li v-if="auth.esAdmin">
                    <router-link :to="{ name: 'marcas' }" class="dropdown-item">
                      <i class="fa-solid fa-tag me-2"></i>Marcas
                    </router-link>
                  </li>
                  <li v-if="auth.esAdmin" class="dropdown-submenu">
                    <a class="dropdown-item" href="#"><i class="fa-solid fa-database me-2"></i>Maestros</a>
                    <ul class="dropdown-menu">
                      <li><router-link :to="{ name: 'unidades-medida' }" class="dropdown-item"><i class="fa-solid fa-ruler me-2"></i>Unidades de Medida</router-link></li>
                      <li><router-link :to="{ name: 'grupos-producto' }" class="dropdown-item"><i class="fa-solid fa-layer-group me-2"></i>Grupos</router-link></li>
                      <li><router-link :to="{ name: 'subgrupos-producto' }" class="dropdown-item"><i class="fa-solid fa-sitemap me-2"></i>Subgrupos</router-link></li>
                      <li><router-link :to="{ name: 'presentaciones' }" class="dropdown-item"><i class="fa-solid fa-box-open me-2"></i>Presentaciones</router-link></li>
                    </ul>
                  </li>
                  <li>
                    <router-link :to="{ name: 'producto' }" class="dropdown-item">
                      <i class="fa-solid fa-boxes-stacked me-2"></i>Productos
                    </router-link>
                  </li>
                  <li class="dropdown-submenu">
                    <a class="dropdown-item" href="#">
                      <i class="fa-solid fa-dollar-sign me-2"></i>Precios de venta
                    </a>
                    <ul class="dropdown-menu">
                      <li>
                        <router-link :to="{ name: 'price-lists' }" class="dropdown-item">
                          <i class="fa-solid fa-list me-2"></i>Listas de precios
                        </router-link>
                      </li>
                      <li>
                        <router-link :to="{ name: 'price-list-items' }" class="dropdown-item">
                          <i class="fa-solid fa-magnifying-glass-dollar me-2"></i>Consulta de precios
                        </router-link>
                      </li>
                      <li>
                        <router-link :to="{ name: 'price-generation' }" class="dropdown-item">
                          <i class="fa-solid fa-calculator me-2"></i>Actualización masiva de precios
                        </router-link>
                      </li>
                    </ul>
                  </li>
                  <li v-if="auth.esAdmin">
                    <router-link :to="{ name: 'product-costs' }" class="dropdown-item">
                      <i class="fa-solid fa-coins me-2"></i>Costos de compra
                    </router-link>
                  </li>
                </ul>
              </li>

              <!-- ══ COMPRAS ══ (Proveedores movido aquí — es donde se usa) -->
              <li
                v-if="auth.esAdmin"
                class="dropdown ms-lg-auto dropdown-menu-end"
              >
                <a class="dropdown-item dropdown-toggle" href="#">
                  <i class="fa-solid fa-file-invoice me-2"></i>Compras
                  <i class="ms-2 fa-solid fa-angle-down"></i>
                </a>
                <ul class="dropdown-menu">
                  <li>
                    <router-link :to="{ name: 'proveedor' }" class="dropdown-item">
                      <i class="fa-solid fa-truck me-2"></i>Proveedores
                    </router-link>
                  </li>
                  <li><hr class="dropdown-divider" /></li>
                  <li>
                    <router-link :to="{ name: 'sugerido-compra' }" class="dropdown-item">
                      <i class="fa-solid fa-lightbulb me-2"></i>Sugerido de compra
                    </router-link>
                  </li>
                  <li>
                    <router-link :to="{ name: 'purchase-orders' }" class="dropdown-item">
                      <i class="fa-solid fa-file-invoice me-2"></i>Órdenes de compra
                    </router-link>
                  </li>
                  <li>
                    <router-link :to="{ name: 'purchase-pending' }" class="dropdown-item">
                      <i class="fa-solid fa-hourglass-half me-2"></i>Pendientes por ingresar
                    </router-link>
                  </li>
                </ul>
              </li>

              <!-- ══ VENTAS ══ (Cierre Diario y Cuentas se movieron a Reportes) -->
              <li
                v-if="auth.esAdmin"
                class="dropdown ms-lg-auto dropdown-menu-end"
              >
                <a class="dropdown-item dropdown-toggle" href="#">
                  <i class="fa-solid fa-cash-register me-2"></i>Ventas
                  <i class="ms-2 fa-solid fa-angle-down"></i>
                </a>
                <ul class="dropdown-menu">
                  <li>
                    <router-link :to="{ name: 'clientes' }" class="dropdown-item">
                      <i class="fa-solid fa-users me-2"></i>Clientes
                    </router-link>
                  </li>
                  <li><hr class="dropdown-divider" /></li>
                  <li>
                    <router-link :to="{ name: 'cotizaciones' }" class="dropdown-item">
                      <i class="fa-solid fa-file-signature me-2"></i>Cotizaciones
                    </router-link>
                  </li>
                  <li>
                    <router-link :to="{ name: 'pedidos' }" class="dropdown-item">
                      <i class="fa-solid fa-clipboard-list me-2"></i>Pedidos
                    </router-link>
                  </li>
                  <li>
                    <router-link :to="{ name: 'ventas' }" class="dropdown-item">
                      <i class="fa-solid fa-file-invoice-dollar me-2"></i>Ventas / Salidas
                    </router-link>
                  </li>
                </ul>
              </li>

              <!-- ══ INVENTARIO ══ -->
              <li
                v-if="auth.esAdmin"
                class="dropdown ms-lg-auto dropdown-menu-end"
              >
                <a class="dropdown-item dropdown-toggle" href="#">
                  <i class="fa-solid fa-warehouse me-2"></i>Inventario
                  <i class="ms-2 fa-solid fa-angle-down"></i>
                </a>
                <ul class="dropdown-menu">
                  <li>
                    <router-link :to="{ name: 'inventory-stock' }" class="dropdown-item">
                      <i class="fa-solid fa-cubes me-2"></i>Existencias
                    </router-link>
                  </li>
                  <li>
                    <router-link :to="{ name: 'inventory-valuation' }" class="dropdown-item">
                      <i class="fa-solid fa-sack-dollar me-2"></i>Inventario valorizado
                    </router-link>
                  </li>
                  <li>
                    <router-link :to="{ name: 'inventory-entries' }" class="dropdown-item">
                      <i class="fa-solid fa-arrow-right-to-bracket me-2"></i>Entradas
                    </router-link>
                  </li>
                  <li>
                    <router-link :to="{ name: 'inventory-salidas' }" class="dropdown-item">
                      <i class="fa-solid fa-arrow-right-from-bracket me-2"></i>Salidas
                    </router-link>
                  </li>
                  <li>
                    <router-link :to="{ name: 'inventory-adjustments' }" class="dropdown-item">
                      <i class="fa-solid fa-sliders me-2"></i>Ajustes de inventario
                    </router-link>
                  </li>
                  <li>
                    <router-link :to="{ name: 'inventory-movements' }" class="dropdown-item">
                      <i class="fa-solid fa-arrows-turn-to-dots me-2"></i>Movimientos
                    </router-link>
                  </li>
                  <li>
                    <router-link :to="{ name: 'kardex' }" class="dropdown-item">
                      <i class="fa-solid fa-clock-rotate-left me-2"></i>Kardex
                    </router-link>
                  </li>
                  <li><hr class="dropdown-divider" /></li>
                  <li>
                    <router-link :to="{ name: 'warehouses' }" class="dropdown-item">
                      <i class="fa-solid fa-warehouse me-2"></i>Bodegas
                    </router-link>
                  </li>
                  <li>
                    <router-link :to="{ name: 'inventory-alerts' }" class="dropdown-item">
                      <i class="fa-solid fa-triangle-exclamation me-2"></i>Alertas
                    </router-link>
                  </li>
                </ul>
              </li>

              <!-- ══ REPORTES ══ (NUEVO: tableros de gerencia — Cierre Diario + Cuentas) -->
              <li
                v-if="auth.esAdmin"
                class="dropdown ms-lg-auto dropdown-menu-end"
              >
                <a class="dropdown-item dropdown-toggle" href="#">
                  <i class="fa-solid fa-chart-line me-2"></i>Reportes
                  <i class="ms-2 fa-solid fa-angle-down"></i>
                </a>
                <ul class="dropdown-menu">
                  <li>
                    <router-link :to="{ name: 'cash-closing' }" class="dropdown-item">
                      <i class="fa-solid fa-cash-register me-2"></i>Cierre Diario
                    </router-link>
                  </li>
                  <li>
                    <router-link :to="{ name: 'accounts' }" class="dropdown-item">
                      <i class="fa-solid fa-building-columns me-2"></i>Cuentas
                    </router-link>
                  </li>
                </ul>
              </li>

              <!-- ══ ADMINISTRACIÓN ══ (NUEVO: config técnica — fuera del piloto,
                   se oculta completo con pilotF2 para no dejar un menú vacío) -->
              <li
                v-if="(auth.esAdmin || auth.esSuperAdmin) && !pilotF2"
                class="dropdown ms-lg-auto dropdown-menu-end"
              >
                <a class="dropdown-item dropdown-toggle" href="#">
                  <i class="fa-solid fa-user-gear me-2"></i>Administración
                  <i class="ms-2 fa-solid fa-angle-down"></i>
                </a>
                <ul class="dropdown-menu">
                  <li v-if="auth.esAdmin">
                    <router-link :to="{ name: 'admin-employees' }" class="dropdown-item">
                      <i class="fa-solid fa-users me-2"></i>Empleados
                    </router-link>
                  </li>
                  <li v-if="auth.esAdmin">
                    <router-link :to="{ path: '/admin/usuarios' }" class="dropdown-item">
                      <i class="fa-solid fa-user-group me-2"></i>Usuarios
                    </router-link>
                  </li>
                  <li v-if="auth.esAdmin" class="dropdown-submenu">
                    <a class="dropdown-item" href="#"><i class="fa-solid fa-tags me-2"></i>Clasificadores</a>
                    <ul class="dropdown-menu">
                      <li>
                        <router-link :to="{ path: '/admin/clasificador-tipo' }" class="dropdown-item">
                          <i class="fa-solid fa-list-ul me-2"></i>Tipos clasificador
                        </router-link>
                      </li>
                      <li>
                        <router-link :to="{ path: '/admin/clasificador' }" class="dropdown-item">
                          <i class="fa-solid fa-tag me-2"></i>Clasificadores
                        </router-link>
                      </li>
                    </ul>
                  </li>
                  <li v-if="auth.esSuperAdmin">
                    <router-link :to="{ path: '/admin/tenants' }" class="dropdown-item">
                      <i class="fa-solid fa-building me-2"></i>Tenants
                    </router-link>
                  </li>
                </ul>
              </li>

              <!-- Not authenticated: show INGRESAR -->
              <li class="dropdown ms-lg-auto" v-if="!auth.user">
                <router-link
                  class="dropdown-item dropdown-toggle pe-0 ps-2"
                  :to="{ name: 'ingreso' }"
                >
                  <i class="fa-solid fa-right-to-bracket me-2"></i>Ingresar
                </router-link>
              </li>
              <!-- Authenticated: show profile menu -->
              <li
                class="dropdown ms-lg-auto dropdown-menu-end dropdown-reverse"
                v-else
              >
                <a class="dropdown-item dropdown-toggle" href="#">
                  <i class="fa-solid fa-user me-2"></i> {{ getName() }}
                  <i class="ms-2 fa-solid fa-angle-down"></i>
                </a>
                <ul class="dropdown-menu">
                  <li>
                    <router-link
                      :to="
                        auth.esAdmin
                          ? { name: 'admin-usuarios' }
                          : { name: 'inicio' }
                      "
                      class="dropdown-item"
                    >
                      <i class="fa-solid fa-id-badge me-2"></i>Perfil de usuario
                    </router-link>
                  </li>
                  <li>
                    <a href="#" @click.prevent="logout" class="dropdown-item">
                      <i class="fa-solid fa-right-from-bracket me-2"></i>Cerrar
                      Sesión
                    </a>
                  </li>
                </ul>
              </li>
            </ul>
          </nav>
        </div>
        <button
          class="btn header-btn-collapse-nav"
          data-bs-toggle="collapse"
          data-bs-target=".header-nav-main nav"
        >
          <i class="fas fa-bars"></i>
        </button>
      </div>
    </div>
  </div>
</template>
