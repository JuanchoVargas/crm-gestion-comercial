<template>
  <div class="modal show d-block" style="background-color: rgba(0, 0, 0, 0.5)">
    <div class="modal-dialog modal-lg">
      <div class="modal-content">
        <div class="modal-header main">
          <h5 class="modal-title">
            <i class="fa-solid fa-tag me-2"></i>
            {{
              mode === "create"
                ? "Nueva Lista de Precios"
                : "Editar Lista de Precios"
            }}
          </h5>
          <button
            type="button"
            class="btn-close"
            @click="$emit('close')"
          ></button>
        </div>

        <div class="modal-body">
          <form @submit.prevent="save">
            <div class="row">
              <div class="col-md-12 mb-3">
                <label class="tit d-block"
                  >Nombre <span class="text-danger">*</span></label
                >
                <input
                  v-model="formData.name"
                  type="text"
                  class="form-control"
                  required
                  placeholder="Nombre de la lista de precios"
                />
              </div>

              <div class="col-md-12 mb-3">
                <label class="tit d-block">Descripción</label>
                <textarea
                  v-model="formData.description"
                  class="form-control"
                  rows="3"
                  placeholder="Descripción de la lista de precios"
                ></textarea>
              </div>

              <div class="col-md-6 mb-3">
                <label class="tit d-block">Válida desde</label>
                <input
                  v-model="formData.validFrom"
                  type="date"
                  class="form-control"
                />
              </div>
              <div class="col-md-6 mb-3">
                <label class="tit d-block">Válida hasta</label>
                <input
                  v-model="formData.validTo"
                  type="date"
                  class="form-control"
                />
              </div>

              <div class="col-md-12 mb-3 d-flex align-items-center">
                <input
                  id="isActive"
                  v-model="formData.isActive"
                  type="checkbox"
                  class="form-check-input me-2"
                />
                <label class="form-check-label" for="isActive"
                  >Lista activa</label
                >
              </div>

              <div v-if="errors.length" class="alert alert-danger mb-0">
                <ul class="mb-0">
                  <li v-for="error in errors" :key="error">{{ error }}</li>
                </ul>
              </div>
            </div>
          </form>
        </div>

        <div class="modal-footer d-flex justify-content-between">
          <button type="button" class="btn btn-gray" @click="$emit('close')">
            <i class="fa-solid fa-circle-xmark"></i>&nbsp;&nbsp;CANCELAR
          </button>
          <button
            type="button"
            class="btn btn-main"
            :disabled="loading"
            @click="save"
          >
            <span
              v-if="loading"
              class="spinner-border spinner-border-sm me-2"
            ></span>
            {{ mode === "create" ? "GUARDAR" : "GUARDAR" }}
            <i class="fa-solid fa-floppy-disk ms-2"></i>
          </button>
        </div>
      </div>
    </div>
  </div>
</template>

<script setup>
import { ref, watch, computed, nextTick, onMounted } from "vue";

console.log("PriceListModal script setup executed");

const props = defineProps({
  visible: {
    type: Boolean,
    default: false,
  },
  mode: {
    type: String,
    enum: ["create", "edit"],
    default: "create",
  },
  item: {
    type: Object,
    default: null,
  },
});

const emit = defineEmits(["close", "save"]);

const formData = ref({
  name: "",
  description: "",
  validFrom: new Date().toISOString().split("T")[0],
  validTo: null,
  isActive: true,
});

const errors = ref([]);
const loading = ref(false);

onMounted(() => {
  console.log("PriceListModal mounted, props:", {
    visible: props.visible,
    mode: props.mode,
    item: props.item,
  });
});

// Resetear formulario cuando el modal se abre
// Load data when item prop changes (edit mode)
watch(
  () => props.item,
  async (newItem) => {
    console.log("=== Watch props.item triggered ===");
    console.log("newItem:", newItem);
    if (newItem && props.mode === "edit") {
      console.log("✅ Conditions met! Loading data into formData");
      formData.value.name = newItem.name || "";
      formData.value.description = newItem.description || "";
      formData.value.validFrom = newItem.validFrom
        ? newItem.validFrom.split("T")[0]
        : new Date().toISOString().split("T")[0];
      formData.value.validTo = newItem.validTo
        ? newItem.validTo.split("T")[0]
        : null;
      formData.value.isActive = newItem.isActive || true;
      await nextTick();
      console.log("Item loaded into formData:", formData.value);
    } else {
      console.log("❌ Conditions NOT met");
    }
  },
  { deep: true, immediate: true },
);

// Reset form when modal visibility changes
watch(
  () => props.visible,
  async (newVal) => {
    if (newVal) {
      if (props.mode === "create") {
        formData.value.name = "";
        formData.value.description = "";
        formData.value.validFrom = new Date().toISOString().split("T")[0];
        formData.value.validTo = null;
        formData.value.isActive = true;
      }
      errors.value = [];
      await nextTick();
      console.log(
        "PriceListModal visibility changed, formData:",
        formData.value,
      );
    }
  },
  { immediate: true },
);

const save = async () => {
  errors.value = [];

  // Validaciones
  if (!formData.value.name?.trim()) {
    errors.value.push("El nombre es requerido");
  }

  if (errors.value.length > 0) {
    return;
  }

  loading.value = true;
  try {
    const payload = {
      name: formData.value.name,
      description: formData.value.description || "",
      validFrom: formData.value.validFrom,
      validTo: formData.value.validTo || null,
      isActive: formData.value.isActive,
    };

    emit(
      "save",
      props.mode === "edit" ? { ...props.item, ...payload } : payload,
    );
  } catch (err) {
    const apiError = err?.response?.data?.error || err.message;
    errors.value.push(apiError || "Error al guardar");
  } finally {
    loading.value = false;
  }
};
</script>

<style scoped>
.modal {
  z-index: 1050;
}
</style>
