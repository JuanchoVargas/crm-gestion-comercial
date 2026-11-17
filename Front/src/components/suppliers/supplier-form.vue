<template>
	<div class="supplier-form">
		<!-- Datos básicos -->
		<div class="row g-3 mb-3">
			<div class="col-md-3">
				<label class="tit">Código</label>
				<!-- El consecutivo (PRV-) lo asigna el servidor al guardar -->
				<DxTextBox v-model="form.code" :disabled="true" :placeholder="form.id ? '' : '(automático)'" />
			</div>
			<div class="col-md-5">
				<label class="tit">Nombre *</label>
				<DxTextBox v-model="form.name" :disabled="readonly" placeholder="Nombre del proveedor" :element-attr="{ id: 'prv-nombre' }" />
			</div>
			<div class="col-md-4">
				<label class="tit">Contacto</label>
				<DxTextBox v-model="form.contactName" :disabled="readonly" placeholder="Nombre de contacto" />
			</div>
		</div>

		<div class="row g-3 mb-3">
			<div class="col-md-3">
				<label class="tit">Tipo Documento</label>
				<DxSelectBox v-model="form.documentType" :data-source="documentTypes" display-expr="text" value-expr="value" :disabled="readonly" />
			</div>
			<div class="col-md-3">
				<label class="tit">NIT / Documento</label>
				<DxTextBox v-model="form.documentNumber" :disabled="readonly" />
			</div>
			<div class="col-md-3">
				<label class="tit">Departamento</label>
				<DxSelectBox
					v-model="form.departmentId"
					:data-source="departamentos"
					display-expr="name"
					value-expr="id"
					:disabled="readonly"
					:search-enabled="true"
					search-expr="name"
					:show-clear-button="true"
					placeholder="Seleccione..."
				/>
			</div>
			<div class="col-md-3">
				<label class="tit">Ciudad</label>
				<DxSelectBox
					v-model="form.cityId"
					:data-source="ciudadesFiltradas"
					display-expr="name"
					value-expr="id"
					:disabled="readonly"
					:search-enabled="true"
					search-expr="name"
					:show-clear-button="true"
					placeholder="Seleccione..."
				/>
			</div>
		</div>

		<div class="row g-3 mb-3">
			<div class="col-md-6">
				<label class="tit">Dirección</label>
				<DxTextBox v-model="form.address" :disabled="readonly" />
			</div>
			<div class="col-md-3">
				<label class="tit">Teléfono 1</label>
				<DxTextBox v-model="form.phone" :disabled="readonly" />
			</div>
			<div class="col-md-3">
				<label class="tit">Teléfono 2</label>
				<DxTextBox v-model="form.phone2" :disabled="readonly" />
			</div>
		</div>

		<div class="row g-3 mb-3">
			<div class="col-md-6">
				<label class="tit">Email</label>
				<DxTextBox v-model="form.email" :disabled="readonly" />
			</div>
			<div class="col-md-3">
				<label class="tit">Activo</label>
				<DxSelectBox v-model="form.isActive" :data-source="siNo" display-expr="text" value-expr="value" :disabled="readonly" />
			</div>
		</div>

		<!-- Marcas que le compro -->
		<div class="mt-2 p-3 border rounded bg-light">
			<h6 class="fw-bold mb-2"><i class="fa-solid fa-tags me-1"></i> Marcas que le compro</h6>
			<DxTagBox
				v-model="form.brandIds"
				:data-source="brandOptions"
				display-expr="name"
				value-expr="id"
				:search-enabled="true"
				:show-selection-controls="true"
				:disabled="readonly"
				placeholder="Seleccione las marcas que compra a este proveedor"
				:element-attr="{ id: 'prv-marcas' }"
			/>
			<small class="text-muted">
				Define qué marcas maneja este proveedor. Se usa para agrupar el sugerido de compra y precargar
				el proveedor al generar la orden de compra.
			</small>

			<!-- #4a: marcar el proveedor PRINCIPAL por marca (una marca puede tener
			     varios proveedores; el sugerido agrupa en el principal). -->
			<div v-if="selectedBrands.length && !readonly" class="mt-2">
				<label class="tit mb-1">Proveedor principal por marca</label>
				<div class="d-flex flex-wrap gap-2">
					<button
						v-for="b in selectedBrands"
						:key="b.id"
						type="button"
						class="btn btn-sm"
						:class="isPrimary(b.id) ? 'btn-main' : 'btn-outline-secondary'"
						:title="isPrimary(b.id) ? 'Es el proveedor principal de esta marca' : 'Marcar como proveedor principal de esta marca'"
						@click.prevent="togglePrimary(b.id)"
					>
						<i class="fa-solid" :class="isPrimary(b.id) ? 'fa-star' : 'fa-star-half-stroke'"></i>
						{{ b.name }}
					</button>
				</div>
				<small class="text-muted d-block mt-1">
					Marque con ★ la(s) marca(s) donde este proveedor es el principal. En el sugerido, esas marcas
					se agrupan directo en este proveedor (sin pasar por "Elegir proveedor"). Solo un principal por marca.
				</small>
			</div>
		</div>
	</div>
</template>

<script setup>
import { ref, computed, watch, onMounted, defineExpose } from "vue";
import { DxTextBox } from "devextreme-vue/text-box";
import { DxSelectBox } from "devextreme-vue/select-box";
import { DxTagBox } from "devextreme-vue/tag-box";
import { useBrandStore } from "@/stores/modules/_brand";
import { useSupplierStore } from "@/stores/modules/_supplier";
import { useClassifierStore } from "@/stores";
import { showError } from "@/utils/confirm";

