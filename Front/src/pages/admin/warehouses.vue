<script setup>
import { ref, onMounted } from "vue";
import { buildDxCustomStore } from "@/utils/dx";
import { DxTextBox, DxNumberBox, DxValidationGroup } from "devextreme-vue";
import DxValidator, {
  DxRequiredRule,
  DxStringLengthRule,
} from "devextreme-vue/validator";
import {
  DxColumn,
  DxColumnChooser,
  DxDataGrid,
  DxRemoteOperations,
  DxFilterRow,
  DxSelection,
  DxLoadPanel,
  DxPager,
  DxPaging,
  DxSearchPanel,
  DxSorting,
  DxStateStoring,
} from "devextreme-vue/data-grid";
import { useAuthStore, useWarehouseStore } from "@/stores";
import api from "@/utils/api";
import { confirmAction } from "@/utils/confirm";

const grid = ref(null);
const bodegas = ref(null);
const formValidationGroup = ref(null);

// Stores
const authStore = useAuthStore();
const warehouseStore = useWarehouseStore();

// Panel state
const bodegaSeleccionada = ref(null);
const isEditing = ref(false);
const viewOnly = ref(false);
let panelData = null;
let panelGrid = null;

const onInitialized = (o) => {
  grid.value = o.component;
};

const load = async () => {
  try {
    bodegas.value = buildDxCustomStore({
      key: "id",
      endpoint: "/api/v1/admin/Warehouses/dx",
      extraParams: (loadOptions) => ({
        activeOnly: false,
        search: loadOptions.searchValue,
      }),
    });
  } catch (error) {
    console.error("Error al cargar bodegas:", error);
  }
};

const start = (row = null, editar = false) => {
  panelData = $("#data");
  panelGrid = $("#grid");
  if (row) {
    $("#tit-action").text(editar ? "Editar Bodega" : "Ver Bodega");
    bodegaSeleccionada.value = { ...row };
    isEditing.value = !!editar;
    viewOnly.value = !editar;
  } else {
    $("#tit-action").text("Nueva Bodega");
    bodegaSeleccionada.value = {
      code: "",
      name: "",
      address: "",
      defaultMinStock: 0,
      defaultMaxStock: 0,
      isActive: true,
    };
    isEditing.value = true;
    viewOnly.value = false;
  }
  panelGrid.fadeOut("normal", () => panelData.fadeIn("normal"));
};

const cancel = (cb) => {
  panelData = $("#data");
  panelGrid = $("#grid");
  panelData.fadeOut("normal", () => {
    panelGrid.fadeIn("normal", () => {
      bodegaSeleccionada.value = null;
      isEditing.value = false;
      viewOnly.value = false;
      if (typeof cb === "function") cb();
    });
  });
};

const editarBodega = (row) => start(row, true);
const verBodega = (row) => start(row, false);

const toggleActivo = async (row) => {
  try {
    const activar = !row.isActive;
    const ok = await confirmAction(
      `¿Confirma ${activar ? "activar" : "desactivar"} la bodega "${row.name}"?`
    );
    if (!ok) return;

    if (activar) {
      await warehouseStore.activateWarehouse(row.id);
    } else {
      await warehouseStore.deactivateWarehouse(row.id);
    }

    if (grid.value) grid.value.refresh();
    if (window.msg)
      msg.success("Éxito", `Bodega ${activar ? "activada" : "desactivada"}`);
  } catch (e) {
    console.error("Error toggle activo", e);
    if (window.msg)
      msg.error("Error", "No se pudo actualizar el estado de la bodega");
  }
};

