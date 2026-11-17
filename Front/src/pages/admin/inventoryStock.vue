<script setup>
import { computed, nextTick, ref } from "vue";
import { celdaFecha, celdaFechaHora, diaColombia, formatFecha, formatFechaHora, inicioDiaZ, finDiaExclusivoZ, hoyColombia, primerDiaMesColombia, fechaArchivoColombia } from "@/utils/fechas";
import {
	DxColumn,
	DxDataGrid,
	DxEditing,
	DxExport,
	DxFilterRow,
	DxHeaderFilter,
	DxPager,
	DxPaging,
} from "devextreme-vue/data-grid";
import { DxPopup } from "devextreme-vue/popup";
import { DxSelectBox } from "devextreme-vue/select-box";
import { exportGridToExcel } from "@/utils/exportGrid";
import api from "@/utils/api";
import { buildDxCustomStore } from "@/utils/dx";
import { confirmAction, showDownloadOk, showError, showSuccess, showWarning } from "@/utils/confirm";
import downloadBlobResponse from "@/utils/download";
import { escapeHtml, LIMITE_ARCHIVO_BYTES, MENSAJE_ARCHIVO_GRANDE, mensajeDeError, sinRespuesta } from "@/utils/errores";

// ── Grid data source con edición en línea de Stock mín/máx (guardado por fila) ──
let gridInstance = null;

// ── Consulta rápida (Bloque 3, sep 2026): un solo campo filtra en vivo por
// código, nombre o marca del lado del servidor (stock/dx?search=), con debounce
// de 300 ms — mismo patrón ?search= de la grid de clientes. ──
const stockSearch = ref("");
let searchDebounce = null;
const onSearchInput = () => {
	if (searchDebounce) clearTimeout(searchDebounce);
	searchDebounce = setTimeout(() => { if (gridInstance) gridInstance.refresh(); }, 300);
};
const clearSearch = () => {
	stockSearch.value = "";
	if (searchDebounce) clearTimeout(searchDebounce);
	if (gridInstance) gridInstance.refresh();
};

const gridDataSource = buildDxCustomStore({
	endpoint: "/api/v1/admin/inventory-movements/stock/dx",
	key: "id",
	extraParams: () => ({ search: stockSearch.value?.trim() || undefined }),
	update: (key, values) =>
		api()
			.put(`/api/v1/admin/inventory-movements/stock/${key}/limits`, {
				minStock: Number(values.minStock) || 0,
				maxStock: Number(values.maxStock) || 0,
			})
			.then((r) => r.data),
});

// ── R14 (oct 2026): existencias a una FECHA DE CORTE ──
// Se reconstruyen sumando el libro de movimientos. Es una consulta histórica: no se
// edita nada y no se importa nada mientras esté activa.
// Si la fecha es anterior al primer movimiento, el servidor responde 400 con el motivo
// y la grid lo pinta en su fila de error (buildDxCustomStore ya traduce el mensaje).
const aFecha = ref(false);
const fechaCorte = ref(diaColombia(new Date())); // AAAA-MM-DD: lo que espera <input type="date">
const dataSourceAFecha = buildDxCustomStore({
	endpoint: "/api/v1/admin/inventory-movements/stock/as-of/dx",
	key: "id",
	extraParams: () => ({
		date: fechaCorte.value || undefined,
		search: stockSearch.value?.trim() || undefined,
	}),
});
const origenDatos = computed(() => (aFecha.value ? dataSourceAFecha : gridDataSource));

const consultarAFecha = () => { if (gridInstance) gridInstance.refresh(); };
const volverAHoy = () => {
	aFecha.value = false;
	if (gridInstance) gridInstance.refresh();
};

// Las dos columnas de abajo usan calculate-cell-value y NO customize-text: customizeText
// solo recibe el valor de la celda, no la fila, y hace falta mirar sinRegistro. Además
// calculate-cell-value sí se aplica al exportar, que es lo que pidió el cliente (las
// plantillas de celda no: eso ya mordió en Existencias con "Unidad base").

/**
 * Cantidad al corte. Un producto cuyo primer movimiento es POSTERIOR al corte no tenía
 * cero ese día: todavía no estaba en el libro. Un 0 haría creer que estaba agotado, así
 * que la celda queda vacía y la columna de al lado explica por qué. Se devuelve número
 * (no texto) para que el Excel siga siendo sumable.
 */
const cantidadAFecha = (fila) => (fila?.sinRegistro ? null : fila?.quantity ?? null);

/** Por qué no hay número: "Sin registro — cargado el 14/10/2026". */
const notaAFecha = (fila) => {
	if (!fila?.sinRegistro) return "";
	return fila.firstMovementDate
		? `Sin registro — cargado el ${formatFecha(fila.firstMovementDate)}`
		: "Sin registro — sin movimientos";
};

const onGridInitialized = (e) => { gridInstance = e.component; };

