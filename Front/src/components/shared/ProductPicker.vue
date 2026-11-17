<!--
  Componente COMPARTIDO — selección de producto con cascada OPCIONAL
  Marca → Grupo → Subgrupo que acota el dropdown de Producto, más Presentación
  filtrada por el producto elegido. Los tres niveles son opcionales: quien sabe
  el nombre escribe directo en el buscador del combo de Producto; quien no, va
  acotando. Reutilizable en Ajustes, Sugerido, venta de mostrador (Bloque 2), etc.

  Uso:
    <ProductPicker v-model:product-id="line.productId"
                   v-model:presentation-id="line.productPresentationId" />
-->
<template>
	<div class="product-picker row g-2">
		<div class="col-md-3">
			<label v-if="showLabels" class="form-label mb-1 small">Marca</label>
			<DxSelectBox
				v-model="brandId"
				:data-source="brandOptions"
				display-expr="name"
				value-expr="id"
				:search-enabled="true"
				:show-clear-button="true"
				:disabled="disabled"
				placeholder="Todas"
				@value-changed="onCascadeChanged"
			/>
		</div>
		<div class="col-md-3">
			<label v-if="showLabels" class="form-label mb-1 small">Grupo</label>
			<DxSelectBox
				v-model="groupId"
				:data-source="groupOptions"
				display-expr="name"
				value-expr="id"
				:search-enabled="true"
				:show-clear-button="true"
				:disabled="disabled"
				placeholder="Todos"
				@value-changed="onCascadeChanged"
			/>
		</div>
		<div class="col-md-3">
			<label v-if="showLabels" class="form-label mb-1 small">Subgrupo</label>
			<DxSelectBox
				v-model="subgroupId"
				:data-source="subgroupOptions"
				display-expr="name"
				value-expr="id"
				:search-enabled="true"
				:show-clear-button="true"
				:disabled="disabled"
				placeholder="Todos"
				@value-changed="onCascadeChanged"
			/>
		</div>
		<div class="col-md-3"></div>

		<div class="col-md-6">
			<label v-if="showLabels" class="form-label mb-1 small fw-bold">Producto *</label>
			<DxSelectBox
				:value="productId"
				:data-source="filteredProducts"
				display-expr="displayName"
				value-expr="id"
				:search-enabled="true"
				:search-expr="['name', 'code', 'brandName']"
				:show-clear-button="true"
				:disabled="disabled"
				placeholder="Buscar producto por nombre o código..."
				@value-changed="onProductChanged"
			/>
		</div>
		<div class="col-md-6">
			<label v-if="showLabels" class="form-label mb-1 small">Presentación</label>
			<DxSelectBox
				:value="presentationId"
				:data-source="presentations"
				display-expr="name"
				value-expr="id"
				:show-clear-button="true"
				:disabled="disabled || !productId"
				:placeholder="allowBaseUnit ? 'Unidad base' : 'Seleccione presentación...'"
				@value-changed="onPresentationChanged"
			/>
		</div>
	</div>
</template>

<script setup>
import { ref, computed, watch, onMounted } from "vue";
import { DxSelectBox } from "devextreme-vue/select-box";
import api from "@/utils/api";
import { useProductPresentationsStore } from "@/stores/modules/_productPresentations";

const props = defineProps({
	productId: { type: String, default: null },
	presentationId: { type: String, default: null },
	disabled: { type: Boolean, default: false },
	showLabels: { type: Boolean, default: true },
	// Bloque 2 — en la venta de mostrador la presentación es OBLIGATORIA (la
	// resolución de precio e inventario la exige): "Unidad base" NUNCA aparece,
	// solo presentaciones reales. En Ajustes/otros usos sí se permite (default).
	allowBaseUnit: { type: Boolean, default: true },
});
const emit = defineEmits(["update:productId", "update:presentationId"]);

const presentationsStore = useProductPresentationsStore();

const allProducts = ref([]);
const brandId = ref(null);
const groupId = ref(null);
const subgroupId = ref(null);
const presentations = ref([]);
// Guarda para no limpiar el producto cuando la cascada se ajusta al hidratar
// desde un productId entrante (mismo patrón que Productos).
const hydrating = ref(false);

