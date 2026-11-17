<script setup>
// Presentaciones del producto (modelo catálogo F1):
// SKU generado en servidor + captura de PC/PVP por presentación (spec funcional §3.2)
import { ref, onMounted } from "vue";
import { useProductPresentationStore } from "@/stores";
import { confirmAction, showError, showSuccess } from "@/utils/confirm";
import { escapeHtml } from "@/utils/errores";
import { DxSelectBox, DxNumberBox, DxTextBox } from "devextreme-vue";
import {
  DxDataGrid,
  DxColumn,
  DxPaging,
  DxPager,
  DxLoadPanel,
  DxEditing,
} from "devextreme-vue/data-grid";

const props = defineProps({
  productId: String,
  readonly: Boolean,
  // true = la política efectiva no deriva PVP (marca sin margen): captura manual obligatoria
  pvpRequired: Boolean,
});

const store = useProductPresentationStore();
const items = ref([]);
const available = ref([]);
const adding = ref(false);
const newItem = ref({ brandPresentationId: null, pc: null, pvp: null, supplierCode: null });

const load = async () => {
  if (!props.productId) {
    items.value = [];
    return;
  }
  const r = await store.fetchByProduct(props.productId);
  items.value = r?.items || [];
};

const loadAvailable = async () => {
  const r = await store.fetchAvailable(props.productId);
  available.value = r?.items || r || [];
};

const startAdd = async () => {
  newItem.value = { brandPresentationId: null, pc: null, pvp: null, supplierCode: null };
  await loadAvailable();
  if (!available.value.length) {
    showError("La marca del producto no tiene más presentaciones parametrizadas disponibles. Configúrelas en el wizard de la marca.");
    return;
  }
  adding.value = true;
};

const confirmAdd = async () => {
  if (!newItem.value.brandPresentationId) {
    showError("Seleccione una presentación");
    return;
  }
  if (newItem.value.pc == null || newItem.value.pc < 0) {
    showError("Ingrese el PC (precio de costo, neto sin IVA)");
    return;
  }
  if (props.pvpRequired && newItem.value.pvp == null) {
    showError("Ingrese el PVP: la marca no tiene margen parametrizado, el PVP es de captura manual.");
    return;
  }
  try {
    const r = await store.add(props.productId, {
      brandPresentationId: newItem.value.brandPresentationId,
      pc: newItem.value.pc,
      pvp: newItem.value.pvp, // null → el servidor sugiere por política de marca
      supplierCode: newItem.value.supplierCode || null,
    });
    adding.value = false;
    await load();
    const sku = r?.sku;
    showSuccess(sku ? `Presentación agregada — SKU ${sku}` : "Presentación agregada");
    if (r?.warnings?.length) showError(r.warnings.join(" · "));
  } catch (e) {
    showError(escapeHtml(e.response?.data?.error || "No se pudo agregar la presentación"));
  }
};

const handleDelete = async (data) => {
  const ok = await confirmAction(`¿Eliminar la presentación "${data.displayName}"${data.sku ? ` (SKU ${data.sku})` : ""}?`);
  if (!ok) return;
  try {
    await store.remove(props.productId, data.id);
    await load();
  } catch (e) {
    showError(escapeHtml(e.response?.data?.error || "No se pudo eliminar"));
  }
};

// Edición inline del "código proveedor" en la grid (cell edit de esa columna).
const onRowUpdated = async (e) => {
  try {
    await store.updateSupplierCode(
      props.productId,
      e.data.id,
      e.data.supplierCode || null,
    );
    showSuccess("Código proveedor actualizado");
  } catch (err) {
    showError(
      escapeHtml(err.response?.data?.error || "No se pudo actualizar el código proveedor"),
    );
    await load(); // revertir el valor local si el guardado falló
  }
};

defineExpose({ reload: load });
onMounted(load);
</script>

