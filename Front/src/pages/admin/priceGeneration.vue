<template>
  <div class="container content">
    <div class="card data">
      <div class="card-header main d-flex justify-content-between">
        <span>
          <i class="fa-solid fa-calculator"></i>
          Administración &raquo; Actualización masiva de precios
        </span>
      </div>

      <div class="card-body pt-3 pb-4">
        <!-- Ayuda colapsable -->
        <details class="mb-3 border rounded p-2 bg-light">
          <summary class="fw-bold" style="cursor: pointer">
            <i class="fa-solid fa-circle-question me-1"></i>¿Cómo funciona esta pantalla?
          </summary>
          <ol class="small text-muted mt-2 mb-0">
            <li>Elige la <strong>lista de precios</strong> que quieres actualizar.</li>
            <li>Revisa los <strong>precios recalculados</strong> con el margen vigente de la lista.</li>
            <li>
              Selecciona y <strong>aplica</strong> los que quieras. Los precios
              especiales con margen propio del producto se respetan solos (no se tocan).
            </li>
          </ol>
        </details>

        <!-- Estado "cero listas": mensaje accionable en vez de filtros mudos -->
        <div v-if="sinListas" class="alert alert-info">
          <i class="fa-solid fa-circle-info me-1"></i>{{ SIN_LISTAS_MSG }}
        </div>

        <!-- Filtros -->
        <div v-else class="row g-2 mb-3">
          <div class="col-md-4">
            <label class="tit">Lista de Precios destino *</label>
            <DxSelectBox
              v-model:value="filters.priceListId"
              :data-source="priceLists"
              display-expr="name"
              value-expr="id"
              placeholder="Seleccione lista de precios"
              :search-enabled="true"
              :show-clear-button="true"
            />
          </div>
          <div class="col-md-3">
            <label class="tit">Marca (opcional)</label>
            <DxSelectBox
              v-model:value="filters.brandId"
              :data-source="brands"
              display-expr="name"
              value-expr="id"
              placeholder="Todas las marcas"
              :search-enabled="true"
              :show-clear-button="true"
              no-data-text="No hay marcas con productos para precificar."
            />
          </div>
          <div class="col-md-3">
            <label class="tit">Producto (opcional)</label>
            <DxSelectBox
              v-model:value="filters.productId"
              :data-source="products"
              display-expr="name"
              value-expr="id"
              placeholder="Todos los productos"
              :search-enabled="true"
              :show-clear-button="true"
            />
          </div>
          <div class="col-md-2 d-flex align-items-end">
            <button
              class="btn btn-main w-100"
              :disabled="!filters.priceListId || loadingPreview"
              @click="runPreview"
            >
              <i class="fa-solid fa-eye me-1"></i>
              {{ loadingPreview ? "Cargando..." : "Vista previa" }}
            </button>
          </div>
        </div>

        <!-- Resumen -->
        <div v-if="previewData" class="d-flex gap-2 flex-wrap mb-3 align-items-center">
          <span class="badge bg-secondary">Total: {{ previewData.totalItems }}</span>
          <span class="badge bg-success" :title="statusTooltip('ready')">Listos: {{ previewData.readyCount }}</span>
          <span class="badge bg-light text-dark border" :title="statusTooltip('unchanged')">Sin cambios: {{ previewData.unchangedCount }}</span>
          <span class="badge bg-dark" :title="statusTooltip('pct_override')">Con margen propio (respetados): {{ previewData.pctOverrideCount }}</span>
          <span class="badge bg-warning text-dark" :title="statusTooltip('below_cost')">Bajo costo: {{ previewData.warningCount }}</span>
          <span class="badge bg-danger" :title="statusTooltip('error')">Errores: {{ previewData.errorCount }}</span>
          <span class="badge bg-primary">Seleccionados: {{ selectedCount }}</span>
          <span class="ms-auto d-flex gap-2">
            <button class="btn btn-sm btn-outline-secondary" @click="selectAllReady">
              <i class="fa-solid fa-check-double me-1"></i>Seleccionar aplicables
            </button>
            <button class="btn btn-sm btn-outline-secondary" @click="deselectAll">
              <i class="fa-solid fa-xmark me-1"></i>Deseleccionar todos
            </button>
          </span>
        </div>

        <!-- Grid -->
        <div v-if="previewData">
          <DxDataGrid
            ref="grid"
            :data-source="previewItems"
            key-expr="rowKey"
            :show-borders="false"
            :hover-state-enabled="true"
            :row-alternation-enabled="true"
            :word-wrap-enabled="true"
            :column-auto-width="true"
            @initialized="(e) => (gridInstance = e.component)"
          >
            <DxLoadPanel :enabled="false" />
            <DxSorting mode="multiple" />
            <DxPaging :page-size="20" />
            <DxPager
              :visible="true"
              :show-info="true"
              :show-page-size-selector="true"
              :allowed-page-sizes="[20, 50, 100]"
              info-text="{2} precios (página {0} de {1})"
            />

            <DxColumn
              data-field="selected"
              caption=""
              :width="45"
              alignment="center"
              cell-template="checkboxTpl"
              :allow-filtering="false"
              :allow-sorting="false"
            />
            <template #checkboxTpl="{ data }">
              <input
                type="checkbox"
                :checked="data.data.selected"
                :disabled="!data.data.selectable"
                @change="toggleRow(data.data)"
                style="cursor: pointer; width: 16px; height: 16px;"
              />
            </template>

            <DxColumn data-field="brandName" caption="Marca" :width="130" />
            <DxColumn data-field="productName" caption="Producto" :width="200" />
            <DxColumn data-field="presentationName" caption="Presentación" :width="140" />

            <DxColumn
              data-field="level"
              caption="Precio que manda"
              :width="200"
              cell-template="levelTpl"
              :allow-filtering="false"
            />
            <template #levelTpl="{ data }">
              <span v-if="data.value === 'PRODUCT_OVERRIDE'" class="badge bg-dark">Precio especial del producto</span>
              <span v-else-if="data.value === 'BRAND_MARGIN'" class="badge bg-info text-dark">Margen especial de la marca</span>
              <span v-else-if="data.value === 'LIST_GENERAL'" class="badge bg-secondary">Margen general de la lista</span>
              <span v-else class="text-muted">—</span>
            </template>

            <DxColumn
              data-field="pct"
              caption="%"
              :width="70"
              alignment="right"
              :customize-text="formatPct"
            />

            <DxColumn
              data-field="basisValue"
              caption="Costo vigente"
              :width="140"
              alignment="right"
              cell-template="basisTpl"
              :allow-header-filtering="false"
            />
            <template #basisTpl="{ data }">
              <span v-if="data.value != null">
                {{ formatCOPValue(data.value) }}
                <small class="d-block text-muted">
                  {{ data.data.basis === 'PVP_FABRICANTE' ? 'PVP fabricante' : 'costo vigente' }}
                </small>
              </span>
              <span v-else class="text-muted">—</span>
            </template>

            <DxColumn
              data-field="currentPrice"
              caption="Precio actual en la lista"
              :width="150"
              alignment="right"
              :allow-header-filtering="false"
              :customize-text="formatCOP"
            />

            <DxColumn
              data-field="suggestedPrice"
              caption="Precio recalculado"
              :width="150"
              alignment="right"
              cell-template="suggestedTpl"
            />
            <template #suggestedTpl="{ data }">
              <span v-if="data.value != null">
                <strong>{{ formatCOPValue(data.value) }}</strong>
                <small v-if="data.data.formula" class="d-block text-muted">
                  {{ data.data.formula }}
                </small>
              </span>
              <span v-else class="text-muted">—</span>
            </template>

            <DxColumn
              data-field="difference"
              caption="Cambio"
              :width="130"
              alignment="right"
              cell-template="diffTpl"
            />
            <template #diffTpl="{ data }">
              <span
                v-if="data.value != null"
                :class="diffClass(data.value)"
                :title="diffTooltip(data.value)"
              >
                <i v-if="data.value > 0" class="fa-solid fa-arrow-up"></i>
                <i v-else-if="data.value < 0" class="fa-solid fa-arrow-down"></i>
                {{ data.value > 0 ? '+' : '' }}{{ formatCOPValue(data.value) }}
                <small v-if="data.data.differencePercent != null">({{ data.data.differencePercent > 0 ? '+' : '' }}{{ data.data.differencePercent }}%)</small>
              </span>
              <span v-else class="text-muted">—</span>
            </template>

            <DxColumn
              data-field="status"
              caption="Estado"
              :width="140"
              cell-template="statusTpl"
              :allow-filtering="true"
            />
            <template #statusTpl="{ data }">
              <span :class="statusBadgeClass(data.value)" :title="statusTooltip(data.value)">{{ statusLabel(data.value) }}</span>
              <span v-if="data.data.warning" class="d-block small text-muted mt-1">
                {{ data.data.warning }}
              </span>
            </template>
          </DxDataGrid>
        </div>

        <!-- Empty state -->
        <div v-if="!previewData && !loadingPreview" class="text-center text-muted py-5">
          <i class="fa-solid fa-calculator fa-3x mb-3 d-block"></i>
          Seleccione una lista de precios y pulse <strong>Vista previa</strong> para generar el cálculo.
        </div>

        <!-- Apply button -->
        <div v-if="previewData" class="mt-3 d-flex justify-content-between align-items-center">
          <div>
            <span class="text-muted" v-if="selectedCount > 0">
              Se aplicarán <strong>{{ selectedCount }}</strong> precio(s) a la lista <strong>{{ previewData.priceListName }}</strong>
            </span>
          </div>
          <button
            class="btn btn-main btn-lg"
            :disabled="selectedCount === 0 || applying"
            @click="runApply"
          >
            <i class="fa-solid fa-check me-1"></i>
            {{ applying ? "Aplicando..." : `Aplicar ${selectedCount} seleccionado(s)` }}
          </button>
        </div>

        <!-- Apply results -->
        <div v-if="applyResult" class="alert mt-3" :class="applyResult.errors?.length ? 'alert-warning' : 'alert-success'">
          <h6 class="fw-bold"><i class="fa-solid fa-circle-check me-1"></i> Resultado de aplicación</h6>
          <div class="d-flex gap-3 mb-2">
            <span><strong>Creados:</strong> {{ applyResult.created }}</span>
            <span><strong>Actualizados:</strong> {{ applyResult.updated }}</span>
            <span v-if="applyResult.errors?.length"><strong class="text-danger">Errores:</strong> {{ applyResult.errors.length }}</span>
          </div>
          <div v-if="applyResult.errors?.length">
            <details>
              <summary class="text-danger">Ver errores</summary>
              <ul class="mt-1 mb-0">
                <li v-for="(err, i) in applyResult.errors" :key="i" class="small text-danger">
                  {{ err.error }}
                </li>
              </ul>
            </details>
          </div>
          <button class="btn btn-sm btn-outline-primary mt-2" @click="runPreview">
            <i class="fa-solid fa-refresh me-1"></i>Refrescar vista previa
          </button>
        </div>
      </div>
    </div>
  </div>
