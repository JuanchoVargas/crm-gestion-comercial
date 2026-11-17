<script setup>
import { ref, onMounted } from "vue";
import { buildDxCustomStore } from "@/utils/dx";
import {
	DxColumn,
	DxDataGrid,
	DxExport,
	DxGrouping,
	DxGroupPanel,
	DxLoadPanel,
	DxLookup,
	DxPager,
	DxPaging,
	DxSorting,
} from "devextreme-vue/data-grid";
import { useAuthStore } from "@/stores";
import { useTenantStore } from "@/stores/modules/_tenant";
import { useSupplierStore } from "@/stores/modules/_supplier";
import SupplierForm from "@/components/suppliers/supplier-form.vue";
import { confirmAction, showError, showSuccess } from "@/utils/confirm";
import { exportGridToExcel } from "@/utils/exportGrid";
import { fechaArchivoColombia } from "@/utils/fechas";
import api from "@/utils/api";

const grid = ref(null);
const proveedores = ref(null);

// Stores
const authStore = useAuthStore();
const tenantStore = useTenantStore();
const supplierStore = useSupplierStore();

// Panel state (patrón Clientes: v-if remonta el form limpio en cada apertura)
const showForm = ref(false);
const isEditing = ref(false);
const viewOnly = ref(false);
const saving = ref(false);
const supplierSeleccionado = ref(null);
const formRef = ref(null);

const onInitialized = (o) => {
	grid.value = o.component;
};

// "Exportar todo a Excel" (oct 2026): el botón existía sin handler y no hacía nada.
const onExporting = (e) => exportGridToExcel(e, { sheetName: "Proveedores", fileName: `proveedores_${fechaArchivoColombia()}.xlsx` });

const load = async () => {
	proveedores.value = buildDxCustomStore({
		key: "id",
		endpoint: "/api/v1/admin/Suppliers/dx",
		extraParams: (loadOptions) => ({
			activeOnly: false,
			search: loadOptions.searchValue,
		}),
	});
	if (authStore.esSuperAdmin) {
		try {
			await tenantStore.fetchTenants();
		} catch (e) {
			console.warn("No se pudieron cargar tenants", e);
		}
	}
};

// row=null → Nuevo (form limpio). editar=false → solo lectura.
const start = async (row, editar = false) => {
	viewOnly.value = row ? !editar : false;
	isEditing.value = row ? !!editar : true;
	if (row) {
		try {
			const r = await api().get(`/api/v1/admin/Suppliers/${row.id}`);
			supplierSeleccionado.value = r.data;
		} catch (e) {
			supplierSeleccionado.value = { ...row };
		}
	} else {
		supplierSeleccionado.value = null;
	}
	showForm.value = true;
};

const openNew = () => start(null, true);
const editarProveedor = (row) => start(row, true);
const verProveedor = (row) => start(row, false);

const cancel = () => {
	showForm.value = false;
	supplierSeleccionado.value = null;
	isEditing.value = false;
	viewOnly.value = false;
};

const toggleActivo = async (row) => {
	try {
		const activar = !row.isActive;
		const ok = await confirmAction(`¿Confirma ${activar ? "activar" : "desactivar"} el proveedor "${row.name}"?`);
		if (!ok) return;
		if (row.isActive) await supplierStore.deactivateSupplier(row.id);
		else await supplierStore.activateSupplier(row.id);
		if (grid.value) grid.value.refresh();
	} catch (e) {
		console.error("Error toggle activo", e);
	}
};

const save = () => {
	if (formRef.value && typeof formRef.value.triggerSave === "function") formRef.value.triggerSave();
};

const onSupplierSaved = async (payload) => {
	saving.value = true;
	try {
		let supplierId = payload.id;
		if (payload.id) {
			await supplierStore.updateSupplier(payload.id, payload);
		} else {
			const created = await supplierStore.createSupplier(payload);
			supplierId = created?.id;
		}
		// Persistir el vínculo proveedor↔marcas (Bloque 5/6)
		if (supplierId && Array.isArray(payload.brandIds)) {
			await supplierStore.setSupplierBrands(supplierId, payload.brandIds, payload.primaryBrandIds || []);
		}
		if (grid.value) grid.value.refresh();
		showSuccess("Proveedor guardado.");
		cancel();
	} catch (e) {
		showError(e?.response?.data?.error || "Error al guardar el proveedor.");
	} finally {
		saving.value = false;
	}
};

