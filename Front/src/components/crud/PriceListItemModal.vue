<template>
  <div class="modal show d-block" style="background-color: rgba(0, 0, 0, 0.5)">
    <div class="modal-dialog modal-lg">
      <div class="modal-content">
        <div class="modal-header">
          <h5 class="modal-title">
            {{ mode === "create" ? "Nuevo Precio" : "Editar Precio" }}
          </h5>
          <button
            type="button"
            class="btn-close"
            @click="$emit('close')"
          ></button>
        </div>

        <div class="modal-body">
          <form @submit.prevent="save">
            <!-- Lista de Precios (oculto si viene predefinido, readonly en edit) -->
            <div v-if="!hasPredefinedPriceList" class="mb-3">
              <label class="form-label"
                >Lista de Precios <span class="text-danger">*</span></label
              >
              <DxSelectBox
                v-model="formData.priceListId"
                :data-source="priceListsDataSource"
                display-expr="name"
                value-expr="id"
                placeholder="Selecciona lista de precios"
                :disabled="mode === 'edit'"
              />
            </div>

            <!-- Producto -->
            <div class="mb-3">
              <label class="form-label"
                >Producto <span class="text-danger">*</span></label
              >
              <DxSelectBox
                v-model="formData.productId"
                :data-source="productsDataSource"
                display-expr="name"
                value-expr="id"
                placeholder="Selecciona producto"
                @value-changed="onProductChanged"
              />
            </div>

            <!-- Presentación (cascada del producto) -->
            <div class="mb-3">
              <label class="form-label"
                >Presentación <span class="text-danger">*</span></label
              >
              <DxSelectBox
                v-model="formData.productPresentationId"
                :data-source="presentationsDataSource"
                display-expr="name"
                value-expr="id"
                placeholder="Selecciona presentación"
                :disabled="!formData.productId"
              />
            </div>

            <!-- Fila: Precio y Descuento -->
            <div class="row mb-3">
              <div class="col-md-6">
                <label class="form-label"
                  >Precio <span class="text-danger">*</span></label
                >
                <input
                  v-model.number="formData.price"
                  type="number"
                  step="0.01"
                  class="form-control"
                  required
                  min="0"
                  placeholder="Precio"
                />
              </div>
              <div class="col-md-6">
                <label class="form-label">Descuento %</label>
                <input
                  v-model.number="formData.discountPercentage"
                  type="number"
                  step="0.01"
                  class="form-control"
                  min="0"
                  max="100"
                  placeholder="0"
                />
              </div>
            </div>

            <!-- Errores -->
            <div v-if="errors.length" class="alert alert-danger mb-3">
              <ul class="mb-0">
                <li v-for="error in errors" :key="error">{{ error }}</li>
              </ul>
            </div>
          </form>
        </div>

        <div class="modal-footer">
          <button
            type="button"
            class="btn btn-secondary"
            @click="$emit('close')"
          >
            Cancelar
          </button>
          <button
            type="button"
            class="btn btn-primary"
            :disabled="loading"
            @click="save"
          >
            <span
              v-if="loading"
              class="spinner-border spinner-border-sm me-2"
            ></span>
            {{ mode === "create" ? "Crear" : "Guardar" }}
          </button>
        </div>
      </div>
    </div>
  </div>
</template>

<script setup>
import { ref, watch, onMounted, computed, nextTick } from "vue";
import { DxSelectBox } from "devextreme-vue/select-box";
import { useProductoStore } from "@/stores/modules/_producto";
import { useProductPresentationsStore } from "@/stores/modules/_productPresentations";
import { usePriceListsStore } from "@/stores/modules/_priceLists";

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
  priceListId: {
    type: String,
    default: null,
  },
});

const emit = defineEmits(["close", "save"]);


const productoStore = useProductoStore();
const presentacionesStore = useProductPresentationsStore();
const priceListsStore = usePriceListsStore();

