<template>
  <div class="container content">
    <div class="card data" id="price-query">
      <div class="card-header main d-flex justify-content-between">
        <span>
          <i class="fa-solid fa-magnifying-glass-dollar"></i>
          Administración &raquo; Precios de venta &raquo;
          <span>Consulta de precios</span>
          <small v-if="selectedList" class="text-muted ms-2">({{ selectedList.name }})</small>
        </span>
        <span class="d-flex gap-2 align-items-center">
          <router-link
            v-if="selectedList"
            :to="{ name: 'price-list-form', params: { id: selectedList.id } }"
            class="btn btn-sm btn-outline-secondary"
            title="Abrir la lista: márgenes por marca y precios especiales"
          >
            <i class="fa-solid fa-sliders me-1"></i>Configurar lista
          </router-link>
        </span>
      </div>

      <div class="card-body pt-3 pb-4">
        <!--
          Bloque 5 (2026-09-01): esta consulta muestra el precio de venta de CADA
          presentación activa del catálogo, calculado por la lista elegida (costo o
          PVP × margen/descuento del producto, de la marca o general de la lista).
          Antes solo listaba los "precios especiales" y, como en producción no hay
          ninguno, la pantalla salía vacía ("no carga").
        -->
        <div class="row g-2 align-items-end mb-2">
          <div class="col-md-4">
            <label class="form-label fw-bold mb-1">Lista de precios</label>
            <DxSelectBox
              v-model="selectedListId"
              :data-source="priceLists"
              display-expr="name"
              value-expr="id"
              placeholder="Seleccione la lista..."
              :search-enabled="true"
              search-expr="name"
              @value-changed="onListChanged"
            />
          </div>
          <div class="col-md-3">
            <label class="form-label fw-bold mb-1">Marca</label>
            <DxSelectBox
              v-model="brandId"
              :data-source="brands"
              display-expr="name"
              value-expr="id"
              placeholder="(Todas)"
              :search-enabled="true"
              search-expr="name"
              :show-clear-button="true"
              @value-changed="refreshGrid"
            />
          </div>
          <div class="col-md-3">
            <div class="form-check mt-4">
              <input id="onlyProblems" v-model="onlyProblems" class="form-check-input" type="checkbox" @change="refreshGrid" />
              <label class="form-check-label" for="onlyProblems">Solo presentaciones sin precio</label>
            </div>
          </div>
        </div>

        <div v-if="!priceLists.length && loadedLists" class="alert alert-warning">
          <i class="fa-solid fa-triangle-exclamation me-1"></i>
          No hay listas de precios activas. Cree una en <router-link :to="{ name: 'price-lists' }">Listas de Precios</router-link>.
        </div>

        <div class="small text-muted mb-2 d-flex flex-wrap" style="gap: 0.25rem 1.25rem">
          <span>🟢 Margen sano (≥ margen general de la lista)</span>
          <span>🟡 Ganas menos que el margen general</span>
          <span>🔴 Sin ganancia o pérdida (precio ≤ costo)</span>
          <span>⚪ Sin precio: falta costo, PVP o margen (vea la columna Motivo)</span>
        </div>

        <DxDataGrid
          v-if="selectedListId"
          :key="selectedListId"
          :data-source="gridDataSource"
          :remote-operations="true"
          :show-borders="false"
          :hover-state-enabled="true"
          :row-alternation-enabled="false"
          :word-wrap-enabled="true"
          :column-auto-width="true"
          @initialized="onInitialized"
          @row-prepared="onRowPrepared"
        >
          <DxSearchPanel
            :visible="true"
            :width="420"
            :highlight-search-text="false"
            placeholder="Buscar por código, nombre, marca o presentación..."
          />
          <DxSorting mode="single" />
          <DxPaging :page-size="20" />
          <DxPager
            :visible="true"
            :show-info="true"
            :show-page-size-selector="true"
            :show-navigation-buttons="true"
            :allowed-page-sizes="[20, 50, 100]"
            info-text="{2} presentaciones (página {0} de {1})"
          />
          <DxColumn data-field="sku" caption="Código" :width="140" :allow-header-filtering="false" :calculate-cell-value="codeOf" />
          <DxColumn data-field="brandName" caption="Marca" :width="130" :allow-header-filtering="false" />
          <DxColumn data-field="productName" caption="Producto" :allow-header-filtering="false" />
          <DxColumn data-field="presentationName" caption="Presentación" :width="170" :allow-header-filtering="false" />
          <DxColumn data-field="standardCost" caption="Costo" :width="120" data-type="number" alignment="right" :allow-header-filtering="false" :customize-text="formatCOPOrDash" />
          <DxColumn data-field="price" caption="Precio de venta" :width="140" data-type="number" alignment="right" :allow-header-filtering="false" cell-template="priceTpl" />
          <template #priceTpl="{ data }">
            <span v-if="data.data.found" class="fw-bold">{{ formatCOP(data.data.price) }}</span>
            <span v-else class="text-muted">—</span>
          </template>
          <DxColumn data-field="levelLabel" caption="Cómo se calcula" :width="220" :allow-sorting="false" :allow-header-filtering="false" cell-template="levelTpl" />
          <template #levelTpl="{ data }">
            <span v-if="data.data.found" :title="data.data.formula">
              {{ data.data.levelLabel }}<span v-if="data.data.pct != null" class="text-muted"> ({{ data.data.pct }} %)</span>
            </span>
            <span v-else class="text-danger small">{{ data.data.error }}</span>
          </template>
          <DxColumn data-field="marginPct" caption="Margen real (%)" :width="130" data-type="number" alignment="center" :allow-header-filtering="false" :customize-text="formatMargin" header-cell-template="marginHeader" />
          <template #marginHeader>
            <span title="Lo que ganas sobre la venta con este precio frente al costo estándar vigente.">
              Margen real (%) <i class="fa-solid fa-circle-info text-muted ms-1"></i>
            </span>
          </template>
          <DxColumn :width="60" alignment="center" cell-template="cmdTpl" caption="" name="cmds" :allow-sorting="false" />
          <template #cmdTpl="{ data }">
            <span class="cmds">
              <a
                title="Poner precio especial a esta presentación en la lista"
                class="cmd-item color-main-600"
                href="#"
                @click.prevent="openSpecialPrice(data.data)"
              >
                <i class="fa-solid fa-tag fa-lg"></i>
              </a>
            </span>
          </template>
        </DxDataGrid>
        <p v-else-if="loadedLists && priceLists.length" class="text-muted fst-italic">Seleccione una lista para ver sus precios.</p>
      </div>
    </div>
  </div>
