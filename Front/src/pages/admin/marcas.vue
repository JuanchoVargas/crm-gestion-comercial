<script setup>
// Marcas con wizard de parametrización en 5 pasos (spec funcional §3.3):
// 1) Datos básicos → 2) Grupos → 3) Subgrupos → 4) Presentaciones → 5) Confirmación
// El resultado llena BrandGroups / BrandSubgroups / BrandPresentations, que
// restringen qué puede elegirse al crear productos de la marca (validado en backend).
import { ref, computed, onMounted } from "vue";
import { buildDxCustomStore } from "@/utils/dx";
import { DxTextBox, DxValidationGroup, DxCheckBox, DxNumberBox, DxSelectBox } from "devextreme-vue";
import DxValidator, {
  DxRequiredRule,
  DxStringLengthRule,
  DxPatternRule,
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
import { useBrandStore } from "@/stores";
import WizardGroupPicker from "@/components/crud/WizardGroupPicker.vue";
import api from "@/utils/api";
import { confirmAction, showError, showSuccess } from "@/utils/confirm";

const grid = ref(null);
const marcas = ref(null);
const formValidationGroup = ref(null);
const brandStore = useBrandStore();

// ── Estado del wizard ──
const marcaSeleccionada = ref(null);
const isEditing = ref(false);
const viewOnly = ref(false);
const wizardStep = ref(1);
const saving = ref(false);
let panelData = null;
let panelGrid = null;

// Catálogos para los pasos 2-4
const allGroups = ref([]);
const allSubgroups = ref([]);
const allPresentations = ref([]);
const allUnits = ref([]); // unidades de medida (para el alta rápida de presentación)

// ── Alta rápida (quick-add) inline en los pasos 2/3/4 ──
// Crea grupo / subgrupo / presentación sin salir del wizard; al crear, queda
// seleccionado para la marca. El código lo asigna el servidor (automático).
const qa = ref({
  open: false,
  type: null, // "group" | "subgroup" | "presentation"
  groupId: null, // contexto para subgrupo
  name: "",
  content: null,
  unitId: null,
  saving: false,
});
const qaTitle = computed(
  () =>
    ({
      group: "Nuevo grupo",
      subgroup: "Nuevo subgrupo",
      presentation: "Nueva presentación",
    })[qa.value.type] || "",
);
const qaContextGroupName = computed(
  () => allGroups.value.find((g) => g.id === qa.value.groupId)?.name || "",
);
const openQuickAdd = (type, opts = {}) => {
  qa.value = {
    open: true,
    type,
    groupId: opts.groupId ?? null,
    // Alta de presentación desde una sección de envase: precarga el envase.
    name: opts.namePrefill ? `${opts.namePrefill} ` : "",
    content: null,
    unitId: null,
    saving: false,
  };
};
const closeQuickAdd = () => {
  qa.value.open = false;
};
const saveQuickAdd = async () => {
  if (qa.value.saving) return;
  const name = (qa.value.name || "").trim();
  if (!name) {
    showError("El nombre es requerido");
    return;
  }
  if (qa.value.type === "presentation") {
    if (!qa.value.unitId) {
      showError("La unidad es requerida");
      return;
    }
    if (qa.value.content == null || qa.value.content <= 0) {
      showError("El contenido es requerido (mayor a 0)");
      return;
    }
  }
  qa.value.saving = true;
  try {
    if (qa.value.type === "group") {
      const r = await api().post("/api/v1/admin/product-groups", { name });
      const g = {
        id: r.data.id,
        name: r.data.name ?? name,
        shortCode: r.data.shortCode ?? null,
      };
      allGroups.value.push(g);
      if (!selGroups.value.includes(g.id)) selGroups.value.push(g.id);
    } else if (qa.value.type === "subgroup") {
      const r = await api().post("/api/v1/admin/product-subgroups", {
        productGroupId: qa.value.groupId,
        name,
      });
      const s = {
        id: r.data.id,
        name: r.data.name ?? name,
        productGroupId: r.data.productGroupId ?? qa.value.groupId,
        shortCode: r.data.shortCode ?? null,
      };
      allSubgroups.value.push(s);
      if (!selSubgroups.value.includes(s.id)) selSubgroups.value.push(s.id);
    } else if (qa.value.type === "presentation") {
      const r = await api().post("/api/v1/admin/presentations", {
        name,
        defaultContent: qa.value.content,
        defaultUnitOfMeasureId: qa.value.unitId,
      });
      // El create devuelve id/nombre/código; el contenido y la unidad los
      // conocemos del form, y son los que hacen a la presentación seleccionable.
      const p = {
        id: r.data.id,
        name: r.data.name ?? name,
        shortCode: r.data.shortCode ?? null,
        defaultContent: qa.value.content,
        defaultUnitOfMeasureId: qa.value.unitId,
      };
      allPresentations.value.push(p);
      if (!selPresentations.value.includes(p.id))
        selPresentations.value.push(p.id);
    }
    showSuccess("Creado y seleccionado para la marca");
    closeQuickAdd();
  } catch (e) {
    showError(e.response?.data?.error || "No se pudo crear el registro");
  } finally {
    qa.value.saving = false;
  }
};

// Selecciones (ids) + puentes originales (para sincronizar altas/bajas)
const selGroups = ref([]);
const selSubgroups = ref([]);
const selPresentations = ref([]); // ids de Presentation (combo)
let originalBridges = { groups: [], subgroups: [], presentations: [] };

const steps = [
  { n: 1, label: "Datos básicos" },
  { n: 2, label: "Grupos" },
  { n: 3, label: "Subgrupos" },
  { n: 4, label: "Presentaciones" },
  { n: 5, label: "Confirmación" },
];

// Subgrupos visibles: solo los de los grupos elegidos, agrupados por grupo
const subgroupsByGroup = computed(() => {
  const byGroup = [];
  for (const gId of selGroups.value) {
    const g = allGroups.value.find((x) => x.id === gId);
    const subs = allSubgroups.value.filter((s) => s.productGroupId === gId);
    if (g) byGroup.push({ group: g, subgroups: subs });
  }
  return byGroup;
});

const presentationSelectable = (p) => p.defaultContent != null && p.defaultUnitOfMeasureId != null;

// ── Grupos para el WizardGroupPicker (pasos 2, 3 y 4) ──
// Paso 2: grupos en una sola sección (búsqueda + seleccionar todas + quick-add).
const groupPickerGroups = computed(() => [
  {
    key: "grupos",
    label: "Grupos de producto",
    items: allGroups.value.map((g) => ({
      id: g.id,
      label: (g.shortCode ? `[${g.shortCode}] ` : "") + g.name,
      search: `${g.name} ${g.shortCode ?? ""}`,
    })),
  },
]);

// Paso 3: subgrupos agrupados por su grupo padre (ya viene agrupado).
const subgroupPickerGroups = computed(() =>
  subgroupsByGroup.value.map((entry) => ({
    key: entry.group.id,
    label: entry.group.name,
    items: entry.subgroups.map((s) => ({
      id: s.id,
      label: (s.shortCode ? `[${s.shortCode}] ` : "") + s.name,
      search: s.name,
    })),
  })),
);

// Paso 4: presentaciones agrupadas por ENVASE = primera palabra del nombre
// ("GALON 3,785 lt" → "GALON"). El nombre ya trae envase + contenido + unidad.
const envaseDe = (name) => (name || "").trim().split(/\s+/)[0] || "(sin envase)";
const presentationPickerGroups = computed(() => {
  const byEnvase = new Map();
  for (const p of allPresentations.value) {
    const env = envaseDe(p.name);
    if (!byEnvase.has(env)) byEnvase.set(env, []);
    byEnvase.get(env).push({
      id: p.id,
      label: p.name,
      search: `${p.name} ${p.defaultContent ?? ""}`,
      selectable: presentationSelectable(p),
    });
  }
  return [...byEnvase.entries()]
    .sort((a, b) => a[0].localeCompare(b[0]))
    .map(([env, items]) => ({
      key: env,
      label: env,
      items: items.sort((a, b) =>
        a.label.localeCompare(b.label, undefined, { numeric: true }),
      ),
    }));
});

// Alta rápida desde el picker: por sección (grupo padre / envase) o global.
const onGroupQuickAdd = () => openQuickAdd("group");
const onSubgroupQuickAdd = (groupId) => {
  if (groupId) openQuickAdd("subgroup", { groupId });
};
const onPresentationQuickAdd = (envase) =>
  openQuickAdd("presentation", envase ? { namePrefill: envase } : {});

const summaryNames = computed(() => ({
  groups: allGroups.value.filter((g) => selGroups.value.includes(g.id)).map((g) => g.name),
  subgroups: allSubgroups.value.filter((s) => selSubgroups.value.includes(s.id)).map((s) => s.name),
  presentations: allPresentations.value.filter((p) => selPresentations.value.includes(p.id)).map((p) => p.name),
}));

const onInitialized = (o) => {
  grid.value = o.component;
};

const load = async () => {
  marcas.value = buildDxCustomStore({
    key: "id",
    endpoint: "/api/v1/admin/Brands/dx",
    extraParams: (loadOptions) => ({
      activeOnly: false,
      search: loadOptions.searchValue,
    }),
  });
};

const loadCatalogs = async () => {
  const [g, s, p, u] = await Promise.all([
    api().get("/api/v1/admin/product-groups", { params: { activeOnly: true } }),
    api().get("/api/v1/admin/product-subgroups", { params: { activeOnly: true } }),
    api().get("/api/v1/admin/presentations", { params: { activeOnly: true } }),
    api().get("/api/v1/admin/units-of-measure", { params: { activeOnly: true } }),
  ]);
  allGroups.value = g.data?.items || g.data || [];
  allSubgroups.value = s.data?.items || s.data || [];
  allPresentations.value = p.data?.items || p.data || [];
  allUnits.value = u.data?.items || u.data || [];
};

const loadBridges = async (brandId) => {
  const [g, s, p] = await Promise.all([
    api().get(`/api/v1/admin/Brands/${brandId}/groups`),
    api().get(`/api/v1/admin/Brands/${brandId}/subgroups`),
    api().get(`/api/v1/admin/Brands/${brandId}/presentations`),
  ]);
  originalBridges = {
    groups: g.data || [],
    subgroups: s.data || [],
    presentations: p.data || [],
  };
  selGroups.value = originalBridges.groups.map((x) => x.productGroupId);
  selSubgroups.value = originalBridges.subgroups.map((x) => x.productSubgroupId);
  selPresentations.value = originalBridges.presentations.map((x) => x.presentationId);
};

const start = async (row = null, editar = false) => {
  panelData = $("#data");
  panelGrid = $("#grid");
  wizardStep.value = 1;
  selGroups.value = [];
  selSubgroups.value = [];
  selPresentations.value = [];
  originalBridges = { groups: [], subgroups: [], presentations: [] };

  try {
    await loadCatalogs();
  } catch (e) {
    showError("No se pudieron cargar los catálogos (grupos/subgrupos/presentaciones)");
    return;
  }

  if (row) {
    $("#tit-action").text(editar ? "Editar Marca" : "Ver Marca");
    marcaSeleccionada.value = { ...row };
    isEditing.value = !!editar;
    viewOnly.value = !editar;
    try {
      await loadBridges(row.id);
    } catch (e) {
      showError("No se pudo cargar la parametrización de la marca");
    }
  } else {
    $("#tit-action").text("Nueva Marca");
    marcaSeleccionada.value = {
      code: "",
      shortCode: "",
      name: "",
      description: "",
      pricingMode: 0,
      defaultDiscountPct: null,
      defaultMarginPct: null,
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
      marcaSeleccionada.value = null;
      isEditing.value = false;
      viewOnly.value = false;
      wizardStep.value = 1;
      if (typeof cb === "function") cb();
    });
  });
};