</template>

<script setup>
import { ref, computed, onMounted } from "vue";
import api from "@/utils/api";
import { formatCOP } from "@/utils/dx";
import { confirmAction } from "@/utils/confirm";
import { useBrandStore } from "@/stores/modules/_brand";
import { useProductoStore } from "@/stores";
import {
  DxDataGrid,
  DxColumn,
  DxLoadPanel,
  DxFilterRow,
  DxSorting,
  DxPaging,
  DxPager,
} from "devextreme-vue/data-grid";
import { DxSelectBox } from "devextreme-vue";

// Stores
const brandStore = useBrandStore();
const productoStore = useProductoStore();

// State
const priceLists = ref([]);
const listsLoaded = ref(false);
// Estado "cero listas": sin listas activas no hay nada que recalcular.
const sinListas = computed(
  () => listsLoaded.value && priceLists.value.length === 0,
);
const SIN_LISTAS_MSG =
  "Aún no hay listas de precios creadas. Créelas en Precios de venta → Listas de precios.";
const brands = ref([]);
const products = ref([]);
const filters = ref({ priceListId: null, brandId: null, productId: null });
const loadingPreview = ref(false);
const applying = ref(false);
const previewData = ref(null);
const previewItems = ref([]);
const applyResult = ref(null);
const gridInstance = ref(null);