const save = async () => {
  if (!formValidationGroup.value || !formValidationGroup.value.instance) return;

  const valid = await formValidationGroup.value.instance.validate();
  if (!valid.isValid) {
    if (window.msg)
      msg.error("Validación", "Completa todos los campos requeridos");
    return;
  }

  try {
    const payload = {
      code: bodegaSeleccionada.value.code.toUpperCase(),
      name: bodegaSeleccionada.value.name,
      address: bodegaSeleccionada.value.address || null,
      defaultMinStock: bodegaSeleccionada.value.defaultMinStock || 0,
      defaultMaxStock: bodegaSeleccionada.value.defaultMaxStock || 0,
      isActive: bodegaSeleccionada.value.isActive,
    };

    if (bodegaSeleccionada.value.id) {
      await warehouseStore.updateWarehouse(bodegaSeleccionada.value.id, payload);
      if (window.msg) msg.success("Éxito", "Bodega actualizada");
    } else {
      await warehouseStore.createWarehouse(payload);
      if (window.msg) msg.success("Éxito", "Bodega creada");
    }

    if (grid.value) grid.value.refresh();
    cancel();
  } catch (e) {
    console.error("Error guardando bodega", e);
    if (window.msg) msg.error("Error", "No se pudo guardar la bodega");
  }
};

const deleteBodega = async (row) => {
  try {
    const ok = await confirmAction(`¿Eliminar la bodega "${row.name}"?`);
    if (!ok) return;

    await warehouseStore.deleteWarehouse(row.id);
    if (window.msg) msg.success("Éxito", "Bodega eliminada");
    if (grid.value) grid.value.refresh();
  } catch (e) {
    console.error("Error eliminando bodega", e);
    if (window.msg) msg.error("Error", "No se pudo eliminar la bodega");
  }
};

onMounted(load);
</script>