<template>
  <div class="presentations-section">
    <div class="d-flex justify-content-between align-items-center mb-3">
      <h5 class="mb-0">
        <i class="fa-solid fa-boxes-stacked me-1"></i>
        Presentaciones y precios (netos sin IVA)
      </h5>
      <button
        v-if="!readonly && !adding"
        type="button"
        class="btn btn-sm btn-primary"
        @click="startAdd"
      >
        <i class="fa-solid fa-plus"></i> Agregar
      </button>
    </div>

    <!-- Captura: presentación + PC + PVP -->
    <div v-if="adding" class="row g-2 align-items-end mb-3 p-2 border rounded bg-white">
      <div class="col-md-4">
        <label class="form-label mb-1">Presentación (de la marca)</label>
        <DxSelectBox
          v-model:value="newItem.brandPresentationId"
          :data-source="available"
          display-expr="displayName"
          value-expr="id"
          placeholder="Seleccione..."
        />
      </div>
      <div class="col-md-3">
        <label class="form-label mb-1">PC — Precio de costo</label>
        <DxNumberBox v-model:value="newItem.pc" :min="0" format="$ #,##0.##" />
      </div>
      <div class="col-md-3">
        <label class="form-label mb-1">
          <!-- B3 (cliente 16/07): "PVP" a secas confundía — es el precio de
               referencia del fabricante, no el precio de venta del sistema -->
          PVP fabricante (referencia)
          <span class="text-danger">*</span>
          <small class="text-muted">(precio de referencia del fabricante — captura manual)</small>
        </label>
        <DxNumberBox v-model:value="newItem.pvp" :min="0" format="$ #,##0.##" />
      </div>
      <div class="col-md-3">
        <label class="form-label mb-1">
          Código proveedor <small class="text-muted">(opcional)</small>
        </label>
        <DxTextBox v-model:value="newItem.supplierCode" placeholder="Ej. ABC-123" />
      </div>
      <div class="col-md-2 d-flex gap-1">
        <button type="button" class="btn btn-sm btn-main" @click="confirmAdd">
          <i class="fa-solid fa-check"></i>
        </button>
        <button type="button" class="btn btn-sm btn-gray" @click="adding = false">
          <i class="fa-solid fa-times"></i>
        </button>
      </div>
    </div>

    <DxDataGrid
      :data-source="items"
      :column-auto-width="true"
      :row-alternation-enabled="true"
      :show-borders="false"
      width="100%"
      @row-updated="onRowUpdated"
    >
      <DxPaging :page-size="10" />
      <DxPager :visible="true" :show-info="true" />
      <DxLoadPanel :enabled="false" />
      <!-- Solo la columna "Código proveedor" es editable (cell edit); el resto,
           lectura. El guardado real lo hace @row-updated contra el PUT. -->
      <DxEditing
        v-if="!readonly"
        mode="cell"
        :allow-updating="true"
        :allow-adding="false"
        :allow-deleting="false"
      />

      <DxColumn data-field="sku" caption="SKU" width="160" css-class="fw-bold" :allow-editing="false" />
      <DxColumn data-field="displayName" caption="Presentación" width="200" :allow-editing="false" />
      <DxColumn data-field="supplierCode" caption="Cód. proveedor" width="150" :allow-editing="true" />
      <DxColumn data-field="pc" caption="PC (costo)" width="120" format="$ #,##0.##" alignment="right" :allow-editing="false" />
      <DxColumn data-field="pvp" caption="PVP fabricante (referencia)" width="170" format="$ #,##0.##" alignment="right" :allow-editing="false" />
      <DxColumn data-field="pvpSource" caption="Origen PVP" width="110" alignment="center" cell-template="pvpSourceTpl" :allow-editing="false" />
      <DxColumn data-field="isActive" caption="Activo" width="80" alignment="center" cell-template="activeTpl" :allow-editing="false" />
      <DxColumn v-if="!readonly" width="70" alignment="center" cell-template="actions" :allow-editing="false" />

      <template #pvpSourceTpl="{ data }">
        <span v-if="data.data.pvpSource === 'MANUAL'" class="badge bg-primary">Manual</span>
        <span v-else-if="data.data.pvpSource === 'DERIVED'" class="badge bg-secondary">Derivado</span>
        <span v-else class="text-muted">—</span>
      </template>
      <template #activeTpl="{ data }">
        <span>{{ data.data.isActive ? "Sí" : "No" }}</span>
      </template>
      <template #actions="{ data }">
        <button
          type="button"
          class="btn btn-sm btn-outline-danger"
          title="Eliminar"
          @click="handleDelete(data.data)"
        >
          <i class="fa-solid fa-trash"></i>
        </button>
      </template>
    </DxDataGrid>
  </div>
</template>

<style scoped>
.presentations-section {
  padding: 15px;
  border: 1px solid #e0e0e0;
  border-radius: 4px;
  background-color: #fafafa;
}
</style>