const formData = ref({
  priceListId: null,
  productId: null,
  productPresentationId: null,
  price: 0,
  discountPercentage: 0,
});

const errors = ref([]);
const loading = ref(false);
const priceListsDataSource = ref([]);
const productsDataSource = ref([]);
const presentationsDataSource = ref([]);

// Mostrar/ocultar selector de lista según el modo
const hasPredefinedPriceList = computed(() => {
  return props.mode === "edit";
});

onMounted(async () => {
  await loadPriceLists();
  await loadProducts();
});

const loadPriceLists = async () => {
  try {
    const result = await priceListsStore.loadDx({
      skip: 0,
      take: 1000,
      requireTotalCount: false,
    });
    priceListsDataSource.value = result.data || [];
  } catch (err) {
    console.error("Error loading price lists:", err);
  }
};

const loadProducts = async (search = "") => {
  try {
    // Use simple lookup instead of full DX load for better performance
    const products = await productoStore.lookupProducts(search, 50);
    productsDataSource.value = products;
  } catch (err) {
    console.error("Error loading products:", err);
    productsDataSource.value = [];
  }
};

const onProductChanged = async (e) => {
  formData.value.productPresentationId = null;
  if (e.value) {
    try {
      // Use simple lookup for presentations instead of full DX load
      const presentations = await presentacionesStore.lookupByProduct(e.value);
      presentationsDataSource.value = presentations;
    } catch (err) {
      console.error("Error loading presentations:", err);
      presentationsDataSource.value = [];
    }
  } else {
    presentationsDataSource.value = [];
  }
};

// Load data when item prop changes (edit mode)
watch(
  () => props.item,
  async (newItem) => {
    if (newItem && props.mode === "edit") {
      formData.value.priceListId = newItem.priceListId || null;
      formData.value.productId = newItem.productId || null;
      formData.value.productPresentationId = newItem.productPresentationId || null;
      formData.value.price = newItem.price || 0;
      formData.value.discountPercentage = newItem.discountPercentage || 0;

      if (newItem.productId) {
        try {
          const presentations = await presentacionesStore.lookupByProduct(
            newItem.productId,
          );
          presentationsDataSource.value = presentations || [];
        } catch (err) {
          console.error("Error loading presentations:", err);
        }
      }
      await nextTick();
    } else {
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
        // Create mode - campo de lista vacío, usuario debe seleccionar
        formData.value.priceListId = null;
        formData.value.productId = null;
        formData.value.productPresentationId = null;
        formData.value.price = 0;
        formData.value.discountPercentage = 0;
        presentationsDataSource.value = [];
      }
      errors.value = [];
      await nextTick();
    }
  },
  { immediate: true },
);

const save = async () => {
  errors.value = [];

  // Validaciones
  if (!formData.value.priceListId && !hasPredefinedPriceList.value) {
    errors.value.push("La lista de precios es requerida");
  }
  if (!formData.value.productId) {
    errors.value.push("El producto es requerido");
  }
  if (!formData.value.productPresentationId) {
    errors.value.push("La presentación es requerida");
  }
  if (!formData.value.price || formData.value.price <= 0) {
    errors.value.push("El precio debe ser mayor a 0");
  }
  if (
    formData.value.discountPercentage < 0 ||
    formData.value.discountPercentage > 100
  ) {
    errors.value.push("El descuento debe estar entre 0 y 100");
  }

  if (errors.value.length > 0) {
    return;
  }

  loading.value = true;
  try {
    const payload = {
      priceListId: formData.value.priceListId,
      productId: formData.value.productId,
      productPresentationId: formData.value.productPresentationId,
      price: formData.value.price,
      discountPercentage: formData.value.discountPercentage,
    };

    // DEBUG: Log payload to console for troubleshooting

    emit(
      "save",
      props.mode === "edit" ? { ...props.item, ...payload } : payload,
    );
  } catch (err) {
    errors.value.push(err.message || "Error al guardar");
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
