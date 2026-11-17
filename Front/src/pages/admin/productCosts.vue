<template>
  <div class="container content">
    <div class="card data">
      <div class="card-header main d-flex justify-content-between">
        <span>
          <i class="fa-solid fa-coins"></i>
          Administración &raquo; Costos de compra
        </span>
        <span class="d-flex gap-2 align-items-center">
          <button
            type="button"
            class="btn btn-sm btn-outline-secondary"
            @click.prevent="copyAllLastCosts"
            title="Copiar todos los últimos costos de compra al costo estándar"
          >
            <i class="fa-solid fa-copy me-1"></i>Usar todos los últimos costos
          </button>
        </span>
      </div>

      <div class="card-body pt-3 pb-4">
        <p class="text-muted small mb-2">
          <i class="fa-solid fa-magnifying-glass me-1"></i>
          Escriba en el buscador el código, SKU, nombre del producto, marca o presentación para
          consultar el costo rápidamente. La búsqueda se hace sobre todos los costos vigentes.
        </p>
        <div class="row">
          <div class="col">
            <!--
              Bloque 6 (2026-09-01): la grilla pasó de cargar 500 filas en memoria (en
              producción hay más de 1.400 costos vigentes: el resto NO se veía) a
              paginación/orden/búsqueda server-side (DataSourceLoader). El buscador del
              panel viaja como `?search=` y el backend filtra por código, SKU, nombre,
              marca y presentación — mismo patrón que la grilla de Marcas.
            -->
            <DxDataGrid
              ref="grid"
              :data-source="gridDataSource"
              :remote-operations="true"
              :show-borders="false"
              :hover-state-enabled="true"
              :row-alternation-enabled="true"
              :word-wrap-enabled="true"
              :column-auto-width="true"
              @initialized="onInitialized"
            >
              <DxSearchPanel
                :visible="true"
                :width="420"
                :highlight-search-text="false"
                placeholder="Buscar por código, nombre, marca o presentación..."
              />
              <DxSorting mode="single" />
              <DxPaging :page-size="15" />
              <DxPager
                :visible="true"
                :show-info="true"
                :show-page-size-selector="true"
                :show-navigation-buttons="true"
                :allowed-page-sizes="[15, 30, 50, 100]"
                info-text="{2} registros (página {0} de {1})"
              />
              <DxColumn
                data-field="productCode"
                caption="Código"
                :width="130"
                :allow-header-filtering="false"
              />
              <DxColumn
                data-field="brandName"
                caption="Marca"
                :width="150"
                :allow-header-filtering="false"
                sort-order="asc"
                :sort-index="0"
              />
              <DxColumn
                data-field="productName"
                caption="Producto"
                :allow-header-filtering="false"
                sort-order="asc"
                :sort-index="1"
              />
              <DxColumn
                data-field="presentationName"
                caption="Presentación"
                :width="180"
                :allow-header-filtering="false"
              />
              <DxColumn
                data-field="standardCost"
                caption="Costo Estándar"
                :width="150"
                data-type="number"
                :allow-header-filtering="false"
                :customize-text="formatCOP"
                alignment="right"
              />
              <DxColumn
                data-field="lastPurchaseCost"
                caption="Últ. Costo Compra"
                :width="160"
                data-type="number"
                :allow-header-filtering="false"
                :customize-text="formatCOP"
                alignment="right"
              />
              <DxColumn
                data-field="suggestedRetailPrice"
                caption="PVP"
                :width="140"
                data-type="number"
                :allow-header-filtering="false"
                :customize-text="formatCOP"
                alignment="right"
              />
              <DxColumn
                data-field="lastPurchaseDate"
                caption="Fecha Últ. Compra"
                :width="150"
                data-type="date"
                :customize-text="celdaFecha"
                alignment="center"
                :allow-header-filtering="false"
              />
              <DxColumn
                data-field="updatedAt"
                caption="Última Actualización"
                :width="150"
                data-type="date"
                :customize-text="celdaFechaHora"
                alignment="center"
                :visible="false"
              />
              <DxColumn
                :width="90"
                alignment="center"
                cell-template="commandsTemplate"
                caption=""
                name="cmds"
                :fixed="true"
                fixed-position="right"
                :allow-sorting="false"
              />
              <template #commandsTemplate="{ data }">
                <span class="cmds">
                  <a
                    title="Editar costo y PVP"
                    class="cmd-item color-main-600 me-2"
                    @click.prevent="onEditCost(data.data)"
                    href="#"
                  >
                    <i class="fa-solid fa-pen-to-square fa-lg"></i>
                  </a>
                  <a
                    v-if="data.data.lastPurchaseCost"
                    title="Usar último costo de compra"
                    class="cmd-item color-main-600"
                    @click.prevent="onCopyLastCost(data.data)"
                    href="#"
                  >
                    <i class="fa-solid fa-copy fa-lg"></i>
                  </a>
                </span>
              </template>
            </DxDataGrid>
          </div>
        </div>
      </div>
    </div>

    <!-- Modal editar costo y PVP -->
    <div
      v-if="editingItem"
      class="modal fade show d-block"
      tabindex="-1"
      style="background: rgba(0, 0, 0, 0.5)"
      @click.self="editingItem = null"
    >
      <div class="modal-dialog modal-dialog-centered">
        <div class="modal-content">
          <div class="modal-header">
            <h5 class="modal-title">Editar Costo y PVP</h5>
            <button
              type="button"
              class="btn-close"
              @click="editingItem = null"
            ></button>
          </div>
          <div class="modal-body">
            <div class="mb-3">
              <label class="tit d-block text-muted"
                >{{ editingItem.brandName || "Sin marca" }} &raquo;
                {{ editingItem.productName }} &raquo;
                {{ editingItem.presentationName }}</label
              >
            </div>
            <div class="mb-3" v-if="editingItem.lastPurchaseCost">
              <label class="tit d-block"
                >Último costo de compra:
                <strong>{{
                  formatCOPValue(editingItem.lastPurchaseCost)
                }}</strong></label
              >
            </div>
            <div class="mb-3">
              <label class="tit d-block">Costo Estándar</label>
              <DxNumberBox
                v-model:value="editCostValue"
                :min="0"
                format="currency"
                :show-spin-buttons="true"
                :show-clear-button="true"
              />
            </div>
            <div class="mb-3">
              <label class="tit d-block">PVP (Precio Sugerido al Público)</label>
              <DxNumberBox
                v-model:value="editPvpValue"
                :min="0"
                format="currency"
                :show-spin-buttons="true"
                :show-clear-button="true"
                placeholder="Opcional"
              />
              <small class="text-muted">Precio sugerido al público. Se usa en marcas con política PVP - Descuento.</small>
            </div>
          </div>
          <div class="modal-footer">
            <button
              type="button"
              class="btn btn-gray"
              @click="editingItem = null"
            >
              Cancelar
            </button>
            <button
              type="button"
              class="btn btn-main"
              @click="saveEditCost"
              :disabled="saving"
            >
              {{ saving ? "Guardando..." : "Guardar" }}
            </button>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<script setup>
