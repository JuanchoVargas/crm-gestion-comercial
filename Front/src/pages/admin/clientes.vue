<script setup>
import { ref, computed, watch, onMounted, nextTick } from "vue";
import api from "@/utils/api";
import { buildDxCustomStore } from "@/utils/dx";
import { DxSelectBox, DxTextBox, DxTextArea } from "devextreme-vue";
import { useClassifierStore } from "@/stores";
import {
	DxColumn,
	DxDataGrid,
	DxEditing,
	DxExport,
	DxGrouping,
	DxGroupPanel,
	DxLoadPanel,
	DxPager,
	DxPaging,
	DxSorting,
} from "devextreme-vue/data-grid";
import { useAuthStore } from "@/stores";
import { useCustomerStore } from "@/stores/modules/_customer";
import { confirmAction, showDownloadOk, showError, showSuccess, showWarning } from "@/utils/confirm";
import downloadBlobResponse from "@/utils/download";
import { exportGridToExcel } from "@/utils/exportGrid";
import { escapeHtml, LIMITE_ARCHIVO_BYTES, MENSAJE_ARCHIVO_GRANDE, mensajeDeError, sinRespuesta } from "@/utils/errores";
import { fechaArchivoColombia } from "@/utils/fechas";

const grid = ref(null);
const customerStore = useCustomerStore();
const authStore = useAuthStore();
const classifierStore = useClassifierStore();

// Departamentos y ciudades desde clasificadores
const departamentos = ref([]);
const allCiudades = ref([]);
const ciudadesFiltradas = ref([]);

// Localidades de Bogotá (mapa de la spec, servido por la API) y listas de precios
const localidades = ref([]);   // [{locality, route}]
const priceLists = ref([]);    // lookup de listas activas
const listsLoaded = ref(false);
// Estado "cero listas": la REGLA DURA del backend exige que ningún cliente quede
// con marcas sin lista efectiva; sin NINGUNA lista creada, el alta es imposible de
// satisfacer. Se bloquea con un mensaje accionable (en vez del error-callejón).
const sinListas = computed(() => listsLoaded.value && priceLists.value.length === 0);
const SIN_LISTAS_MSG =
  "No hay listas de precios creadas. Cree al menos una lista en Precios de venta → Listas de precios antes de registrar clientes.";

// ── Grid ──
const gridDataSource = buildDxCustomStore({
	key: "id",
	endpoint: "/api/v1/admin/customers/dx",
	extraParams: () => ({
		activeOnly: false,
		// La búsqueda APLICADA (la que ya filtró la grid tras el debounce): así la
		// exportación siempre coincide con lo que se ve (oct 2026).
		search: lastSearch,
	}),
});

const onInitialized = (o) => { grid.value = o.component; };

// "Exportar todo a Excel" (oct 2026): el botón existía sin handler y no hacía nada.
const onExporting = (e) => exportGridToExcel(e, { sheetName: "Clientes", fileName: `clientes_${fechaArchivoColombia()}.xlsx` });

// ── Buscador (sep 2026): mismo patrón que Existencias y Productos — un campo arriba
// de la grid, ?search= filtrado en el servidor con debounce de 300 ms, desde 2
// caracteres; se combina con los filtros por columna. ──
const customerSearch = ref("");
let searchDebounce = null;
let lastSearch;
const effectiveSearch = () => {
	const s = customerSearch.value?.trim() || "";
	return s.length >= 2 ? s : undefined;
};
const refreshIfSearchChanged = () => {
	const s = effectiveSearch();
	if (s === lastSearch) return;
	lastSearch = s;
	if (grid.value) grid.value.refresh();
};
const onSearchInput = () => {
	if (searchDebounce) clearTimeout(searchDebounce);
	searchDebounce = setTimeout(refreshIfSearchChanged, 300);
};
const clearSearch = () => {
	customerSearch.value = "";
	if (searchDebounce) clearTimeout(searchDebounce);
	refreshIfSearchChanged();
};

