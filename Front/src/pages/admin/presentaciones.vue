<script setup>
import { ref, onMounted } from "vue";
import { buildDxCustomStore } from "@/utils/dx";
import { DxTextBox, DxValidationGroup, DxCheckBox, DxSelectBox, DxNumberBox } from "devextreme-vue";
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
  DxPager,
  DxPaging,
  DxSearchPanel,
  DxSorting,
  DxStateStoring,
} from "devextreme-vue/data-grid";
import { usePresentationStore, useUnitOfMeasureStore } from "@/stores";
import { confirmAction } from "@/utils/confirm";

const grid = ref(null);
const dataSource = ref(null);
const formValidationGroup = ref(null);

const store = usePresentationStore();
const uomStore = useUnitOfMeasureStore();

// Ver nota en subgruposProducto.vue: el form se renderiza siempre (solo se oculta
// con CSS), así que `selected` en null reventaba el primer render de la página.
const selected = ref({
  shortCode: "",
  name: "",
  description: "",
  defaultContent: null,
  defaultUnitOfMeasureId: null,
  isActive: true,
});
const units = ref([]);

const loadUnits = async () => {
  try {
    units.value = (await uomStore.fetchAll({ activeOnly: true })) || [];
  } catch (e) {
    console.error("Error cargando unidades de medida:", e);
  }
};
const isEditing = ref(false);
const viewOnly = ref(false);
let panelData = null;
let panelGrid = null;

const onInitialized = (o) => {
  grid.value = o.component;
};

const load = async () => {
  try {
    dataSource.value = buildDxCustomStore({
      key: "id",
      endpoint: "/api/v1/admin/presentations/dx",
      extraParams: (loadOptions) => ({
        activeOnly: false,
        search: loadOptions.searchValue,
      }),
    });
  } catch (error) {
    console.error("Error al cargar presentaciones:", error);
  }
};

const start = async (row = null, editar = false) => {
  panelData = $("#data");
  panelGrid = $("#grid");
  await loadUnits();
  if (row) {
    $("#tit-action").text(editar ? "Editar Presentacion" : "Ver Presentacion");
    selected.value = { ...row };
    isEditing.value = !!editar;
    viewOnly.value = !editar;
  } else {
    $("#tit-action").text("Nueva Presentacion");
    selected.value = {
      shortCode: "",
      name: "",
      description: "",
      defaultContent: null,
      defaultUnitOfMeasureId: null,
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
      // Nunca null: el form sigue montado (oculto por CSS) y sus bindings
      // leen selected.* en cada render (mismo bug de "página en blanco").
      selected.value = {
        shortCode: "",
        name: "",
        description: "",
        defaultContent: null,
        defaultUnitOfMeasureId: null,
        isActive: true,
      };
      isEditing.value = false;
      viewOnly.value = false;
      if (typeof cb === "function") cb();
    });
  });
};

const editar = (row) => start(row, true);
const ver = (row) => start(row, false);

const save = async () => {
  if (!formValidationGroup.value || !formValidationGroup.value.instance) return;

  const valid = await formValidationGroup.value.instance.validate();
  if (!valid.isValid) {
    if (window.msg) msg.error("Validacion", "Completa todos los campos requeridos");
    return;
  }

  try {
    const payload = {
      // El ShortCode/contenido/unidad SIEMPRE viajan: si el form no los mandara,
      // el backend interpretaba null y los borraba al editar (bug del piloto).
      shortCode: selected.value.shortCode || null,
      name: selected.value.name,
      description: selected.value.description || null,
      defaultContent: selected.value.defaultContent ?? null,
      defaultUnitOfMeasureId: selected.value.defaultUnitOfMeasureId || null,
      isActive: selected.value.isActive,
    };

    if (selected.value.id) {
      await store.update(selected.value.id, payload);
      if (window.msg) msg.success("Exito", "Presentacion actualizada");
    } else {
      const created = await store.create(payload);
      if (window.msg)
        msg.success("Exito", created?.shortCode
          ? `Presentacion creada con código ${created.shortCode}`
          : "Presentacion creada");
    }

    if (grid.value) grid.value.refresh();
    cancel();
  } catch (e) {
    console.error("Error guardando presentacion", e);
    if (window.msg) msg.error("Error", "No se pudo guardar la presentacion");
  }
};

const deleteItem = async (row) => {
  try {
    const ok = await confirmAction(`Eliminar la presentacion "${row.name}"?`);
    if (!ok) return;

    await store.remove(row.id);
    if (window.msg) msg.success("Exito", "Presentacion eliminada");
    if (grid.value) grid.value.refresh();
  } catch (e) {
    console.error("Error eliminando presentacion", e);
    if (window.msg) msg.error("Error", "No se pudo eliminar la presentacion");
  }
};

onMounted(load);
</script>

