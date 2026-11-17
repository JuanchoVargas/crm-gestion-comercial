<template>
  <div :class="embedded ? 'plt-embedded' : 'container content'">
    <div :class="embedded ? '' : 'card data'">
      <!-- Header completo solo en modo standalone (con contexto vía menú). -->
      <div
        v-if="!embedded"
        class="card-header main d-flex justify-content-between"
      >
        <span>
          <i class="fa-solid fa-magnifying-glass-dollar"></i>
          Administración &raquo; Precios de venta &raquo;
          <span>Consulta de precios</span>
          <small v-if="productName" class="text-muted ms-2"
            >({{ productName }})</small
          >
          <small v-else-if="priceListName" class="text-muted ms-2"
            >({{ priceListName }})</small
          >
        </span>
        <span class="d-flex gap-2 align-items-center">
          <!-- Consulta = solo lectura + editar por fila. Crear/eliminar precios
               especiales se hace en la lista (pestaña Precios especiales). -->
          <button
            v-if="selectedProductId"
            type="button"
            class="btn btn-sm btn-outline-secondary"
            @click="clearProductFilter"
            title="Limpiar filtro de producto"
          >
            <i class="fa-solid fa-circle-xmark me-1"></i>Limpiar Filtro
          </button>
        </span>
      </div>
      <!-- Modo embebido (pestaña de la lista): solo el botón Nuevo; el contexto
           de lista ya lo pone el hub, por eso se oculta el selector de lista. -->
      <div v-else class="d-flex justify-content-between align-items-center mb-2">
        <small class="text-muted">
          Precios especiales de esta lista (pisan el margen general y el de la marca).
        </small>
        <button
          type="button"
          class="btn btn-trans"
          @click.prevent="openCreateForm"
          title="Nuevo precio especial"
        >
          <i class="fa-solid fa-square-plus"></i>NUEVO
        </button>
      </div>

      <div :class="embedded ? '' : 'card-body pt-3 pb-4'">
        <!-- Leyenda del semáforo de márgenes -->
        <div class="small text-muted mb-2 d-flex flex-wrap" style="gap: 0.25rem 1.25rem">
          <span>🟢 Margen sano (≥ margen general de la lista)</span>
          <span>🟡 Ganas menos que el margen general</span>
          <span>🔴 Sin ganancia o pérdida (precio ≤ costo)</span>
        </div>
        <div class="row">
          <div class="col">
            <DxDataGrid
              ref="grid"
              :data-source="itemsStore.items"
              key-expr="id"
              :show-borders="false"
              :hover-state-enabled="true"
              :row-alternation-enabled="false"
              :remote-operations="false"
              :word-wrap-enabled="true"
              @initialized="onInitialized"
              @row-prepared="onRowPrepared"
            >
              <DxLoadPanel :enabled="false" />
              <DxSorting mode="single" />
              <DxPaging :page-size="15" />
              <DxPager
                :visible="true"
                :show-info="true"
                :show-page-size-selector="false"
                :show-navigation-buttons="true"
                :allowed-page-sizes="[15, 50, 'Todos']"
                info-text="{2} precios (página {0} de {1})"
              />
              <DxColumn
                data-field="priceListId"
                caption="Lista de Precios"
                :visible="!embedded"
                :lookup="{
                  dataSource: priceListsDataSource,
                  displayExpr: 'name',
                  valueExpr: 'id',
                }"
                @value-changed="onPriceListFilterChanged"
              />
              <DxColumn
                data-field="brandName"
                caption="Marca"
                :width="130"
                :visible="true"
              />
              <DxColumn
                data-field="productName"
                caption="Producto"
                :visible="true"
              />
              <DxColumn
                data-field="presentationName"
                caption="Presentación"
                :visible="true"
              />
              <DxColumn
                data-field="overrideType"
                caption="Tipo de precio especial"
                :width="130"
                alignment="center"
                :lookup="{
                  dataSource: overrideTypes,
                  displayExpr: 'name',
                  valueExpr: 'id',
                }"
              />
              <DxColumn
                data-field="price"
                caption="Precio fijo"
                :width="120"
                data-type="number"
                :allow-header-filtering="false"
                :customize-text="formatPriceOrDash"
                alignment="right"
              />
              <DxColumn
                data-field="marginPct"
                caption="Margen propio (%)"
                :width="120"
                data-type="number"
                :allow-header-filtering="false"
                :customize-text="formatPctOrDash"
                alignment="right"
              />
              <DxColumn
                data-field="standardCost"
                caption="Costo Estándar"
                :width="140"
                data-type="number"
                :allow-header-filtering="false"
                :customize-text="formatCOP"
                alignment="right"
              />
              <DxColumn
                data-field="lastPurchaseCost"
                caption="Últ. Costo"
                :width="120"
                data-type="number"
                :allow-header-filtering="false"
                :customize-text="formatCOP"
                alignment="right"
                :visible="false"
              />
              <DxColumn
                data-field="marginPercent"
                caption="Margen real (%)"
                :width="130"
                data-type="number"
                :customize-text="formatMargin"
                alignment="center"
                header-cell-template="marginRealHeader"
              />
              <template #marginRealHeader>
                <span
                  title="Lo que ganas sobre la venta con este precio frente al costo estándar."
                >
                  Margen real (%)
                  <i class="fa-solid fa-circle-info text-muted ms-1"></i>
                </span>
              </template>
              <DxColumn
                :width="70"
                alignment="center"
                cell-template="commandsTemplate"
                caption=""
                name="cmds"
                :fixed="true"
                fixed-position="right"
              />
              <template #commandsTemplate="{ data }">
                <span class="cmds">
                  <a
                    title="Editar"
                    class="cmd-item color-main-600 me-2"
                    @click.prevent="onEdit(data.data)"
                    href="#"
                  >
                    <i class="fa-solid fa-pen-to-square fa-lg"></i>
                  </a>
                  <a
                    v-if="embedded"
                    title="Eliminar"
                    class="cmd-item color-main-600"
                    @click.prevent="onDelete(data.data)"
                    href="#"
                  >
                    <i class="fa-solid fa-trash fa-lg"></i>
                  </a>
                </span>
              </template>
            </DxDataGrid>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<script setup>