// ── Excel Import / Template (extrapolado de Productos) ──
const fileInput = ref(null);
const importing = ref(false);
const importResults = ref(null);
const previewMode = ref(false);
const previewResults = ref(null);
const pendingFile = ref(null);
// Oct 2026: igual que en Existencias, la vista previa sale debajo de la lista de clientes y no se
// veía. Al llegar, la página baja sola hasta ella. La tarjeta lleva scroll-margin-top (ver <style>)
// para no quedar tapada por el menú superior, que en escritorio se queda fijo al bajar.
const previewCard = ref(null);
const scrollToPreview = async () => {
	await nextTick(); // espera a que la tarjeta (v-if) exista en la página
	previewCard.value?.scrollIntoView({ behavior: "smooth", block: "start" });
};

const downloadTemplate = async () => {
	try {
		// hideErrors: el aviso lo da esta pantalla (uno solo, con el motivo del servidor)
		const response = await api({ hideErrors: true }).get("/api/v1/admin/customers/template", { responseType: "blob" });
		const fileName = downloadBlobResponse(response, "plantilla_clientes.xlsx");
		showDownloadOk(fileName);
	} catch (e) {
		showError(escapeHtml(mensajeDeError(e, "Error al descargar la plantilla.")));
	}
};

const triggerFileInput = () => {
	fileInput.value?.click();
};

const onFileSelected = async (event) => {
	const file = event.target.files?.[0];
	if (!file) return;
	// Oct 2026: el API acepta hasta 10 MB; por encima, IIS puede responder un 404 que confunde
	if (file.size > LIMITE_ARCHIVO_BYTES) {
		showWarning(MENSAJE_ARCHIVO_GRANDE);
		fileInput.value.value = "";
		return;
	}

	importing.value = true;
	importResults.value = null;
	previewResults.value = null;
	previewMode.value = false;
	try {
		const formData = new FormData();
		formData.append("file", file);
		const response = await api({ hideErrors: true }).post("/api/v1/admin/customers/import?preview=true", formData, {
			headers: { "Content-Type": "multipart/form-data" },
		});
		previewResults.value = response.data;
		pendingFile.value = file;
		previewMode.value = true;
		scrollToPreview(); // sin await: el finally libera el botón IMPORTAR de una vez
	} catch (e) {
		showError(escapeHtml(mensajeDeError(e, "Error al procesar el archivo.")));
	} finally {
		importing.value = false;
		fileInput.value.value = "";
	}
};

const hasMissingReferences = () => {
	if (!previewResults.value?.missingReferences) return false;
	const mr = previewResults.value.missingReferences;
	return mr.localities?.length > 0 || mr.priceLists?.length > 0;
};

const confirmImport = async () => {
	if (!pendingFile.value) return;

	const ok = await confirmAction(`¿Confirmar la importación de <b>${previewResults.value.validRows}</b> cliente(s)?`);
	if (!ok) return;

	importing.value = true;
	try {
		const formData = new FormData();
		formData.append("file", pendingFile.value);
		const response = await api({ hideErrors: true }).post("/api/v1/admin/customers/import", formData, {
			headers: { "Content-Type": "multipart/form-data" },
		});
		importResults.value = response.data;
		previewMode.value = false;
		previewResults.value = null;
		pendingFile.value = null;
		if (response.data.created > 0) {
			showSuccess(`Se importaron <b>${response.data.created}</b> cliente(s) exitosamente.${response.data.failed > 0 ? ` <b>${response.data.failed}</b> fila(s) con errores.` : ""}`, "Importación completa");
			if (grid.value) grid.value.refresh();
		} else if (response.data.failed > 0) {
			showWarning(`No se importó ningún cliente. <b>${response.data.failed}</b> fila(s) con errores.<br><br>Revise los detalles abajo.`, "Importación con errores");
		} else {
			showWarning("El archivo no contiene filas de datos para importar.", "Archivo vacío");
		}
	} catch (e) {
		showError(escapeHtml(sinRespuesta(e) ? "Se perdió la conexión al confirmar la carga. Antes de repetirla, revise si quedó aplicada." : mensajeDeError(e, "Error al importar el archivo.")));
	} finally {
		importing.value = false;
	}
};

const cancelImport = () => {
	previewMode.value = false;
	previewResults.value = null;
	pendingFile.value = null;
};