// Computed
const selectedCount = computed(() => previewItems.value.filter((i) => i.selected).length);

// Formatters
const formatCOPValue = (v) => {
  if (v == null) return "—";
  return new Intl.NumberFormat("es-CO", {
    style: "currency",
    currency: "COP",
    minimumFractionDigits: 0,
    maximumFractionDigits: 0,
  }).format(v);
};

const formatPct = (cellInfo) => {
  const v = typeof cellInfo === "object" ? cellInfo.value : cellInfo;
  if (v == null) return "—";
  return `${v}%`;
};

const diffClass = (v) => {
  if (v > 0) return "text-success fw-bold";
  if (v < 0) return "text-danger fw-bold";
  return "text-muted";
};

const diffTooltip = (v) => {
  if (v < 0)
    return "El precio bajaría. El precio actual suele ser un precio fijo definido con otro margen; recalcular con el margen vigente lo baja.";
  if (v > 0) return "El precio subiría al recalcular con el margen vigente de la lista.";
  return "Sin cambio.";
};

const statusTooltip = (status) =>
  ({
    ready: "Precio recalculado listo para aplicar.",
    unchanged: "El precio recalculado es igual al actual: no hay nada que cambiar.",
    pct_override:
      "Tiene margen propio del producto: el motor ya lo aplica; no se toca en la actualización masiva.",
    below_cost:
      "El precio recalculado queda por debajo del costo vigente: revísalo antes de aplicar.",
    error: "No se pudo resolver un precio para esta presentación.",
  })[status] || "";

