<script setup>
import { ref, onMounted, computed, watch } from "vue";
import { inicioDiaZ, finDiaExclusivoZ, hoyColombia, primerDiaMesColombia, formatFecha } from "@/utils/fechas";
import { DxDateBox, DxSelectBox } from "devextreme-vue";
import { useAuthStore, useDashboardStore, useAccountStore } from "@/stores";
import api from "@/utils/api";
import { formatCOP } from "@/utils/dx";

import KpiCard from "@/components/dashboard/KpiCard.vue";
import DashSection from "@/components/dashboard/DashSection.vue";
import SalesTrendChart from "@/components/dashboard/SalesTrendChart.vue";
import PaymentMethodChart from "@/components/dashboard/PaymentMethodChart.vue";
import SellerPerformance from "@/components/dashboard/SellerPerformance.vue";
import TopRanking from "@/components/dashboard/TopRanking.vue";
import AccountBalances from "@/components/dashboard/AccountBalances.vue";
import ReconciliationSummary from "@/components/dashboard/ReconciliationSummary.vue";
import InventoryAlerts from "@/components/dashboard/InventoryAlerts.vue";
import ProfitTrendChart from "@/components/dashboard/ProfitTrendChart.vue";
import ProfitByBrandChart from "@/components/dashboard/ProfitByBrandChart.vue";
import CostCoverage from "@/components/dashboard/CostCoverage.vue";

const auth = useAuthStore();
const dashStore = useDashboardStore();
const accountStore = useAccountStore();

// ── State ──
const loading = ref(true);
const errorMsg = ref(null);
const activeTab = ref("commercial"); // "commercial" | "profitability"

// ── Filters ──
// H6 (2026-09-18): el rango por defecto es "este mes" en COLOMBIA. Los DxDateBox guardan
// un Date a medianoche local; al consultar se convierten a instantes "Z" de inicio de día
// y de inicio del día siguiente (exclusivo) — antes se mandaba la fecha UTC y después de
// las 7 pm "hoy" era mañana.
const filters = ref({
  dateFrom: primerDiaMesColombia(),
  dateTo: hoyColombia(),
  sellerId: null,
  warehouseId: null,
  brandId: null,
});

// ── Computed data mapped from store ──
const sellers = computed(() => dashStore.sellers);
const warehouses = computed(() => dashStore.warehouses);
const brands = computed(() => dashStore.brands);

const kpis = computed(() => {
  const d = dashStore.data;
  if (!d) return { totalSold: 0, totalCollected: 0, totalPending: 0, averageTicket: 0, salesCount: 0 };
  return {
    totalSold: d.totalSold ?? 0,
    totalCollected: d.totalCollected ?? 0,
    totalPending: d.totalPending ?? 0,
    averageTicket: d.averageTicket ?? 0,
    salesCount: d.salesCount ?? 0,
  };
});

const dailyTrend = computed(() => dashStore.data?.dailyTrend ?? []);
const byPaymentMethod = computed(() => dashStore.data?.byPaymentMethod ?? []);
const sellerData = computed(() => dashStore.data?.bySeller ?? []);
const topProducts = computed(() => dashStore.data?.topProducts ?? []);
const topCustomers = computed(() => dashStore.data?.topCustomers ?? []);

// ── Accounts + Reconciliation (loaded independently, not filtered by commercial filters) ──
const accountsData = ref([]);
const reconciliationData = ref(null);
const inventoryData = ref({ stockValue: 0, lowStockCount: 0, negativeStockCount: 0, totalProducts: 0 });

// ── Profitability computed data ──
const profitKpis = computed(() => {
  const d = dashStore.profitData;
  if (!d) return { totalRevenue: 0, totalCost: 0, totalGrossProfit: 0, grossMarginPct: 0, linesWithCost: 0, linesWithoutCost: 0 };
  return d;
});
const profitDailyTrend = computed(() => dashStore.profitData?.dailyProfitTrend ?? []);
const profitByBrand = computed(() => dashStore.profitData?.byBrand ?? []);
const profitBySeller = computed(() => dashStore.profitData?.bySeller ?? []);
const profitTopProducts = computed(() => dashStore.profitData?.topProfitableProducts ?? []);
const profitBottomProducts = computed(() => dashStore.profitData?.bottomProfitableProducts ?? []);