const downloadErrorReport = async () => {
	if (!pendingFile.value) return;
	try {
		const formData = new FormData();
		formData.append("file", pendingFile.value);
		const response = await api({ hideErrors: true }).post("/api/v1/admin/customers/import?preview=true&format=excel", formData, {
			headers: { "Content-Type": "multipart/form-data" },
			responseType: "blob",
		});
		const now = new Date();
		const ts = `${now.getFullYear()}${String(now.getMonth()+1).padStart(2,'0')}${String(now.getDate()).padStart(2,'0')}_${String(now.getHours()).padStart(2,'0')}${String(now.getMinutes()).padStart(2,'0')}${String(now.getSeconds()).padStart(2,'0')}`;
		downloadBlobResponse(
			response,
			`errores_importacion_clientes_${ts}.xlsx`,
			{ preferServerName: false },
		);
	} catch (e) {
		showError(escapeHtml(mensajeDeError(e, "Error al descargar el reporte de errores.")));
	}
};

// ── Form state ──
const showForm = ref(false);
const isEditing = ref(false);
const viewOnly = ref(false);
const saving = ref(false);

const emptyForm = () => ({
	id: null,
	code: "",
	name: "",
	documentType: "NIT",
	documentNumber: "",
	department: "",
	city: "",
	// H4 (Bloque 6): la UI trabaja con los ids de clasificador; el texto lo deriva el servidor
	departmentId: null,
	cityId: null,
	address: "",
	neighborhood: "",
	locality: null,
	creditDays: 0,
	notes: "",
	phone: "",
	phone2: "",
	email: "",
	contactName: "",
	defaultPriceListId: null,
	isActive: true,
});

const form = ref(emptyForm());

// Ruta SIEMPRE derivada de la localidad (el backend la recalcula igual)
const rutaDerivada = computed(() => {
	const l = localidades.value.find((x) => x.locality === form.value.locality);
	return l ? l.route : "—";
});

const documentTypes = [
	{ value: "NIT", text: "NIT" },
	{ value: "CC", text: "Cédula" },
	{ value: "CE", text: "C. Extranjería" },
	{ value: "TI", text: "Tarjeta Identidad" },
	{ value: "PASS", text: "Pasaporte" },
];

// Plazos de crédito fijos (decisión cliente 21/07) — el backend valida el mismo set
const creditTermOptions = [
	{ value: 0, text: "Contado" },
	{ value: 8, text: "8 días" },
	{ value: 10, text: "10 días" },
	{ value: 15, text: "15 días" },
	{ value: 30, text: "30 días" },
];

// ── Asignación de listas cliente×marca (grid del form) ──
const assignRows = ref([]);       // [{brandId, shortCode, name, priceListId, effectivePriceListId}]
const assignDirty = ref(false);
const assignGrid = ref(null);

const priceListsConNinguna = computed(() => [
	{ id: null, name: "(usar lista general)" },
	...priceLists.value,
]);

const loadAssignments = async (customerId) => {
	try {
		const r = await api().get(`/api/v1/admin/customers/${customerId}/brand-price-lists`);
		assignRows.value = r.data.rows || [];
		assignDirty.value = false;
	} catch (e) {
		console.error("Error cargando asignación de listas", e);
		assignRows.value = [];
	}
};

const saveAssignments = async (customerId) => {
	const payload = {
		defaultPriceListId: form.value.defaultPriceListId || null,
		rows: assignRows.value.map((r) => ({ brandId: r.brandId, priceListId: r.priceListId || null })),
	};
	await api().put(`/api/v1/admin/customers/${customerId}/brand-price-lists`, payload);
	assignDirty.value = false;
};

// ── Actions ──
const openNew = () => {
	form.value = emptyForm();
	assignRows.value = [];
	assignDirty.value = false;
	isEditing.value = true;
	viewOnly.value = false;
	showForm.value = true;
};

const openEdit = async (row) => {
	try {
		const r = await api().get(`/api/v1/admin/customers/${row.id}`);
		form.value = { ...emptyForm(), ...r.data };
	} catch (e) {
		form.value = { ...row };
	}
	isEditing.value = true;
	viewOnly.value = false;
	showForm.value = true;
	await loadAssignments(row.id);
};

const cancel = () => {
	showForm.value = false;
	form.value = emptyForm();
	assignRows.value = [];
};

