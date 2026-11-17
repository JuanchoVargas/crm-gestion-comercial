<script setup>
import { ref, computed, onMounted, watch } from "vue";
import { celdaFecha, celdaFechaHora, formatFecha, formatFechaHora, inicioDiaZ, finDiaExclusivoZ, hoyColombia, primerDiaMesColombia, customizeCellFechas } from "@/utils/fechas";
import { DxSelectBox, DxDateBox, DxNumberBox, DxTextArea, DxTextBox } from "devextreme-vue";
import {
	DxColumn,
	DxDataGrid,
	DxFilterRow,
	DxPager,
	DxPaging,
} from "devextreme-vue/data-grid";
import api from "@/utils/api";
import { buildDxCustomStore, formatCOP } from "@/utils/dx";
import { printHtml, escapeHtml } from "@/utils/printDoc";
import { usePurchaseOrdersStore } from "@/stores/modules/_purchaseOrders";
import { useKardexStore } from "@/stores/modules/_kardex";
import { confirmAction, showSuccess, showError } from "@/utils/confirm";
import ProductPresentationSearch from "@/components/shared/ProductPresentationSearch.vue";
import { useDocumentLines } from "@/composables/useDocumentLines";

const poStore = usePurchaseOrdersStore();
const kardexStore = useKardexStore();

// ── Lookups ──
const suppliers = ref([]);
const warehouses = computed(() => kardexStore.warehouses);

// Estados con los nombres de la spec funcional (§5.5):
// DRAFT=BORRADOR, ISSUED=APROBADA, PARTIAL intermedio, RECEIVED=RECIBIDA,
// CANCELLED=ANULADA, CLOSED=CERRADA
const statusLabels = {
	DRAFT: "BORRADOR",
	ISSUED: "APROBADA",
	PARTIAL: "PARCIAL",
	RECEIVED: "RECIBIDA",
	CANCELLED: "ANULADA",
	CLOSED: "CERRADA",
};

const statusClass = {
	DRAFT: "bg-secondary",
	ISSUED: "bg-primary",
	PARTIAL: "bg-warning text-dark",
	RECEIVED: "bg-success",
	CANCELLED: "bg-danger",
	CLOSED: "bg-dark",
};

// ── Grid ──
let gridInstance = null;

const gridDataSource = buildDxCustomStore({
	endpoint: "/api/v1/admin/purchase-orders/dx",
	key: "id",
	extraParams: () => rangoParams(),
});

const onGridInitialized = (e) => { gridInstance = e.component; };
const refreshGrid = () => { if (gridInstance) gridInstance.refresh(); };

// 4B (H6, 2026-09-18): rango de fechas arriba de la grilla (el filtro por fila en la columna
// fecha se desactivó en el Bloque 4 porque DevExtreme mandaba la fecha local sin zona).
const filterDateFrom = ref(null);
const filterDateTo = ref(null);
const rangoParams = () => ({
	dateFrom: filterDateFrom.value ? inicioDiaZ(filterDateFrom.value) : undefined,
	dateTo: filterDateTo.value ? finDiaExclusivoZ(filterDateTo.value) : undefined,
});
const limpiarRango = () => { filterDateFrom.value = null; filterDateTo.value = null; };
watch([filterDateFrom, filterDateTo], () => { refreshGrid(); });


// ── Form ──
const showForm = ref(false);
const saving = ref(false);
const editingId = ref(null);

const emptyForm = () => ({
	date: new Date(),
	supplierId: null,
	brandId: null, // Sprint 3: OC por marca (spec §5.5)
	warehouseId: null,
	expectedDate: null,
	notes: "",
});

const form = ref(emptyForm());

// ── Líneas: mecánica compartida con Cotizaciones (Bloque 1, 2026-09-01) ──
// `lines` vive aparte del header del formulario; cada línea tiene `_uid` único
// (key del v-for) y se crea como objeto nuevo en cada agregado.
const { lines, addLine, removeLine, setLines, clear: clearLines, lineTotal, total: formTotal } =
	useDocumentLines({ qtyField: "orderedQuantity", priceField: "unitCost" });

// Bloque 2 — costo por defecto de la línea: último costo de compra > costo
// estándar > 0. SIEMPRE editable: el proveedor puede cotizar distinto.
const defaultCost = (last, std) => {
	if (Number(last) > 0) return Number(last);
	if (Number(std) > 0) return Number(std);
	return 0;
};

/**
 * Avisa si el producto+presentación ya está en la orden, SIN impedirlo (oct 2026).
 *
 * Nada de fusionar las líneas automáticamente: dos lotes del mismo producto con costos
 * distintos son legítimos y fusionarlos perdería esa información. Lo que se evita es la
 * línea repetida por descuido, que es lo que originó el incidente del 21/10 (la orden
 * PO-2026-000009 traía el mismo SKU dos veces y la recepción fallaba con clave duplicada;
 * el servidor ya lo soporta desde el hotfix, pero casi siempre es un error de captura).
 */
const lineasRepetidas = (item) =>
	lines.value
		.map((l, i) => ({ l, nro: i + 1 }))
		.filter(({ l }) => l.productId === item.productId && l.productPresentationId === item.productPresentationId);