const editarMarca = (row) => start(row, true);
const verMarca = (row) => start(row, false);

const nextStep = async () => {
  if (wizardStep.value === 1 && !viewOnly.value) {
    const valid = await formValidationGroup.value?.instance?.validate();
    if (valid && !valid.isValid) {
      showError("Completa los campos requeridos del paso 1");
      return;
    }
  }
  if (wizardStep.value === 3) {
    // limpiar subgrupos de grupos deseleccionados
    const validSub = new Set(
      allSubgroups.value.filter((s) => selGroups.value.includes(s.productGroupId)).map((s) => s.id)
    );
    selSubgroups.value = selSubgroups.value.filter((id) => validSub.has(id));
  }
  if (wizardStep.value < 5) wizardStep.value++;
};

const prevStep = () => {
  if (wizardStep.value > 1) wizardStep.value--;
};

const toggleActivo = async (row) => {
  try {
    const activar = !row.isActive;
    const ok = await confirmAction(
      `¿Confirma ${activar ? "activar" : "desactivar"} la marca "${row.name}"?`
    );
    if (!ok) return;
    if (activar) await brandStore.activateBrand(row.id);
    else await brandStore.deactivateBrand(row.id);
    if (grid.value) grid.value.refresh();
    showSuccess(`Marca ${activar ? "activada" : "desactivada"}`);
  } catch (e) {
    showError("No se pudo actualizar el estado de la marca");
  }
};