// ── Excel Import / Template (extrapolado de Productos): carga inicial de
// existencias. La "Cantidad" del archivo es la cantidad OBJETIVO por bodega +
// producto + presentación; el servidor calcula la diferencia contra el stock
// actual y genera un ajuste de inventario (no reemplaza compras ni ventas). ──
const fileInput = ref(null);
const importing = ref(false);
const importResults = ref(null);
const previewMode = ref(false);
const previewResults = ref(null);
const pendingFile = ref(null);
// Oct 2026: la vista previa sale debajo de la tabla de Existencias y no se veía. Al llegar,
// la página baja sola hasta ella. La tarjeta lleva scroll-margin-top (ver <style>) para no
// quedar tapada por el menú superior, que en escritorio se queda fijo al bajar.
const previewCard = ref(null);
const scrollToPreview = async () => {
	await nextTick(); // espera a que la tarjeta (v-if) exista en la página
	previewCard.value?.scrollIntoView({ behavior: "smooth", block: "start" });
};

// ── Modo de importación (sep 2026). Antes de elegir el archivo el usuario decide,
// sin preselección, cómo se interpreta la Cantidad del archivo:
//   target → cantidad FINAL (conteo físico): se ajusta la diferencia, puede restar.
//   add    → se SUMA a lo existente (carga inicial / entrada): nunca resta.
// El modo viaja a preview, confirmación y reporte de errores (?mode=). ──
const IMPORT_MODES = {
	target: {
		label: "Ajustar a cantidad final (conteo físico)",
		lines: ["La cantidad del archivo reemplaza el stock actual.", "El sistema calcula la diferencia y ajusta — puede restar."],
		short: "Ajustar a cantidad final",
	},
	add: {
		label: "Sumar a lo existente (carga inicial o entrada)",
		lines: ["La cantidad del archivo se suma al stock actual.", "Nunca resta."],
		short: "Sumar a lo existente",
	},
};
const importMode = ref(null);
const modeModalVisible = ref(false);

const openModeModal = () => {
	importMode.value = null;
	modeModalVisible.value = true;
};
const closeModeModal = () => {
	modeModalVisible.value = false;
};
const continueWithMode = () => {
	if (!importMode.value) return;
	modeModalVisible.value = false;
	fileInput.value?.click();
};
const importModeLabel = (mode) => IMPORT_MODES[mode]?.short || mode;
// Oct 2026: Confirmar y Descargar Errores usan el modo con el que se armó la vista previa que está en
// pantalla (lo devuelve el API), no el último elegido en el modal. Volver a pulsar IMPORTAR con la vista
// previa abierta reinicia ese modo (o lo cambia, si luego se cancela el diálogo de archivo) y la carga
// salía en un modo distinto del que mostraba la vista previa: Sumar en vez de Ajustar, o al revés.
const previewImportMode = () => previewResults.value?.importMode || importMode.value || "target";

// ── Plantilla por marca (Bloque 2, sep 2026): PLANTILLA abre un modal con el
// selector de marca (obligatorio) y descarga solo los productos de esa marca.
// El import no cambia: acepta el archivo venga de la marca que venga. ──
const templateModalVisible = ref(false);
const templateBrandId = ref(null);
const templateBrands = ref([]);
const loadingBrands = ref(false);
const downloadingTemplate = ref(false);

const openTemplateModal = async () => {
	templateBrandId.value = null;
	templateModalVisible.value = true;
	if (templateBrands.value.length) return;
	loadingBrands.value = true;
	try {
		// Marcas activas con productos (lookup liviano de BrandsAdmin.List, mismo que Consulta de precios)
		const r = await api({ hideErrors: true }).get("/api/v1/admin/Brands", { params: { activeOnly: true, withProductsOnly: true } });
		templateBrands.value = r.data?.items || r.data || [];
	} catch (e) {
		showError(escapeHtml(mensajeDeError(e, "No se pudieron cargar las marcas.")));
	} finally {
		loadingBrands.value = false;
	}
};

const closeTemplateModal = () => {
	templateModalVisible.value = false;
};