// Buscador único (código/nombre/marca/presentación) con existencia y costo actuales
const onQuickAdd = async (item) => {
	const repetidas = lineasRepetidas(item);
	if (repetidas.length) {
		const donde = repetidas.length === 1
			? `la línea ${repetidas[0].nro}`
			: `las líneas ${repetidas.map((r) => r.nro).join(", ")}`;
		const cantidades = repetidas
			.map((r) => Number(r.l.orderedQuantity) || 0)
			.filter((q) => q > 0);
		const conCantidad = cantidades.length ? ` (${cantidades.join(" + ")} unidades)` : "";
		const seguir = await confirmAction(
			`"${item.name}" ya está en ${donde}${conCantidad}. ¿Agregar otra línea igual?\n\n` +
			"Sirve para registrar dos lotes con costos distintos. Si fue un descuido, cancele y edite la línea que ya existe.",
		);
		if (!seguir) return;
	}

	const last = item.lastPurchaseCost ?? null;
	const std = item.standardCost ?? null;
	addLine({
		productId: item.productId,
		productPresentationId: item.productPresentationId,
		productName: item.name,
		presentationName: item.presentationDisplayName,
		brandName: item.brandName,
		// Existencia al momento de agregar (includeStock): visible en la línea
		// para decidir cuánto pedir. Solo informativa: el stock cambia al recibir.
		_stock: item.stock ?? null,
		_stockDetail: item.stockDetail || "",
		// Referencia de costo (includeCost) para el texto "Último costo: $X"
		_lastCost: last,
		_stdCost: std,
		orderedQuantity: null,
		unitCost: defaultCost(last, std),
	});
};

// Bloque 3 — stock proyectado: existencia actual + cantidad pedida, en vivo
const stockAfter = (line) => (Number(line._stock) || 0) + (Number(line.orderedQuantity) || 0);

// ── Validation ──
const validationErrors = ref([]);

const validate = () => {
	const errs = [];
	if (!form.value.supplierId) errs.push("Proveedor es requerido.");
	if (!form.value.warehouseId) errs.push("Bodega es requerida.");
	if (lines.value.length === 0) errs.push("Debe agregar al menos una linea.");
	lines.value.forEach((l, i) => {
		if (!l.productId) errs.push(`Linea ${i + 1}: Producto es requerido.`);
		if (!l.productPresentationId) errs.push(`Linea ${i + 1}: Presentación es requerida.`);
		if (l.orderedQuantity === null || l.orderedQuantity === undefined || l.orderedQuantity === "" || Number(l.orderedQuantity) <= 0)
			errs.push(`Linea ${i + 1}: Cantidad debe ser mayor a 0.`);
		if (l.unitCost === null || l.unitCost === undefined || l.unitCost === "" || Number(l.unitCost) < 0)
			errs.push(`Linea ${i + 1}: Costo unitario es requerido.`);
	});
	validationErrors.value = errs;
	return errs.length === 0;
};

// ── Submit (save as DRAFT) ──
const resultMessage = ref(null);

const onSaveDraft = async () => {
	if (!validate()) return;
	saving.value = true;
	resultMessage.value = null;
	try {
		const payload = {
			date: form.value.date,
			supplierId: form.value.supplierId,
			brandId: form.value.brandId || null,
			warehouseId: form.value.warehouseId,
			expectedDate: form.value.expectedDate || null,
			notes: form.value.notes || null,
			lines: lines.value.map((l) => ({
				productId: l.productId,
				productPresentationId: l.productPresentationId || null,
				orderedQuantity: Number(l.orderedQuantity),
				unitCost: Number(l.unitCost),
			})),
		};

		if (editingId.value) {
			await poStore.update(editingId.value, payload);
			resultMessage.value = { text: "Borrador actualizado.", type: "success" };
		} else {
			await poStore.create(payload);
			resultMessage.value = { text: "Orden de compra creada como borrador.", type: "success" };
		}
		showForm.value = false;
		editingId.value = null;
		form.value = emptyForm();
		clearLines();
		refreshGrid();
	} catch (e) {
		const msg = e.response?.data?.error || "Error al guardar.";
		resultMessage.value = { text: msg, type: "danger" };
	} finally {
		saving.value = false;
	}
};

// ── Open form / edit ──
const openNew = () => {
	form.value = emptyForm();
	clearLines();
	editingId.value = null;
	validationErrors.value = [];
	resultMessage.value = null;
	receiveStep.value = null;
	showForm.value = true;
};

const openEdit = async (row) => {
	if (row.status !== "DRAFT") return;
	resultMessage.value = null;
	receiveStep.value = null;
	try {
		const doc = await poStore.fetchById(row.id);
		form.value = {
			date: new Date(doc.date),
			supplierId: doc.supplierId,
			brandId: doc.brandId || null,
			warehouseId: doc.warehouseId,
			expectedDate: doc.expectedDate ? new Date(doc.expectedDate) : null,
			notes: doc.notes || "",
		};
		setLines(doc.lines.map((l) => ({
			productId: l.productId,
			productPresentationId: l.productPresentationId,
			productName: l.productName,
			presentationName: l.presentationName,
			brandName: l.brandName,
			// Existencia y costo de referencia vienen en el detalle (GetById)
			_stock: l.currentStock ?? null,
			_stockDetail: l.stockDetail || "",
			_lastCost: l.lastPurchaseCost ?? null,
			_stdCost: l.standardCost ?? null,
			orderedQuantity: l.orderedQuantity,
			unitCost: l.unitCost,
		})));
		editingId.value = doc.id;
		validationErrors.value = [];
		showForm.value = true;
	} catch (e) {
		resultMessage.value = { text: "Error al cargar la orden.", type: "danger" };
	}
};

const onCancel = () => {
	showForm.value = false;
	form.value = emptyForm();
	clearLines();
	editingId.value = null;
	validationErrors.value = [];
};