onMounted(load);
</script>

<template>
	<div class="container content">
		<!-- GRID -->
		<div class="card content" v-show="!showForm">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i class="fa-solid fa-truck"></i>
					Administración &raquo; Proveedores
				</span>
				<span>
					<button type="button" class="btn btn-trans" title="Nuevo" @click.prevent="openNew"><i class="fa-solid fa-square-plus"></i>&nbsp;NUEVO</button>
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<DxDataGrid :data-source="proveedores" :remote-operations="true" :row-alternation-enabled="true" :show-borders="false" @initialized="onInitialized" @exporting="onExporting">
					<DxLoadPanel :enabled="false" />
					<DxSorting mode="single" />
					<DxPaging :page-size="15" />
					<DxExport :enabled="true" />
					<DxPager :visible="true" :show-info="true" :show-navigation-buttons="true" :show-page-size-selector="false" />
					<DxGrouping :auto-expand-all="true" />
					<DxGroupPanel :visible="true" :allow-sorting="true" :allow-column-dragging="true" />

					<DxColumn data-field="name" caption="Nombre" :min-width="400" :fixed="true" fixed-position="left" sort-order="asc" :sort-index="0" />
					<DxColumn data-field="code" caption="Código" :width="140" />
					<DxColumn data-field="documentType" caption="Tipo de Documento" :width="150" />
					<DxColumn data-field="documentNumber" caption="Número de Documento" :width="170" />
					<DxColumn data-field="department" caption="Departamento" :width="150" />
					<DxColumn data-field="city" caption="Ciudad" :width="130" />
					<DxColumn data-field="address" caption="Dirección" :min-width="200" />
					<DxColumn data-field="phone" caption="Teléfono 1" :width="130" />
					<DxColumn data-field="phone2" caption="Teléfono 2" :width="130" />
					<DxColumn v-if="authStore.esSuperAdmin" data-field="tenantId" caption="Tenant" :width="160" :allow-filtering="true">
						<DxLookup :data-source="tenantStore.tenants" value-expr="id" display-expr="code" />
					</DxColumn>
					<DxColumn data-field="isActive" caption="Activo" :width="90" alignment="center" />
					<DxColumn :width="80" alignment="center" cell-template="accionesTpl" :fixed="true" fixed-position="right" :allow-exporting="false" />
					<template #accionesTpl="{ data }">
						<span class="cmds">
							<a title="Editar" class="cmd-item color-main-600 me-2" @click.prevent="editarProveedor(data.data)" href="#">
								<i class="fa-solid fa-pen-to-square fa-lg"></i>
							</a>
							<a v-if="data.data.isActive" title="Desactivar" class="cmd-item color-main-600" @click.prevent="toggleActivo(data.data)" href="#">
								<i class="fa-regular fa-square-check fa-lg"></i>
							</a>
							<a v-else title="Activar" class="cmd-item color-main-600" @click.prevent="toggleActivo(data.data)" href="#">
								<i class="fa-regular fa-square-minus fa-lg"></i>
							</a>
						</span>
					</template>
				</DxDataGrid>
			</div>
		</div>

		<!-- FORM -->
		<div class="card data" v-if="showForm">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i class="fa-solid fa-truck"></i>
					Administración &raquo; Proveedores &raquo;
					<span id="tit-action">{{ supplierSeleccionado && supplierSeleccionado.id ? (viewOnly ? "Ver" : "Editar") : "Nuevo" }} proveedor</span>
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<SupplierForm ref="formRef" :supplier="supplierSeleccionado" :is-editing="isEditing" :readonly="viewOnly" @save="onSupplierSaved" />
			</div>
			<div class="card-footer">
				<div class="d-flex justify-content-between align-items-center">
					<a class="btn btn-gray" @click.prevent="cancel"><i class="fa-solid fa-circle-xmark"></i>&nbsp;&nbsp;CANCELAR</a>
					<a v-if="!viewOnly" class="btn btn-main" :class="{ disabled: saving }" @click.prevent="save">{{ saving ? "GUARDANDO..." : "GUARDAR" }}&nbsp;&nbsp;<i class="fa-solid fa-floppy-disk"></i></a>
				</div>
			</div>
		</div>
	</div>
</template>