const save = async () => {
	if (!form.value.name) {
		showError("El nombre es requerido.");
		return;
	}
	if (!form.value.locality) {
		showError("La localidad es requerida (para fuera de Bogotá use 'MUNICIPIO / OTRO').");
		return;
	}
	// Alta imposible sin listas (REGLA DURA): pre-empta el error-callejón del backend.
	if (!form.value.id && sinListas.value) {
		showError(SIN_LISTAS_MSG);
		return;
	}
	saving.value = true;
	try {
		if (form.value.id) {
			await customerStore.updateCustomer(form.value.id, payload());
			if (assignDirty.value) await saveAssignments(form.value.id);
			showForm.value = false;
			form.value = emptyForm();
		} else {
			const created = await customerStore.createCustomer(payload());
			// Recién creado: quedarse en el form para asignar listas por marca
			if (created?.id) {
				form.value.id = created.id;
				if (created.code) form.value.code = created.code; // consecutivo asignado por el servidor
				showSuccess(`Cliente creado${created.code ? ` con código ${created.code}` : ""}. La lista general cubre todas las marcas; ajuste excepciones por marca si aplica.`);
				await loadAssignments(created.id);
			} else {
				showForm.value = false;
				form.value = emptyForm();
			}
		}
		if (grid.value) grid.value.refresh();
	} catch (e) {
		const errMsg = e.response?.data?.error || "Error al guardar.";
		showError(errMsg);
	} finally {
		saving.value = false;
	}
};

const toggleActivo = async (row) => {
	try {
		const activar = !row.isActive;
		const ok = await confirmAction(`¿Confirma ${activar ? "activar" : "desactivar"} el cliente "${row.name}"?`);
		if (!ok) return;
		if (row.isActive) await customerStore.deactivateCustomer(row.id);
		else await customerStore.activateCustomer(row.id);
		if (grid.value) grid.value.refresh();
	} catch (e) {
		console.error("Error toggle activo", e);
	}
};

// H4 (Bloque 6): filtrar ciudades por el id del departamento y descartar una ciudad que ya no le pertenece
watch(() => form.value.departmentId, (deptId) => {
	if (deptId) {
		ciudadesFiltradas.value = allCiudades.value.filter(c => c.parentId === deptId);
		if (form.value.cityId && !ciudadesFiltradas.value.some(c => c.id === form.value.cityId)) form.value.cityId = null;
	} else {
		ciudadesFiltradas.value = allCiudades.value;
	}
});
// Ciudad elegida sin departamento: se toma el departamento padre
watch(() => form.value.cityId, (cityId) => {
	if (!cityId || form.value.departmentId) return;
	const c = allCiudades.value.find(x => x.id === cityId);
	if (c?.parentId) form.value.departmentId = c.parentId;
});

// El servidor resuelve por id; el texto (department/city) NO viaja para que no reviva un valor ya limpiado
const payload = () => ({ ...form.value, department: null, city: null });

onMounted(async () => {
	try {
		const dptosData = await classifierStore.fetchList({ type: "departamento", activeOnly: true });
		departamentos.value = dptosData || [];
		const ciudadesData = await classifierStore.fetchList({ type: "ciudad", activeOnly: true });
		allCiudades.value = ciudadesData || [];
		ciudadesFiltradas.value = allCiudades.value;
	} catch (e) {
		console.warn("No se pudieron cargar departamentos/ciudades desde clasificadores", e);
	}
	try {
		const loc = await api().get("/api/v1/admin/customers/localities");
		localidades.value = loc.data || [];
	} catch (e) {
		console.error("No se pudieron cargar las localidades", e);
	}
	try {
		const pl = await api().get("/api/v1/admin/price-lists/lookup");
		priceLists.value = pl.data || [];
		listsLoaded.value = true;
	} catch (e) {
		console.error("No se pudieron cargar las listas de precios", e);
	}
});
</script>

