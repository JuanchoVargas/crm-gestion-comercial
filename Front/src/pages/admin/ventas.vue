<script setup>
import { ref, computed, onMounted, watch } from "vue";
import { celdaFecha, celdaFechaHora, formatFecha, formatFechaHora, inicioDiaZ, finDiaExclusivoZ, hoyColombia, primerDiaMesColombia, fechaArchivoColombia } from "@/utils/fechas";
import { DxSelectBox, DxDateBox, DxNumberBox, DxTextBox, DxTextArea } from "devextreme-vue";
import {
	DxColumn,
	DxDataGrid,
	DxExport,
	DxFilterRow,
	DxPager,
	DxPaging,
} from "devextreme-vue/data-grid";
import { exportGridToExcel } from "@/utils/exportGrid";
import api from "@/utils/api";
import { buildDxCustomStore, formatCOP } from "@/utils/dx";
import { confirmAction, showSuccess, showError } from "@/utils/confirm";
import { useSalesStore } from "@/stores/modules/_sales";
import { useKardexStore } from "@/stores/modules/_kardex";
import ProductPresentationSearch from "@/components/shared/ProductPresentationSearch.vue";
import { printHtml, escapeHtml } from "@/utils/printDoc";

const salesStore = useSalesStore();
const kardexStore = useKardexStore();

// ── Lookups ──
const customers = ref([]);
const sellers = ref([]);
// Vendedor del usuario logueado (si está vinculado a un Seller); preasigna la salida.
const defaultSellerId = ref(null);
// Cliente MOSTRADOR (consumidor final): preseleccionado para la venta rápida de paso.
const defaultCustomerId = ref(null);
const warehouses = computed(() => kardexStore.warehouses);

// Bloque 2 — tipo de entrega (textos acordados con el cliente)
const deliveryTypes = [
	{ value: "MOSTRADOR", label: "Retira en tienda" },
	{ value: "DOMICILIO", label: "Domicilio" },
	{ value: "APP_EXTERNA", label: "Pedido por app externa" },
];
const deliveryLabels = { MOSTRADOR: "Retira en tienda", DOMICILIO: "Domicilio", APP_EXTERNA: "App externa" };

const statusLabels = { DRAFT: "BORRADOR", CONFIRMED: "CONFIRMADO", VOIDED: "ANULADA" };
const paymentLabels = { PENDING: "PENDIENTE", PARTIAL: "PARCIAL", PAID: "PAGADO" };
const methodLabels = { CASH: "Efectivo", NEQUI: "Nequi", DAVIPLATA: "Daviplata", BANK_TRANSFER: "Transferencia" };
const paymentMethods = [
	{ value: "CASH", label: "Efectivo" },
	{ value: "NEQUI", label: "Nequi" },
	{ value: "DAVIPLATA", label: "Daviplata" },
	{ value: "BANK_TRANSFER", label: "Transferencia" },
];

// ── Grid ──
let gridInstance = null;