// ── Issue (DRAFT → ISSUED) ──
const onIssue = async (row) => {
	const ok = await confirmAction(`Emitir la orden de compra?\nEsto generara un numero de documento y no podra editarla.`);
	if (!ok) return;
	resultMessage.value = null;
	try {
		const result = await poStore.issue(row.id);
		resultMessage.value = { text: `Orden emitida: ${result.docNumber}`, type: "success" };
		refreshGrid();
	} catch (e) {
		const msg = e.response?.data?.error || "Error al emitir la orden.";
		resultMessage.value = { text: msg, type: "danger" };
	}
};

// ── Delete DRAFT ──
const onDelete = async (row) => {
	const ok = await confirmAction("Eliminar este borrador de orden de compra?");
	if (!ok) return;
	resultMessage.value = null;
	try {
		await poStore.deleteDraft(row.id);
		resultMessage.value = { text: "Borrador eliminado.", type: "success" };
		refreshGrid();
	} catch (e) {
		const msg = e.response?.data?.error || "Error al eliminar.";
		resultMessage.value = { text: msg, type: "danger" };
	}
};

// ── Cancel (ISSUED/PARTIAL → CANCELLED) ──
const onCancelOrder = async (row) => {
	const ok = await confirmAction("Cancelar esta orden de compra?\nLas cantidades pendientes no se recibiran.");
	if (!ok) return;
	resultMessage.value = null;
	try {
		await poStore.cancel(row.id);
		resultMessage.value = { text: "Orden cancelada.", type: "success" };
		refreshGrid();
	} catch (e) {
		const msg = e.response?.data?.error || "Error al cancelar.";
		resultMessage.value = { text: msg, type: "danger" };
	}
};

// ── Receive flow ──
const receiveStep = ref(null); // null, 'editing', 'processing'
const receiveOrder = ref(null);
const receiveLines = ref([]);
const receiveDate = ref(new Date());
const receiveNotes = ref("");
// Bloque 5/6 — factura del proveedor (obligatoria): la entrada se concilia
// contra la OC ("la factura debe dar igual que la OC").
const receiveInvoiceNumber = ref("");

const openReceive = async (row) => {
	resultMessage.value = null;
	showForm.value = false;
	try {
		const doc = await poStore.fetchById(row.id);
		receiveOrder.value = doc;
		receiveDate.value = new Date();
		receiveNotes.value = "";
		receiveInvoiceNumber.value = "";
		receiveLines.value = doc.lines
			.filter(l => l.pendingQuantity > 0)
			.map(l => ({
				id: l.id,
				productName: l.productName,
				productCode: l.productCode,
				supplierCode: l.supplierCode,
				manufacturerRef: l.manufacturerRef,
				brandName: l.brandName,
				presentationName: l.presentationName || "(Unidad base)",
				orderedQuantity: l.orderedQuantity,
				receivedQuantity: l.receivedQuantity,
				pendingQuantity: l.pendingQuantity,
				unitCost: l.unitCost,
				quantityReceivedNow: 0,
				// Sprint 3: costo REAL de la recepción (spec §5.6); por defecto el de la OC
				unitCostActual: l.unitCost,
			}));
		receiveStep.value = "editing";
	} catch (e) {
		resultMessage.value = { text: "Error al cargar la orden para recepcion.", type: "danger" };
	}
};

const cancelReceive = () => {
	receiveStep.value = null;
	receiveOrder.value = null;
	receiveLines.value = [];
};

const receiveValidationErrors = ref([]);

const validateReceive = () => {
	const errs = [];
	if (!receiveInvoiceNumber.value || !receiveInvoiceNumber.value.trim())
		errs.push("El número de factura del proveedor es obligatorio para registrar la entrada.");
	const hasAny = receiveLines.value.some(l => l.quantityReceivedNow > 0);
	if (!hasAny) errs.push("Debe ingresar cantidad recibida en al menos una linea.");
	receiveLines.value.forEach((l, i) => {
		if (l.quantityReceivedNow < 0) errs.push(`Linea ${i + 1}: La cantidad no puede ser negativa.`);
		if (l.quantityReceivedNow > l.pendingQuantity)
			errs.push(`Linea ${i + 1}: La cantidad recibida (${l.quantityReceivedNow}) excede la pendiente (${l.pendingQuantity}).`);
		if (l.quantityReceivedNow > 0 && (!l.unitCostActual || Number(l.unitCostActual) <= 0))
			errs.push(`Linea ${i + 1}: El costo real debe ser mayor a 0.`);
	});
	receiveValidationErrors.value = errs;
	return errs.length === 0;
};

const executeReceive = async () => {
	if (!validateReceive()) return;
	receiveStep.value = "processing";
	resultMessage.value = null;
	try {
		const payload = {
			date: receiveDate.value,
			notes: receiveNotes.value || null,
			invoiceNumber: receiveInvoiceNumber.value.trim(),
			lines: receiveLines.value
				.filter(l => l.quantityReceivedNow > 0)
				.map(l => ({
					purchaseOrderLineId: l.id,
					quantityReceivedNow: Number(l.quantityReceivedNow),
					unitCostActual: Number(l.unitCostActual),
				})),
		};
		const result = await poStore.receive(receiveOrder.value.id, payload);

		const statusText = result.status === "RECEIVED" ? "COMPLETA" : "PARCIAL";
		let msg = `Recepcion ${statusText} registrada. Entrada ${result.entrada || ""} (factura ${result.invoiceNumber || ""}).`;
		if (result.wasNegative) msg += " Se detecto stock negativo.";
		if (result.alertsGenerated > 0) msg += ` ${result.alertsGenerated} alerta(s) generada(s).`;

		// Reporte de novedades del documento (spec §5.6): faltantes y cambios de costo
		const byLineId = new Map(receiveLines.value.map(l => [l.id, l]));
		receiveNovedades.value = (result.novedades || []).map(n => ({
			...n,
			productName: byLineId.get(n.purchaseOrderLineId)?.productName || n.productId,
			presentationName: byLineId.get(n.purchaseOrderLineId)?.presentationName || "",
		}));
		if (receiveNovedades.value.length > 0) msg += ` ${receiveNovedades.value.length} novedad(es) — ver detalle abajo.`;

		resultMessage.value = {
			text: msg,
			type: result.status === "RECEIVED" ? "success" : "info",
		};

		cancelReceive();
		refreshGrid();
	} catch (e) {
		const msg = e.response?.data?.error || "Error al registrar la recepcion.";
		resultMessage.value = { text: msg, type: "danger" };
		receiveStep.value = "editing";
	}
};