const downloadTemplate = async () => {
	// Oct 2026: el botón ya no se deshabilita sin marca. Si el usuario ESCRIBE la marca
	// y no la elige de la lista, DevExtreme borra el texto al salir del campo y antes el
	// botón quedaba gris sin explicación; ahora se le dice qué hacer.
	if (!templateBrandId.value) {
		showWarning("Seleccione la marca de la lista.");
		return;
	}
	downloadingTemplate.value = true;
	try {
		// hideErrors: el aviso lo da esta pantalla (uno solo, con el motivo del servidor)
		const response = await api({ hideErrors: true }).get("/api/v1/admin/inventory-movements/stock/template", {
			params: { brandId: templateBrandId.value },
			responseType: "blob",
		});
		// El servidor nombra el archivo existencias_{Marca}_{yyyyMMdd}.xlsx (Content-Disposition)
		const fileName = downloadBlobResponse(response, "plantilla_existencias.xlsx");
		templateModalVisible.value = false;
		showDownloadOk(fileName);
	} catch (e) {
		// api.js ya convirtió el cuerpo blob al JSON del servidor
		showError(escapeHtml(mensajeDeError(e, "Error al descargar la plantilla.")));
	} finally {
		downloadingTemplate.value = false;
	}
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
	if (!importMode.value) {
		showWarning("Seleccione primero el modo de importación.");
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
		const response = await api({ hideErrors: true }).post(`/api/v1/admin/inventory-movements/stock/import?preview=true&mode=${importMode.value}`, formData, {
			headers: { "Content-Type": "multipart/form-data" },
		});
		previewResults.value = response.data;
		pendingFile.value = file;
		previewMode.value = true;
		showOnlyDecreases.value = false;
		scrollToPreview(); // sin await: el finally libera el botón IMPORTAR de una vez
	} catch (e) {
		showError(escapeHtml(mensajeDeError(e, "Error al procesar el archivo.")));
	} finally {
		importing.value = false;
		fileInput.value.value = "";
	}
};

// ── Bloque 2: advertencia en el momento de la decisión. En modo target con al menos
// una fila que resta, la alerta va DENTRO de la vista previa; el botón filtra la
// tabla a esas filas. En modo add nunca aparece (no puede haber restas). ──
const showOnlyDecreases = ref(false);
const previewIsTarget = computed(() => (previewResults.value?.importMode || "target") === "target");
const previewDecreases = computed(() => previewResults.value?.decreases || 0);
const previewTotalDecrease = computed(() => previewResults.value?.totalDecrease || 0);
const showDecreaseWarning = computed(() => previewIsTarget.value && previewDecreases.value > 0);
const visiblePreviewRows = computed(() => {
	const rows = previewResults.value?.preview || [];
	return showOnlyDecreases.value ? rows.filter((r) => r.delta < 0) : rows;
});
const toggleOnlyDecreases = () => { showOnlyDecreases.value = !showOnlyDecreases.value; };
const fmtUnits = (n) => Number(n || 0).toLocaleString("es-CO", { maximumFractionDigits: 2 });

// Texto del botón de confirmar: dice el EFECTO, no solo la cantidad.
const confirmLabel = computed(() => {
	const p = previewResults.value;
	if (!p) return "Confirmar";
	const parts = [];
	if (p.increases) parts.push(`+${p.increases} suben`);
	if (p.decreases) parts.push(`${p.decreases} bajan`);
	if (p.unchanged) parts.push(`${p.unchanged} sin cambio`);
	const noun = previewIsTarget.value ? "ajustes" : "entradas";
	return `Confirmar (${p.validRows} ${noun}${parts.length ? ": " + parts.join(", ") : ""})`;
});

const hasMissingReferences = () => {
	if (!previewResults.value?.missingReferences) return false;
	const mr = previewResults.value.missingReferences;
	return mr.warehouses?.length > 0 || mr.products?.length > 0 || mr.presentations?.length > 0;
};

