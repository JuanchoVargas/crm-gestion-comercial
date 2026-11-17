<script setup>
import { ref, onMounted } from "vue";
import { buildDxCustomStore } from "@/utils/dx";
import { DxTextBox, DxValidationGroup, DxCheckBox } from "devextreme-vue";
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
import { useUnitOfMeasureStore } from "@/stores";
import { confirmAction } from "@/utils/confirm";

const grid = ref(null);
const dataSource = ref(null);
const formValidationGroup = ref(null);

const store = useUnitOfMeasureStore();

// Ver nota en subgruposProducto.vue: el form se renderiza siempre (solo se oculta
// con CSS), así que `selected` en null reventaba el primer render de la página.
const selected = ref({ shortCode: "", name: "", abbreviation: "", isActive: true });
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
      endpoint: "/api/v1/admin/units-of-measure/dx",
      extraParams: (loadOptions) => ({
        activeOnly: false,
        search: loadOptions.searchValue,
      }),
    });
  } catch (error) {
    console.error("Error al cargar unidades de medida:", error);
  }
};

const start = (row = null, editar = false) => {
  panelData = $("#data");
  panelGrid = $("#grid");
  if (row) {
    $("#tit-action").text(editar ? "Editar Unidad de Medida" : "Ver Unidad de Medida");
    selected.value = { ...row };
    isEditing.value = !!editar;
    viewOnly.value = !editar;
  } else {
    $("#tit-action").text("Nueva Unidad de Medida");
    selected.value = {
      shortCode: "",
      name: "",
      abbreviation: "",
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
      selected.value = { shortCode: "", name: "", abbreviation: "", isActive: true };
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
      // El ShortCode SIEMPRE viaja: si el form no lo mandara, el backend
      // interpretaba null y borraba el código existente (bug del piloto).
      shortCode: selected.value.shortCode || null,
      name: selected.value.name,
      abbreviation: selected.value.abbreviation || null,
      isActive: selected.value.isActive,
    };

    if (selected.value.id) {
      await store.update(selected.value.id, payload);
      if (window.msg) msg.success("Exito", "Unidad de medida actualizada");
    } else {
      const created = await store.create(payload);
      if (window.msg)
        msg.success("Exito", created?.shortCode
          ? `Unidad de medida creada con código ${created.shortCode}`
          : "Unidad de medida creada");
    }

    if (grid.value) grid.value.refresh();
    cancel();
  } catch (e) {
    console.error("Error guardando unidad de medida", e);
    if (window.msg) msg.error("Error", "No se pudo guardar la unidad de medida");
  }
};

const deleteItem = async (row) => {
  try {
    const ok = await confirmAction(`Eliminar la unidad de medida "${row.name}"?`);
    if (!ok) return;

    await store.remove(row.id);
    if (window.msg) msg.success("Exito", "Unidad de medida eliminada");
    if (grid.value) grid.value.refresh();
  } catch (e) {
    console.error("Error eliminando unidad de medida", e);
    if (window.msg) msg.error("Error", "No se pudo eliminar la unidad de medida");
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
          <i class="fa-solid fa-ruler"></i>
          Unidades de Medida
        </span>
        <div>
          <button class="btn btn-main" @click="() => start()">
            <i class="fa-solid fa-plus"></i>
            Nueva Unidad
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
            data-field="abbreviation"
            caption="Abreviatura"
            width="150"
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
            storage-key="dxDataGridUnidadesMedida"
          />
        </dx-data-grid>
      </div>
    </div>

    <!-- Panel de formulario -->
    <div class="card content" id="data" style="display: none">
      <div class="card-header main d-flex justify-content-between align-items-center">
        <span>
          <i class="fa-solid fa-ruler"></i>
          <span id="tit-action">Nueva Unidad de Medida</span>
        </span>
        <button class="btn btn-trans" @click="cancel">
          <i class="fa-solid fa-times"></i>
          Cerrar
        </button>
      </div>
      <div class="card-body pt-3 pb-3">
        <dx-validation-group ref="formValidationGroup">
          <!-- Código de registro — HOTFIX 23/07: lo asigna el servidor al guardar -->
          <div class="mb-3">
            <label class="form-label">Código (2 dígitos)</label>
            <dx-text-box
              v-model:value="selected.shortCode"
              :read-only="true"
              :placeholder="selected.id ? '' : '(automático)'"
              :max-length="2"
            >
            </dx-text-box>
          </div>

          <!-- Nombre -->
          <div class="mb-3">
            <label class="form-label">Nombre</label>
            <dx-text-box
              v-model:value="selected.name"
              :read-only="viewOnly"
              placeholder="Ej. Unidad, Kilogramo, Litro"
            >
              <dx-required-rule message="El nombre es requerido" />
              <dx-string-length-rule :min="1" :max="200" message="Maximo 200 caracteres" />
            </dx-text-box>
          </div>

          <!-- Abreviatura -->
          <div class="mb-3">
            <label class="form-label">Abreviatura</label>
            <dx-text-box
              v-model:value="selected.abbreviation"
              :read-only="viewOnly"
              placeholder="Ej. UN, KG, LT"
            >
              <dx-string-length-rule :max="20" message="Maximo 20 caracteres" />
            </dx-text-box>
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