// Total recibido ahora (al costo REAL)
const receiveTotalNow = computed(() => {
	return receiveLines.value.reduce((sum, l) => sum + (Number(l.quantityReceivedNow) || 0) * (Number(l.unitCostActual) || 0), 0);
});

// Diferencia de costo por línea: costo factura (real) − costo OC. Resaltada.
const lineCostDiff = (line) => (Number(line.unitCostActual) || 0) - (Number(line.unitCost) || 0);

// Novedades de la última recepción (faltantes, cambios de costo)
const receiveNovedades = ref([]);

// ── Close (RECEIVED → CLOSED, CERRADA de la spec) ──
const onCloseOrder = async (row) => {
	const ok = await confirmAction("¿Cerrar esta orden de compra?\nUna orden CERRADA queda solo de consulta.");
	if (!ok) return;
	resultMessage.value = null;
	try {
		await poStore.close(row.id);
		resultMessage.value = { text: "Orden cerrada.", type: "success" };
		refreshGrid();
	} catch (e) {
		const msg = e.response?.data?.error || "Error al cerrar la orden.";
		resultMessage.value = { text: msg, type: "danger" };
	}
};

// ── Grid helpers ──

// ── View detail (read-only) ──
const viewDetail = ref(null);

const openViewDetail = async (row) => {
	resultMessage.value = null;
	try {
		viewDetail.value = await poStore.fetchById(row.id);
	} catch (e) {
		resultMessage.value = { text: "Error al cargar detalle.", type: "danger" };
	}
};

const closeViewDetail = () => { viewDetail.value = null; };

// ── B1.3: OC imprimible (print-friendly, enviable al proveedor) ──
const printOC = (doc) => {
	if (!doc) return;
	const lines = (doc.lines || [])
		.map(
			(l) => `<tr>
				<td>${escapeHtml(l.supplierCode || l.manufacturerRef || "")}</td>
				<td>${escapeHtml(l.sku || l.productCode || "")}</td>
				<td>${escapeHtml(l.productName || "")}</td>
				<td>${escapeHtml(l.presentationName || "")}</td>
				<td class="num">${Number(l.orderedQuantity).toLocaleString("es-CO")}</td>
				<td class="num">${formatCOP(l.unitCost)}</td>
				<td class="num">${formatCOP((Number(l.orderedQuantity) || 0) * (Number(l.unitCost) || 0))}</td>
			</tr>`
		)
		.join("");
	const total = (doc.lines || []).reduce((s, l) => s + (Number(l.orderedQuantity) || 0) * (Number(l.unitCost) || 0), 0);
	const fecha = formatFecha(doc.date);
	const esperada = formatFecha(doc.expectedDate) || "—";
	const html = `
		<div class="doc-head">
			<div><div class="doc-title">COMERCIAL DEMO S.A.S.</div><div class="muted">Orden de compra</div></div>
			<div class="doc-meta">
				<div><strong>Orden:</strong> ${escapeHtml(doc.docNumber || "(Borrador)")}</div>
				<div><strong>Fecha:</strong> ${escapeHtml(fecha)}</div>
				<div><strong>Entrega:</strong> ${escapeHtml(esperada)}</div>
			</div>
		</div>
		<h2>Proveedor: ${escapeHtml(doc.supplierName || "—")}</h2>
		<p class="muted">Bodega destino: ${escapeHtml(doc.warehouseName || "—")}</p>
		<table>
			<thead><tr>
				<th>Cód. prov.</th><th>SKU</th><th>Producto</th><th>Presentación</th>
				<th class="num">Cantidad</th><th class="num">Costo unit.</th><th class="num">Subtotal</th>
			</tr></thead>
			<tbody>${lines}</tbody>
			<tfoot><tr><td colspan="6" class="num">TOTAL</td><td class="num">${formatCOP(total)}</td></tr></tfoot>
		</table>
		${doc.notes ? `<p class="muted">Notas: ${escapeHtml(doc.notes)}</p>` : ""}`;
	printHtml(`OC ${doc.docNumber || ""}`, html);
};

// ── Load lookups ──
const loadSuppliers = async () => {
	try {
		const r = await api().get("/api/v1/admin/Suppliers", { params: { activeOnly: true } });
		suppliers.value = r.data?.items || r.data || [];
	} catch (e) {
		console.error("Error cargando proveedores", e);
	}
};

onMounted(async () => {
	await Promise.all([loadSuppliers(), kardexStore.loadWarehouses()]);
});
// 2026-09-18 (H6): formateo único en hora Colombia — ver src/utils/fechas.js
const formatDate = celdaFecha;
</script>