import { ref, computed, onMounted } from "vue";
import { useRoute, useRouter } from "vue-router";

// Modo embebido: cuando la grid se usa como pestaña "Precios especiales" de una
// lista, el hub le pasa la lista por prop. En ese modo se oculta el selector de
// lista y "Nuevo/Editar" llevan el contexto de la lista al formulario.
const props = defineProps({
  embeddedListId: { type: String, default: null },
  embeddedListName: { type: String, default: "" },
});
const embedded = computed(() => !!props.embeddedListId);
import { usePriceListsStore } from "@/stores/modules/_priceLists";
import { usePriceListItemsStore } from "@/stores/modules/_priceListItems";
import { useProductCostsStore } from "@/stores/modules/_productCosts";
import { formatCOP } from "@/utils/dx";
import {
  DxDataGrid,
  DxColumn,
  DxLoadPanel,
  DxFilterRow,
  DxSorting,
  DxPaging,
  DxPager,
} from "devextreme-vue/data-grid";
import { DxSelectBox } from "devextreme-vue/select-box";
import { confirmAction } from "@/utils/confirm";

const route = useRoute();
const router = useRouter();
const priceListsStore = usePriceListsStore();
const itemsStore = usePriceListItemsStore();
const costsStore = useProductCostsStore();
const costsMap = ref({});

const grid = ref(null);
const selectedPriceListId = ref(null);
const priceListName = ref("");
const priceListsDataSource = ref([]);
const selectedProductId = ref(null);
const productName = ref("");

let gridInstance = null;