const loadAccounts = async () => {
  try {
    const all = await accountStore.fetchAccounts({ activeOnly: true });
    accountsData.value = all;
  } catch (e) {
    console.error("Error cargando cuentas:", e);
  }
};

const loadReconciliation = async () => {
  try {
    const params = new URLSearchParams();
    if (filters.value.dateFrom) params.set("dateFrom", inicioDiaZ(filters.value.dateFrom));
    if (filters.value.dateTo) params.set("dateTo", finDiaExclusivoZ(filters.value.dateTo));
    const q = params.toString();
    const r = await api().get(`/api/v1/admin/accounts/reconciliation-summary${q ? "?" + q : ""}`);
    reconciliationData.value = r.data;
  } catch (e) {
    console.error("Error cargando conciliación:", e);
  }
};

const loadInventorySummary = async () => {
  try {
    const [alertsRes, productsRes, valuationRes] = await Promise.all([
      api().get("/api/v1/admin/inventory-movements/alerts"),
      api().get("/api/v1/admin/Products/lookup?take=9999"),
      api().get("/api/v1/admin/dashboard/inventory-valuation"),
    ]);
    const alerts = alertsRes.data ?? [];
    const lowStock = alerts.filter((a) => a.type === 1 || a.type === "LowStock").length;
    const negStock = alerts.filter((a) => a.type === 0 || a.type === "NegativeStock").length;
    const totalProducts = Array.isArray(productsRes.data) ? productsRes.data.length : 0;
    const stockValue = valuationRes.data?.totalValue ?? 0;
    inventoryData.value = {
      stockValue,
      lowStockCount: lowStock,
      negativeStockCount: negStock,
      totalProducts,
    };
  } catch (e) {
    console.error("Error cargando inventario:", e);
  }
};

// ── Build filter params object ── (instantes "Z" en hora Colombia, ver utils/fechas)
const filterParams = () => ({
  dateFrom: inicioDiaZ(filters.value.dateFrom) || undefined,
  dateTo: finDiaExclusivoZ(filters.value.dateTo) || undefined,
  sellerId: filters.value.sellerId || undefined,
  warehouseId: filters.value.warehouseId || undefined,
  brandId: filters.value.brandId || undefined,
});

// ── Load commercial data ──
const refreshData = async () => {
  loading.value = true;
  errorMsg.value = null;
  try {
    const params = filterParams();
    if (activeTab.value === "commercial") {
      await dashStore.fetchCommercial(params);
      loadReconciliation();
    } else {
      await dashStore.fetchProfitability(params);
    }
  } catch (e) {
    errorMsg.value = dashStore.error || dashStore.profitError || "Error al cargar el dashboard";
    console.error("Dashboard error:", e);
  } finally {
    loading.value = false;
  }
};

// ── Tab switch triggers data load ──
watch(activeTab, () => refreshData());

// ── Watch filters for auto-refresh ──
let filterDebounce = null;
watch(filters, () => {
  if (filterDebounce) clearTimeout(filterDebounce);
  filterDebounce = setTimeout(() => refreshData(), 400);
}, { deep: true });

// ── Lifecycle ──
onMounted(async () => {
  // Load filter dropdowns in parallel (fire-and-forget, don't block dashboard)
  dashStore.fetchSellers();
  dashStore.fetchWarehouses();
  dashStore.fetchBrands();
  loadAccounts();
  loadInventorySummary();
  // Load main commercial data
  await refreshData();
});

// ── Greeting ──
const greeting = computed(() => {
  const h = new Date().getHours();
  if (h < 12) return "Buenos días";
  if (h < 18) return "Buenas tardes";
  return "Buenas noches";
});

const userName = computed(() => {
  if (!auth.user) return "";
  const fn = auth.user.firstName || auth.user.FirstName || "";
  return fn.split(/\s+/)[0] || "";
});

const fmtCOP = (v) => formatCOP({ value: v });
</script>