// Sincroniza un puente: agrega los seleccionados que faltan, elimina los removidos
const syncBridge = async (brandId, resource, originals, selectedIds, originalKey, payloadKey) => {
  const originalIds = originals.map((x) => x[originalKey]);
  const toAdd = selectedIds.filter((id) => !originalIds.includes(id));
  const toRemove = originals.filter((x) => !selectedIds.includes(x[originalKey]));

  for (const id of toAdd) {
    const payload = { [payloadKey]: id };
    if (resource === "presentations") {
      const combo = allPresentations.value.find((p) => p.id === id);
      payload.unitOfMeasureId = combo.defaultUnitOfMeasureId;
      payload.content = combo.defaultContent;
    }
    await api().post(`/api/v1/admin/Brands/${brandId}/${resource}`, payload);
  }
  for (const bridge of toRemove) {
    await api().delete(`/api/v1/admin/Brands/${brandId}/${resource}/${bridge.id}`);
  }
};

const save = async () => {
  if (saving.value) return;
  saving.value = true;
  try {
    const payload = {
      code: marcaSeleccionada.value.code.toUpperCase(),
      shortCode: marcaSeleccionada.value.shortCode || null,
      name: marcaSeleccionada.value.name,
      description: marcaSeleccionada.value.description || null,
      pricingMode: marcaSeleccionada.value.pricingMode ?? 0,
      // null = sin pricing parametrizado: el PVP de los productos será de captura manual
      defaultDiscountPct: marcaSeleccionada.value.defaultDiscountPct ?? null,
      defaultMarginPct: marcaSeleccionada.value.defaultMarginPct ?? null,
      isActive: marcaSeleccionada.value.isActive,
    };

    let brandId = marcaSeleccionada.value.id;
    let assignedShort = null;
    if (brandId) {
      await brandStore.updateBrand(brandId, payload);
    } else {
      const created = await brandStore.createBrand(payload);
      brandId = created?.id || created?.data?.id;
      // Código SKU asignado por el servidor (para el toast).
      assignedShort = created?.shortCode ?? created?.data?.shortCode ?? null;
    }
    if (!brandId) throw new Error("No se obtuvo el id de la marca");

    // Sincronizar parametrización (los subgrupos requieren su grupo ya asociado)
    await syncBridge(brandId, "groups", originalBridges.groups, selGroups.value, "productGroupId", "productGroupId");
    await syncBridge(brandId, "subgroups", originalBridges.subgroups, selSubgroups.value, "productSubgroupId", "productSubgroupId");
    await syncBridge(brandId, "presentations", originalBridges.presentations, selPresentations.value, "presentationId", "presentationId");

    showSuccess(
      marcaSeleccionada.value.id
        ? "Marca actualizada"
        : `Marca creada${assignedShort ? ` con código SKU ${assignedShort}` : ""}`,
    );
    if (grid.value) grid.value.refresh();
    cancel();
  } catch (e) {
    showError(e.response?.data?.error || "No se pudo guardar la marca");
  } finally {
    saving.value = false;
  }
};