const props = defineProps({
	supplier: { type: Object, default: null },
	isEditing: { type: Boolean, default: false },
	readonly: { type: Boolean, default: false },
});

const emit = defineEmits(["save"]);

const empty = () => ({
	id: null,
	code: "",
	name: "",
	documentType: "NIT",
	documentNumber: "",
	department: "",
	city: "",
	// H4 (Bloque 9): la UI trabaja con los ids de clasificador; el texto lo deriva el servidor
	departmentId: null,
	cityId: null,
	address: "",
	phone: "",
	phone2: "",
	email: "",
	isActive: true,
	brandIds: [],
	primaryBrandIds: [],
});

const form = ref(empty());
const brandStore = useBrandStore();
const supplierStore = useSupplierStore();
const classifierStore = useClassifierStore();

const brandOptions = ref([]);
const departamentos = ref([]);
const allCiudades = ref([]);
const ciudadesFiltradas = ref([]);

const documentTypes = [
	{ value: "NIT", text: "NIT" },
	{ value: "CC", text: "Cédula" },
	{ value: "CE", text: "C. Extranjería" },
];

const siNo = [
	{ value: true, text: "Sí" },
	{ value: false, text: "No" },
];

const loadBrandOptions = async () => {
	try {
		const res = await brandStore.fetchBrands({ activeOnly: true });
		const list = Array.isArray(res) ? res : res?.items ?? res?.data ?? res?.value ?? [];
		brandOptions.value = list.map((b) => ({ id: b.id, name: b.name, code: b.code }));
	} catch (e) {
		console.warn("No se pudieron cargar marcas", e);
	}
};

// Cascada departamento → ciudad, reutilizando la lógica de Clientes.
const loadLocalidades = async () => {
	try {
		departamentos.value = (await classifierStore.fetchList({ type: "departamento", activeOnly: true })) || [];
		allCiudades.value = (await classifierStore.fetchList({ type: "ciudad", activeOnly: true })) || [];
		ciudadesFiltradas.value = allCiudades.value;
	} catch (e) {
		console.warn("No se pudieron cargar departamentos/ciudades", e);
	}
};

// H4 (Bloque 9): filtrar ciudades por el id del departamento y descartar una ciudad que ya no le pertenece
watch(
	() => form.value.departmentId,
	(deptId) => {
		if (deptId) {
			ciudadesFiltradas.value = allCiudades.value.filter((c) => c.parentId === deptId);
			if (form.value.cityId && !ciudadesFiltradas.value.some((c) => c.id === form.value.cityId)) form.value.cityId = null;
		} else {
			ciudadesFiltradas.value = allCiudades.value;
		}
	}
);
// Ciudad elegida sin departamento: se toma el departamento padre
watch(
	() => form.value.cityId,
	(cityId) => {
		if (!cityId || form.value.departmentId) return;
		const c = allCiudades.value.find((x) => x.id === cityId);
		if (c?.parentId) form.value.departmentId = c.parentId;
	}
);

const loadSupplierBrands = async (id) => {
	if (!id) return [];
	try {
		return await supplierStore.fetchSupplierBrands(id); // [{brandId, name, isPrimary}]
	} catch (e) {
		console.warn("No se pudieron cargar marcas del proveedor", e);
		return [];
	}
};

// Inicializa el form: LIMPIO en creación, del registro en edición. El componente
// se remonta en cada apertura (v-if en la página), así que el estado nunca se
// arrastra entre proveedores (bug de marcas fantasma).
watch(
	() => props.supplier,
	async (v) => {
		form.value = v ? { ...empty(), ...v, brandIds: [], primaryBrandIds: [] } : empty();
		if (v?.id) {
			const items = await loadSupplierBrands(v.id);
			form.value.brandIds = items.map((x) => x.brandId);
			form.value.primaryBrandIds = items.filter((x) => x.isPrimary).map((x) => x.brandId);
		}
	},
	{ immediate: true }
);

// Marcas seleccionadas (para mostrar el toggle "principal" de cada una).
const selectedBrands = computed(() =>
	brandOptions.value.filter((b) => (form.value.brandIds || []).includes(b.id))
);

// Al quitar una marca, deja de ser principal.
watch(
	() => form.value.brandIds,
	(ids) => {
		form.value.primaryBrandIds = (form.value.primaryBrandIds || []).filter((id) => (ids || []).includes(id));
	}
);

const isPrimary = (brandId) => (form.value.primaryBrandIds || []).includes(brandId);
const togglePrimary = (brandId) => {
	const set = new Set(form.value.primaryBrandIds || []);
	if (set.has(brandId)) set.delete(brandId);
	else set.add(brandId);
	form.value.primaryBrandIds = [...set];
};

const onSubmit = () => {
	if (!form.value.name || !form.value.name.trim()) {
		showError("El nombre es requerido.");
		return;
	}
	// El servidor resuelve por id; el texto (department/city) NO viaja para que no reviva un valor ya limpiado
	emit("save", { ...form.value, department: null, city: null });
};

const triggerSave = () => onSubmit();
defineExpose({ triggerSave });

onMounted(async () => {
	await Promise.all([loadBrandOptions(), loadLocalidades()]);
});
</script>

<style scoped>
.supplier-form :deep(.dx-texteditor) {
	width: 100%;
}
</style>