<template>
  <div class="dashboard-container">
    <!-- Header -->
    <div class="dash-header">
      <div class="dash-header-left">
        <h1 class="dash-title">Panel de Control</h1>
        <p class="dash-subtitle">{{ greeting }}<span v-if="userName">, {{ userName }}</span>. Resumen de tu negocio.</p>
      </div>
      <div class="dash-header-right">
        <button class="btn btn-main btn-sm" @click="refreshData" :disabled="loading">
          <i class="fa-solid fa-arrows-rotate me-1" :class="{ 'fa-spin': loading }"></i>
          Actualizar
        </button>
      </div>
    </div>

    <!-- Error banner -->
    <div v-if="errorMsg" class="dash-error">
      <i class="fa-solid fa-circle-exclamation me-2"></i>
      {{ errorMsg }}
      <button class="btn btn-sm btn-outline-danger ms-3" @click="refreshData">Reintentar</button>
    </div>

    <!-- Global filters -->
    <div class="dash-filters">
      <div class="filter-item">
        <label class="filter-label">Desde</label>
        <dx-date-box
          v-model:value="filters.dateFrom"
          type="date"
          display-format="dd/MM/yyyy"
          :width="140"
          :styling-mode="'outlined'"
        />
      </div>
      <div class="filter-item">
        <label class="filter-label">Hasta</label>
        <dx-date-box
          v-model:value="filters.dateTo"
          type="date"
          display-format="dd/MM/yyyy"
          :width="140"
          :styling-mode="'outlined'"
        />
      </div>
      <div class="filter-item">
        <label class="filter-label">Vendedor</label>
        <dx-select-box
          v-model:value="filters.sellerId"
          :items="sellers"
          display-expr="name"
          value-expr="id"
          placeholder="Todos"
          :show-clear-button="true"
          :width="170"
          :styling-mode="'outlined'"
        />
      </div>
      <div class="filter-item">
        <label class="filter-label">Bodega</label>
        <dx-select-box
          v-model:value="filters.warehouseId"
          :items="warehouses"
          display-expr="name"
          value-expr="id"
          placeholder="Todas"
          :show-clear-button="true"
          :width="160"
          :styling-mode="'outlined'"
        />
      </div>
      <div class="filter-item">
        <label class="filter-label">Marca</label>
        <dx-select-box
          v-model:value="filters.brandId"
          :items="brands"
          display-expr="name"
          value-expr="id"
          placeholder="Todas"
          :show-clear-button="true"
          :width="160"
          :styling-mode="'outlined'"
        />
      </div>
    </div>

    <!-- Pestañas: ver .dash-tabs en el CSS (position relative sin z-index: encima de la marca de agua del fondo, debajo del menú) -->
    <div class="dash-tabs">
      <button type="button" class="dash-tab" :class="{ active: activeTab === 'commercial' }" @click.stop="activeTab = 'commercial'">
        <i class="fa-solid fa-chart-line me-1"></i> Resumen Comercial
      </button>
      <button type="button" class="dash-tab" :class="{ active: activeTab === 'profitability' }" @click.stop="activeTab = 'profitability'">
        <i class="fa-solid fa-scale-balanced me-1"></i> Rentabilidad
      </button>
    </div>

    <!-- ═══════════════════════════════════════════════ -->
    <!-- TAB: Commercial (existing)                      -->
    <!-- ═══════════════════════════════════════════════ -->
    <div v-show="activeTab === 'commercial'">

    <!-- KPI Row -->
    <div class="row g-3 mb-3">
      <div class="col-6 col-lg">
        <KpiCard
          title="Ventas"
          :value="kpis.totalSold"
          icon="fa-solid fa-chart-line"
          color="#4182ad"
          :loading="loading"
        />
      </div>
      <div class="col-6 col-lg">
        <KpiCard
          title="Cobrado"
          :value="kpis.totalCollected"
          icon="fa-solid fa-hand-holding-dollar"
          color="#059669"
          :loading="loading"
        />
      </div>
      <div class="col-6 col-lg">
        <KpiCard
          title="Pendiente"
          :value="kpis.totalPending"
          icon="fa-solid fa-clock"
          color="#d97706"
          :loading="loading"
        />
      </div>
      <div class="col-6 col-lg">
        <KpiCard
          title="Ticket Promedio"
          :value="kpis.averageTicket"
          icon="fa-solid fa-receipt"
          color="#7c3aed"
          :loading="loading"
        />
      </div>
      <div class="col-12 col-lg">
        <KpiCard
          title="# Ventas"
          :value="kpis.salesCount"
          icon="fa-solid fa-file-invoice"
          color="#2563eb"
          format="number"
          :loading="loading"
        />
      </div>
    </div>

    <!-- Charts Row: Trend + Payment Methods -->
    <div class="row g-3 mb-3">
      <DashSection title="Tendencia de Ventas" icon="fa-solid fa-chart-area" cols="col-lg-8 col-12">
        <SalesTrendChart :data="dailyTrend" :loading="loading" />
      </DashSection>
      <DashSection title="Cobros por Método" icon="fa-solid fa-credit-card" cols="col-lg-4 col-12">
        <PaymentMethodChart :data="byPaymentMethod" :loading="loading" />
      </DashSection>
    </div>

    <!-- Sellers Row -->
    <div class="row g-3 mb-3">
      <DashSection title="Ventas por Vendedor" icon="fa-solid fa-users" cols="col-12">
        <SellerPerformance :data="sellerData" :loading="loading" />
      </DashSection>
    </div>

    <!-- Rankings Row: Top Products + Top Customers -->
    <div class="row g-3 mb-3">
      <DashSection title="Top 10 Productos" icon="fa-solid fa-trophy" cols="col-lg-6 col-12">
        <TopRanking
          :data="topProducts"
          name-field="name"
          value-field="total"
          secondary-field="brandName"
          secondary-label=""
          :loading="loading"
          empty-text="Sin ventas en el período"
        />
      </DashSection>
      <DashSection title="Top 10 Clientes" icon="fa-solid fa-star" cols="col-lg-6 col-12">
        <TopRanking
          :data="topCustomers"
          name-field="name"
          value-field="total"
          secondary-field="salesCount"
          secondary-label="docs:"
          :loading="loading"
          empty-text="Sin ventas en el período"
        />
      </DashSection>
    </div>

    <!-- Finance Row: Account Balances + Reconciliation -->
    <div class="row g-3 mb-3">
      <DashSection title="Saldos por Cuenta" icon="fa-solid fa-building-columns" cols="col-lg-5 col-12">
        <AccountBalances :data="accountsData" :loading="loading" />
      </DashSection>
      <DashSection title="Conciliación Operativa" icon="fa-solid fa-scale-balanced" cols="col-lg-7 col-12">
        <ReconciliationSummary :data="reconciliationData" :loading="loading" />
      </DashSection>
    </div>

    <!-- Inventory Row -->
    <div class="row g-3 mb-4">
      <DashSection title="Resumen de Inventario" icon="fa-solid fa-warehouse" cols="col-12">
        <InventoryAlerts
          :stock-value="inventoryData.stockValue"
          :low-stock-count="inventoryData.lowStockCount"
          :negative-stock-count="inventoryData.negativeStockCount"
          :total-products="inventoryData.totalProducts"
          :loading="loading"
        />
      </DashSection>
    </div>

    </div><!-- /TAB: Commercial -->

    <!-- ═══════════════════════════════════════════════ -->
    <!-- TAB: Profitability                              -->
    <!-- ═══════════════════════════════════════════════ -->
    <div v-show="activeTab === 'profitability'">

      <!-- Error profitability -->
      <div v-if="dashStore.profitError" class="dash-error mb-3">
        <i class="fa-solid fa-circle-exclamation me-2"></i>
        {{ dashStore.profitError }}
      </div>

      <!-- KPI Row -->
      <div class="row g-3 mb-3">
        <div class="col-6 col-lg">
          <KpiCard title="Ingresos" :value="profitKpis.totalRevenue" icon="fa-solid fa-money-bill-trend-up" color="#4182ad" :loading="dashStore.profitLoading" />
        </div>
        <div class="col-6 col-lg">
          <KpiCard title="Costo" :value="profitKpis.totalCost" icon="fa-solid fa-boxes-stacked" color="#dc2626" :loading="dashStore.profitLoading" />
        </div>
        <div class="col-6 col-lg">
          <KpiCard title="Utilidad Bruta" :value="profitKpis.totalGrossProfit" icon="fa-solid fa-sack-dollar" color="#059669" :loading="dashStore.profitLoading" />
        </div>
        <div class="col-6 col-lg">
          <KpiCard title="Margen Bruto" :value="profitKpis.grossMarginPct" icon="fa-solid fa-percent" color="#7c3aed" format="percent" :loading="dashStore.profitLoading" />
        </div>
        <div class="col-12 col-lg">
          <KpiCard title="Sin Costo" :value="profitKpis.linesWithoutCost" icon="fa-solid fa-triangle-exclamation" :color="profitKpis.linesWithoutCost > 0 ? '#d97706' : '#059669'" format="number" :loading="dashStore.profitLoading" />
        </div>
      </div>

      <!-- Charts Row: Daily Profit Trend + Brand Profitability -->
      <div class="row g-3 mb-3">
        <DashSection title="Tendencia Diaria de Rentabilidad" icon="fa-solid fa-chart-area" cols="col-lg-8 col-12">
          <ProfitTrendChart :data="profitDailyTrend" :loading="dashStore.profitLoading" />
        </DashSection>
        <DashSection title="Rentabilidad por Marca" icon="fa-solid fa-tags" cols="col-lg-4 col-12">
          <ProfitByBrandChart :data="profitByBrand" :loading="dashStore.profitLoading" />
        </DashSection>
      </div>

      <!-- Sellers + Top Profitable Products -->
      <div class="row g-3 mb-3">
        <DashSection title="Rentabilidad por Vendedor" icon="fa-solid fa-users" cols="col-lg-5 col-12">
          <div v-if="dashStore.profitLoading" class="text-center text-muted py-4">Cargando...</div>
          <div v-else-if="!profitBySeller.length" class="text-center text-muted py-4">Sin datos de vendedores</div>
          <table v-else class="table table-sm table-hover mb-0">
            <thead>
              <tr>
                <th class="profit-th">Vendedor</th>
                <th class="profit-th text-end">Ingresos</th>
                <th class="profit-th text-end">Costo</th>
                <th class="profit-th text-end">Utilidad</th>
                <th class="profit-th text-end">Margen</th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="s in profitBySeller" :key="s.sellerId">
                <td class="profit-td">{{ s.sellerName }}</td>
                <td class="profit-td text-end">{{ fmtCOP(s.revenue) }}</td>
                <td class="profit-td text-end">{{ fmtCOP(s.cost) }}</td>
                <td class="profit-td text-end fw-semibold" :style="{ color: s.grossProfit >= 0 ? '#059669' : '#dc2626' }">{{ fmtCOP(s.grossProfit) }}</td>
                <td class="profit-td text-end">
                  <span class="badge" :class="s.grossMarginPct >= 30 ? 'bg-success-subtle text-success' : s.grossMarginPct >= 15 ? 'bg-warning-subtle text-warning' : 'bg-danger-subtle text-danger'">
                    {{ s.grossMarginPct }}%
                  </span>
                </td>
              </tr>
            </tbody>
          </table>
        </DashSection>
        <DashSection title="Top 10 Mas Rentables" icon="fa-solid fa-trophy" cols="col-lg-7 col-12">
          <TopRanking
            :data="profitTopProducts"
            name-field="productName"
            value-field="grossProfit"
            secondary-field="brandName"
            :loading="dashStore.profitLoading"
            empty-text="Sin datos de rentabilidad"
          />
        </DashSection>
      </div>

      <!-- Bottom Products + Cost Coverage -->
      <div class="row g-3 mb-4">
        <DashSection title="Top 10 Menos Rentables" icon="fa-solid fa-arrow-down" cols="col-lg-7 col-12">
          <TopRanking
            :data="profitBottomProducts"
            name-field="productName"
            value-field="grossProfit"
            secondary-field="brandName"
            :loading="dashStore.profitLoading"
            empty-text="Sin datos de rentabilidad"
          />
        </DashSection>
        <DashSection title="Cobertura de Costo" icon="fa-solid fa-shield-halved" cols="col-lg-5 col-12">
          <CostCoverage
            :lines-with-cost="profitKpis.linesWithCost"
            :lines-without-cost="profitKpis.linesWithoutCost"
            :loading="dashStore.profitLoading"
          />
        </DashSection>
      </div>

    </div><!-- /TAB: Profitability -->

  </div>
