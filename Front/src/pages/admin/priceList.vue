<template>
  <div class="container content">
    <div class="card data">
      <div class="card-header main d-flex justify-content-between">
        <span>
          <i class="fa-solid fa-tag"></i>
          Administración &raquo; Precios &raquo;
          <span>Listas de Precios</span>
        </span>
        <span>
          <button
            type="button"
            class="btn btn-trans"
            @click.prevent="openCreateForm"
            title="Nuevo"
          >
            <i class="fa-solid fa-square-plus"></i>NUEVO
          </button>
        </span>
      </div>

      <div class="card-body pt-3 pb-4">
        <div class="row">
          <div class="col">
            <DxDataGrid
              ref="grid"
              :data-source="store.items"
              key-expr="id"
              :show-borders="false"
              :hover-state-enabled="true"
              :row-alternation-enabled="true"
              :remote-operations="false"
              :word-wrap-enabled="true"
              @initialized="onInitialized"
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
                info-text="{2} listas de precios (página {0} de {1})"
              />
              <DxColumn
                data-field="shortCode"
                caption="Código"
                :width="85"
                sort-order="asc"
              />
              <DxColumn data-field="name" caption="Nombre" :visible="true" />
              <DxColumn
                data-field="listType"
                caption="Tipo"
                :width="210"
                :lookup="{
                  dataSource: listTypes,
                  displayExpr: 'name',
                  valueExpr: 'id',
                }"
              />
              <DxColumn
                data-field="generalPct"
                caption="% general"
                :width="100"
                alignment="right"
                :allow-header-filtering="false"
                cell-template="pctTemplate"
              />
              <template #pctTemplate="{ data }">
                <span v-if="data.data.generalPct != null"
                  >{{ data.data.generalPct }} %</span
                >
                <span v-else class="text-muted">—</span>
              </template>
              <DxColumn
                data-field="brandMarginsCount"
                caption="% por marca"
                :width="105"
                alignment="center"
                :allow-header-filtering="false"
              />
              <DxColumn
                data-field="isActive"
                caption="Activa"
                :width="100"
                alignment="center"
                :visible="true"
                cell-template="activeTemplate"
              />
              <template #activeTemplate="{ data }">
                <span v-if="data.data.isActive">SI</span>
                <span v-else>NO</span>
              </template>
              <DxColumn
                data-field="validFrom"
                caption="Válida desde"
                :width="120"
                data-type="date"
                :customize-text="celdaFecha"
              />
              <DxColumn
                data-field="validTo"
                caption="Válida hasta"
                :width="120"
                data-type="date"
                :customize-text="celdaFecha"
              />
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
import { ref, onMounted } from "vue";
import { celdaFecha, celdaFechaHora } from "@/utils/fechas";
import { useRouter } from "vue-router";
import { usePriceListsStore } from "@/stores/modules/_priceLists";
import {
  DxDataGrid,
  DxColumn,
  DxLoadPanel,
  DxFilterRow,
  DxSorting,
  DxPaging,
  DxPager,
} from "devextreme-vue/data-grid";
import { confirmAction } from "@/utils/confirm";

const router = useRouter();
const store = usePriceListsStore();
const grid = ref(null);

const listTypes = [
  { id: "MARGIN", name: "Margen sobre venta" },
  { id: "DISCOUNT", name: "Descuento sobre PVP" },
  { id: "FIXED", name: "Precio fijo" },
];

let gridInstance = null;

const onInitialized = (e) => {
  gridInstance = e.component;
};

onMounted(async () => {
  try {
    await store.loadDx({ skip: 0, take: 100, requireTotalCount: true });
  } catch (err) {
    console.error("Error loading price lists:", err);
  }
});

const openCreateForm = () => {
  router.push({ name: "price-list-form", params: { id: "new" } });
};

const onEdit = (data) => {
  router.push({ name: "price-list-form", params: { id: data.id } });
};

const onDelete = async (data) => {
  const confirmed = await confirmAction(
    `¿Está seguro de eliminar la lista "${data.name}"?`,
  );
  if (!confirmed) return;

  try {
    await store.deleteItem(data.id);
    await store.loadDx({ skip: 0, take: 100, requireTotalCount: true });
  } catch (err) {
    console.error("Error deleting price list:", err);
    if (window.msg) window.msg.error("Error", "Error al eliminar la lista de precios"); else console.error("Error al eliminar la lista de precios");
  }
};
</script>

<style scoped>
.container-fluid {
  background-color: #f5f5f5;
}
</style>