const onInitialized = (e) => {
  gridInstance = e.component;
};

const loadCostsMap = async () => {
  try {
    await costsStore.loadDx({ skip: 0, take: 5000, requireTotalCount: false });
    const map = {};
    for (const c of costsStore.items) {
      const key = `${c.productId}_${c.productPresentationId}`;
      map[key] = c;
    }
    costsMap.value = map;
  } catch (err) {
    console.error("Error loading costs:", err);
  }
};

const enrichItemsWithCosts = () => {
  for (const item of itemsStore.items) {
    const key = `${item.productId}_${item.productPresentationId}`;
    const cost = costsMap.value[key];
    if (cost) {
      item.standardCost = cost.standardCost || 0;
      item.lastPurchaseCost = cost.lastPurchaseCost;
      // "Margen real" = margen SOBRE LA VENTA ((precio − costo) / precio), la
      // misma base que el margen general de la lista, para que el semáforo compare
      // peras con peras. Para overrides de % el margen ES el % (mismo criterio).
      item.marginPercent =
        item.price != null && item.price > 0 && cost.standardCost > 0
          ? ((item.price - cost.standardCost) / item.price) * 100
          : (item.marginPct ?? null);
    } else {
      item.standardCost = null;
      item.lastPurchaseCost = null;
      item.marginPercent = item.marginPct ?? null;
    }
  }
};

const overrideTypes = [
  { id: "FIJO", name: "Precio fijo" },
  { id: "PCT", name: "Margen propio" },
];

const formatPriceOrDash = (cellInfo) =>
  cellInfo.value == null ? "—" : formatCOP(cellInfo);
const formatPctOrDash = (cellInfo) =>
  cellInfo.value == null ? "—" : `${cellInfo.value} %`;

const formatMargin = (cellInfo) => {
  const val = cellInfo.value ?? (cellInfo && typeof cellInfo === "number" ? cellInfo : null);
  if (val == null) return "-";
  return val.toFixed(1) + "%";
};

const generalPctOf = (priceListId) => {
  const pl = priceListsDataSource.value.find((p) => p.id === priceListId);
  return pl?.generalPct ?? null;
};

// Semáforo: 🔴 sin ganancia (margen ≤ 0), 🟡 gana menos que el margen general de
// su lista, 🟢 iguala o supera el general.
const marginStatus = (row) => {
  const m = row.marginPercent;
  if (m == null) return null;
  if (m <= 0) return "red";
  const gen = generalPctOf(row.priceListId);
  if (gen != null && m < gen) return "yellow";
  return "green";
};

const onRowPrepared = (e) => {
  if (e.rowType !== "data") return;
  const status = marginStatus(e.data);
  if (!status) return;
  if (status === "red") {
    e.rowElement.style.backgroundColor = "#fde8e8";
    e.rowElement.title =
      "Sin ganancia: este precio es igual o menor al costo estándar.";
  } else if (status === "yellow") {
    e.rowElement.style.backgroundColor = "#fff8e1";
    const gen = generalPctOf(e.data.priceListId);
    e.rowElement.title = `Ganas menos que el margen general de la lista${gen != null ? ` (${gen}%)` : ""}.`;
  } else {
    e.rowElement.style.backgroundColor = "#e8f5e9";
  }
};