</template>

<style scoped>
.dashboard-container {
  max-width: 1400px;
  margin: 0 auto;
  padding: 1.25rem 1rem 2rem;
}

/* Header */
.dash-header {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  margin-bottom: 1rem;
}
.dash-title {
  font-size: 1.5rem;
  font-weight: 700;
  color: #1f2937;
  margin: 0;
  line-height: 1.3;
}
.dash-subtitle {
  font-size: 0.9rem;
  color: #6b7280;
  margin: 0.15rem 0 0;
}
.dash-header-right {
  flex-shrink: 0;
}

/* Filters */
.dash-filters {
  display: flex;
  flex-wrap: wrap;
  gap: 0.75rem;
  align-items: flex-end;
  margin-bottom: 1.25rem;
  padding: 0.85rem 1rem;
  background: #fff;
  border-radius: 10px;
  box-shadow: 0 1px 3px rgba(0, 0, 0, 0.06);
}
.filter-item {
  display: flex;
  flex-direction: column;
  gap: 0.2rem;
}
.filter-label {
  font-size: 0.72rem;
  font-weight: 600;
  color: #6b7280;
  text-transform: uppercase;
  letter-spacing: 0.4px;
}

/* Error */
.dash-error {
  background: #fef2f2;
  border: 1px solid #fecaca;
  color: #991b1b;
  border-radius: 8px;
  padding: 0.75rem 1rem;
  margin-bottom: 1rem;
  font-size: 0.9rem;
  display: flex;
  align-items: center;
}