const deleteMarca = async (row) => {
  try {
    const ok = await confirmAction(`¿Eliminar la marca "${row.name}"?`);
    if (!ok) return;
    await brandStore.deleteBrand(row.id);
    showSuccess("Marca eliminada");
    if (grid.value) grid.value.refresh();
  } catch (e) {
    showError("No se pudo eliminar la marca");
  }
};

onMounted(load);
</script>

<template>
  <div class="container content">
    <!-- Grid de marcas -->
    <div class="card content" id="grid">
      <div class="card-header main d-flex justify-content-between align-items-center">
        <span>
          <i class="fa-solid fa-tag"></i>
          Marcas
        </span>
        <div>
          <button class="btn btn-main" @click="() => start()">
            <i class="fa-solid fa-plus"></i>
            Nueva Marca
          </button>
        </div>
      </div>
      <div class="card-body pt-3 pb-0">
        <dx-data-grid :data-source="marcas" key-expr="id" @initialized="onInitialized">
          <dx-remote-operations :parsing="true" />
          <dx-column data-field="shortCode" caption="Cód. SKU" width="90" alignment="center" />
          <dx-column data-field="code" caption="Código" width="130" allow-search="true" />
          <dx-column data-field="name" caption="Nombre" width="220" allow-search="true" />
          <!-- Columnas de política de precios de marca retiradas (2026-07-29):
               el precio de venta se maneja 100% desde las Listas de precios. -->
          <dx-column data-field="isActive" caption="Activo" width="90" :cell-template="(data) => (data.value ? 'Sí' : 'No')" />
          <dx-column
            type="buttons"
            width="150"
            :buttons="[
              { hint: 'Ver', icon: 'info', onClick: (e) => verMarca(e.row.data) },
              { hint: 'Editar / Parametrizar', icon: 'edit', onClick: (e) => editarMarca(e.row.data) },
              { hint: 'Toggle Activo', icon: 'toggle', onClick: (e) => toggleActivo(e.row.data) },
              { hint: 'Eliminar', icon: 'trash', onClick: (e) => deleteMarca(e.row.data) },
            ]"
          />
          <dx-paging :page-size="20" />
          <dx-pager :show-page-size-selector="true" :show-info="true" />
          <dx-search-panel :visible="true" />
          <dx-sorting mode="multiple" />
          <dx-column-chooser :enabled="true" />
          <dx-state-storing :enabled="true" type="localStorage" storage-key="dxDataGridMarcas" />
        </dx-data-grid>
      </div>
    </div>

    <!-- Wizard de marca (5 pasos) -->
    <div class="card content" id="data" style="display: none">
      <div class="card-header main d-flex justify-content-between align-items-center">
        <span>
          <i class="fa-solid fa-tag"></i>
          <span id="tit-action">Nueva Marca</span>
        </span>
        <button class="btn btn-trans" @click="cancel">
          <i class="fa-solid fa-times"></i>
          Cerrar
        </button>
      </div>

      <div class="card-body pt-3 pb-3" v-if="marcaSeleccionada">
        <!-- Stepper -->
        <div class="wizard-steps d-flex mb-4">
          <div
            v-for="s in steps"
            :key="s.n"
            class="wizard-step flex-fill text-center"
            :class="{ active: wizardStep === s.n, done: wizardStep > s.n }"
            @click="wizardStep > s.n || viewOnly ? (wizardStep = s.n) : null"
          >
            <div class="step-circle">{{ wizardStep > s.n ? "✓" : s.n }}</div>
            <small>{{ s.label }}</small>
          </div>
        </div>

        <!-- Paso 1: datos básicos -->
        <div v-show="wizardStep === 1">
          <dx-validation-group ref="formValidationGroup">
            <div class="row g-3">
              <div class="col-md-3">
                <label class="form-label">Código</label>
                <dx-text-box
                  v-model:value="marcaSeleccionada.code"
                  :read-only="viewOnly"
                  placeholder="Ej. TONNER"
                  @blur="() => { marcaSeleccionada.code = marcaSeleccionada.code?.toUpperCase(); }"
                >
                  <dx-required-rule message="El código es requerido" />
                  <dx-string-length-rule :min="1" :max="50" message="Máximo 50 caracteres" />
                </dx-text-box>
              </div>
              <div class="col-md-3">
                <label class="form-label">Código SKU (2 dígitos)</label>
                <dx-text-box
                  :value="marcaSeleccionada.id ? marcaSeleccionada.shortCode : '(automático)'"
                  :read-only="true"
                />
                <small class="text-muted">{{
                  marcaSeleccionada.id
                    ? "Segmento MM del SKU (MMGGSSS-PPPP-EE). Asignado automáticamente."
                    : "Se asigna automáticamente al guardar (siguiente disponible)."
                }}</small>
              </div>
              <div class="col-md-6">
                <label class="form-label">Nombre</label>
                <dx-text-box v-model:value="marcaSeleccionada.name" :read-only="viewOnly" placeholder="Ej. TONNER">
                  <dx-required-rule message="El nombre es requerido" />
                  <dx-string-length-rule :min="1" :max="200" message="Máximo 200 caracteres" />
                </dx-text-box>
              </div>
              <div class="col-12">
                <label class="form-label">Descripción</label>
                <dx-text-box v-model:value="marcaSeleccionada.description" :read-only="viewOnly" placeholder="Opcional" />
              </div>
            </div>

            <!-- La Política de Precios de la marca se retiró de la UI (decisión
                 cliente 2026-07-29): el precio de venta se maneja 100% desde las
                 Listas de precios. El PVP fabricante de cada presentación es SIEMPRE
                 de captura manual. Los campos del modelo (pricingMode/margen/
                 descuento) se conservan pero ya no se editan aquí. -->

            <div class="mt-3">
              <dx-check-box v-model:value="marcaSeleccionada.isActive" :disabled="viewOnly" text="¿Marca activa?" />
            </div>
          </dx-validation-group>
        </div>

        <!-- Paso 2: grupos (buscador + seleccionar todas + quick-add) -->
        <div v-show="wizardStep === 2">
          <p class="text-muted">Grupos de producto habilitados para esta marca ({{ selGroups.length }} seleccionados):</p>
          <WizardGroupPicker
            v-model="selGroups"
            :groups="groupPickerGroups"
            :readonly="viewOnly"
            :quick-add="false"
            :global-quick-add="true"
            quick-add-label="Crear nuevo grupo"
            search-placeholder="Buscar grupo por nombre o código..."
            empty-text="No hay grupos de producto."
            @quick-add="onGroupQuickAdd"
          />
        </div>

        <!-- Paso 3: subgrupos (agrupados por su grupo padre, con buscador) -->
        <div v-show="wizardStep === 3">
          <p class="text-muted">Subgrupos habilitados, por grupo seleccionado ({{ selSubgroups.length }} seleccionados):</p>
          <div v-if="!subgroupsByGroup.length" class="alert alert-warning">
            Seleccione al menos un grupo en el paso anterior.
          </div>
          <WizardGroupPicker
            v-else
            v-model="selSubgroups"
            :groups="subgroupPickerGroups"
            :readonly="viewOnly"
            :quick-add="true"
            :global-quick-add="false"
            section-quick-add-label="Crear subgrupo en"
            search-placeholder="Buscar subgrupo por nombre..."
            empty-text="No hay subgrupos parametrizados en los grupos elegidos."
            @quick-add="onSubgroupQuickAdd"
          />
        </div>

        <!-- Paso 4: presentaciones (agrupadas por envase, con buscador) -->
        <div v-show="wizardStep === 4">
          <p class="text-muted">Presentaciones (envase + contenido + unidad) habilitadas ({{ selPresentations.length }} seleccionadas):</p>
          <WizardGroupPicker
            v-model="selPresentations"
            :groups="presentationPickerGroups"
            :readonly="viewOnly"
            :quick-add="true"
            :global-quick-add="true"
            quick-add-label="Crear nueva presentación"
            section-quick-add-label="Crear presentación en"
            search-placeholder="Buscar por envase, contenido o unidad (ej. GALON, 3,785, kg)..."
            empty-text="La marca no tiene presentaciones disponibles."
            @quick-add="onPresentationQuickAdd"
          />
        </div>

        <!-- Paso 5: confirmación -->
        <div v-show="wizardStep === 5">
          <h6 class="fw-bold mb-3">Resumen de la parametrización</h6>
          <table class="table table-sm">
            <tbody>
              <tr><th style="width: 180px">Marca</th><td>{{ marcaSeleccionada.name }} <span v-if="marcaSeleccionada.shortCode" class="badge bg-dark">SKU {{ marcaSeleccionada.shortCode }}</span></td></tr>
              <tr><th>Grupos ({{ summaryNames.groups.length }})</th><td>{{ summaryNames.groups.join(", ") || "—" }}</td></tr>
              <tr><th>Subgrupos ({{ summaryNames.subgroups.length }})</th><td>{{ summaryNames.subgroups.join(", ") || "—" }}</td></tr>
              <tr><th>Presentaciones ({{ summaryNames.presentations.length }})</th><td>{{ summaryNames.presentations.join(", ") || "—" }}</td></tr>
            </tbody>
          </table>
          <div v-if="!viewOnly" class="alert alert-info">
            <i class="fa-solid fa-circle-info me-1"></i>
            Al guardar, esta parametrización restringe qué grupos, subgrupos y presentaciones
            pueden usarse al crear productos de la marca (validado también en el servidor).
          </div>
        </div>

        <!-- Navegación del wizard -->
        <div class="d-flex justify-content-between mt-4 pt-3 border-top">
          <button class="btn btn-gray" :disabled="wizardStep === 1" @click="prevStep">
            <i class="fa-solid fa-arrow-left"></i> Anterior
          </button>
          <div>
            <button v-if="wizardStep < 5" class="btn btn-main" @click="nextStep">
              Siguiente <i class="fa-solid fa-arrow-right"></i>
            </button>
            <button v-else-if="!viewOnly" class="btn btn-main" :disabled="saving" @click="save">
              <i class="fa-solid fa-save"></i> {{ saving ? "Guardando..." : "Guardar marca y parametrización" }}
            </button>
          </div>
        </div>
      </div>
    </div>

    <!-- Mini-modal de alta rápida (grupo / subgrupo / presentación) -->
    <div v-if="qa.open" class="qa-backdrop" @click.self="closeQuickAdd">
      <div class="qa-modal card">
        <div class="card-header main d-flex justify-content-between align-items-center">
          <span><i class="fa-solid fa-plus me-1"></i>{{ qaTitle }}</span>
          <button class="btn btn-trans btn-sm" @click="closeQuickAdd">
            <i class="fa-solid fa-times"></i>
          </button>
        </div>
        <div class="card-body">
          <div v-if="qa.type === 'subgroup'" class="mb-3 small text-muted">
            Grupo en contexto: <strong>{{ qaContextGroupName }}</strong>
          </div>
          <div class="mb-3">
            <label class="form-label">Nombre <span class="text-danger">*</span></label>
            <dx-text-box v-model:value="qa.name" placeholder="Nombre" />
            <small class="text-muted">El código se asigna automáticamente al guardar.</small>
          </div>
          <template v-if="qa.type === 'presentation'">
            <div class="mb-3">
              <label class="form-label">Unidad <span class="text-danger">*</span></label>
              <dx-select-box
                v-model:value="qa.unitId"
                :data-source="allUnits"
                display-expr="name"
                value-expr="id"
                placeholder="Seleccione unidad"
                :search-enabled="true"
              />
            </div>
            <div class="mb-3">
              <label class="form-label">Contenido <span class="text-danger">*</span></label>
              <dx-number-box v-model:value="qa.content" :min="0" :show-spin-buttons="false" placeholder="Ej. 500" />
              <small class="text-muted">Cantidad por presentación (p. ej. 500 ml).</small>
            </div>
          </template>
        </div>
        <div class="card-footer d-flex justify-content-end gap-2">
          <button class="btn btn-gray" @click="closeQuickAdd">Cancelar</button>
          <button class="btn btn-main" :disabled="qa.saving" @click="saveQuickAdd">
            <i class="fa-solid fa-save"></i> {{ qa.saving ? "Guardando..." : "Crear y seleccionar" }}
          </button>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.card {
  margin-bottom: 1rem;
}
.wizard-steps {
  gap: 4px;
}
.wizard-step {
  cursor: default;
  opacity: 0.55;
  padding: 6px 0;
}
.wizard-step.active {
  opacity: 1;
  font-weight: 600;
}
.wizard-step.done {
  opacity: 0.85;
  cursor: pointer;
}
.step-circle {
  width: 32px;
  height: 32px;
  line-height: 32px;
  border-radius: 50%;
  background: #e9ecef;
  margin: 0 auto 4px;
  font-weight: 700;
}
.wizard-step.active .step-circle {
  background: var(--bs-primary, #0d6efd);
  color: #fff;
}
.wizard-step.done .step-circle {
  background: #198754;
  color: #fff;
}
.pick-item {
  border: 1px solid #dee2e6;
  border-radius: 6px;
  padding: 8px 10px;
  cursor: pointer;
  user-select: none;
  font-size: 0.9rem;
}
.pick-item:hover {
  background: #f8f9fa;
}
.pick-item.picked {
  border-color: var(--bs-primary, #0d6efd);
  background: rgba(13, 110, 253, 0.08);
}
.pick-item.disabled {
  opacity: 0.5;
  cursor: not-allowed;
}
/* Mini-modal de alta rápida */
.qa-backdrop {
  position: fixed;
  inset: 0;
  background: rgba(0, 0, 0, 0.4);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1080;
}
.qa-modal {
  width: 100%;
  max-width: 460px;
  margin: 0 1rem;
  box-shadow: 0 10px 40px rgba(0, 0, 0, 0.25);
}
</style>