</template>

<script setup>
import { ref, computed, onMounted } from "vue";
import { useRouter } from "vue-router";
import { DxDataGrid, DxColumn, DxSearchPanel, DxSorting, DxPaging, DxPager } from "devextreme-vue/data-grid";
import { DxSelectBox } from "devextreme-vue/select-box";
import api from "@/utils/api";
import { buildDxCustomStore, formatCOP } from "@/utils/dx";
import { usePriceListsStore } from "@/stores/modules/_priceLists";

const router = useRouter();
const priceListsStore = usePriceListsStore();

const priceLists = ref([]);
const loadedLists = ref(false);
const brands = ref([]);
const selectedListId = ref(null);
const brandId = ref(null);
const onlyProblems = ref(false);

const selectedList = computed(() => priceLists.value.find((p) => p.id === selectedListId.value) || null);

let gridInstance = null;
const onInitialized = (e) => { gridInstance = e.component; };
const refreshGrid = () => { if (gridInstance) gridInstance.refresh(); };

// Server-side: paginación/orden en el backend; el buscador viaja como ?search=
const gridDataSource = computed(() =>
  buildDxCustomStore({
    endpoint: `/api/v1/admin/price-lists/${selectedListId.value}/prices/dx`,
    key: "productPresentationId",
    extraParams: (loadOptions) => ({
      search: loadOptions.searchValue || undefined,
      brandId: brandId.value || undefined,
      onlyProblems: onlyProblems.value || undefined,
    }),
  }),
);

const onListChanged = () => { /* el :key del grid lo recrea con el nuevo endpoint */ };

const codeOf = (row) => row.sku || row.productCode || "";
const formatCOPOrDash = (cellInfo) => (cellInfo.value == null ? "—" : formatCOP(cellInfo));
const formatMargin = (cellInfo) => (cellInfo.value == null ? "—" : `${Number(cellInfo.value).toFixed(1)}%`);

// Semáforo: 🔴 sin ganancia (margen ≤ 0), 🟡 gana menos que el margen general de la
// lista, 🟢 iguala o supera el general. Sin precio → fila gris.
const marginStatus = (row) => {
  if (!row.found) return "none";
  const m = row.marginPct;
  if (m == null) return null;
  if (m <= 0) return "red";
  const gen = selectedList.value?.generalPct;
  if (gen != null && m < gen) return "yellow";
  return "green";
};

const onRowPrepared = (e) => {
  if (e.rowType !== "data") return;
  const status = marginStatus(e.data);
  if (!status) return;
  if (status === "none") {
    e.rowElement.style.backgroundColor = "#f3f3f3";
    e.rowElement.title = e.data.error || "Sin precio";
  } else if (status === "red") {
    e.rowElement.style.backgroundColor = "#fde8e8";
    e.rowElement.title = "Sin ganancia: este precio es igual o menor al costo estándar.";
  } else if (status === "yellow") {
    e.rowElement.style.backgroundColor = "#fff8e1";
    const gen = selectedList.value?.generalPct;
    e.rowElement.title = `Ganas menos que el margen general de la lista${gen != null ? ` (${gen}%)` : ""}.`;
  } else {
    e.rowElement.style.backgroundColor = "#e8f5e9";
  }
};

const openSpecialPrice = (row) => {
  router.push({
    name: "price-list-item-form",
    params: { id: "new" },
    query: { priceListId: selectedListId.value, productId: row.productId, productPresentationId: row.productPresentationId },
  });
};

onMounted(async () => {
  try {
    // Listas con % general (para el semáforo) — activas primero
    const result = await priceListsStore.loadDx({ skip: 0, take: 1000, requireTotalCount: false });
    priceLists.value = (result.data || []).filter((p) => p.isActive);
    if (priceLists.value.length && !selectedListId.value) selectedListId.value = priceLists.value[0].id;
  } catch (err) {
    console.error("Error loading price lists:", err);
  } finally {
    loadedLists.value = true;
  }
  try {
    // Marcas con productos (lookup liviano de BrandsAdmin.List)
    const r = await api().get("/api/v1/admin/Brands", { params: { activeOnly: true, withProductsOnly: true } });
    brands.value = r.data?.items || r.data || [];
  } catch (err) {
    console.error("Error loading brands:", err);
  }
});
</script>