// ── Opciones derivadas de los propios productos (sin depender de maestros) ──
const distinctBy = (arr, idKey, nameKey) => {
	const map = new Map();
	for (const p of arr) {
		const id = p[idKey];
		if (id && !map.has(id)) map.set(id, { id, name: p[nameKey] || "(sin nombre)" });
	}
	return [...map.values()].sort((a, b) => a.name.localeCompare(b.name));
};

const brandOptions = computed(() => distinctBy(allProducts.value, "brandId", "brandName"));
const groupOptions = computed(() => {
	const base = brandId.value ? allProducts.value.filter((p) => p.brandId === brandId.value) : allProducts.value;
	return distinctBy(base, "productGroupId", "productGroupName");
});
const subgroupOptions = computed(() => {
	let base = allProducts.value;
	if (brandId.value) base = base.filter((p) => p.brandId === brandId.value);
	if (groupId.value) base = base.filter((p) => p.productGroupId === groupId.value);
	return distinctBy(base, "productSubgroupId", "productSubgroupName");
});
const filteredProducts = computed(() =>
	allProducts.value.filter(
		(p) =>
			(!brandId.value || p.brandId === brandId.value) &&
			(!groupId.value || p.productGroupId === groupId.value) &&
			(!subgroupId.value || p.productSubgroupId === subgroupId.value)
	)
);

const loadProducts = async () => {
	try {
		const r = await api().post("/api/v1/admin/Products/dx?activeOnly=true", { take: 5000, requireTotalCount: false });
		const items = r.data?.data || r.data || [];
		allProducts.value = items.map((p) => ({
			...p,
			displayName: p.brandName ? `${p.name} [${p.brandName}]` : p.name,
		}));
	} catch (e) {
		console.error("ProductPicker: error cargando productos", e);
	}
};

const loadPresentations = async (productId) => {
	if (!productId) {
		presentations.value = [];
		return;
	}
	try {
		const items = await presentationsStore.lookupByProduct(productId);
		presentations.value = props.allowBaseUnit
			? [{ id: null, name: "Unidad base" }, ...items]
			: items;
	} catch (e) {
		console.error("ProductPicker: error cargando presentaciones", e);
		presentations.value = [];
	}
};

// Si cambia la cascada y el producto elegido ya no cabe en el filtro, se limpia.
const onCascadeChanged = () => {
	if (hydrating.value) return;
	if (props.productId && !filteredProducts.value.some((p) => p.id === props.productId)) {
		emit("update:productId", null);
		emit("update:presentationId", null);
		presentations.value = [];
	}
};

const onProductChanged = (e) => {
	if (hydrating.value) return;
	const id = e.value || null;
	if (id === props.productId) return;
	emit("update:productId", id);
	emit("update:presentationId", null);
	loadPresentations(id);
};

const onPresentationChanged = (e) => {
	if (hydrating.value) return;
	emit("update:presentationId", e.value || null);
};

// Hidratación: cuando llega un productId desde afuera (edición/prefill), ajusta
// la cascada a la marca/grupo/subgrupo del producto SIN limpiarlo, y carga sus
// presentaciones.
const hydrateFromProduct = async (id) => {
	if (!id) {
		presentations.value = [];
		return;
	}
	const p = allProducts.value.find((x) => x.id === id);
	hydrating.value = true;
	if (p) {
		brandId.value = p.brandId || null;
		groupId.value = p.productGroupId || null;
		subgroupId.value = p.productSubgroupId || null;
	}
	await loadPresentations(id);
	hydrating.value = false;
};

watch(
	() => props.productId,
	(id) => {
		// Solo hidratar si el cambio vino de afuera (no de nuestra propia emisión).
		if (id && (!presentations.value.length || !allProducts.value.some((p) => p.id === id && brandId.value === p.brandId))) {
			hydrateFromProduct(id);
		} else if (!id) {
			presentations.value = [];
		}
	}
);

onMounted(async () => {
	await loadProducts();
	if (props.productId) await hydrateFromProduct(props.productId);
});
</script>