<template>
	<div class="container content">
		<div class="card data" id="purchase-orders">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i class="fa-solid fa-file-invoice"></i>
					Compras &raquo; Ordenes de Compra
				</span>
				<span class="d-flex gap-2 align-items-center">
					<button type="button" class="btn btn-trans" @click.prevent="openNew" v-if="!showForm && !receiveStep">
						<i class="fa-solid fa-square-plus"></i>&nbsp;NUEVA ORDEN
					</button>
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<!-- Result messages -->
				<div v-if="resultMessage" class="alert mb-3" :class="`alert-${resultMessage.type}`" role="alert">
					<span style="white-space: pre-line;">{{ resultMessage.text }}</span>
					<button type="button" class="btn-close float-end" @click="resultMessage = null"></button>
				</div>

				<!-- Novedades de la última recepción (spec §5.6) -->
				<div v-if="receiveNovedades.length" class="border rounded p-3 mb-4" style="background-color: #fff8e1; border-color: #ffecb3 !important;">
					<div class="d-flex justify-content-between align-items-center mb-2">
						<h6 class="fw-bold mb-0"><i class="fa-solid fa-triangle-exclamation me-1"></i> Novedades de la recepción</h6>
						<button type="button" class="btn-close" @click="receiveNovedades = []"></button>
					</div>
					<table class="table table-sm table-bordered mb-0">
						<thead class="table-light">
							<tr>
								<th>Producto</th>
								<th>Presentacion</th>
								<th class="text-end">Recibido</th>
								<th class="text-end">Faltante</th>
								<th class="text-end">Costo OC</th>
								<th class="text-end">Costo real</th>
								<th class="text-center">Costo actualizado</th>
								<th class="text-center">PVP desactualizado</th>
							</tr>
						</thead>
						<tbody>
							<tr v-for="(n, i) in receiveNovedades" :key="i">
								<td>{{ n.productName }}</td>
								<td>{{ n.presentationName }}</td>
								<td class="text-end">{{ n.recibido }}</td>
								<td class="text-end" :class="{ 'text-danger fw-bold': n.faltante > 0 }">{{ n.faltante }}</td>
								<td class="text-end">{{ formatCOP(n.costoOC) }}</td>
								<td class="text-end fw-bold">{{ formatCOP(n.costoReal) }}</td>
								<td class="text-center">
									<span v-if="n.costoActualizado" class="badge bg-warning text-dark">SÍ (nueva versión)</span>
									<span v-else class="text-muted">no</span>
								</td>
								<td class="text-center">
									<span v-if="n.pvpMarcadoDesactualizado" class="badge bg-secondary">revisar PVP</span>
									<span v-else class="text-muted">—</span>
								</td>
							</tr>
						</tbody>
					</table>
				</div>

				<!-- ══════ VIEW DETAIL (read-only) ══════ -->
				<div v-if="viewDetail" class="border rounded p-3 mb-4 bg-light">
					<div class="d-flex justify-content-between align-items-center mb-3">
						<h6 class="fw-bold mb-0">
							<i class="fa-solid fa-eye me-1"></i>
							Detalle Orden {{ viewDetail.docNumber || '(Borrador)' }}
							<span class="badge ms-2" :class="statusClass[viewDetail.status]">{{ statusLabels[viewDetail.status] }}</span>
						</h6>
						<div class="d-flex gap-2">
							<button class="btn btn-sm btn-outline-primary" @click="printOC(viewDetail)" title="Imprimir / enviar al proveedor">
								<i class="fa-solid fa-print"></i> Imprimir
							</button>
							<button class="btn btn-sm btn-outline-secondary" @click="closeViewDetail">
								<i class="fa-solid fa-times"></i> Cerrar
							</button>
						</div>
					</div>
					<div class="row g-2 mb-3">
						<div class="col-md-3"><strong>Proveedor:</strong> {{ viewDetail.supplierName }}</div>
						<div class="col-md-3"><strong>Bodega:</strong> {{ viewDetail.warehouseName }}</div>
						<div class="col-md-3"><strong>Fecha:</strong> {{ formatFecha(viewDetail.date) }}</div>
						<div class="col-md-3"><strong>Fecha esperada:</strong> {{ formatFecha(viewDetail.expectedDate) || 'N/A' }}</div>
					</div>
					<table class="table table-sm table-bordered mb-2">
						<thead class="table-light">
							<tr>
								<th>Producto</th>
								<th>Cód. proveedor</th>
								<th>Marca</th>
								<th>Presentacion</th>
								<th class="text-end">Pedida</th>
								<th class="text-end">Recibida</th>
								<th class="text-end">Pendiente</th>
								<th class="text-end">Costo Unit.</th>
								<th class="text-end">Subtotal</th>
							</tr>
						</thead>
						<tbody>
							<tr v-for="l in viewDetail.lines" :key="l.id">
								<td>{{ l.productCode }} - {{ l.productName }}</td>
								<td>{{ l.supplierCode || l.manufacturerRef || '—' }}</td>
								<td>{{ l.brandName || '—' }}</td>
								<td>{{ l.presentationName || '(Unidad base)' }}</td>
								<td class="text-end">{{ l.orderedQuantity }}</td>
								<td class="text-end">{{ l.receivedQuantity }}</td>
								<td class="text-end fw-bold" :class="{ 'text-danger': l.pendingQuantity > 0 }">{{ l.pendingQuantity }}</td>
								<td class="text-end">{{ formatCOP(l.unitCost) }}</td>
								<td class="text-end">{{ formatCOP(l.orderedQuantity * l.unitCost) }}</td>
							</tr>
						</tbody>
					</table>
					<div v-if="viewDetail.notes" class="mt-2"><strong>Notas:</strong> {{ viewDetail.notes }}</div>
				</div>

				<!-- ══════ RECEIVE FLOW ══════ -->
				<div v-if="receiveStep" class="border rounded p-3 mb-4 bg-light">
					<h6 class="fw-bold mb-1">
						<i class="fa-solid fa-truck-ramp-box me-1"></i>
						Recepcion de Orden {{ receiveOrder?.docNumber }}
					</h6>
					<p class="text-muted mb-3" style="font-size: 0.85rem;">
						Reciba la mercancía que llegó. Puede hacer recepciones parciales.
						<strong>El costo de la factura debe coincidir con el de la orden</strong>; las diferencias se resaltan
						en la columna Diferencia antes de confirmar.
					</p>

					<!-- Validation errors -->
					<div v-if="receiveValidationErrors.length" class="alert alert-danger mb-3">
						<ul class="mb-0">
							<li v-for="(err, i) in receiveValidationErrors" :key="i">{{ err }}</li>
						</ul>
					</div>

					<div class="row g-2 mb-3">
						<div class="col-md-3">
							<label class="form-label fw-bold">Fecha recepción</label>
							<DxDateBox v-model="receiveDate" type="date" display-format="dd/MM/yyyy" />
						</div>
						<div class="col-md-3">
							<label class="form-label fw-bold">N° de factura del proveedor *</label>
							<DxTextBox v-model="receiveInvoiceNumber" placeholder="Ej: FV-12345" :element-attr="{ id: 'recv-factura' }" />
						</div>
						<div class="col-md-4">
							<label class="form-label">Notas</label>
							<DxTextArea v-model="receiveNotes" placeholder="Opcional" :height="36" />
						</div>
					</div>

					<table class="table table-sm table-bordered align-middle receive-table mb-3">
						<thead class="table-light">
							<tr>
								<th>Producto</th>
								<th>Cód. proveedor</th>
								<th>Marca</th>
								<th>Presentación</th>
								<th class="text-end">Pedida</th>
								<th class="text-end">Recibida</th>
								<th class="text-end">Pendiente</th>
								<th class="text-end" style="width: 150px;">Recibir ahora</th>
								<th class="text-end" title="Costo unitario de la orden de compra">Costo unit. orden</th>
								<th class="text-end" style="width: 160px;" title="Costo unitario que viene en la factura del proveedor — se compara con el de la orden">Costo unit. factura *</th>
								<th class="text-end">Diferencia</th>
							</tr>
						</thead>
						<tbody>
							<tr v-for="(line, idx) in receiveLines" :key="line.id">
								<td>{{ line.productCode }} - {{ line.productName }}</td>
								<td>{{ line.supplierCode || line.manufacturerRef || '—' }}</td>
								<td>{{ line.brandName || '—' }}</td>
								<td>{{ line.presentationName }}</td>
								<td class="text-end">{{ line.orderedQuantity }}</td>
								<td class="text-end">{{ line.receivedQuantity }}</td>
								<td class="text-end fw-bold text-danger">{{ line.pendingQuantity }}</td>
								<td>
									<DxNumberBox
										v-model="line.quantityReceivedNow"
										:min="0"
										:max="line.pendingQuantity"
										:show-spin-buttons="true"
										:step="1"
										format="#,##0"
										:width="130"
									/>
								</td>
								<td class="text-end">{{ formatCOP(line.unitCost) }}</td>
								<td>
									<!-- Spec §5.6: en la entrada se verifica si cambió el costo;
									     si difiere, se versiona el costo vigente -->
									<DxNumberBox
										v-model="line.unitCostActual"
										:min="0"
										format="currency"
										:width="140"
										:element-attr="{ class: lineCostDiff(line) !== 0 ? 'border border-warning' : '' }"
									/>
								</td>
								<td class="text-end" :class="lineCostDiff(line) !== 0 ? 'fw-bold text-danger' : 'text-success fw-bold'">
									<template v-if="lineCostDiff(line) === 0"><i class="fa-solid fa-check me-1"></i>igual</template>
									<template v-else>{{ lineCostDiff(line) > 0 ? '+' : '' }}{{ formatCOP(lineCostDiff(line)) }}</template>
								</td>
							</tr>
						</tbody>
						<tfoot>
							<tr class="fw-bold">
								<td colspan="8" class="text-end">Total a recibir (costo factura):</td>
								<td class="text-end" colspan="3">{{ formatCOP(receiveTotalNow) }}</td>
							</tr>
						</tfoot>
					</table>

					<div class="d-flex justify-content-between">
						<button class="btn btn-gray" @click.prevent="cancelReceive" :disabled="receiveStep === 'processing'">
							<i class="fa-solid fa-circle-xmark"></i>&nbsp;&nbsp;CANCELAR
						</button>
						<button class="btn btn-success" @click.prevent="executeReceive" :disabled="receiveStep === 'processing'">
							{{ receiveStep === 'processing' ? 'PROCESANDO...' : 'REGISTRAR RECEPCION' }}&nbsp;&nbsp;<i class="fa-solid fa-check"></i>
						</button>
					</div>
				</div>

				<!-- ══════ CREATE / EDIT FORM ══════ -->
				<div v-if="showForm" class="border rounded p-3 mb-4 bg-light">
					<h6 class="fw-bold mb-1">
						<i class="fa-solid fa-plus-circle me-1"></i>
						{{ editingId ? 'Editar Orden (Borrador)' : 'Nueva Orden de Compra' }}
					</h6>
					<p class="text-muted mb-3" style="font-size: 0.8rem;">Complete los datos y guarde como borrador. Luego emita desde el grid para generar numero de documento.</p>

					<!-- Validation errors -->
					<div v-if="validationErrors.length" class="alert alert-danger mb-3">
						<ul class="mb-0">
							<li v-for="(err, i) in validationErrors" :key="i">{{ err }}</li>
						</ul>
					</div>

					<!-- Header -->
					<div class="row g-2 mb-3">
						<div class="col-md-2">
							<label class="form-label fw-bold">Fecha *</label>
							<DxDateBox v-model="form.date" type="date" display-format="dd/MM/yyyy" />
						</div>
						<div class="col-md-3">
							<label class="form-label fw-bold">Proveedor *</label>
							<DxSelectBox
								v-model="form.supplierId"
								:data-source="suppliers"
								display-expr="name"
								value-expr="id"
								placeholder="Buscar proveedor..."
								:search-enabled="true"
								search-expr="name"
								:show-clear-button="true"
							/>
						</div>
						<div class="col-md-3">
							<label class="form-label fw-bold">Bodega destino *</label>
							<DxSelectBox
								v-model="form.warehouseId"
								:data-source="warehouses"
								display-expr="name"
								value-expr="id"
								placeholder="Seleccione..."
								:search-enabled="true"
								search-expr="name"
								:show-clear-button="true"
							/>
						</div>
						<div class="col-md-2">
							<label class="form-label">Fecha esperada</label>
							<DxDateBox v-model="form.expectedDate" type="date" display-format="dd/MM/yyyy" :show-clear-button="true" />
						</div>
						<div class="col-md-5">
							<label class="form-label">Notas</label>
							<DxTextArea v-model="form.notes" placeholder="Observaciones de la orden (opcional)" :min-height="72" :auto-resize-enabled="true" />
						</div>
					</div>

					<!-- Lines — buscador único (código/nombre/marca/presentación) con existencia -->
					<h6 class="fw-bold mt-3 mb-2">Lineas de Producto</h6>
					<div class="mb-2">
						<label class="form-label mb-1 small fw-bold">Buscar y agregar producto</label>
						<ProductPresentationSearch :include-stock="true" :include-cost="true" @select="onQuickAdd" />
					</div>
					<p v-if="!lines.length" class="text-muted fst-italic mb-2">Aún no ha agregado productos. Use el buscador de arriba.</p>
					<div v-for="(line, idx) in lines" :key="line._uid" class="row g-2 mb-2 align-items-end border-bottom pb-2 po-linea">
						<div class="col-md-5">
							<label v-if="idx === 0" class="form-label fw-bold small">Producto</label>
							<div class="fw-bold">{{ line.productName }} <span v-if="line.brandName" class="text-muted fw-normal">[{{ line.brandName }}]</span></div>
							<div class="text-muted small">{{ line.presentationName }}</div>
							<!-- Bloque 3: stock en vivo — actual → después de recibir (solo informativo;
							     el stock NO cambia hasta que la OC se recibe) -->
							<div v-if="line._stock !== null && line._stock !== undefined" class="small">
								<i class="fa-solid fa-boxes-stacked me-1"></i>
								<span :class="line._stock > 0 ? 'text-success' : 'text-danger'">Stock actual: {{ Number(line._stock) || 0 }}</span>
								<span class="text-muted mx-1">→</span>
								<span class="fw-bold" title="Existencia actual + cantidad de esta línea. El stock no cambia hasta recibir la orden.">Después de recibir: {{ stockAfter(line) }}</span>
								<span v-if="line._stockDetail" class="text-muted"> ({{ line._stockDetail }})</span>
							</div>
						</div>
						<div class="col-md-2">
							<label v-if="idx === 0" class="form-label fw-bold">Cantidad *</label>
							<DxNumberBox v-model="line.orderedQuantity" :show-spin-buttons="true" :min="1" :step="1" format="#,##0" placeholder="0" />
						</div>
						<div class="col-md-2">
							<label v-if="idx === 0" class="form-label fw-bold">Costo Unit. *</label>
							<DxNumberBox v-model="line.unitCost" format="currency" :min="0" placeholder="$ 0" />
							<!-- Bloque 2: referencia del costo conocido (el campo sigue editable) -->
							<small v-if="Number(line._lastCost) > 0" class="text-muted d-block">Último costo: {{ formatCOP(line._lastCost) }}</small>
							<small v-else-if="Number(line._stdCost) > 0" class="text-muted d-block">Costo estándar: {{ formatCOP(line._stdCost) }}</small>
							<small v-else class="text-muted d-block">Sin costo registrado</small>
						</div>
						<div class="col-md-2">
							<label v-if="idx === 0" class="form-label">Subtotal</label>
							<div class="form-control-plaintext text-end fw-bold" style="font-size: 0.85rem;">
								{{ formatCOP(lineTotal(line)) }}
							</div>
						</div>
						<div class="col-md-1 d-flex gap-1">
							<button class="btn btn-sm btn-outline-danger" @click.prevent="removeLine(line._uid)" title="Quitar linea">
								<i class="fa-solid fa-trash"></i>
							</button>
						</div>
					</div>

					<!-- Total -->
					<div class="text-end mt-2 mb-3">
						<span class="fw-bold fs-5">Total: {{ formatCOP(formTotal) }}</span>
					</div>

					<!-- Actions -->
					<div class="d-flex justify-content-between mt-3">
						<button class="btn btn-gray" @click.prevent="onCancel">
							<i class="fa-solid fa-circle-xmark"></i>&nbsp;&nbsp;CANCELAR
						</button>
						<button class="btn btn-main" @click.prevent="onSaveDraft" :disabled="saving">
							{{ saving ? 'GUARDANDO...' : 'GUARDAR BORRADOR' }}&nbsp;&nbsp;<i class="fa-solid fa-floppy-disk"></i>
						</button>
					</div>
				</div>

				<!-- 4B: rango de fechas (hora Colombia) -->
				<div class="row g-2 align-items-end mb-3 rango-fechas">
					<div class="col-md-2"><label class="form-label fw-bold small mb-1">Fecha desde</label><DxDateBox v-model="filterDateFrom" type="date" display-format="dd/MM/yyyy" :show-clear-button="true" /></div>
					<div class="col-md-2"><label class="form-label fw-bold small mb-1">Fecha hasta</label><DxDateBox v-model="filterDateTo" type="date" display-format="dd/MM/yyyy" :show-clear-button="true" /></div>
					<div class="col-md-2"><button class="btn btn-sm btn-gray" @click.prevent="limpiarRango" :disabled="!filterDateFrom && !filterDateTo"><i class="fa-solid fa-eraser me-1"></i>LIMPIAR</button></div>
				</div>
				<!-- ══════ GRID PRINCIPAL ══════ -->
				<DxDataGrid
					:data-source="gridDataSource"
					:remote-operations="true"
					:row-alternation-enabled="true"
					:show-borders="false"
					:word-wrap-enabled="true"
					key-expr="id"
					@initialized="onGridInitialized"
				>
					<DxPaging :page-size="15" />
					<DxPager
						:visible="true"
						:show-info="true"
						:show-navigation-buttons="true"
						:show-page-size-selector="true"
						:allowed-page-sizes="[15, 30, 50]"
					/>

					<DxColumn data-field="docNumber" caption="Nro. Orden" :width="160" />
					<DxColumn data-field="date" caption="Fecha" :width="110" :customize-text="formatDate" sort-order="desc" :allow-filtering="false" />
					<DxColumn data-field="supplierName" caption="Proveedor" :min-width="180" />
					<DxColumn data-field="brandName" caption="Marca" :width="130" />
					<DxColumn data-field="warehouseName" caption="Bodega" :width="140" />
					<DxColumn data-field="status" caption="Estado" :width="120" cell-template="statusTpl" />
					<template #statusTpl="{ data }">
						<span class="badge" :class="statusClass[data.data.status] || 'bg-secondary'">
							{{ statusLabels[data.data.status] || data.data.status }}
						</span>
					</template>
					<DxColumn data-field="total" caption="Total" :width="130" :allow-header-filtering="false" :customize-text="formatCOP" alignment="right" />
					<DxColumn data-field="expectedDate" caption="Fecha Esperada" :width="130" :customize-text="formatDate" :allow-filtering="false" />
					<DxColumn data-field="lastReceiptDate" caption="Ult. Recepcion" :width="130" :customize-text="formatDate" :allow-filtering="false" />
					<DxColumn data-field="lastReceiptBy" caption="Usuario Recepcion" :width="150" />
					<DxColumn :width="150" alignment="center" cell-template="accionesTpl" caption="Acciones" />
					<template #accionesTpl="{ data }">
						<span class="cmds">
							<!-- DRAFT: Edit, Issue, Delete -->
							<a v-if="data.data.status === 'DRAFT'" title="Editar" class="cmd-item color-main-600 me-2" @click.prevent="openEdit(data.data)" href="#">
								<i class="fa-solid fa-pen-to-square fa-lg"></i>
							</a>
							<a v-if="data.data.status === 'DRAFT'" title="Emitir" class="cmd-item text-primary me-2" @click.prevent="onIssue(data.data)" href="#">
								<i class="fa-solid fa-paper-plane fa-lg"></i>
							</a>
							<a v-if="data.data.status === 'DRAFT'" title="Eliminar" class="cmd-item text-danger me-2" @click.prevent="onDelete(data.data)" href="#">
								<i class="fa-solid fa-trash fa-lg"></i>
							</a>
							<!-- ISSUED: Receive, Cancel -->
							<a v-if="data.data.status === 'ISSUED'" title="Recibir" class="cmd-item text-success me-2" @click.prevent="openReceive(data.data)" href="#">
								<i class="fa-solid fa-truck-ramp-box fa-lg"></i>
							</a>
							<a v-if="data.data.status === 'ISSUED'" title="Cancelar orden" class="cmd-item text-danger me-2" @click.prevent="onCancelOrder(data.data)" href="#">
								<i class="fa-solid fa-ban fa-lg"></i>
							</a>
							<!-- PARTIAL: Receive -->
							<a v-if="data.data.status === 'PARTIAL'" title="Continuar recepcion" class="cmd-item text-success me-2" @click.prevent="openReceive(data.data)" href="#">
								<i class="fa-solid fa-truck-ramp-box fa-lg"></i>
							</a>
							<!-- RECEIVED: Close (CERRADA de la spec) -->
							<a v-if="data.data.status === 'RECEIVED'" title="Cerrar orden" class="cmd-item text-dark me-2" @click.prevent="onCloseOrder(data.data)" href="#">
								<i class="fa-solid fa-lock fa-lg"></i>
							</a>
							<!-- ALL: View detail -->
							<a title="Ver detalle" class="cmd-item text-secondary" @click.prevent="openViewDetail(data.data)" href="#">
								<i class="fa-solid fa-eye fa-lg"></i>
							</a>
						</span>
					</template>
				</DxDataGrid>

				<div v-if="!showForm && !receiveStep && !viewDetail" class="text-center text-muted py-3" style="font-size: 0.85rem;">
					<i class="fa-solid fa-info-circle me-1"></i>
					Use <strong>NUEVA ORDEN</strong> para crear un borrador. Emita desde las acciones del grid para generar numero de documento.
				</div>
			</div>
		</div>
	</div>
</template>

<style scoped>
.receive-table th,
.receive-table td {
	padding: 0.5rem 0.6rem;
	vertical-align: middle;
}
.receive-table thead th {
	white-space: nowrap;
}
</style>