const confirmImport = async () => {
	if (!pendingFile.value) return;

	const mode = previewImportMode();
	const effect = mode === "add"
		? "Se generará una <b>entrada</b> de inventario que <b>suma</b> las cantidades del archivo al stock actual."
		: `Se generará un ajuste de inventario con la diferencia contra el stock actual${previewResults.value.decreases > 0 ? ` (<b class="text-danger">${previewResults.value.decreases} fila(s) RESTAN unidades</b>)` : ""}.`;
	const ok = await confirmAction(`¿Confirmar la carga de existencias para <b>${previewResults.value.validRows}</b> fila(s) en modo <b>${importModeLabel(mode)}</b>?<br><br>${effect}`);
	if (!ok) return;

	importing.value = true;
	try {
		const formData = new FormData();
		formData.append("file", pendingFile.value);
		const response = await api({ hideErrors: true }).post(`/api/v1/admin/inventory-movements/stock/import?mode=${mode}`, formData, {
			headers: { "Content-Type": "multipart/form-data" },
		});
		importResults.value = response.data;
		previewMode.value = false;
		previewResults.value = null;
		pendingFile.value = null;
		if (response.data.created > 0) {
			showSuccess(`Se ajustaron <b>${response.data.created}</b> línea(s) de existencias exitosamente.${response.data.failed > 0 ? ` <b>${response.data.failed}</b> fila(s) con errores.` : ""}`, "Carga completa");
			if (gridInstance) gridInstance.refresh();
		} else if (response.data.failed > 0) {
			showWarning(`No se cargó ninguna línea. <b>${response.data.failed}</b> fila(s) con errores.<br><br>Revise los detalles abajo.`, "Carga con errores");
		} else {
			showWarning("El archivo no generó cambios (sin filas o cantidades ya coincidentes).", "Sin cambios");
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
		const response = await api({ hideErrors: true }).post(`/api/v1/admin/inventory-movements/stock/import?preview=true&format=excel&mode=${previewImportMode()}`, formData, {
			headers: { "Content-Type": "multipart/form-data" },
			responseType: "blob",
		});
		const now = new Date();
		const ts = `${now.getFullYear()}${String(now.getMonth()+1).padStart(2,'0')}${String(now.getDate()).padStart(2,'0')}_${String(now.getHours()).padStart(2,'0')}${String(now.getMinutes()).padStart(2,'0')}${String(now.getSeconds()).padStart(2,'0')}`;
		downloadBlobResponse(
			response,
			`errores_importacion_existencias_${ts}.xlsx`,
			{ preferServerName: false },
		);
	} catch (e) {
		showError(escapeHtml(mensajeDeError(e, "Error al descargar el reporte de errores.")));
	}
};

// El endpoint de límites exige min Y máx: al editar una sola celda, completamos
// la otra con el valor vigente de la fila.
const onRowUpdating = (e) => {
	e.newData = {
		minStock: e.newData.minStock ?? e.oldData.minStock,
		maxStock: e.newData.maxStock ?? e.oldData.maxStock,
	};
};

// Tras guardar, refrescamos para recomputar el mínimo efectivo y el coloreado.
const onRowUpdated = () => { if (gridInstance) gridInstance.refresh(); };

const onExporting = (e) =>
	aFecha.value
		? exportGridToExcel(e, {
			// El nombre lleva la fecha DEL CORTE, no la de hoy: es lo que identifica al archivo.
			sheetName: "Existencias a la fecha",
			fileName: `existencias_al_${String(fechaCorte.value).replace(/-/g, "")}.xlsx`,
			numberFields: ["quantity", "currentQuantity"],
			extraColumns: [{ dataField: "productoEliminado", header: "Producto eliminado", width: 20, value: (f) => (f.productoEliminado ? "SI" : "") }],
		})
		: exportGridToExcel(e, {
			sheetName: "Existencias",
			fileName: `existencias_${fechaArchivoColombia()}.xlsx`,
			numberFields: ["quantity", "minStock", "maxStock"],
			extraColumns: [{ dataField: "productoEliminado", header: "Producto eliminado", width: 20, value: (f) => (f.productoEliminado ? "SI" : "") }],
		});

// ── Grid helpers ──

// La plantilla de celda no se aplica al exportar: sin esto, "Unidad base" salía en blanco
// en el Excel donde la pantalla sí lo muestra.
const presentacionTexto = (cellInfo) => cellInfo.value || "Unidad base";

const formatNum = (cellInfo) => {
	if (cellInfo.value === null || cellInfo.value === undefined) return "";
	return Number(cellInfo.value).toLocaleString("es-CO", { minimumFractionDigits: 0, maximumFractionDigits: 0 });
};

// Rojo: stock negativo o cantidad <= mínimo (Bloque 3). Azul: por encima del máximo.
// El mínimo es el EFECTIVO (el de la fila o, si está en 0, el por defecto de la bodega).
const rowClass = (e) => {
	if (e.rowType === "data" && e.data) {
		const qty = e.data.quantity;
		const effMin = e.data.effectiveMinStock || 0;
		const effMax = e.data.effectiveMaxStock || 0;
		if (qty < 0) e.rowElement.classList.add("row-negative-stock");
		else if (effMin > 0 && qty <= effMin) e.rowElement.classList.add("row-low-stock");
		else if (effMax > 0 && qty > effMax) e.rowElement.classList.add("row-over-stock");
		// Producto borrado que conserva stock: antes la fila no se mostraba y esas unidades
		// quedaban fuera de todos los reportes aunque siguieran en la bodega (oct 2026).
		if (e.data.productoEliminado) e.rowElement.classList.add("row-producto-eliminado");
	}
};
// 2026-09-18 (H6): formateo único en hora Colombia — ver src/utils/fechas.js
const formatDate = formatFechaHora;
</script>

<template>
	<div class="container content">
		<div class="card data" id="inventory-stock">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i class="fa-solid fa-cubes"></i>
					Inventario &raquo; Existencias
				</span>
				<span class="d-flex gap-2 align-items-center">
					<button type="button" class="btn btn-trans" @click.prevent="openTemplateModal" title="Descargar plantilla Excel de una marca">
						<i class="fa-solid fa-file-excel"></i>&nbsp;PLANTILLA
					</button>
					<button type="button" class="btn btn-trans" @click.prevent="openModeModal" :disabled="importing" title="Cargar existencias desde Excel">
						<i class="fa-solid fa-file-import"></i>&nbsp;{{ importing ? 'IMPORTANDO...' : 'IMPORTAR' }}
					</button>
					<input type="file" ref="fileInput" accept=".xlsx" style="display:none" @change="onFileSelected" />
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<p class="text-muted small mb-2">
					Stock actual por producto y bodega. <strong>Mínimo y máximo son editables</strong> por celda y se guardan
					por fila; lo que esté por debajo del mínimo aparece en <strong>Compras &raquo; Sugerido de compra</strong>.
					Para una carga masiva: <strong>PLANTILLA</strong> (por marca) y luego <strong>IMPORTAR</strong>, donde
					elegirá si las cantidades del archivo <em>reemplazan</em> o <em>se suman</em> al stock actual.
				</p>

				<div class="input-group mb-3" id="stock-search">
					<span class="input-group-text"><i class="fa-solid fa-magnifying-glass"></i></span>
					<input
						type="search"
						class="form-control"
						v-model="stockSearch"
						placeholder="Buscar por código, nombre o marca..."
						autocomplete="off"
						@input="onSearchInput"
						@keyup.enter="onSearchInput"
					/>
					<button v-if="stockSearch" type="button" class="btn btn-outline-secondary" @click="clearSearch" title="Limpiar">
						<i class="fa-solid fa-xmark"></i>
					</button>
				</div>

				<!-- R14: consulta histórica. Es otra pregunta ("¿qué había el día X?"), así que se
				     activa aparte y mientras esté puesta no se edita nada. -->
				<div class="border rounded p-2 mb-3 bg-light" id="stock-a-fecha">
					<div class="d-flex flex-wrap gap-2 align-items-center">
						<div class="form-check mb-0">
							<input class="form-check-input" type="checkbox" id="stock-modo-fecha" v-model="aFecha" @change="consultarAFecha" />
							<label class="form-check-label fw-bold" for="stock-modo-fecha">Ver existencias a una fecha</label>
						</div>
						<template v-if="aFecha">
							<input type="date" class="form-control form-control-sm" style="width: 11rem" v-model="fechaCorte" id="stock-fecha-corte" />
							<button type="button" class="btn btn-sm btn-main" @click.prevent="consultarAFecha">CONSULTAR</button>
							<button type="button" class="btn btn-sm btn-outline-secondary" @click.prevent="volverAHoy">Volver a hoy</button>
						</template>
					</div>
					<small v-if="aFecha" class="text-muted d-block mt-2">
						Saldo al cierre del día elegido, en hora Colombia, reconstruido con el libro de movimientos.
						Los productos que todavía no estaban en el libro ese día dicen <strong>Sin registro</strong> y la
						fecha en que se cargaron — no es lo mismo que tener cero. Mínimo y máximo no se editan aquí.
					</small>
				</div>

				<DxDataGrid
					:data-source="origenDatos"
					:remote-operations="true"
					:row-alternation-enabled="true"
					:show-borders="false"
					:word-wrap-enabled="true"
					key-expr="id"
					@initialized="onGridInitialized"
					@row-prepared="rowClass"
					@row-updating="onRowUpdating"
					@row-updated="onRowUpdated"
					@exporting="onExporting"
				>
					<DxEditing :allow-updating="!aFecha" mode="cell" :use-icons="true" />
					<DxExport :enabled="true" />
					<DxFilterRow :visible="true" />
					<DxHeaderFilter :visible="true" />
					<DxPaging :page-size="20" />
					<DxPager
						:visible="true"
						:show-info="true"
						:show-navigation-buttons="true"
						:show-page-size-selector="true"
						:allowed-page-sizes="[20, 50, 100]"
						info-text="{2} registros (p&aacute;gina {0} de {1})"
					/>

					<DxColumn data-field="productCode" caption="C&oacute;digo" :width="115" :allow-editing="false" />
					<DxColumn data-field="productName" caption="Producto" :min-width="180" :allow-editing="false" cell-template="productoTpl" />
					<template #productoTpl="{ data }">
						{{ data.data.productName }}
						<span v-if="data.data.productoEliminado" class="badge bg-secondary ms-1" title="El producto o la presentación están eliminados, pero esta existencia sigue registrada en la bodega">eliminado</span>
					</template>
					<DxColumn data-field="brandName" caption="Marca" :width="130" :allow-editing="false" />
					<DxColumn data-field="presentationName" caption="Presentaci&oacute;n" :width="150" :allow-editing="false" cell-template="presentationTpl" :customize-text="presentacionTexto" />
					<template #presentationTpl="{ data }">
						{{ data.data.presentationName || "Unidad base" }}
					</template>
					<DxColumn data-field="warehouseName" caption="Bodega" :width="150" :allow-editing="false" />
					<!-- Hoy -->
					<DxColumn v-if="!aFecha" data-field="quantity" caption="Cantidad" :width="105" alignment="right" :allow-editing="false" :customize-text="formatNum" />
					<DxColumn v-if="!aFecha" data-field="minStock" caption="M&iacute;nimo (editable)" :width="140" alignment="right" data-type="number" :allow-editing="true" />
					<DxColumn v-if="!aFecha" data-field="maxStock" caption="M&aacute;ximo (editable)" :width="140" alignment="right" data-type="number" :allow-editing="true" />
					<DxColumn v-if="!aFecha" data-field="lastUpdated" caption="&Uacute;lt. Actualizaci&oacute;n" :width="150" :allow-editing="false" cell-template="dateTpl" />

					<!-- A una fecha. La cantidad queda VACÍA (no 0) cuando el producto todavía no
					     estaba en el libro, y la columna de al lado dice desde cuándo lo está. -->
					<DxColumn v-if="aFecha" data-field="quantity" caption="Cantidad al corte" :width="130" alignment="right"
						data-type="number" :allow-editing="false" :calculate-cell-value="cantidadAFecha" :customize-text="formatNum" />
					<DxColumn v-if="aFecha" data-field="sinRegistro" caption="Observaci&oacute;n" :min-width="230"
						:allow-editing="false" :allow-sorting="false" :calculate-cell-value="notaAFecha" />
					<DxColumn v-if="aFecha" data-field="currentQuantity" caption="Cantidad hoy" :width="115" alignment="right"
						data-type="number" :allow-editing="false" :customize-text="formatNum" />
					<template #dateTpl="{ data }">
						{{ formatDate(data.data.lastUpdated) }}
					</template>
				</DxDataGrid>
			</div>
		</div>

		<!-- Plantilla por marca -->
		<DxPopup
			:visible="templateModalVisible"
			title="Plantilla de existencias"
			width="460"
			height="auto"
			:show-close-button="true"
			@update:visible="closeTemplateModal"
		>
			<div class="p-3" id="stock-template-modal">
				<p class="text-muted small mb-3">
					Seleccione la marca: la plantilla saldrá solo con los productos y presentaciones de esa marca.
				</p>
				<label class="form-label">Marca *</label>
				<DxSelectBox
					v-model:value="templateBrandId"
					:data-source="templateBrands"
					display-expr="name"
					value-expr="id"
					:search-enabled="true"
					search-expr="name"
					:show-clear-button="true"
					:disabled="loadingBrands"
					:placeholder="loadingBrands ? 'Cargando marcas...' : 'Seleccione una marca...'"
				/>
				<div v-if="!loadingBrands && templateBrands.length === 0" class="text-warning small mt-2">
					No hay marcas activas con productos.
				</div>
			</div>
			<div class="template-modal-footer">
				<button type="button" class="btn btn-secondary" @click="closeTemplateModal" :disabled="downloadingTemplate">
					Cancelar
				</button>
				<button type="button" class="btn btn-primary" @click="downloadTemplate" :disabled="downloadingTemplate">
					<i class="fa-solid fa-file-excel me-1"></i>{{ downloadingTemplate ? "Generando..." : "Descargar" }}
				</button>
			</div>
		</DxPopup>

		<!-- Modo de importación: decisión consciente antes de elegir el archivo -->
		<DxPopup
			:visible="modeModalVisible"
			title="¿Cómo se debe interpretar la Cantidad del archivo?"
			width="560"
			height="auto"
			:show-close-button="true"
			@update:visible="closeModeModal"
		>
			<div class="p-3" id="stock-import-mode-modal">
				<label
					v-for="(m, key) in IMPORT_MODES"
					:key="key"
					class="import-mode-option"
					:class="{ selected: importMode === key }"
				>
					<input type="radio" class="form-check-input mt-1" name="stock-import-mode" :value="key" v-model="importMode" />
					<span class="import-mode-text">
						<strong>{{ m.label }}</strong>
						<span v-for="(l, i) in m.lines" :key="i" class="d-block text-muted small">{{ l }}</span>
					</span>
				</label>
			</div>
			<div class="template-modal-footer">
				<button type="button" class="btn btn-secondary" @click="closeModeModal">Cancelar</button>
				<button type="button" class="btn btn-primary" @click="continueWithMode" :disabled="!importMode">
					<i class="fa-solid fa-file-import me-1"></i>Continuar y elegir archivo
				</button>
			</div>
		</DxPopup>

		<!-- Import Preview -->
		<div class="card mt-3 import-preview-card" id="stock-import-preview" ref="previewCard" v-if="previewMode && previewResults">
			<div class="card-header main d-flex justify-content-between align-items-center">
				<span>
					<i class="fa-solid fa-magnifying-glass me-1"></i> Vista Previa de Carga de Existencias
					<span class="badge ms-2" :class="previewIsTarget ? 'bg-warning text-dark' : 'bg-info text-dark'">
						Modo: {{ importModeLabel(previewResults.importMode || "target") }}
					</span>
				</span>
				<button class="btn btn-sm btn-outline-secondary" @click="cancelImport"><i class="fa-solid fa-xmark"></i></button>
			</div>
			<div class="card-body">
				<!-- Bloque 2: la advertencia en el momento de la decisión (solo target con restas) -->
				<div v-if="showDecreaseWarning" class="alert alert-danger decrease-warning mb-3" id="stock-decrease-warning">
					<div class="fw-bold fs-6 mb-2">
						<i class="fa-solid fa-triangle-exclamation me-1"></i>
						Esta importación va a RESTAR unidades del inventario
					</div>
					<p class="mb-2">
						<strong>{{ previewDecreases }}</strong> producto(s) quedarán con menos stock del que tienen hoy.<br />
						Total a restar: <strong>{{ fmtUnits(previewTotalDecrease) }}</strong> unidades.
					</p>
					<p class="mb-2">
						En modo <strong>"Ajustar a cantidad final"</strong>, las cantidades del archivo
						<strong>REEMPLAZAN</strong> el stock actual — no se suman.
					</p>
					<p class="mb-2">
						En un conteo físico es normal que algunas cantidades bajen: el sistema quedará con lo que usted contó.
						Si una cantidad está mal escrita o la bodega no es la correcta, pulse <strong>Cancelar</strong>,
						corrija el archivo y vuelva a subirlo.
					</p>
					<button type="button" class="btn btn-sm btn-outline-danger" @click="toggleOnlyDecreases">
						<i class="fa-solid" :class="showOnlyDecreases ? 'fa-list' : 'fa-filter'"></i>
						{{ showOnlyDecreases ? "Ver todas las filas" : `Ver las ${previewDecreases} filas que restan` }}
					</button>
				</div>

				<div class="mb-3">
					<span class="badge bg-success me-2" style="font-size: 0.9em;">Listos: {{ previewResults.validRows }}</span>
					<span class="badge bg-danger me-2" style="font-size: 0.9em;">Errores: {{ previewResults.errorRows }}</span>
					<span v-if="previewResults.skipped" class="badge bg-secondary me-2" style="font-size: 0.9em;">Sin cantidad (ignoradas): {{ previewResults.skipped }}</span>
					<span class="badge bg-secondary" style="font-size: 0.9em;">Total procesados: {{ previewResults.totalProcessed }}</span>
				</div>

				<!-- Missing references warning -->
				<div v-if="hasMissingReferences()" class="alert alert-warning py-2 mb-3">
					<strong><i class="fa-solid fa-triangle-exclamation me-1"></i> Referencias no encontradas en el sistema:</strong>
					<ul class="mb-0 mt-1">
						<li v-if="previewResults.missingReferences.warehouses?.length">
							<strong>Bodegas:</strong> {{ previewResults.missingReferences.warehouses.join(', ') }}
						</li>
						<li v-if="previewResults.missingReferences.products?.length">
							<strong>Productos:</strong> {{ previewResults.missingReferences.products.join(', ') }}
						</li>
						<li v-if="previewResults.missingReferences.presentations?.length">
							<strong>Presentaciones:</strong> {{ previewResults.missingReferences.presentations.join(', ') }}
						</li>
					</ul>
				</div>

				<!-- Valid rows preview -->
				<div v-if="previewResults.preview?.length" class="mb-3">
					<h6 class="fw-bold">
						{{ previewIsTarget ? "Existencias a ajustar:" : "Existencias a sumar:" }}
						<span v-if="showOnlyDecreases" class="badge bg-danger ms-2">Solo filas que restan ({{ visiblePreviewRows.length }})</span>
					</h6>
					<table class="table table-sm table-bordered">
						<thead class="table-light">
							<tr><th>Fila</th><th>Bodega</th><th>Código</th><th>Presentación</th><th>Cant. actual</th><th>{{ previewIsTarget ? "Cant. final" : "Cant. a sumar" }}</th><th>Diferencia</th><th>Costo Unitario</th></tr>
						</thead>
						<tbody>
							<tr v-for="r in visiblePreviewRows" :key="r.row" :class="r.delta < 0 ? 'table-danger' : ''">
								<td>{{ r.row }}</td>
								<td>{{ r.warehouse }}</td>
								<td>{{ r.productCode }}</td>
								<td>{{ r.presentation }}</td>
								<td class="text-end">{{ r.currentQuantity }}</td>
								<td class="text-end">{{ r.targetQuantity }}</td>
								<td class="text-end">
									<span :class="r.delta > 0 ? 'text-success' : (r.delta < 0 ? 'text-danger' : 'text-muted')">
										{{ r.delta > 0 ? '+' : '' }}{{ r.delta }}
									</span>
								</td>
								<td class="text-end">{{ r.unitCost ?? "—" }}</td>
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
							<tr><th>Fila</th><th>Bodega</th><th>Código</th><th>Presentación</th><th>Error</th></tr>
						</thead>
						<tbody>
							<tr v-for="r in previewResults.rows.filter(r => !r.success)" :key="r.row" class="table-danger">
								<td>{{ r.row }}</td>
								<td>{{ r.warehouse }}</td>
								<td>{{ r.productCode }}</td>
								<td>{{ r.presentation }}</td>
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
					{{ importing ? 'IMPORTANDO...' : confirmLabel }}
					<i class="fa-solid fa-check ms-1" v-if="!importing"></i>
				</button>
			</div>
		</div>

		<!-- Import Results (after confirmed import) -->
		<div class="card mt-3" v-if="importResults">
			<div class="card-header d-flex justify-content-between align-items-center">
				<span><i class="fa-solid fa-file-import me-1"></i> Resultados de la carga</span>
				<button class="btn btn-sm btn-outline-secondary" @click="importResults = null"><i class="fa-solid fa-xmark"></i></button>
			</div>
			<div class="card-body">
				<div class="mb-2">
					<span class="badge bg-success me-2">{{ importResults.importMode === "add" ? "Sumadas" : "Ajustadas" }}: {{ importResults.created }}</span>
					<span v-if="importResults.costsUpdated" class="badge bg-info text-dark me-2">Costos actualizados: {{ importResults.costsUpdated }}</span>
					<span class="badge bg-danger me-2">Errores: {{ importResults.failed }}</span>
					<span v-if="importResults.skipped" class="badge bg-secondary me-2">Sin cantidad (ignoradas): {{ importResults.skipped }}</span>
					<span class="badge bg-secondary">Total procesados: {{ importResults.totalProcessed }}</span>
				</div>
				<div v-if="importResults.warnings?.length" class="alert alert-warning py-2 mb-2">
					<ul class="mb-0">
						<li v-for="(w, i) in importResults.warnings" :key="i">{{ w }}</li>
					</ul>
				</div>
				<table v-if="importResults.rows?.length" class="table table-sm table-bordered">
					<thead>
						<tr><th>Fila</th><th>Bodega</th><th>Código</th><th>Presentación</th><th>Estado</th><th>Error</th></tr>
					</thead>
					<tbody>
						<tr v-for="r in importResults.rows" :key="r.row" :class="r.success ? '' : 'table-danger'">
							<td>{{ r.row }}</td>
							<td>{{ r.warehouse }}</td>
							<td>{{ r.productCode }}</td>
							<td>{{ r.presentation }}</td>
							<td><span :class="r.success ? 'text-success' : 'text-danger'">{{ r.success ? 'OK' : 'Error' }}</span></td>
							<td>{{ r.error || '' }}</td>
						</tr>
					</tbody>
				</table>
			</div>
		</div>
	</div>
</template>

<style scoped>
/* Rojo: cantidad <= mínimo (Bloque 3); rojo más intenso: stock negativo */
.row-low-stock {
	background-color: #f8d7da !important;
}
.row-negative-stock {
	background-color: #f1aeb5 !important;
}
.row-over-stock {
	background-color: #cfe2ff !important;
}
/* Producto o presentación borrados que todavía tienen stock: la fila se muestra
   atenuada en vez de desaparecer, que es lo que hacía antes (oct 2026). */
.row-producto-eliminado td {
	font-style: italic;
	color: #6c757d;
}
.template-modal-footer {
	display: flex;
	justify-content: flex-end;
	gap: 10px;
	padding: 15px;
	border-top: 1px solid #e0e0e0;
}
/* Bloque 2: alerta de restas dentro de la vista previa */
.decrease-warning {
	border-left: 6px solid #dc3545;
}
/* Oct 2026: al bajar sola hasta la vista previa, la deja debajo del menú superior. En
   escritorio (>= 992 px) el menú queda fijo al bajar: ~153 px (stickyHeaderContainerHeight
   150 en header.vue + bordes) y hasta ~170 px entre 992 y 1024 px, donde global.scss apila
   las filas del encabezado. 180 px deja aire. En pantallas angostas el menú no queda fijo. */
.import-preview-card {
	scroll-margin-top: 180px;
}
@media (max-width: 991.98px) {
	.import-preview-card {
		scroll-margin-top: 12px;
	}
}
/* Opciones del modo de importación: tarjetas clicables, ninguna preseleccionada */
.import-mode-option {
	display: flex;
	gap: 12px;
	align-items: flex-start;
	padding: 12px 14px;
	margin-bottom: 10px;
	border: 1px solid #dee2e6;
	border-radius: 6px;
	cursor: pointer;
}
.import-mode-option:hover {
	background-color: #f8f9fa;
}
.import-mode-option.selected {
	border-color: #0d6efd;
	background-color: #eef4ff;
}
.import-mode-text {
	display: block;
	line-height: 1.35;
}
</style>