<template>
  <div class="container content">
    <!-- Grid de bodegas -->
    <div class="card content" id="grid">
      <div
        class="card-header main d-flex justify-content-between align-items-center"
      >
        <span>
          <i class="fa-solid fa-warehouse"></i>
          Bodegas
        </span>
        <div>
          <button class="btn btn-main" @click="() => start()">
            <i class="fa-solid fa-plus"></i>
            Nueva Bodega
          </button>
        </div>
      </div>
      <div class="card-body pt-3 pb-4">
        <dx-data-grid
          :data-source="bodegas"
          key-expr="id"
          :remote-operations="true"
          :row-alternation-enabled="true"
          :show-borders="false"
          @initialized="onInitialized"
        >
          <dx-load-panel :enabled="false" />
          <dx-sorting mode="single" />
          <dx-paging :page-size="15" />
          <dx-pager
            :visible="true"
            :show-info="true"
            :show-navigation-buttons="true"
            :show-page-size-selector="false"
          />
          <dx-search-panel :visible="true" />
          <dx-column-chooser :enabled="true" />
          <dx-state-storing
            :enabled="true"
            type="localStorage"
            storage-key="dxDataGridBodegas"
          />
          <dx-column data-field="code" caption="Código" :width="140" />
          <dx-column data-field="name" caption="Nombre" :min-width="250" />
          <dx-column
            data-field="address"
            caption="Dirección"
            :min-width="200"
          />
          <dx-column
            data-field="isActive"
            caption="Activo"
            :width="90"
            alignment="center"
            data-type="boolean"
            :customize-text="(cellInfo) => (cellInfo.value ? 'Sí' : 'No')"
          />
          <dx-column
            :width="80"
            alignment="center"
            cell-template="accionesTpl"
            :fixed="true"
            fixed-position="right"
          />
          <template #accionesTpl="{ data }">
            <span class="cmds">
              <a
                title="Editar"
                class="cmd-item color-main-600 me-2"
                @click.prevent="editarBodega(data.data)"
                href="#"
              >
                <i class="fa-solid fa-pen-to-square fa-lg"></i>
              </a>
              <a
                v-if="data.data.isActive"
                title="Desactivar"
                class="cmd-item color-main-600"
                @click.prevent="toggleActivo(data.data)"
                href="#"
              >
                <i class="fa-regular fa-square-check fa-lg"></i>
              </a>
              <a
                v-else
                title="Activar"
                class="cmd-item color-main-600"
                @click.prevent="toggleActivo(data.data)"
                href="#"
              >
                <i class="fa-regular fa-square-minus fa-lg"></i>
              </a>
            </span>
          </template>
        </dx-data-grid>
      </div>
    </div>

    <!-- Panel de formulario -->
    <div class="card content" id="data" style="display: none">
      <div
        class="card-header main d-flex justify-content-between align-items-center"
      >
        <span>
          <i class="fa-solid fa-warehouse"></i>
          <span id="tit-action">Nueva Bodega</span>
        </span>
        <button class="btn btn-trans" @click="cancel">
          <i class="fa-solid fa-times"></i>
          Cerrar
        </button>
      </div>
      <div v-if="bodegaSeleccionada" class="card-body pt-3 pb-3">
        <dx-validation-group ref="formValidationGroup">
          <!-- Código -->
          <div class="mb-3">
            <label class="form-label">Código</label>
            <dx-text-box
              v-model:value="bodegaSeleccionada.code"
              :read-only="viewOnly"
              placeholder="Ej. BOD01, PRINCIPAL"
              @blur="
                () => {
                  bodegaSeleccionada.code =
                    bodegaSeleccionada.code?.toUpperCase();
                }
              "
            >
              <dx-required-rule message="El código es requerido" />
              <dx-string-length-rule
                :min="1"
                :max="50"
                message="Máximo 50 caracteres"
              />
            </dx-text-box>
          </div>

          <!-- Nombre -->
          <div class="mb-3">
            <label class="form-label">Nombre</label>
            <dx-text-box
              v-model:value="bodegaSeleccionada.name"
              :read-only="viewOnly"
              placeholder="Ej. Bodega Principal"
            >
              <dx-required-rule message="El nombre es requerido" />
              <dx-string-length-rule
                :min="1"
                :max="200"
                message="Máximo 200 caracteres"
              />
            </dx-text-box>
          </div>

          <!-- Dirección -->
          <div class="mb-3">
            <label class="form-label">Dirección</label>
            <dx-text-box
              v-model:value="bodegaSeleccionada.address"
              :read-only="viewOnly"
              placeholder="Dirección de la bodega (opcional)"
            >
              <dx-string-length-rule
                :max="500"
                message="Máximo 500 caracteres"
              />
            </dx-text-box>
          </div>

          <!-- Stock mínimo / máximo por defecto -->
          <div class="row mb-3">
            <div class="col-md-6">
              <label class="form-label">Stock mínimo por defecto</label>
              <dx-number-box
                v-model:value="bodegaSeleccionada.defaultMinStock"
                :min="0"
                :show-spin-buttons="true"
                format="#,##0"
                :read-only="viewOnly"
                placeholder="0 = sin mínimo"
              />
              <small class="text-muted">Se aplica cuando el SKU no tiene mínimo propio</small>
            </div>
            <div class="col-md-6">
              <label class="form-label">Stock máximo por defecto</label>
              <dx-number-box
                v-model:value="bodegaSeleccionada.defaultMaxStock"
                :min="0"
                :show-spin-buttons="true"
                format="#,##0"
                :read-only="viewOnly"
                placeholder="0 = sin máximo"
              />
              <small class="text-muted">Se aplica cuando el SKU no tiene máximo propio</small>
            </div>
          </div>

          <!-- Activo -->
          <div class="mb-3 form-check">
            <input
              type="checkbox"
              class="form-check-input"
              id="chkActivo"
              v-model="bodegaSeleccionada.isActive"
              :disabled="viewOnly"
            />
            <label class="form-check-label" for="chkActivo">
              ¿Bodega activa?
            </label>
          </div>

          <!-- Botones -->
          <div v-if="!viewOnly" class="mb-3">
            <button class="btn btn-main me-2" @click="save">
              <i class="fa-solid fa-save"></i>
              Guardar
            </button>
            <button class="btn btn-gray" @click="cancel">
              <i class="fa-solid fa-times"></i>
              Cancelar
            </button>
          </div>
        </dx-validation-group>
      </div>
    </div>
  </div>
</template>

<style scoped>
.card {
  margin-bottom: 1rem;
}
</style>