<template>
	<div class="container content">
		<!-- GRID -->
		<div class="card content" v-show="!showForm">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i class="fa-solid fa-users"></i>
					Ventas &raquo; Clientes
				</span>
				<span class="d-flex gap-2 align-items-center">
					<button type="button" class="btn btn-trans" @click.prevent="downloadTemplate" title="Descargar plantilla Excel">
						<i class="fa-solid fa-file-excel"></i>&nbsp;PLANTILLA
					</button>
					<button type="button" class="btn btn-trans" @click.prevent="triggerFileInput" :disabled="importing" title="Importar clientes desde Excel">
						<i class="fa-solid fa-file-import"></i>&nbsp;{{ importing ? 'IMPORTANDO...' : 'IMPORTAR' }}
					</button>
					<input type="file" ref="fileInput" accept=".xlsx" style="display:none" @change="onFileSelected" />
					<button type="button" class="btn btn-trans" title="Nuevo" @click.prevent="openNew">
						<i class="fa-solid fa-square-plus"></i>&nbsp;NUEVO
					</button>
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<div class="input-group mb-3" id="customer-search">
					<span class="input-group-text"><i class="fa-solid fa-magnifying-glass"></i></span>
					<input
						type="search"
						class="form-control"
						v-model="customerSearch"
						placeholder="Buscar por código, nombre, documento, ciudad, contacto o email..."
						autocomplete="off"
						@input="onSearchInput"
						@keyup.enter="onSearchInput"
					/>
					<button v-if="customerSearch" type="button" class="btn btn-outline-secondary" @click="clearSearch" title="Limpiar">
						<i class="fa-solid fa-xmark"></i>
					</button>
				</div>
				<DxDataGrid :data-source="gridDataSource" :remote-operations="true" :row-alternation-enabled="true" :show-borders="false" @initialized="onInitialized" @exporting="onExporting">
					<DxLoadPanel :enabled="false" />
					<DxSorting mode="single" />
					<DxPaging :page-size="15" />
					<DxExport :enabled="true" />
					<DxPager :visible="true" :show-info="true" :show-navigation-buttons="true" :show-page-size-selector="false" />
					<DxGrouping :auto-expand-all="true" />
					<DxGroupPanel :visible="true" :allow-sorting="true" :allow-column-dragging="true" />

					<DxColumn data-field="code" caption="Código" :width="110" sort-order="asc" :sort-index="0" />
					<DxColumn data-field="name" caption="Nombre" :min-width="240" />
					<DxColumn data-field="documentNumber" caption="NIT" :width="130" />
					<DxColumn data-field="locality" caption="Localidad" :width="140" />
					<DxColumn data-field="route" caption="Ruta" :width="110" />
					<DxColumn data-field="city" caption="Ciudad" :width="120" :visible="false" />
					<DxColumn data-field="creditDays" caption="Días crédito" :width="105" alignment="center" :allow-header-filtering="false" />
					<DxColumn data-field="defaultPriceListName" caption="Lista general" :width="140" />
					<DxColumn data-field="phone" caption="Teléfono" :width="120" :visible="false" />
					<DxColumn data-field="email" caption="Email" :width="180" :visible="false" />
					<DxColumn data-field="isActive" caption="Activo" :width="80" alignment="center" />
					<DxColumn :width="100" alignment="center" cell-template="accionesTpl" caption="Acciones" :allow-exporting="false" />
					<template #accionesTpl="{ data }">
						<span class="cmds">
							<a title="Editar" class="cmd-item color-main-600 me-2" @click.prevent="openEdit(data.data)" href="#">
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

		<!-- Import Preview -->
		<div class="card mt-3 import-preview-card" ref="previewCard" v-if="previewMode && previewResults" v-show="!showForm">
			<div class="card-header main d-flex justify-content-between align-items-center">
				<span><i class="fa-solid fa-magnifying-glass me-1"></i> Vista Previa de Importación</span>
				<button class="btn btn-sm btn-outline-secondary" @click="cancelImport"><i class="fa-solid fa-xmark"></i></button>
			</div>
			<div class="card-body">
				<div class="mb-3">
					<span class="badge bg-success me-2" style="font-size: 0.9em;">Listos: {{ previewResults.validRows }}</span>
					<span class="badge bg-danger me-2" style="font-size: 0.9em;">Errores: {{ previewResults.errorRows }}</span>
					<span class="badge bg-secondary" style="font-size: 0.9em;">Total procesados: {{ previewResults.totalProcessed }}</span>
				</div>

				<!-- Missing references warning -->
				<div v-if="hasMissingReferences()" class="alert alert-warning py-2 mb-3">
					<strong><i class="fa-solid fa-triangle-exclamation me-1"></i> Referencias no encontradas en el sistema:</strong>
					<ul class="mb-0 mt-1">
						<li v-if="previewResults.missingReferences.localities?.length">
							<strong>Localidades:</strong> {{ previewResults.missingReferences.localities.join(', ') }}
						</li>
						<li v-if="previewResults.missingReferences.priceLists?.length">
							<strong>Listas de precios:</strong> {{ previewResults.missingReferences.priceLists.join(', ') }}
						</li>
					</ul>
				</div>

				<!-- Valid customers preview -->
				<div v-if="previewResults.preview?.length" class="mb-3">
					<h6 class="fw-bold">Clientes a importar:</h6>
					<table class="table table-sm table-bordered">
						<thead class="table-light">
							<tr><th>Fila</th><th>Nombre</th><th>Documento</th><th>Localidad</th><th>Ruta</th><th>Plazo</th><th>Lista</th></tr>
						</thead>
						<tbody>
							<tr v-for="r in previewResults.preview" :key="r.row">
								<td>{{ r.row }}</td>
								<td>{{ r.name }}</td>
								<td>{{ r.documentNumber }}</td>
								<td>{{ r.locality }}</td>
								<td>{{ r.route }}</td>
								<td>{{ r.creditDays === 0 ? 'Contado' : `${r.creditDays} días` }}</td>
								<td>{{ r.priceList }}</td>
							</tr>
						</tbody>
					</table>
				</div>

				<!-- Error rows -->
				<div v-if="previewResults.errorRows > 0" class="mb-3">
					<div class="d-flex justify-content-between align-items-center mb-2">
						<h6 class="fw-bold text-danger mb-0">Filas con errores:</h6>
						<button type="button" class="btn btn-sm btn-outline-danger" @click="downloadErrorReport">
							<i class="fa-solid fa-file-excel me-1"></i>Descargar Errores ({{ previewResults.errorRows }})
						</button>
					</div>
					<table class="table table-sm table-bordered">
						<thead class="table-light">
							<tr><th>Fila</th><th>Nombre</th><th>Error</th></tr>
						</thead>
						<tbody>
							<tr v-for="r in previewResults.rows.filter(r => !r.success)" :key="r.row" class="table-danger">
								<td>{{ r.row }}</td>
								<td>{{ r.name }}</td>
								<td>{{ r.error }}</td>
							</tr>
						</tbody>
					</table>
				</div>
			</div>
			<div class="card-footer d-flex justify-content-between">
				<button class="btn btn-gray" @click="cancelImport">
					<i class="fa-solid fa-circle-xmark me-1"></i>Cancelar
				</button>
				<button class="btn btn-main" @click="confirmImport" :disabled="previewResults.validRows === 0 || importing">
					{{ importing ? 'IMPORTANDO...' : `Confirmar Importación (${previewResults.validRows} clientes)` }}
					<i class="fa-solid fa-check ms-1" v-if="!importing"></i>
				</button>
			</div>
		</div>

		<!-- Import Results (after confirmed import) -->
		<div class="card mt-3" v-if="importResults" v-show="!showForm">
			<div class="card-header d-flex justify-content-between align-items-center">
				<span><i class="fa-solid fa-file-import me-1"></i> Resultados de importación</span>
				<button class="btn btn-sm btn-outline-secondary" @click="importResults = null"><i class="fa-solid fa-xmark"></i></button>
			</div>
			<div class="card-body">
				<div class="mb-2">
					<span class="badge bg-success me-2">Creados: {{ importResults.created }}</span>
					<span class="badge bg-danger me-2">Errores: {{ importResults.failed }}</span>
					<span class="badge bg-secondary">Total procesados: {{ importResults.totalProcessed }}</span>
				</div>
				<table v-if="importResults.rows?.length" class="table table-sm table-bordered">
					<thead>
						<tr><th>Fila</th><th>Código</th><th>Nombre</th><th>Estado</th><th>Error</th></tr>
					</thead>
					<tbody>
						<tr v-for="r in importResults.rows" :key="r.row" :class="r.success ? '' : 'table-danger'">
							<td>{{ r.row }}</td>
							<td>{{ r.code }}</td>
							<td>{{ r.name }}</td>
							<td><span :class="r.success ? 'text-success' : 'text-danger'">{{ r.success ? 'OK' : 'Error' }}</span></td>
							<td>{{ r.error || '' }}</td>
						</tr>
					</tbody>
				</table>
			</div>
		</div>

		<!-- FORM -->
		<div class="card data" v-if="showForm">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i class="fa-solid fa-users"></i>
					Ventas &raquo; Clientes &raquo; {{ form.id ? (viewOnly ? 'Ver' : 'Editar') : 'Nuevo' }} Cliente
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<!-- Estado "cero listas": alta bloqueada con mensaje accionable -->
				<div v-if="!form.id && sinListas" class="alert alert-warning">
					<i class="fa-solid fa-triangle-exclamation me-1"></i>{{ SIN_LISTAS_MSG }}
				</div>
				<div class="row g-3 mb-3">
					<div class="col-md-3">
						<label class="form-label fw-bold">Código</label>
						<!-- HOTFIX 21/07: el consecutivo lo asigna el servidor al guardar -->
						<DxTextBox v-model="form.code" :disabled="true" :placeholder="form.id ? '' : '(automático)'" />
					</div>
					<div class="col-md-5">
						<label class="form-label fw-bold">Nombre *</label>
						<DxTextBox v-model="form.name" :disabled="viewOnly" placeholder="Nombre del cliente" />
					</div>
					<div class="col-md-4">
						<label class="form-label">Contacto</label>
						<DxTextBox v-model="form.contactName" :disabled="viewOnly" placeholder="Nombre de contacto" />
					</div>
				</div>
				<div class="row g-3 mb-3">
					<div class="col-md-3">
						<label class="form-label">Tipo Documento</label>
						<DxSelectBox v-model="form.documentType" :data-source="documentTypes" display-expr="text" value-expr="value" :disabled="viewOnly" />
					</div>
					<div class="col-md-3">
						<label class="form-label">NIT / Documento</label>
						<DxTextBox v-model="form.documentNumber" :disabled="viewOnly" />
					</div>
					<div class="col-md-3">
						<label class="form-label">Departamento</label>
						<DxSelectBox v-model="form.departmentId" :data-source="departamentos" display-expr="name" value-expr="id" :disabled="viewOnly" :search-enabled="true" search-expr="name" :show-clear-button="true" placeholder="Seleccione..." />
					</div>
					<div class="col-md-3">
						<label class="form-label">Ciudad</label>
						<DxSelectBox v-model="form.cityId" :data-source="ciudadesFiltradas" display-expr="name" value-expr="id" :disabled="viewOnly" :search-enabled="true" search-expr="name" :show-clear-button="true" placeholder="Seleccione..." />
					</div>
				</div>
				<div class="row g-3 mb-3">
					<div class="col-md-4">
						<label class="form-label">Dirección</label>
						<DxTextBox v-model="form.address" :disabled="viewOnly" />
					</div>
					<div class="col-md-2">
						<label class="form-label">Barrio</label>
						<DxTextBox v-model="form.neighborhood" :disabled="viewOnly" />
					</div>
					<div class="col-md-3">
						<label class="form-label fw-bold">Localidad (Bogotá) *</label>
						<DxSelectBox
							v-model="form.locality"
							:data-source="localidades"
							display-expr="locality"
							value-expr="locality"
							:disabled="viewOnly"
							:search-enabled="true"
							search-expr="locality"
							placeholder="Seleccione localidad..."
							:element-attr="{ id: 'cli-localidad' }"
						/>
						<small class="text-muted">Fuera de Bogotá: MUNICIPIO / OTRO</small>
					</div>
					<div class="col-md-3">
						<label class="form-label">Ruta de despacho</label>
						<input type="text" class="form-control" :value="rutaDerivada" disabled id="cli-ruta" />
						<small class="text-muted">Derivada de la localidad</small>
					</div>
				</div>
				<div class="row g-3 mb-3">
					<div class="col-md-3">
						<label class="form-label">Teléfono 1</label>
						<DxTextBox v-model="form.phone" :disabled="viewOnly" />
					</div>
					<div class="col-md-3">
						<label class="form-label">Teléfono 2</label>
						<DxTextBox v-model="form.phone2" :disabled="viewOnly" />
					</div>
					<div class="col-md-4">
						<label class="form-label">Email</label>
						<DxTextBox v-model="form.email" :disabled="viewOnly" />
					</div>
					<div class="col-md-2">
						<label class="form-label">Plazo de crédito</label>
						<!-- HOTFIX 21/07: plazos fijos, no número libre -->
						<DxSelectBox v-model="form.creditDays" :data-source="creditTermOptions" display-expr="text" value-expr="value" :disabled="viewOnly" />
					</div>
				</div>
				<div class="row g-3 mb-3">
					<div class="col-md-9">
						<label class="form-label">Observaciones</label>
						<DxTextArea v-model="form.notes" :height="60" :disabled="viewOnly" />
					</div>
					<div class="col-md-3">
						<label class="form-label">Activo</label>
						<DxSelectBox v-model="form.isActive" :data-source="[{ value: true, text: 'Sí' }, { value: false, text: 'No' }]" display-expr="text" value-expr="value" :disabled="viewOnly" />
					</div>
				</div>

				<!-- Listas de precios: general (un clic cubre todas las marcas) + excepciones por marca -->
				<div class="mt-3 p-3 border rounded bg-light">
					<h6 class="fw-bold mb-2">
						<i class="fa-solid fa-tags me-1"></i> Listas de precios del cliente
						<small class="text-muted ms-2 fw-normal">sin lista efectiva no hay precio (regla del 16/07)</small>
					</h6>
					<div class="row g-3 mb-2">
						<div class="col-md-5">
							<label class="form-label fw-bold">Lista general (todas las marcas) *</label>
							<DxSelectBox
								v-model="form.defaultPriceListId"
								:data-source="priceLists"
								display-expr="name"
								value-expr="id"
								:disabled="viewOnly"
								:show-clear-button="true"
								placeholder="Seleccione la lista general..."
								:element-attr="{ id: 'cli-lista-general' }"
								@value-changed="assignDirty = true"
							/>
							<small class="text-muted">Un clic aquí cubre todas las marcas; abajo puede sobrescribir por marca.</small>
						</div>
					</div>
					<div v-if="form.id">
						<DxDataGrid
							id="grid-cliente-marcas"
							:data-source="assignRows"
							key-expr="brandId"
							:show-borders="false"
							:row-alternation-enabled="true"
							@initialized="(e) => (assignGrid = e.component)"
							@row-updated="assignDirty = true"
						>
							<DxEditing mode="cell" :allow-updating="!viewOnly" />
							<DxPaging :enabled="false" />
							<DxColumn data-field="shortCode" caption="Código" :width="90" :allow-editing="false" />
							<DxColumn data-field="name" caption="Marca" :allow-editing="false" />
							<DxColumn
								data-field="priceListId"
								caption="Lista para esta marca"
								:width="260"
								:lookup="{
									dataSource: priceListsConNinguna,
									displayExpr: 'name',
									valueExpr: 'id',
									allowClearing: true,
								}"
							/>
						</DxDataGrid>
						<small class="text-muted">Vacío = usa la lista general del cliente.</small>
					</div>
					<div v-else class="text-muted">
						<i class="fa-solid fa-circle-info"></i>
						Guarde el cliente para ajustar excepciones por marca (la lista general ya cubre todas).
					</div>
				</div>
			</div>
			<div class="card-footer">
				<div class="d-flex justify-content-between align-items-center">
					<a class="btn btn-gray" @click.prevent="cancel"><i class="fa-solid fa-circle-xmark"></i>&nbsp;&nbsp;CANCELAR</a>
					<a v-if="!viewOnly" class="btn btn-main" @click.prevent="save" :class="{ disabled: saving }">
						{{ saving ? 'GUARDANDO...' : 'GUARDAR' }}&nbsp;&nbsp;<i class="fa-solid fa-floppy-disk"></i>
					</a>
				</div>
			</div>
		</div>
	</div>
</template>

<style scoped>
/* Oct 2026: mismo margen que la vista previa de Existencias (inventoryStock.vue): al bajar sola, la
   deja debajo del menú superior. En escritorio (>= 992 px) el menú queda fijo al bajar: ~153 px
   (stickyHeaderContainerHeight 150 en header.vue + bordes) y hasta ~170 px entre 992 y 1024 px;
   180 px deja aire. Por debajo de 992 px el menú no queda fijo. */
.import-preview-card {
	scroll-margin-top: 180px;
}
@media (max-width: 991.98px) {
	.import-preview-card {
		scroll-margin-top: 12px;
	}
}
</style>
