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
import { useProductGroupStore } from "@/stores";
import { confirmAction } from "@/utils/confirm";

const grid = ref(null);
const dataSource = ref(null);
const formValidationGroup = ref(null);

const store = useProductGroupStore();

// Ver nota en subgruposProducto.vue: el form se renderiza siempre (solo se oculta
// con CSS), así que `selected` en null reventaba el primer render de la página.
const selected = ref({ shortCode: "", name: "", description: "", isActive: true });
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
      endpoint: "/api/v1/admin/product-groups/dx",
      extraParams: (loadOptions) => ({
        activeOnly: false,
        search: loadOptions.searchValue,
      }),
    });
  } catch (error) {
    console.error("Error al cargar grupos de producto:", error);
  }
};

const start = (row = null, editar = false) => {
  panelData = $("#data");
  panelGrid = $("#grid");
  if (row) {
    $("#tit-action").text(editar ? "Editar Grupo" : "Ver Grupo");
    selected.value = { ...row };
    isEditing.value = !!editar;
    viewOnly.value = !editar;
  } else {
    $("#tit-action").text("Nuevo Grupo");
    selected.value = {
      shortCode: "",
      name: "",
      description: "",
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
      selected.value = { shortCode: "", name: "", description: "", isActive: true };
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
      description: selected.value.description || null,
      isActive: selected.value.isActive,
    };

    if (selected.value.id) {
      await store.update(selected.value.id, payload);
      if (window.msg) msg.success("Exito", "Grupo actualizado");
    } else {
      const created = await store.create(payload);
      if (window.msg)
        msg.success("Exito", created?.shortCode
          ? `Grupo creado con código ${created.shortCode}`
          : "Grupo creado");
    }

    if (grid.value) grid.value.refresh();
    cancel();
  } catch (e) {
    console.error("Error guardando grupo", e);
    if (window.msg) msg.error("Error", "No se pudo guardar el grupo");
  }
};

const deleteItem = async (row) => {
  try {
    const ok = await confirmAction(`Eliminar el grupo "${row.name}"?`);
    if (!ok) return;

    await store.remove(row.id);
    if (window.msg) msg.success("Exito", "Grupo eliminado");
    if (grid.value) grid.value.refresh();
  } catch (e) {
    console.error("Error eliminando grupo", e);
    if (window.msg) msg.error("Error", "No se pudo eliminar el grupo");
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
          <i class="fa-solid fa-layer-group"></i>
          Grupos de Producto
        </span>
        <div>
          <button class="btn btn-main" @click="() => start()">
            <i class="fa-solid fa-plus"></i>
            Nuevo Grupo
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
            storage-key="dxDataGridGruposProducto"
          />
        </dx-data-grid>
      </div>
    </div>

    <!-- Panel de formulario -->
    <div class="card content" id="data" style="display: none">
      <div class="card-header main d-flex justify-content-between align-items-center">
        <span>
          <i class="fa-solid fa-layer-group"></i>
          <span id="tit-action">Nuevo Grupo</span>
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
              placeholder="Ej. Bebidas, Alimentos"
            >
              <dx-required-rule message="El nombre es requerido" />
              <dx-string-length-rule :min="1" :max="200" message="Maximo 200 caracteres" />
            </dx-text-box>
          </div>

          <!-- Descripcion -->
          <div class="mb-3">
            <label class="form-label">Descripcion</label>
            <dx-text-box
              v-model:value="selected.description"
              :read-only="viewOnly"
              placeholder="Descripcion opcional del grupo"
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