/* Tabs
   position: relative hace falta: sin posición, la marca de agua del fondo (div#app::before en global.scss,
   absoluta, de 80 px hasta el final de la primera pantalla y sin pointer-events: none) queda encima de los
   botones y se come los clics.
   Sin z-index (oct 2026): con 1050 quedaban encima del encabezado (#header, 1030 en tm.css) y tapaban el menú
   desplegable: Inventario » Movimientos caía en la pestaña. */
.dash-tabs {
  display: flex;
  gap: 0;
  margin-bottom: 1.25rem;
  background: #fff;
  border-radius: 10px;
  box-shadow: 0 1px 3px rgba(0, 0, 0, 0.06);
  overflow: hidden;
  position: relative;
}
.dash-tab {
  flex: 1;
  padding: 0.65rem 1rem;
  border: none;
  background: transparent;
  font-size: 0.85rem;
  font-weight: 600;
  color: #6b7280;
  cursor: pointer;
  transition: all 0.2s;
  border-bottom: 2px solid transparent;
}
.dash-tab:hover { color: #374151; background: #f9fafb; }
.dash-tab.active {
  color: #4182ad;
  border-bottom-color: #4182ad;
  background: #f0f7ff;
}

/* Profitability table */
.profit-th {
  font-size: 0.75rem;
  text-transform: uppercase;
  letter-spacing: 0.4px;
  color: #6b7280;
  border-bottom: 2px solid #e5e7eb !important;
  padding: 0.4rem 0.5rem;
  white-space: nowrap;
}
.profit-td {
  font-size: 0.83rem;
  padding: 0.35rem 0.5rem;
  vertical-align: middle;
}

/* Responsive */
@media (max-width: 767px) {
  .dashboard-container {
    padding: 0.75rem 0.5rem 1.5rem;
  }
  .dash-header {
    flex-direction: column;
    gap: 0.75rem;
  }
  .dash-title {
    font-size: 1.25rem;
  }
  .dash-filters {
    gap: 0.5rem;
  }
  .filter-item {
    flex: 1;
    min-width: calc(50% - 0.5rem);
  }
}
</style>
