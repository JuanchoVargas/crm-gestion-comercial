<template>
	<div class="container content">
		<div class="card content" id="grid">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i class="fa-solid fa-gears"></i>
					<span v-html="titulo" />
				</span>
				<span>
					<button type="button" class="btn btn-trans" @click.prevent="start()" title="Nuevo"><i class="fa-solid fa-square-plus"></i>NUEVO</button>
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<div class="row">
					<div class="col">
						<DxDataGrid
							width="100%"
							ref="dataGridRef"
							:data-source="tenantsDs"
							:hover-state-enabled="true"
							:remote-operations="true"
							:word-wrap-enabled="true"
							:row-alternation-enabled="true"
							:show-borders="false"
							id="gridContainer"
						>
							<DxLoadPanel :enabled="true" />
							<DxSorting mode="multiple" />
							<DxPaging :page-size="10" />
							<DxPager
								:visible="true"
								:show-info="true"
								:show-page-size-selector="true"
								:show-navigation-buttons="true"
								:allowed-page-sizes="[5, 10, 20, 50]"
								info-text="{2} tenants (página {0} de {1})"
							/>
							<!-- Nombre Comercial fijo a la izquierda -->
							<DxColumn data-field="commercialName" caption="Nombre Comercial" :min-width="180" :fixed="true" fixed-position="left" />
							<DxColumn data-field="businessName" caption="Razón Social" :min-width="200" />
							<DxColumn data-field="identificationNumber" caption="NIT" :width="120" alignment="center" />
							<DxColumn data-field="personType" caption="Tipo" :width="80" alignment="center">
								<DxLookup :data-source="tiposPersonaLookup" display-expr="text" value-expr="value" />
							</DxColumn>
							<DxColumn data-field="contactEmail" caption="Email" :min-width="200" />
							<DxColumn data-field="contactPhone" caption="Teléfono" :width="120" />
							<DxColumn data-field="city" caption="Ciudad" :width="120" />
							<DxColumn data-field="status" caption="Estado" :width="100" alignment="center">
								<DxLookup :data-source="estados" display-expr="text" value-expr="value" />
							</DxColumn>
							<DxColumn data-field="createdAt" caption="Creado" data-type="date" :customize-text="celdaFecha" :width="100" />
							<!-- Acciones fijo a la derecha -->
							<DxColumn :width="120" alignment="center" cell-template="tpl" caption="Acciones" :fixed="true" fixed-position="right" />
							<template #tpl="{ data }">
								<span class="cmds">
									<a title="Editar" class="cmd-item color-main-600 me-2" @click.prevent="start(data.data, true)" href="#">
										<i class="fa-solid fa-pen-to-square fa-lg"></i>
									</a>
									<a title="Ver detalles" class="cmd-item color-main-600 me-2" @click.prevent="start(data.data, false)" href="#">
										<i class="fa-solid fa-circle-info fa-lg"></i>
									</a>
									<a
										v-if="data.data.status === 'Active'"
										title="Desactivar"
										class="cmd-item color-main-600"
										@click.prevent="toggleEstadoCliente(data.data)"
										href="#"
									>
										<i class="fa-regular fa-square-check fa-lg"></i>
									</a>
									<a v-else title="Activar" class="cmd-item color-main-600" @click.prevent="toggleEstadoCliente(data.data)" href="#">
										<i class="fa-regular fa-square-minus fa-lg"></i>
									</a>
								</span>
							</template>
						</DxDataGrid>
					</div>
				</div>
			</div>
		</div>
		<div class="card data hidden" id="data">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i class="fa-solid fa-gears"></i>
					<span v-html="titulo" /> &raquo;
					<span id="tit-action">Nuevo tenant</span>
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<TenantForm
					ref="tenantFormRef"
					:tenant="tenantSeleccionado"
					:is-editing="isEditing"
					:readonly="viewOnly"
					:show-actions="false"
					@save="onClienteSaved"
					@cancel="cancel"
				/>
			</div>
			<div class="card-footer">
				<div class="d-flex justify-content-between align-items-center">
					<a class="btn btn-gray" @click.prevent="cancel"><i class="fa-solid fa-circle-xmark"></i>&nbsp;&nbsp;CANCELAR</a>
					<a v-if="!viewOnly" class="btn btn-main" @click.prevent="save">GUARDAR&nbsp;&nbsp;<i class="fa-solid fa-floppy-disk"></i></a>
				</div>
			</div>
		</div>
	</div>
</template>

<script setup>
import { ref, computed, onMounted } from "vue";
import { celdaFecha, celdaFechaHora } from "@/utils/fechas";
import { buildDxCustomStore } from "@/utils/dx";
import { useTenantStore } from "@/stores";
import TenantForm from "@/components/tenants/tenant-form.vue";
import {
	DxDataGrid,
	DxColumn,
	DxPaging,
	DxPager,
	DxFilterRow,
	DxSearchPanel,
	DxSorting,
	DxColumnChooser,
	DxLoadPanel,
	DxLookup,
} from "devextreme-vue/data-grid";
import { DxButton } from "devextreme-vue/button";
import { DxSelectBox } from "devextreme-vue/select-box";
import { DxTextBox, DxTextBoxButton } from "devextreme-vue/text-box";
// import { DxPopup } from "devextreme-vue/popup";
import { confirmAction } from "@/utils/confirm";

