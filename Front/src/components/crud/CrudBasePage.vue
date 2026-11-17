<script setup>
import { onMounted } from "vue";
import {
	DxColumn,
	DxColumnChooser,
	DxColumnFixing,
	DxDataGrid,
	DxEditing,
	DxExport,
	DxRemoteOperations,
	DxFilterRow,
	DxSelection,
	DxGrouping,
	DxGroupItem,
	DxGroupPanel,
	DxLoadPanel,
	DxLookup,
	DxPager,
	DxPaging,
	DxScrolling,
	DxSearchPanel,
	DxSorting,
	DxStateStoring,
	DxSummary,
} from "devextreme-vue/data-grid";
import { useAuthStore } from "@/stores";
import { useTenantStore } from "@/stores/modules/_tenant";
import { useCrudBase } from "@/composables/useCrudBase";
import { exportGridToExcel, nombreParaArchivo } from "@/utils/exportGrid";
import { fechaArchivoColombia } from "@/utils/fechas";

// Props
const props = defineProps({
	entityName: { type: String, required: true }, // 'employee', 'brand', etc.
	endpoint: { type: String, required: true }, // '/api/v1/payroll/employees'
	displayName: { type: String, required: true }, // 'Empleado', 'Marca'
	store: { type: Object, required: true }, // useEmployeeStore()
	defaultEntity: { type: Function, default: () => () => ({}) },
	adminSection: { type: String, default: "Administración" }, // Sección en breadcrumb
	icon: { type: String, default: "fa-solid fa-gears" }, // Icono del header
	columns: { type: Array, required: true }, // Configuración de columnas
	formComponent: { type: Object, required: true }, // Componente del formulario
	dxEndpoint: { type: String, default: null },
});

// Stores
const authStore = useAuthStore();
const tenantStore = useTenantStore();

// CRUD Base
const {
	grid,
	dataSource,
	selectedEntity,
	isEditing,
	viewOnly,
	formRef,
	actionTitle,
	onInitialized,
	load,
	create,
	edit,
	view,
	toggleActive,
	save,
	cancel,
	onEntitySaved,
} = useCrudBase({
	entityName: props.entityName,
	endpoint: props.endpoint,
	displayName: props.displayName,
	store: props.store,
	defaultEntity: props.defaultEntity,
	dxEndpoint: props.dxEndpoint,
});

// "Exportar todo a Excel" (oct 2026): el botón existía sin handler y no hacía nada.
const onExporting = (e) =>
	exportGridToExcel(e, {
		sheetName: `${props.displayName}s`,
		fileName: `${nombreParaArchivo(props.displayName).toLowerCase()}s_${fechaArchivoColombia()}.xlsx`,
	});

// Inicialización
onMounted(async () => {
	await load();
	if (authStore.esSuperAdmin) {
		try {
			await tenantStore.fetchTenants();
		} catch (e) {
			console.warn("No se pudieron cargar tenants", e);
		}
	}
});
</script>

<template>
	<div class="container content">
		<!-- GRID PRINCIPAL -->
		<div class="card content" id="grid">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i :class="icon"></i>
					{{ adminSection }} » {{ displayName }}s
				</span>
				<span>
					<button type="button" class="btn btn-trans" title="Nuevo" @click.prevent="create()"><i class="fa-solid fa-square-plus"></i>NUEVO</button>
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<div class="row">
					<div class="col">
						<DxDataGrid :data-source="dataSource" :remote-operations="true" :row-alternation-enabled="true" :show-borders="false" @initialized="onInitialized" @exporting="onExporting">
							<DxLoadPanel :enabled="false" />
							<DxSorting mode="single" />
							<DxPaging :page-size="15" />
							<DxExport :enabled="true" />
							<DxPager :visible="true" :show-info="true" :show-navigation-buttons="true" :show-page-size-selector="false" />
							<DxGrouping :auto-expand-all="true" />
							<DxGroupPanel :visible="true" :allow-sorting="true" :allow-column-dragging="true" />

							<!-- COLUMNAS DINÁMICAS -->
							<DxColumn v-for="column in columns" :key="column.dataField" v-bind="column">
								<!-- Lookup para tenants si es superadmin -->
								<DxLookup
									v-if="column.dataField === 'tenantId' && authStore.esSuperAdmin"
									:data-source="tenantStore.tenants"
									value-expr="id"
									display-expr="code"
								/>
							</DxColumn>

							<!-- COLUMNA DE ACCIONES -->
							<DxColumn :width="80" alignment="center" cell-template="accionesTpl" :fixed="true" fixed-position="right" :allow-exporting="false" />

							<template #accionesTpl="{ data }">
								<span class="cmds">
									<a title="Editar" class="cmd-item color-main-600 me-2" @click.prevent="edit(data.data)" href="#">
										<i class="fa-solid fa-pen-to-square fa-lg"></i>
									</a>
									<a v-if="data.data.isActive" title="Desactivar" class="cmd-item color-main-600" @click.prevent="toggleActive(data.data)" href="#">
										<i class="fa-regular fa-square-check fa-lg"></i>
									</a>
									<a v-else title="Activar" class="cmd-item color-main-600" @click.prevent="toggleActive(data.data)" href="#">
										<i class="fa-regular fa-square-minus fa-lg"></i>
									</a>
								</span>
							</template>
						</DxDataGrid>
					</div>
				</div>
			</div>
		</div>

		<!-- PANEL DE EDICIÓN -->
		<div class="card data hidden" id="data">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i :class="icon"></i>
					{{ adminSection }} » {{ displayName }}s &raquo; {{ actionTitle }}
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<component :is="formComponent" ref="formRef" :entity="selectedEntity" :is-editing="isEditing" :readonly="viewOnly" @save="onEntitySaved" />
			</div>
			<div class="card-footer">
				<div class="d-flex justify-content-between align-items-center">
					<a class="btn btn-gray" @click.prevent="cancel"> <i class="fa-solid fa-circle-xmark"></i>&nbsp;&nbsp;CANCELAR </a>
					<a v-if="!viewOnly" class="btn btn-main" @click.prevent="save"> GUARDAR&nbsp;&nbsp;<i class="fa-solid fa-floppy-disk"></i> </a>
				</div>
			</div>
		</div>
	</div>
</template>

<style scoped>
.data.hidden {
	display: none;
}
</style>