import { ref } from "vue";
import { celdaFecha, celdaFechaHora } from "@/utils/fechas";
import { useProductCostsStore } from "@/stores/modules/_productCosts";
import { buildDxCustomStore, formatCOP } from "@/utils/dx";
import { confirmAction } from "@/utils/confirm";
import {
  DxDataGrid,
  DxColumn,
  DxSearchPanel,
  DxSorting,
  DxPaging,
  DxPager,
} from "devextreme-vue/data-grid";
import { DxNumberBox } from "devextreme-vue/number-box";

const store = useProductCostsStore();
const grid = ref(null);
let gridInstance = null;

// Server-side: el texto del searchPanel viaja como ?search= (ver ProductCostsController.Dx)
const gridDataSource = buildDxCustomStore({
  endpoint: "/api/v1/admin/product-costs/dx",
  key: "id",
  extraParams: (loadOptions) => ({ search: loadOptions.searchValue || undefined }),
});

const editingItem = ref(null);
const editCostValue = ref(0);
const editPvpValue = ref(null);
const saving = ref(false);

const formatCOPValue = (value) => {
  if (value == null) return "-";
  return new Intl.NumberFormat("es-CO", {
    style: "currency",
    currency: "COP",
    minimumFractionDigits: 0,
    maximumFractionDigits: 0,
  }).format(value);
};

const onInitialized = (e) => {
  gridInstance = e.component;
};

const refreshGrid = () => {
  if (gridInstance) gridInstance.refresh();
};

const onEditCost = (data) => {
  editingItem.value = { ...data };
  editCostValue.value = data.standardCost || 0;
  editPvpValue.value = data.suggestedRetailPrice ?? null;
};

const saveEditCost = async () => {
  saving.value = true;
  try {
    await store.updateProductCost(editingItem.value.id, {
      standardCost: editCostValue.value,
      suggestedRetailPrice: editPvpValue.value || null,
    });
    editingItem.value = null;
    refreshGrid();
  } catch (err) {
    console.error("Error saving cost:", err);
    if (window.msg)
      window.msg.error("Error", "Error al guardar");
  } finally {
    saving.value = false;
  }
};

const onCopyLastCost = async (data) => {
  const confirmed = await confirmAction(
    `¿Copiar el último costo de compra (${formatCOPValue(data.lastPurchaseCost)}) como costo estándar para ${data.productName} - ${data.presentationName}?`,
  );
  if (!confirmed) return;

  try {
    await store.copyLastCost(data.id);
    refreshGrid();
  } catch (err) {
    console.error("Error copying cost:", err);
    if (window.msg)
      window.msg.error("Error", "Error al copiar el último costo");
  }
};

const copyAllLastCosts = async () => {
  const confirmed = await confirmAction(
    "¿Copiar TODOS los últimos costos de compra como costos estándar? Esta acción afectará todos los productos que tengan un último costo registrado.",
  );
  if (!confirmed) return;

  try {
    const result = await store.copyAllLastCosts();
    refreshGrid();
    if (window.msg)
      window.msg.success(
        "Listo",
        `Se actualizaron ${result.updated} costos estándar.`,
      );
  } catch (err) {
    console.error("Error:", err);
    if (window.msg)
      window.msg.error("Error", "Error al copiar los costos");
  }
};
</script>