const gridDataSource = buildDxCustomStore({
	endpoint: "/api/v1/admin/sales/dx",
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


// Pasa por el helper común (fechas en hora Colombia, avisos si falla, nombre con fecha).
// Los importes salen como número para poder sumarlos en Excel, y el Costo va aunque esté
// oculto en la grilla: sin él la Utilidad queda sin el dato que la explica.
const onExporting = (e) =>
	exportGridToExcel(e, {
		sheetName: "Ventas",
		fileName: `ventas_${fechaArchivoColombia()}.xlsx`,
		moneyFields: ["total", "costoTotal", "utilidad", "totalPaid", "pendingBalance"],
		extraColumns: [{ dataField: "costoTotal", header: "Costo", width: 14, value: (f) => (f.costoTotal === null || f.costoTotal === undefined ? "" : Number(f.costoTotal)) }],
		customizeCell: ({ gridCell, excelCell }) => {
			// Oct 2026: Estado y Estado Pago salen como en la grilla (CONFIRMADO, ANULADA,
			// PAGADO…), no como el código interno (CONFIRMED, VOIDED, PAID…)
			if (gridCell?.rowType !== "data") return;
			const campo = gridCell.column?.dataField;
			if (campo === "status") excelCell.value = statusLabels[gridCell.value] || gridCell.value;
			if (campo === "paymentStatus") excelCell.value = paymentLabels[gridCell.value] || gridCell.value;
		},
	});

// ── Form ──
const showForm = ref(false);
const saving = ref(false);
const editingId = ref(null);

const emptyForm = () => ({
	date: new Date(),
	customerId: null,
	warehouseId: null,
	sellerId: null,
	deliveryType: "MOSTRADOR",
	notes: "",
	lines: [],
});

const form = ref(emptyForm());

// ── Line management (buscador único: agrega la línea ya resuelta) ──
const onQuickAdd = (item) => {
	form.value.lines.push({
		productId: item.productId,
		productPresentationId: item.productPresentationId,
		productName: item.name,
		presentationName: item.presentationDisplayName,
		brandName: item.brandName,
		quantity: 1,
	});
};

const removeLine = (idx) => {
	form.value.lines.splice(idx, 1);
};

// ── Validation ──
const validationErrors = ref([]);

const validate = () => {
	const errs = [];
	if (!form.value.customerId) errs.push("Cliente es requerido.");
	if (!form.value.warehouseId) errs.push("Bodega es requerida.");
	if (!form.value.sellerId) errs.push("Vendedor es requerido.");
	if (!form.value.deliveryType) errs.push("Tipo de entrega es requerido.");
	if (!form.value.lines || form.value.lines.length === 0) errs.push("Debe agregar al menos una línea.");
	form.value.lines.forEach((l, i) => {
		if (!l.productId) errs.push(`Línea ${i + 1}: Producto es requerido.`);
		if (!l.productPresentationId) errs.push(`Línea ${i + 1}: Presentación es requerida (necesaria para resolución de precios e inventario).`);
		if (l.quantity === null || l.quantity === undefined || l.quantity === "" || Number(l.quantity) <= 0)
			errs.push(`Línea ${i + 1}: Cantidad debe ser mayor a 0.`);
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
			customerId: form.value.customerId,
			warehouseId: form.value.warehouseId,
			sellerId: form.value.sellerId,
			deliveryType: form.value.deliveryType,
			notes: form.value.notes || null,
			lines: form.value.lines.map((l) => ({
				productId: l.productId,
				productPresentationId: l.productPresentationId,
				quantity: Number(l.quantity),
			})),
		};

		if (editingId.value) {
			await salesStore.update(editingId.value, payload);
			resultMessage.value = { text: "Borrador actualizado.", type: "success" };
		} else {
			const result = await salesStore.create(payload);
			editingId.value = result.id;
			resultMessage.value = { text: "Borrador creado.", type: "success" };
		}
		showForm.value = false;
		editingId.value = null;
		form.value = emptyForm();
		refreshGrid();
	} catch (e) {
		const msg = e.response?.data?.error || "Error al guardar.";
		resultMessage.value = { text: msg, type: "danger" };
	} finally {
		saving.value = false;
	}
};

// ── Confirm flow ──
const confirmStep = ref(null); // null, 'preview', 'confirming'
const pricePreview = ref(null);
const confirmingId = ref(null);
// Precio COBRADO editable por línea (id de línea → precio); autorización de stock
const chargedPrices = ref({});
const authorizeInsufficient = ref(false);

const startConfirm = async (docId) => {
	confirmingId.value = docId;
	confirmStep.value = "preview";
	pricePreview.value = null;
	chargedPrices.value = {};
	authorizeInsufficient.value = false;
	try {
		const preview = await salesStore.lookupPrices(docId);
		// Precio cobrado por defecto = precio de lista resuelto (editable)
		preview.lines.forEach((l) => {
			if (l.found) chargedPrices.value[l.id] = l.unitPrice;
		});
		pricePreview.value = preview;
	} catch (e) {
		const msg = e.response?.data?.error || "Error al consultar precios.";
		resultMessage.value = { text: msg, type: "danger" };
		confirmStep.value = null;
	}
};

const cancelConfirm = () => {
	confirmStep.value = null;
	pricePreview.value = null;
	confirmingId.value = null;
	chargedPrices.value = {};
	authorizeInsufficient.value = false;
};

// Descuento otorgado por línea = (lista − cobrado) × cantidad
const lineDiscount = (l) => {
	const charged = Number(chargedPrices.value[l.id] ?? l.unitPrice ?? 0);
	const list = Number(l.listUnitPrice ?? l.unitPrice ?? 0);
	return Math.max(0, (list - charged)) * Number(l.quantity || 0);
};
const lineCharged = (l) => Number(chargedPrices.value[l.id] ?? l.unitPrice ?? 0);
const chargedTotal = computed(() => {
	if (!pricePreview.value) return 0;
	return pricePreview.value.lines.reduce(
		(sum, l) => sum + (l.found ? lineCharged(l) * Number(l.quantity || 0) : 0), 0);
});
const anyInsufficient = computed(() =>
	!!pricePreview.value && pricePreview.value.lines.some((l) => l.insufficientStock));
// Cobrado por debajo del costo (regla dura: no se puede confirmar)
const lineBelowCost = (l) => l.standardCost && lineCharged(l) < Number(l.standardCost);
const anyBelowCost = computed(() =>
	!!pricePreview.value && pricePreview.value.lines.some((l) => l.found && lineBelowCost(l)));

const executeConfirm = async () => {
	if (!confirmingId.value) return;
	confirmStep.value = "confirming";
	try {
		const body = {
			lines: (pricePreview.value?.lines || [])
				.filter((l) => l.found)
				.map((l) => ({ lineId: l.id, chargedPrice: Number(chargedPrices.value[l.id] ?? l.unitPrice) })),
			allowInsufficientStock: authorizeInsufficient.value,
		};
		const result = await salesStore.confirm(confirmingId.value, body);
		let msg = `Venta confirmada: ${result.docNumber} — Total: ${formatCOP(result.total)} — Utilidad: ${formatCOP(result.utilidad)} (${result.margen}%)`;
		if (result.authorizedInsufficientStock) msg += " — Autorizada sin stock suficiente.";
		resultMessage.value = { text: msg, type: result.authorizedInsufficientStock ? "warning" : "success" };
		cancelConfirm();
		refreshGrid();
	} catch (e) {
		const data = e.response?.data;
		let msg = data?.error || "Error al confirmar.";
		if (data?.details) {
			msg += "\n" + data.details.map((d) => `• ${d.productName}: ${d.error}`).join("\n");
		}
		if (data?.stockErrors) {
			// El backend permite confirmar con autorización explícita: se muestra la casilla.
			msg += "\n" + data.stockErrors.map((d) => `• ${d.productName || d.productId}: ${d.error}`).join("\n");
		}
		resultMessage.value = { text: msg, type: "danger" };
		confirmStep.value = "preview";
	}
};

// ── Open form / edit ──
const openNew = () => {
	form.value = emptyForm();
	// Venta rápida de mostrador: cliente MOSTRADOR preseleccionado (el vendedor solo
	// lo cambia si la venta es a un cliente registrado con lista especial).
	form.value.customerId = defaultCustomerId.value;
	// Preasignación: usuario que es vendedor → su Seller; admin sin Seller → vacío (obligatorio)
	form.value.sellerId = defaultSellerId.value;
	editingId.value = null;
	validationErrors.value = [];
	resultMessage.value = null;
	showForm.value = true;
};

const openEdit = async (row) => {
	if (row.status !== "DRAFT") return;
	try {
		const doc = await salesStore.fetchById(row.id);
		form.value = {
			date: new Date(doc.date),
			customerId: doc.customerId,
			warehouseId: doc.warehouseId,
			sellerId: doc.sellerId,
			deliveryType: doc.deliveryType || "MOSTRADOR",
			notes: doc.notes || "",
			lines: doc.lines.map((l) => ({
				productId: l.productId,
				productPresentationId: l.productPresentationId,
				productName: l.productName,
				presentationName: l.presentationName,
				brandName: l.brandName,
				quantity: l.quantity,
			})),
		};
		editingId.value = doc.id;
		validationErrors.value = [];
		showForm.value = true;
	} catch (e) {
		resultMessage.value = { text: "Error al cargar el documento.", type: "danger" };
	}
};

const onCancel = () => {
	showForm.value = false;
	form.value = emptyForm();
	editingId.value = null;
	validationErrors.value = [];
};

// ── Grid helpers ──

const formatCurrency = formatCOP;

const formatDelivery = (cellInfo) => cellInfo.value ? (deliveryLabels[cellInfo.value] || cellInfo.value) : "—";

// ── Load lookups ── (los productos los resuelve el buscador único)
const loadCustomers = async () => {
	try {
		const r = await api().get("/api/v1/admin/customers", { params: { activeOnly: true } });
		customers.value = r.data?.items || r.data || [];
		// Cliente MOSTRADOR (consumidor final) preseleccionado en la venta rápida.
		const mostrador = customers.value.find(
			(c) => (c.code || "").toUpperCase() === "MOSTRADOR" || (c.name || "").toUpperCase().includes("MOSTRADOR"));
		defaultCustomerId.value = mostrador?.id || null;
	} catch (e) {
		console.error("Error cargando clientes", e);
	}
};

const loadSellers = async () => {
	try {
		sellers.value = await salesStore.listSellers(true);
		// Preasignar la salida al vendedor del usuario logueado (si lo es)
		const me = await salesStore.mySeller();
		defaultSellerId.value = me?.id || null;
	} catch (e) {
		console.error("Error cargando vendedores", e);
	}
};

// ── Documento imprimible de la salida (printDoc.js) ──
const printSale = async (row) => {
	try {
		const doc = await salesStore.fetchById(row.id);
		const fecha = formatFechaHora(doc.date); // H6: hora Colombia
		const filas = (doc.lines || []).map((l) => `
			<tr>
				<td>${escapeHtml(l.productCode || "")}</td>
				<td>${escapeHtml(l.productName || "")}${l.brandName ? " [" + escapeHtml(l.brandName) + "]" : ""}${l.presentationName ? " — " + escapeHtml(l.presentationName) : ""}</td>
				<td class="num">${Number(l.quantity).toLocaleString("es-CO")}</td>
				<td class="num">${formatCOP(l.unitPrice)}</td>
				<td class="num">${l.descuento ? formatCOP(l.descuento) : "—"}</td>
				<td class="num">${formatCOP(l.lineTotal)}</td>
			</tr>`).join("");
		const html = `
			<div class="doc-head">
				<div><div class="doc-title">DEMO</div><div class="muted">Comprobante de salida</div></div>
				<div class="doc-meta">
					<div><strong>Documento:</strong> ${escapeHtml(doc.docNumber || "")}</div>
					<div><strong>Fecha:</strong> ${escapeHtml(fecha)}</div>
					<div><strong>Entrega:</strong> ${escapeHtml(deliveryLabels[doc.deliveryType] || "—")}</div>
				</div>
			</div>
			<h2>Cliente: ${escapeHtml(doc.customerName || "")}</h2>
			<div class="muted">Vendedor: ${escapeHtml(doc.sellerName || "—")} &nbsp;·&nbsp; Bodega: ${escapeHtml(doc.warehouseName || "")}</div>
			<table>
				<thead><tr><th>SKU</th><th>Producto</th><th class="num">Cant.</th><th class="num">Precio</th><th class="num">Descuento</th><th class="num">Total</th></tr></thead>
				<tbody>${filas}</tbody>
				<tfoot><tr><td colspan="5" class="num">TOTAL</td><td class="num">${formatCOP(doc.total)}</td></tr></tfoot>
			</table>
			<p class="muted">Estado de pago: ${paymentLabels[doc.paymentStatus] || doc.paymentStatus}</p>`;
		printHtml(`Salida ${doc.docNumber || ""}`, html);
	} catch (e) {
		resultMessage.value = { text: "No se pudo generar el documento.", type: "danger" };
	}
};

// ── Payment panel ──
const paymentPanel = ref(null); // { saleId, docNumber, total, totalPaid, pendingBalance, paymentStatus, payments }
const paymentForm = ref({ paymentDate: new Date(), amount: null, method: null, reference: "", notes: "" });
const paymentSaving = ref(false);

const openPaymentPanel = async (row) => {
	resultMessage.value = null;
	try {
		const data = await salesStore.fetchPayments(row.id);
		paymentPanel.value = {
			saleId: row.id,
			docNumber: row.docNumber,
			total: data.total,
			totalPaid: data.totalPaid,
			pendingBalance: data.pendingBalance,
			paymentStatus: data.paymentStatus,
			payments: data.payments,
		};
		paymentForm.value = { paymentDate: new Date(), amount: null, method: null, reference: "", notes: "" };
	} catch (e) {
		resultMessage.value = { text: e.response?.data?.error || "Error al cargar pagos.", type: "danger" };
	}
};

const closePaymentPanel = () => {
	paymentPanel.value = null;
};

const reloadPaymentPanel = async () => {
	if (!paymentPanel.value) return;
	try {
		const data = await salesStore.fetchPayments(paymentPanel.value.saleId);
		paymentPanel.value.totalPaid = data.totalPaid;
		paymentPanel.value.pendingBalance = data.pendingBalance;
		paymentPanel.value.paymentStatus = data.paymentStatus;
		paymentPanel.value.payments = data.payments;
	} catch {}
};

const submitPayment = async () => {
	const pf = paymentForm.value;
	const errs = [];
	if (!pf.paymentDate) errs.push("Fecha de pago es requerida.");
	if (!pf.amount || pf.amount <= 0) errs.push("El monto debe ser mayor a 0.");
	if (pf.amount > paymentPanel.value.pendingBalance) errs.push(`El monto ($${Number(pf.amount).toLocaleString("es-CO")}) excede el saldo pendiente ($${Number(paymentPanel.value.pendingBalance).toLocaleString("es-CO")}).`);
	if (!pf.method) errs.push("Debe seleccionar un método de pago.");
	if (errs.length) { resultMessage.value = { text: errs.join(" "), type: "danger" }; return; }

	paymentSaving.value = true;
	try {
		const result = await salesStore.createPayment(paymentPanel.value.saleId, {
			paymentDate: pf.paymentDate,
			amount: Number(pf.amount),
			method: pf.method,
			reference: pf.reference || null,
			notes: pf.notes || null,
		});
		// El backend avisa cuando el método de pago no tiene cuenta configurada:
		// el pago queda registrado pero NO entra al libro de cuentas (el cierre
		// diario y las cuentas dejarían de cuadrar en silencio).
		if (result?.accountWarning) {
			resultMessage.value = { text: `Pago registrado, pero sin movimiento de cuenta: ${result.accountWarning} Configure la cuenta en Ventas → Cuentas.`, type: "warning" };
		} else {
			showSuccess("Pago registrado exitosamente.", "Pago registrado");
		}
		paymentForm.value = { paymentDate: new Date(), amount: null, method: null, reference: "", notes: "" };
		await reloadPaymentPanel();
		refreshGrid();
	} catch (e) {
		const msg = e.response?.data?.error || "Error al registrar pago.";
		resultMessage.value = { text: msg, type: "danger" };
	} finally {
		paymentSaving.value = false;
	}
};

const voidPayment = async (payment) => {
	const ok = await confirmAction(`¿Anular el pago de ${formatCOP(payment.amount)} (${methodLabels[payment.method] || payment.method})?`);
	if (!ok) return;
	try {
		await salesStore.voidPayment(payment.id);
		showSuccess("Pago anulado exitosamente.", "Pago anulado");
		await reloadPaymentPanel();
		refreshGrid();
	} catch (e) {
		const msg = e.response?.data?.error || "Error al anular pago.";
		resultMessage.value = { text: msg, type: "danger" };
	}
};

// 2026-09-17 (auditoría, Bloque 2B): anular la venta completa desde la grilla.
// Solo para CONFIRMADO (el backend rechaza cualquier otro estado y es idempotente
// si ya está anulada). La confirmación dice exactamente qué se revierte.
const voidSale = async (row) => {
	const pagos = Number(row.totalPaid) > 0
		? `<li>los pagos registrados (${formatCOP(row.totalPaid)}) y sus movimientos de cuenta</li>`
		: `<li>no tiene pagos registrados</li>`;
	const pedido = row.orderDocNumber
		? `<br><small class="text-muted">El pedido origen ${row.orderDocNumber} no cambia de estado.</small>`
		: "";
	const ok = await confirmAction(
		`¿Anular la venta <b>${row.docNumber}</b> (${formatCOP(row.total)})?<br><br>` +
		`Se revierte en una sola operación:<ul class="text-start mb-0">` +
		`<li>el inventario (vuelve a entrar lo despachado)</li>${pagos}` +
		`<li>el documento queda ANULADO y no se puede reabrir</li></ul>${pedido}`,
	);
	if (!ok) return;
	try {
		const r = await salesStore.voidSale(row.id);
		showSuccess(r?.message || `Venta ${row.docNumber} anulada.`, "Venta anulada");
		if (paymentPanel.value?.saleId === row.id) paymentPanel.value = null;
		refreshGrid();
	} catch (e) {
		const msg = e.response?.data?.error || "Error al anular la venta.";
		resultMessage.value = { text: msg, type: "danger" };
	}
};


onMounted(async () => {
	await Promise.all([loadCustomers(), loadSellers(), kardexStore.loadWarehouses()]);
});
// 2026-09-18 (H6): formateo único en hora Colombia — ver src/utils/fechas.js
const formatDate = celdaFechaHora;
// 2026-09-18 (H6): formateo único en hora Colombia — ver src/utils/fechas.js
const formatDateStr = formatFechaHora;
</script>

<template>
	<div class="container content">
		<div class="card data" id="sales">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i class="fa-solid fa-file-invoice-dollar"></i>
					Ventas &raquo; Documentos de Venta
				</span>
				<span class="d-flex gap-2 align-items-center">
					<button type="button" class="btn btn-trans" @click.prevent="openNew" v-if="!showForm">
						<i class="fa-solid fa-square-plus"></i>&nbsp;NUEVA VENTA
					</button>
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<!-- Result messages -->
				<div v-if="resultMessage" class="alert mb-3" :class="`alert-${resultMessage.type}`" role="alert">
					<span style="white-space: pre-line;">{{ resultMessage.text }}</span>
					<button type="button" class="btn-close float-end" @click="resultMessage = null"></button>
				</div>

				<!-- ── CONFIRM PREVIEW MODAL ── -->
				<div v-if="confirmStep" class="border rounded p-3 mb-4 bg-light">
					<h6 class="fw-bold mb-3"><i class="fa-solid fa-check-double me-1"></i> Confirmar Venta — Preview de Precios</h6>

					<div v-if="!pricePreview" class="text-center py-3">
						<i class="fa-solid fa-spinner fa-spin me-2"></i>Consultando precios...
					</div>

					<div v-else>
						<p class="text-muted mb-2" style="font-size: 0.8rem;">
							El <strong>precio de lista</strong> viene de la lista del cliente. Puede editar el
							<strong>precio cobrado</strong> para otorgar un descuento (nunca por debajo del costo).
						</p>
						<table class="table table-sm table-bordered mb-3">
							<thead class="table-light">
								<tr>
									<th>Producto</th>
									<th>Marca</th>
									<th>Presentación</th>
									<th class="text-end">Cantidad</th>
									<th class="text-end">Precio lista</th>
									<th class="text-end">Precio cobrado</th>
									<th class="text-end">Descuento</th>
									<th class="text-end">Costo</th>
									<th class="text-end">Total Línea</th>
									<th class="text-end">Disp.</th>
									<th class="text-center">Estado</th>
								</tr>
							</thead>
							<tbody>
								<tr v-for="(line, idx) in pricePreview.lines" :key="idx" :class="{ 'table-danger': !line.found || (line.found && lineBelowCost(line)) }">
									<td>{{ line.productName }}</td>
									<td>{{ line.brandName || '—' }}</td>
									<td>{{ line.presentationName || '—' }}</td>
									<td class="text-end">{{ line.quantity }}</td>
									<td class="text-end">{{ line.found ? formatCOP(line.listUnitPrice) : '—' }}</td>
									<td class="text-end" style="min-width: 120px;">
										<DxNumberBox
											v-if="line.found"
											v-model="chargedPrices[line.id]"
											format="#,##0"
											:min="0"
											:width="110"
										/>
										<span v-else>—</span>
									</td>
									<td class="text-end">{{ line.found ? formatCOP(lineDiscount(line)) : '—' }}</td>
									<td class="text-end">{{ line.standardCost ? formatCOP(line.standardCost) : '—' }}</td>
									<td class="text-end">{{ line.found ? formatCOP(lineCharged(line) * line.quantity) : '—' }}</td>
									<td class="text-end" :class="{ 'text-danger fw-bold': line.insufficientStock }">{{ line.available }}</td>
									<td class="text-center">
										<span v-if="line.found && lineBelowCost(line)" class="badge bg-danger" title="Cobrado por debajo del costo">BAJO COSTO</span>
										<span v-else-if="line.insufficientStock" class="badge bg-warning text-dark" title="Stock insuficiente">SIN STOCK</span>
										<span v-else-if="line.found" class="badge bg-success">OK</span>
										<span v-else class="badge bg-danger">SIN PRECIO</span>
									</td>
								</tr>
							</tbody>
							<tfoot>
								<tr class="fw-bold">
									<td colspan="8" class="text-end">TOTAL A COBRAR:</td>
									<td class="text-end">{{ formatCOP(chargedTotal) }}</td>
									<td colspan="2"></td>
								</tr>
							</tfoot>
						</table>

						<div v-if="pricePreview.lines.some(l => !l.found)" class="alert alert-danger mb-3">
							<i class="fa-solid fa-exclamation-triangle me-1"></i>
							Hay líneas sin precio. No se puede confirmar hasta que todas las líneas tengan precio en una lista de precios activa y vigente para la marca del producto.
						</div>

						<div v-if="anyBelowCost" class="alert alert-danger mb-3">
							<i class="fa-solid fa-exclamation-triangle me-1"></i>
							Hay líneas con precio cobrado por debajo del costo. No se permite confirmar ventas por debajo del costo base.
						</div>

						<!-- Stock insuficiente: autorización explícita (decisión de negocio) -->
						<div v-if="anyInsufficient" class="alert alert-warning mb-3">
							<i class="fa-solid fa-triangle-exclamation me-1"></i>
							Hay líneas con <strong>stock insuficiente</strong> en la bodega. Puede autorizar la venta
							(el inventario quedará en negativo y se registrará quién autorizó).
							<div class="form-check mt-2">
								<input class="form-check-input" type="checkbox" id="authInsufficient" v-model="authorizeInsufficient" />
								<label class="form-check-label" for="authInsufficient">
									Autorizo la venta sin stock suficiente.
								</label>
							</div>
						</div>

						<div class="d-flex justify-content-between">
							<button class="btn btn-gray" @click.prevent="cancelConfirm">
								<i class="fa-solid fa-circle-xmark"></i>&nbsp;&nbsp;CANCELAR
							</button>
							<button
								class="btn btn-success"
								@click.prevent="executeConfirm"
								:disabled="confirmStep === 'confirming' || pricePreview.lines.some(l => !l.found) || anyBelowCost || (anyInsufficient && !authorizeInsufficient)"
							>
								{{ confirmStep === 'confirming' ? 'CONFIRMANDO...' : 'CONFIRMAR VENTA' }}&nbsp;&nbsp;<i class="fa-solid fa-check"></i>
							</button>
						</div>
					</div>
				</div>

				<!-- ── CREATE / EDIT FORM ── -->
				<div v-if="showForm" class="border rounded p-3 mb-4 bg-light">
					<h6 class="fw-bold mb-1">
						<i class="fa-solid fa-plus-circle me-1"></i>
						{{ editingId ? 'Editar Venta (Borrador)' : 'Nueva Venta' }}
					</h6>
					<p class="text-muted mb-3" style="font-size: 0.8rem;">
						Venta de mostrador: el cliente <strong>MOSTRADOR</strong> viene preseleccionado (precio por la lista Pública).
						Cámbielo solo si la venta es a un cliente registrado con lista especial. Guarde como borrador y confirme desde el grid.
					</p>

					<!-- Validation errors -->
					<div v-if="validationErrors.length" class="alert alert-danger mb-3">
						<ul class="mb-0">
							<li v-for="(err, i) in validationErrors" :key="i">{{ err }}</li>
						</ul>
					</div>

					<!-- Header -->
					<div class="row g-2 mb-3">
						<div class="col-md-3">
							<label class="form-label fw-bold">Fecha *</label>
							<DxDateBox v-model="form.date" type="date" display-format="dd/MM/yyyy" />
						</div>
						<div class="col-md-4">
							<label class="form-label fw-bold">Cliente *</label>
							<DxSelectBox
								v-model="form.customerId"
								:data-source="customers"
								display-expr="name"
								value-expr="id"
								placeholder="Buscar cliente..."
								:search-enabled="true"
								search-expr="name"
								:show-clear-button="true"
							/>
						</div>
						<div class="col-md-3">
							<label class="form-label fw-bold">Bodega *</label>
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
							<label class="form-label fw-bold">Vendedor *</label>
							<DxSelectBox
								v-model="form.sellerId"
								:data-source="sellers"
								display-expr="name"
								value-expr="id"
								placeholder="Seleccione..."
								:search-enabled="true"
								search-expr="name"
								:show-clear-button="true"
							/>
						</div>
					</div>
					<div class="row g-2 mb-3">
						<div class="col-md-4">
							<label class="form-label fw-bold">Tipo de entrega *</label>
							<DxSelectBox
								v-model="form.deliveryType"
								:data-source="deliveryTypes"
								display-expr="label"
								value-expr="value"
								placeholder="Seleccione..."
							/>
						</div>
						<div class="col-md-8">
							<label class="form-label">Notas</label>
							<DxTextArea v-model="form.notes" placeholder="Opcional" :height="50" />
						</div>
					</div>

					<!-- Lines — buscador único (código/nombre/marca/presentación) que agrega
					     la línea directo, sin cascada Marca→Grupo→Subgrupo -->
					<h6 class="fw-bold mt-3 mb-2">Líneas de Producto</h6>
					<div class="mb-2">
						<label class="form-label mb-1 small fw-bold">Buscar y agregar producto</label>
						<ProductPresentationSearch @select="onQuickAdd" />
					</div>
					<p v-if="!form.lines.length" class="text-muted fst-italic mb-2">Aún no ha agregado productos. Use el buscador de arriba.</p>
					<div v-for="(line, idx) in form.lines" :key="idx" class="row g-2 mb-2 align-items-end border-bottom pb-2">
						<div class="col-md-8">
							<label v-if="idx === 0" class="form-label fw-bold small">Producto</label>
							<div class="fw-bold">{{ line.productName }} <span v-if="line.brandName" class="text-muted fw-normal">[{{ line.brandName }}]</span></div>
							<div class="text-muted small">{{ line.presentationName }}</div>
						</div>
						<div class="col-md-2">
							<label v-if="idx === 0" class="form-label fw-bold small">Cantidad *</label>
							<DxNumberBox v-model="line.quantity" :show-spin-buttons="true" :min="1" :step="1" format="#,##0" placeholder="0" />
						</div>
						<div class="col-md-2">
							<button class="btn btn-sm btn-outline-danger" @click.prevent="removeLine(idx)" title="Quitar línea">
								<i class="fa-solid fa-trash"></i>
							</button>
						</div>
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

				<!-- ── PAYMENT PANEL ── -->
				<div v-if="paymentPanel" class="border rounded p-3 mb-4 bg-light">
					<div class="d-flex justify-content-between align-items-center mb-3">
						<h6 class="fw-bold mb-0">
							<i class="fa-solid fa-money-bill-wave me-1"></i>
							Recaudos &mdash; {{ paymentPanel.docNumber }}
						</h6>
						<button class="btn btn-sm btn-outline-secondary" @click.prevent="closePaymentPanel">
							<i class="fa-solid fa-times me-1"></i>Cerrar
						</button>
					</div>

					<!-- Summary -->
					<div class="row g-2 mb-3">
						<div class="col-md-3">
							<div class="border rounded p-2 text-center bg-white">
								<small class="text-muted d-block">Total Venta</small>
								<strong>{{ formatCOP(paymentPanel.total) }}</strong>
							</div>
						</div>
						<div class="col-md-3">
							<div class="border rounded p-2 text-center bg-white">
								<small class="text-muted d-block">Total Pagado</small>
								<strong class="text-success">{{ formatCOP(paymentPanel.totalPaid) }}</strong>
							</div>
						</div>
						<div class="col-md-3">
							<div class="border rounded p-2 text-center bg-white">
								<small class="text-muted d-block">Saldo Pendiente</small>
								<strong class="text-danger">{{ formatCOP(paymentPanel.pendingBalance) }}</strong>
							</div>
						</div>
						<div class="col-md-3">
							<div class="border rounded p-2 text-center bg-white">
								<small class="text-muted d-block">Estado</small>
								<span class="badge" :class="{
									'bg-secondary': paymentPanel.paymentStatus === 'PENDING',
									'bg-info': paymentPanel.paymentStatus === 'PARTIAL',
									'bg-success': paymentPanel.paymentStatus === 'PAID'
								}">
									{{ paymentLabels[paymentPanel.paymentStatus] || paymentPanel.paymentStatus }}
								</span>
							</div>
						</div>
					</div>

					<!-- Payment form (only if pending > 0) -->
					<div v-if="paymentPanel.pendingBalance > 0" class="border rounded p-3 mb-3 bg-white">
						<h6 class="fw-bold mb-2"><i class="fa-solid fa-plus-circle me-1"></i> Registrar Pago</h6>
						<div class="row g-2 align-items-end">
							<div class="col-md-2">
								<label class="form-label fw-bold">Fecha *</label>
								<DxDateBox v-model="paymentForm.paymentDate" type="date" display-format="dd/MM/yyyy" />
							</div>
							<div class="col-md-2">
								<label class="form-label fw-bold">Monto *</label>
								<DxNumberBox v-model="paymentForm.amount" format="currency" :min="1" :max="paymentPanel.pendingBalance" placeholder="0" />
							</div>
							<div class="col-md-2">
								<label class="form-label fw-bold">Método *</label>
								<DxSelectBox
									v-model="paymentForm.method"
									:data-source="paymentMethods"
									display-expr="label"
									value-expr="value"
									placeholder="Seleccione..."
								/>
							</div>
							<div class="col-md-2">
								<label class="form-label">Referencia</label>
								<DxTextBox v-model="paymentForm.reference" placeholder="Nro. transacción" />
							</div>
							<div class="col-md-2">
								<label class="form-label">Notas</label>
								<DxTextBox v-model="paymentForm.notes" placeholder="Opcional" />
							</div>
							<div class="col-md-2">
								<button class="btn btn-main w-100" @click.prevent="submitPayment" :disabled="paymentSaving">
									{{ paymentSaving ? 'Guardando...' : 'REGISTRAR' }}&nbsp;<i class="fa-solid fa-check"></i>
								</button>
							</div>
						</div>
					</div>

					<!-- Payment history -->
					<h6 class="fw-bold mb-2"><i class="fa-solid fa-clock-rotate-left me-1"></i> Historial de Pagos</h6>
					<div v-if="paymentPanel.payments.length === 0" class="text-muted text-center py-2">
						No hay pagos registrados.
					</div>
					<table v-else class="table table-sm table-bordered table-striped mb-0">
						<thead class="table-light">
							<tr>
								<th>Fecha</th>
								<th>Método</th>
								<th class="text-end">Monto</th>
								<th>Referencia</th>
								<th>Notas</th>
								<th>Registrado por</th>
								<th class="text-center">Acciones</th>
							</tr>
						</thead>
						<tbody>
							<tr v-for="p in paymentPanel.payments" :key="p.id">
								<td>{{ formatDateStr(p.paymentDate) }}</td>
								<td>{{ methodLabels[p.method] || p.method }}</td>
								<td class="text-end">{{ formatCOP(p.amount) }}</td>
								<td>{{ p.reference || '—' }}</td>
								<td>{{ p.notes || '—' }}</td>
								<td>{{ p.createdBy }}</td>
								<td class="text-center">
									<a href="#" class="text-danger" title="Anular pago" @click.prevent="voidPayment(p)">
										<i class="fa-solid fa-ban"></i>
									</a>
								</td>
							</tr>
						</tbody>
					</table>
				</div>

				<!-- 4B: rango de fechas (hora Colombia) -->
				<div class="row g-2 align-items-end mb-3 rango-fechas">
					<div class="col-md-2"><label class="form-label fw-bold small mb-1">Fecha desde</label><DxDateBox v-model="filterDateFrom" type="date" display-format="dd/MM/yyyy" :show-clear-button="true" /></div>
					<div class="col-md-2"><label class="form-label fw-bold small mb-1">Fecha hasta</label><DxDateBox v-model="filterDateTo" type="date" display-format="dd/MM/yyyy" :show-clear-button="true" /></div>
					<div class="col-md-2"><button class="btn btn-sm btn-gray" @click.prevent="limpiarRango" :disabled="!filterDateFrom && !filterDateTo"><i class="fa-solid fa-eraser me-1"></i>LIMPIAR</button></div>
				</div>
				<!-- ── GRID ── -->
				<DxDataGrid
					:data-source="gridDataSource"
					:remote-operations="true"
					:row-alternation-enabled="true"
					:show-borders="false"
					:word-wrap-enabled="true"
					key-expr="id"
					@initialized="onGridInitialized"
					@exporting="onExporting"
				>
					<DxExport :enabled="true" />
					<DxPaging :page-size="15" />
					<DxPager
						:visible="true"
						:show-info="true"
						:show-navigation-buttons="true"
						:show-page-size-selector="true"
						:allowed-page-sizes="[15, 30, 50]"
					/>

					<DxColumn data-field="docNumber" caption="Nro. Doc" :width="160" />
					<DxColumn data-field="date" caption="Fecha" :width="110" :customize-text="formatDate" sort-order="desc" :allow-filtering="false" />
					<DxColumn data-field="customerName" caption="Cliente" :min-width="200" />
					<DxColumn data-field="sellerName" caption="Vendedor" :width="150" />
					<DxColumn data-field="warehouseName" caption="Bodega" :width="140" />
					<DxColumn data-field="status" caption="Estado" :width="130" cell-template="statusTpl" />
					<template #statusTpl="{ data }">
						<span :class="data.data.status === 'DRAFT' ? 'badge bg-warning text-dark' : (data.data.status === 'VOIDED' ? 'badge bg-secondary' : 'badge bg-success')">
							{{ statusLabels[data.data.status] || data.data.status }}
						</span>
					</template>
					<DxColumn data-field="total" caption="Total" :width="130" :customize-text="formatCurrency" alignment="right" />
					<!-- Sprint 4 — salidas de la cadena: pedido origen, entrega y utilidad (spec §5.9) -->
					<DxColumn data-field="orderDocNumber" caption="Pedido" :width="140" />
					<DxColumn data-field="deliveryType" caption="Entrega" :width="120" :customize-text="formatDelivery" />
					<DxColumn data-field="costoTotal" caption="Costo" :width="120" :allow-header-filtering="false" :customize-text="formatCurrency" alignment="right" :visible="false" />
					<DxColumn data-field="utilidad" caption="Utilidad" :width="120" :allow-header-filtering="false" :customize-text="formatCurrency" alignment="right" />
					<DxColumn data-field="totalPaid" caption="Pagado" :width="120" :customize-text="formatCurrency" alignment="right" />
					<DxColumn data-field="pendingBalance" caption="Saldo" :width="120" :customize-text="formatCurrency" alignment="right" />
					<DxColumn data-field="paymentStatus" caption="Estado Pago" :width="130" cell-template="paymentTpl" />
					<template #paymentTpl="{ data }">
						<span class="badge" :class="{
							'bg-secondary': data.data.paymentStatus === 'PENDING',
							'bg-info': data.data.paymentStatus === 'PARTIAL',
							'bg-success': data.data.paymentStatus === 'PAID'
						}">
							{{ paymentLabels[data.data.paymentStatus] || data.data.paymentStatus }}
						</span>
					</template>
					<!-- Botones: no van al Excel (salían como una columna "Acciones" vacía) -->
					<DxColumn :width="150" alignment="center" cell-template="accionesTpl" caption="Acciones" :allow-exporting="false" />
					<template #accionesTpl="{ data }">
						<span class="cmds">
							<a v-if="data.data.status === 'DRAFT'" title="Editar" class="cmd-item color-main-600 me-2" @click.prevent="openEdit(data.data)" href="#">
								<i class="fa-solid fa-pen-to-square fa-lg"></i>
							</a>
							<a v-if="data.data.status === 'DRAFT'" title="Confirmar" class="cmd-item text-success me-2" @click.prevent="startConfirm(data.data.id)" href="#">
								<i class="fa-solid fa-check-circle fa-lg"></i>
							</a>
							<a v-if="data.data.status === 'CONFIRMED' && data.data.pendingBalance > 0" title="Registrar pago" class="cmd-item text-success me-2" @click.prevent="openPaymentPanel(data.data)" href="#">
								<i class="fa-solid fa-money-bill-wave fa-lg"></i>
							</a>
							<a v-if="data.data.status === 'CONFIRMED'" title="Imprimir salida" class="cmd-item color-main-600 me-2" @click.prevent="printSale(data.data)" href="#">
								<i class="fa-solid fa-print fa-lg"></i>
							</a>
							<!-- 2026-09-17 (Bloque 2B): anular venta confirmada — revierte inventario, pagos y cuentas -->
							<a v-if="data.data.status === 'CONFIRMED'" title="Anular venta" class="cmd-item text-danger" @click.prevent="voidSale(data.data)" href="#">
								<i class="fa-solid fa-ban fa-lg"></i>
							</a>
						</span>
					</template>
				</DxDataGrid>

				<div v-if="!showForm && !confirmStep && !paymentPanel" class="text-center text-muted py-3" style="font-size: 0.85rem;">
					<i class="fa-solid fa-info-circle me-1"></i>
					Use <strong>NUEVA VENTA</strong> para crear un borrador. Confirme desde las acciones del grid. Use <i class="fa-solid fa-money-bill-wave"></i> para registrar pagos y <i class="fa-solid fa-ban"></i> para anular una venta confirmada (revierte inventario, pagos y cuentas).
				</div>
			</div>
		</div>
	</div>
</template>