const statusBadgeClass = (status) => {
  const map = {
    ready: "badge bg-success",
    unchanged: "badge bg-light text-dark border",
    pct_override: "badge bg-dark",
    below_cost: "badge bg-warning text-dark",
    error: "badge bg-danger",
  };
  return map[status] || "badge bg-secondary";
};

const statusLabel = (status) => {
  const map = {
    ready: "Listo",
    unchanged: "Sin cambios",
    pct_override: "Margen propio (respetado)",
    below_cost: "Bajo costo",
    error: "No resuelve",
  };
  return map[status] || status;
};

// Selection logic
const isSelectable = (status) => status === "ready" || status === "unchanged";

const selectAllReady = () => {
  previewItems.value.forEach((item) => {
    if (item.selectable) item.selected = item.status === "ready";
  });
  if (gridInstance.value) gridInstance.value.refresh();
};

const deselectAll = () => {
  previewItems.value.forEach((item) => {
    item.selected = false;
  });
  if (gridInstance.value) gridInstance.value.refresh();
};

const toggleRow = (rowData) => {
  if (!rowData.selectable) return;
  rowData.selected = !rowData.selected;
  if (gridInstance.value) gridInstance.value.refresh();
};

// Load data
onMounted(async () => {
  try {
    // Load price lists (active ones)
    const plResp = await api().post("/api/v1/admin/price-lists/dx", {
      skip: 0,
      take: 200,
      requireTotalCount: false,
      filter: ["isActive", "=", true],
    });
    priceLists.value = plResp.data.data || [];
    listsLoaded.value = true;
  } catch (e) {
    console.warn("Error loading price lists:", e);
  }

  try {
    // Solo marcas CON productos: una marca sin productos no tiene nada que
    // precificar y filtrar por ella devolvería siempre una vista previa vacía.
    brands.value = await brandStore.lookupBrands({
      activeOnly: true,
      withProductsOnly: true,
    });
  } catch (e) {
    console.warn("Error loading brands:", e);
  }

  try {
    const prodItems = await productoStore.lookupProducts("", 500);
    products.value = prodItems || [];
  } catch (e) {
    console.warn("Error loading products:", e);
  }
});

// Preview
const runPreview = async () => {
  if (!filters.value.priceListId) return;
  loadingPreview.value = true;
  applyResult.value = null;
  try {
    const resp = await api().post("/api/v1/admin/price-generation/preview", {
      priceListId: filters.value.priceListId,
      brandId: filters.value.brandId || null,
      productId: filters.value.productId || null,
    });
    previewData.value = resp.data;
    // Enrich items with selection state
    previewItems.value = (resp.data.items || []).map((item, idx) => ({
      ...item,
      rowKey: `${item.productId}_${item.productPresentationId}`,
      selectable: isSelectable(item.status),
      selected: item.status === "ready", // ready = pre-selected, unchanged = deselected
    }));
  } catch (e) {
    console.error("Error in preview:", e);
    const errMsg = e.response?.data?.error || "Error al generar vista previa.";
    if (window.msg) window.msg.error("Error", errMsg);
  } finally {
    loadingPreview.value = false;
  }
};

// Apply
const runApply = async () => {
  const selected = previewItems.value.filter((i) => i.selected && i.selectable);
  if (selected.length === 0) return;

  const ok = await confirmAction(
    `¿Aplicar <b>${selected.length}</b> precio(s) calculado(s) a la lista <b>${previewData.value.priceListName}</b>?<br><br>Esta acción creará o actualizará los precios en la lista destino.`,
  );
  if (!ok) return;

  applying.value = true;
  applyResult.value = null;
  try {
    const resp = await api().post("/api/v1/admin/price-generation/apply", {
      priceListId: filters.value.priceListId,
      items: selected.map((i) => ({
        productId: i.productId,
        productPresentationId: i.productPresentationId,
        price: i.suggestedPrice,
      })),
    });
    applyResult.value = resp.data;
    if (window.msg) {
      const total = (resp.data.created || 0) + (resp.data.updated || 0);
      if (total > 0) {
        window.msg.success("Listo", `Se aplicaron ${total} precio(s) exitosamente.`);
      }
    }
    // Refresh preview to show updated state
    await runPreview();
  } catch (e) {
    console.error("Error applying:", e);
    const errMsg = e.response?.data?.error || "Error al aplicar precios.";
    if (window.msg) window.msg.error("Error", errMsg);
  } finally {
    applying.value = false;
  }
};
</script>