onMounted(async () => {
  // Modo embebido (pestaña de la lista): contexto fijo a la lista del hub.
  if (embedded.value) {
    selectedPriceListId.value = props.embeddedListId;
    priceListName.value = props.embeddedListName || "";
    await Promise.all([
      loadPriceLists(), // para el semáforo (margen general de la lista)
      loadCostsMap(),
      itemsStore.loadDx(
        { skip: 0, take: 100, requireTotalCount: true },
        props.embeddedListId,
      ),
    ]);
    enrichItemsWithCosts();
    return;
  }

  // Cargar costos en paralelo con listas
  await Promise.all([loadPriceLists(), loadCostsMap()]);

  // Verificar si viene con filtro de productId en query param
  if (route.query.productId) {
    selectedProductId.value = route.query.productId;
    // Mostrar "Producto" como placeholder
    productName.value = "Producto";
    // Cargar items filtrados por producto
    await itemsStore.loadDx(
      { skip: 0, take: 100, requireTotalCount: true },
      null,
      selectedProductId.value,
    );
    // Actualizar nombre si lo podemos obtener de los datos cargados
    if (itemsStore.items.length > 0) {
      productName.value = itemsStore.items[0].productName || "Producto";
    }
  } else if (route.params.priceListId) {
    // Si viene de una ruta con ID de lista, preselecciona esa lista
    selectedPriceListId.value = route.params.priceListId;
    const priceList = await priceListsStore.getById(route.params.priceListId);
    priceListName.value = priceList?.name || "";
    // Cargar items para esa lista
    await itemsStore.loadDx(
      { skip: 0, take: 100, requireTotalCount: true },
      selectedPriceListId.value,
    );
  } else {
    // Sin filtro inicial: cargar todos los precios
    selectedPriceListId.value = null;
    priceListName.value = "";
    await itemsStore.loadDx({ skip: 0, take: 100, requireTotalCount: true });
  }

  // Enriquecer items con costos
  enrichItemsWithCosts();
});

const loadPriceLists = async () => {
  try {
    const result = await priceListsStore.loadDx({
      skip: 0,
      take: 1000,
      requireTotalCount: false,
    });
    priceListsDataSource.value = result.data || [];
  } catch (err) {
    console.error("Error loading price lists:", err);
  }
};

const onPriceListFilterChanged = async (e) => {
  if (e.value) {
    selectedPriceListId.value = e.value;
    const priceList = priceListsDataSource.value.find(
      (pl) => pl.id === e.value,
    );
    priceListName.value = priceList?.name || "";
    await itemsStore.loadDx(
      { skip: 0, take: 100, requireTotalCount: true },
      e.value,
      selectedProductId.value || null,
    );
  } else {
    selectedPriceListId.value = null;
    priceListName.value = "";
    await itemsStore.loadDx(
      { skip: 0, take: 100, requireTotalCount: true },
      null,
      selectedProductId.value || null,
    );
  }
  enrichItemsWithCosts();
};

const clearProductFilter = async () => {
  selectedProductId.value = null;
  productName.value = "";
  // Limpiar query param
  router.replace({ query: {} });
  // Cargar todos los precios
  await itemsStore.loadDx({ skip: 0, take: 100, requireTotalCount: true });
  enrichItemsWithCosts();
};

const openCreateForm = () => {
  const query = {};
  // Contexto ya puesto: desde la pestaña de la lista, precarga la lista.
  if (embedded.value) query.priceListId = props.embeddedListId;
  if (selectedProductId.value) {
    query.productId = selectedProductId.value;
  }
  router.push({ name: "price-list-item-form", params: { id: "new" }, query });
};

const onEdit = (data) => {
  // Lleva el contexto de lista para que el form vuelva al hub al guardar.
  const query = embedded.value ? { priceListId: props.embeddedListId } : {};
  router.push({ name: "price-list-item-form", params: { id: data.id }, query });
};

const onDelete = async (data) => {
  const confirmed = await confirmAction(
    `¿Está seguro de eliminar este precio?`,
  );
  if (!confirmed) return;

  try {
    await itemsStore.deleteItem(data.id);
    if (selectedPriceListId.value) {
      await itemsStore.loadDx(
        { skip: 0, take: 100, requireTotalCount: true },
        selectedPriceListId.value,
      );
    }
  } catch (err) {
    console.error("Error deleting price item:", err);
    if (window.msg) window.msg.error("Error", "Error al eliminar el precio"); else console.error("Error al eliminar el precio");
  }
};
</script>
