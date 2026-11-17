<script setup>
import { ref, watch } from "vue";
import DxValidator, {
  DxRequiredRule,
  DxNumericRule,
} from "devextreme-vue/validator";
import {
  DxTextBox,
  DxNumberBox,
  DxValidationGroup,
} from "devextreme-vue";
import { DxPopup } from "devextreme-vue/popup";

const props = defineProps({
  visible: Boolean,
  productId: String,
  item: Object,
  onSave: Function,
  onCancel: Function,
});

const valGroup = ref(null);
const isSubmitting = ref(false);

const formData = ref({
  name: "",
  quantity: 1,
  isActive: true,
});

watch(
  () => props.visible,
  async (newVal) => {
    if (newVal) {
      if (props.item && props.item.id) {
        // Editar
        formData.value = {
          name: props.item.name,
          quantity: props.item.quantity,
          isActive: props.item.isActive,
        };
      } else {
        // Crear
        formData.value = {
          name: "",
          quantity: 1,
          isActive: true,
        };
      }
      valGroup.value?.instance?.reset();
    }
  },
);

const handleSave = async () => {
  const res = valGroup.value.instance.validate();
  if (!res.isValid) return;

  isSubmitting.value = true;
  try {
    const payload = {
      name: formData.value.name?.trim() || "",
      quantity: parseFloat(formData.value.quantity),
      isActive: formData.value.isActive,
    };

    await props.onSave(payload);
  } catch (e) {
    console.error("Error en handleSave:", e);
    throw e;
  } finally {
    isSubmitting.value = false;
  }
};

const handleCancel = () => {
  valGroup.value?.instance?.reset();
  props.onCancel();
};
</script>

<template>
  <DxPopup
    :visible="visible"
    title="Presentación"
    width="500"
    height="auto"
    :show-close-button="true"
    @update:visible="handleCancel"
  >
    <DxValidationGroup ref="valGroup">
      <div class="p-3">
        <div class="mb-3">
          <label class="form-label">Nombre *</label>
          <DxTextBox
            v-model:value="formData.name"
            placeholder="Ej: Caja de 12"
            :show-clear-button="true"
          >
            <DxRequiredRule />
          </DxTextBox>
        </div>

        <div class="row">
          <div class="col-md-6 mb-3">
            <label class="form-label">Cant. por presentación *</label>
            <DxNumberBox
              v-model:value="formData.quantity"
              :min="0.001"
              :step="0.1"
              format="#,##0.###"
              :show-spin-buttons="true"
            >
              <DxRequiredRule />
              <DxNumericRule />
            </DxNumberBox>
          </div>
        </div>

        <div class="mb-3">
          <div class="form-check">
            <input
              type="checkbox"
              class="form-check-input"
              id="isActive"
              v-model="formData.isActive"
            />
            <label class="form-check-label" for="isActive"> Activo </label>
          </div>
        </div>
      </div>

      <div class="modal-footer">
        <button
          type="button"
          class="btn btn-secondary"
          @click="handleCancel"
          :disabled="isSubmitting"
        >
          Cancelar
        </button>
        <button
          type="button"
          class="btn btn-primary"
          @click="handleSave"
          :disabled="isSubmitting"
        >
          {{ isSubmitting ? "Guardando..." : "Guardar" }}
        </button>
      </div>
    </DxValidationGroup>
  </DxPopup>
</template>

<style scoped>
.modal-footer {
  display: flex;
  justify-content: flex-end;
  gap: 10px;
  padding: 15px;
  border-top: 1px solid #e0e0e0;
}
</style>