<template>
  <div class="container content">
    <!-- Grid -->
    <div class="card content" id="grid">
      <div class="card-header main d-flex justify-content-between align-items-center">
        <span>
          <i class="fa-solid fa-box-open"></i>
          Presentaciones (Envases)
        </span>
        <div>
          <button class="btn btn-main" @click="() => start()">
            <i class="fa-solid fa-plus"></i>
            Nueva Presentacion
          </button>
        </div>
      </div>
      <div class="card-body pt-3 pb-0">
        <dx-data-grid
          :data-source="dataSource"
          key-expr="id"
          @initialized="onInitialized"
        >
          <dx-remote-operations :parsing="true" />
          <dx-column
            data-field="shortCode"
            caption="Código"
            width="100"
          />
          <dx-column
            data-field="name"
            caption="Nombre"
            width="300"
            allow-search="true"
          />
          <dx-column
            data-field="defaultContent"
            caption="Contenido"
            width="120"
          />
          <dx-column
            data-field="defaultUnitAbbreviation"
            caption="Unidad"
            width="100"
          />
          <dx-column
            data-field="description"
            caption="Descripcion"
            width="400"
          />
          <dx-column
            data-field="isActive"
            caption="Activo"
            width="100"
            :cell-template="(data) => (data.value ? 'Si' : 'No')"
          />
          <dx-column
            type="buttons"
            width="150"
            :buttons="[
              {
                hint: 'Ver',
                icon: 'info',
                onClick: (e) => ver(e.row.data),
              },
              {
                hint: 'Editar',
                icon: 'edit',
                onClick: (e) => editar(e.row.data),
              },
              {
                hint: 'Eliminar',
                icon: 'trash',
                onClick: (e) => deleteItem(e.row.data),
              },
            ]"
          />
          <dx-paging :page-size="20" />
          <dx-pager :show-page-size-selector="true" :show-info="true" />
          <dx-search-panel :visible="true" />
          <dx-sorting mode="multiple" />
          <dx-column-chooser :enabled="true" />
          <dx-state-storing
            :enabled="true"
            type="localStorage"
            storage-key="dxDataGridPresentaciones"
          />
        </dx-data-grid>
      </div>
    </div>

    <!-- Panel de formulario -->
    <div class="card content" id="data" style="display: none">
      <div class="card-header main d-flex justify-content-between align-items-center">
        <span>
          <i class="fa-solid fa-box-open"></i>
          <span id="tit-action">Nueva Presentacion</span>
        </span>
        <button class="btn btn-trans" @click="cancel">
          <i class="fa-solid fa-times"></i>
          Cerrar
        </button>
      </div>
      <div class="card-body pt-3 pb-3">
        <dx-validation-group ref="formValidationGroup">
          <!-- Código de registro — HOTFIX 21/07: lo asigna el servidor al guardar -->
          <div class="mb-3">
            <label class="form-label">Código (2 dígitos)</label>
            <dx-text-box
              v-model:value="selected.shortCode"
              :read-only="true"
              :placeholder="selected.id ? '' : '(automático)'"
              :max-length="2"
            />
          </div>

          <!-- Nombre -->
          <div class="mb-3">
            <label class="form-label">Nombre</label>
            <dx-text-box
              v-model:value="selected.name"
              :read-only="viewOnly"
              placeholder="Ej. Botella 500ml, Caja x12"
            >
              <dx-required-rule message="El nombre es requerido" />
              <dx-string-length-rule :min="1" :max="200" message="Maximo 200 caracteres" />
            </dx-text-box>
          </div>

          <!-- Contenido + Unidad de medida (pedido del cliente: reporte mensual
               de ventas por unidad — cada presentación debe declarar su unidad) -->
          <div class="row">
            <div class="col-md-6 mb-3">
              <label class="form-label">Contenido</label>
              <dx-number-box
                v-model:value="selected.defaultContent"
                :read-only="viewOnly"
                :min="0"
                placeholder="Ej. 3.785"
              />
            </div>
            <div class="col-md-6 mb-3">
              <label class="form-label">Unidad de medida <span class="text-danger">*</span></label>
              <dx-select-box
                v-model:value="selected.defaultUnitOfMeasureId"
                :data-source="units"
                display-expr="name"
                value-expr="id"
                :read-only="viewOnly"
                placeholder="Seleccione la unidad"
                :search-enabled="true"
              >
                <dx-validator>
                  <dx-required-rule message="La unidad de medida es requerida" />
                </dx-validator>
              </dx-select-box>
            </div>
          </div>

          <!-- Descripcion -->
          <div class="mb-3">
            <label class="form-label">Descripcion</label>
            <dx-text-box
              v-model:value="selected.description"
              :read-only="viewOnly"
              placeholder="Descripcion opcional de la presentacion"
            />
          </div>

          <!-- Activo -->
          <div class="mb-3">
            <dx-check-box
              v-model:value="selected.isActive"
              :disabled="viewOnly"
              text="Activo?"
            />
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