// Stores
const tenantStore = useTenantStore();
const titulo = "Administración &raquo; Tenants";

// Estado local
const dataGridRef = ref(null);
const tenantsDs = ref(null);
const tenantFormRef = ref(null);
const tenantSeleccionado = ref(null);
const isEditing = ref(false);
const viewOnly = ref(false);
const filtroTipoPersona = ref(null);
const filtroEstado = ref(null);
const busqueda = ref("");

// Datos de lookup
const tiposPersona = [
	{ value: "Natural", text: "Persona Natural" },
	{ value: "Juridica", text: "Persona Jurídica" },
];

const tiposPersonaLookup = tiposPersona;

const estados = [
	{ value: "Active", text: "Activo" },
	{ value: "Inactive", text: "Inactivo" },
	{ value: "Suspended", text: "Suspendido" },
	{ value: "PendingApproval", text: "Pendiente Aprobación" },
	{ value: "Rejected", text: "Rechazado" },
];

// Computed
const modalTitle = computed(() => (isEditing.value ? "Editar Tenant" : "Nuevo Tenant"));

// DataSource remoto DevExtreme
const buildTenantsStore = () => {
	tenantsDs.value = buildDxCustomStore({
		key: "id",
		endpoint: "/api/v1/admin/tenants/dx",
		extraParams: (loadOptions) => ({
			search: loadOptions.searchValue,
			activeOnly: filtroEstado.value === "Active" ? true : undefined,
		}),
	});
};

// Métodos
const cargarClientes = async () => {
	try {
		buildTenantsStore();
	} catch (error) {
		console.error("Error al inicializar tenants store:", error);
	}
};

let panelData = null;
let panelGrid = null;

const start = (cliente, editar = false) => {
	panelData = $("#data");
	panelGrid = $("#grid");
	if (cliente) {
		$("#tit-action").text(editar ? "Editar tenant" : "Ver tenant");
		tenantSeleccionado.value = { ...cliente };
		isEditing.value = !!editar;
		viewOnly.value = !editar;
	} else {
		$("#tit-action").text("Nuevo tenant");
		tenantSeleccionado.value = null;
		isEditing.value = false;
		viewOnly.value = false;
	}
	panelGrid.fadeOut("normal", function () {
		panelData.fadeIn("normal", function () {
			// ready
		});
	});
};

const toggleEstadoCliente = async (cliente) => {
	try {
		const activar = cliente.status !== "Active";
		const ok = await confirmAction(`¿Confirma ${activar ? "activar" : "desactivar"} el tenant "${cliente.commercialName || cliente.businessName}"?`);
		if (!ok) return;
		if (!activar) {
			await tenantStore.deactivateTenant(cliente.id);
		} else {
			await tenantStore.activateTenant(cliente.id);
		}
	} catch (error) {
		console.error("Error al cambiar estado del tenant:", error);
	}
};

const cancel = (cb) => {
	panelData = $("#data");
	panelGrid = $("#grid");
	panelData.fadeOut("normal", function () {
		panelData.clear && panelData.clear();
		panelGrid.fadeIn("normal", function () {
			tenantSeleccionado.value = null;
			isEditing.value = false;
			if (typeof cb === "function") cb();
		});
	});
};

const onClienteSaved = () => {
	cancel(() => cargarClientes());
};

const filtrarClientes = () => {
	// Los filtros se aplican automáticamente en el computed clientesFiltrados
};

const buscarClientes = async () => {
	if (busqueda.value.trim()) {
		try {
			const resultados = await tenantStore.searchTenants(busqueda.value);
			// Aquí podrías mostrar los resultados de búsqueda
		} catch (error) {
			console.error("Error en búsqueda:", error);
		}
	}
};

const save = () => {
	// Delegar el guardado al formulario hijo
	if (tenantFormRef.value && typeof tenantFormRef.value.triggerSave === "function") {
		tenantFormRef.value.triggerSave();
	} else {
		// Fallback: emitir evento de guardar a través del formulario (si tuviera handler propio)
		console.warn("No se pudo invocar triggerSave en TenantForm");
	}
};

// Lifecycle
onMounted(() => {
	// panelGrid.lock("Cargando");
	cargarClientes();
});
</script>

<style scoped>
.tenants-page {
	padding: 20px;
}

.page-header {
	display: flex;
	justify-content: space-between;
	align-items: center;
	margin-bottom: 20px;
}

.page-header h1 {
	margin: 0;
	color: #333;
}

.header-actions {
	display: flex;
	gap: 10px;
}

.filters-section {
	background: #f8f9fa;
	padding: 15px;
	border-radius: 8px;
	margin-bottom: 20px;
}

.filter-row {
	display: flex;
	gap: 15px;
	align-items: end;
}

.filter-item {
	display: flex;
	flex-direction: column;
	gap: 5px;
}

.filter-item label {
	font-weight: 500;
	color: #555;
}

.filter-item.search {
	flex: 1;
	max-width: 300px;
}

.data-grid-container {
	background: white;
	border-radius: 8px;
	box-shadow: 0 2px 4px rgba(0, 0, 0, 0.1);
	overflow: hidden;
}

.action-buttons {
	display: flex;
	gap: 5px;
	justify-content: center;
}

.status-active {
	color: #28a745;
	font-weight: 500;
}

.status-inactive {
	color: #dc3545;
	font-weight: 500;
}
</style>
