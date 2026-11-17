<script setup>
import { ref, onMounted } from "vue";
import { celdaFecha, celdaFechaHora, formatFecha, formatFechaHora, inicioDiaZ, finDiaExclusivoZ, hoyColombia, primerDiaMesColombia, fechaArchivoColombia } from "@/utils/fechas";
import { DxSelectBox, DxDateBox } from "devextreme-vue";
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

// ── Labels ──
const methodLabels = { CASH: "Efectivo", NEQUI: "Nequi", DAVIPLATA: "Daviplata", BANK_TRANSFER: "Transferencia" };
const methodOptions = [
	{ value: null, label: "Todos" },
	{ value: "CASH", label: "Efectivo" },
	{ value: "NEQUI", label: "Nequi" },
	{ value: "DAVIPLATA", label: "Daviplata" },
	{ value: "BANK_TRANSFER", label: "Transferencia" },
];

// ── Filters ──
const today = new Date();
today.setHours(0, 0, 0, 0);
const dateFrom = ref(new Date(today));
const dateTo = ref(new Date(today));
const sellerId = ref(null);
const methodFilter = ref(null);

// ── Data ──
const loading = ref(false);
const summary = ref(null);
const sellers = ref([]);

// ── Grid ──
let gridInstance = null;
const gridDataSource = ref(null);

const onGridInitialized = (e) => { gridInstance = e.component; };

// ── Exportación ──
// El Excel del cierre llevaba SOLO la grilla de pagos: las tarjetas, la caja del período,
// los cortes por método/vendedor/marca y las inconsistencias se quedaban en la pantalla.
// Ahora va una hoja por bloque, con los importes como número para poder sumarlos.
const PESOS = '"$" #,##0';
const PORCENTAJE = "0.0";

/** Escribe una hoja con título, encabezados y filas. `formatos` es el formato por columna. */
const hojaTabla = (wb, nombre, titulo, encabezados, filas, formatos = {}) => {
	const ws = wb.addWorksheet(nombre);
	ws.addRow([titulo]).font = { bold: true, size: 12 };
	ws.addRow([`Período: ${formatFecha(dateFrom.value)} – ${formatFecha(dateTo.value)}`]);
	const filtros = [
		sellerId.value ? `Vendedor: ${sellers.value.find((s) => s.value === sellerId.value)?.label || sellerId.value}` : null,
		methodFilter.value ? `Método: ${methodLabels[methodFilter.value] || methodFilter.value}` : null,
	].filter(Boolean);
	ws.addRow([filtros.length ? filtros.join(" · ") : "Sin filtros de vendedor ni método"]);
	ws.addRow([]);
	if (!filas.length) {
		ws.addRow(["Sin datos en el período."]);
		ws.columns.forEach((c) => { c.width = 24; });
		return ws;
	}
	ws.addRow(encabezados).font = { bold: true };
	for (const f of filas) {
		const fila = ws.addRow(f);
		for (const [i, fmt] of Object.entries(formatos)) {
			const celda = fila.getCell(Number(i) + 1);
			if (typeof celda.value === "number") celda.numFmt = fmt;
		}
	}
	encabezados.forEach((h, i) => { ws.getColumn(i + 1).width = Math.max(14, String(h).length + 4); });
	return ws;
};

/** Hoja 1: las tarjetas del encabezado y la caja del período. */
const hojaResumen = (wb) => {
	const s = summary.value || {};
	const ws = wb.addWorksheet("Resumen");
	ws.addRow(["Cierre diario"]).font = { bold: true, size: 14 };
	ws.addRow([`Período: ${formatFecha(dateFrom.value)} – ${formatFecha(dateTo.value)}`]);
	ws.addRow([`Vendedor: ${sellerId.value ? sellers.value.find((x) => x.value === sellerId.value)?.label || sellerId.value : "Todos"}`]);
	ws.addRow([`Método: ${methodFilter.value ? methodLabels[methodFilter.value] || methodFilter.value : "Todos"}`]);
	ws.addRow([]);

	const dato = (etiqueta, valor, fmt) => {
		const f = ws.addRow([etiqueta, valor]);
		if (fmt && typeof valor === "number") f.getCell(2).numFmt = fmt;
		return f;
	};
	dato("Ventas del período", s.salesCount ?? 0);
	dato("Total vendido", s.totalSold ?? 0, PESOS);
	dato("Total recaudado", s.totalCollected ?? 0, PESOS);
	dato("Pendiente de las ventas del período", s.totalPending ?? 0, PESOS);
	dato("Abonado a esas ventas", s.collectedForPeriodSales ?? 0, PESOS);
	dato("Costo del período", s.totalCost ?? 0, PESOS);
	dato("Utilidad", s.utilidad ?? 0, PESOS);
	dato("Margen sobre venta (%)", Number(s.margen ?? 0), PORCENTAJE);
	ws.addRow([]);

	// Caja del período (libro de cuentas), con su conciliación contra el recaudo
	ws.addRow(["Caja del período (libro de cuentas)"]).font = { bold: true, size: 12 };
	dato("Ingresos por ventas en caja", s.cajaIngresosPorVentas ?? 0, PESOS);
	dato("Recaudo según ventas", s.totalCollected ?? 0, PESOS);
	dato("Diferencia", s.cajaDiferenciaRecaudo ?? 0, PESOS);
	ws.addRow([]);
	const caja = s.caja || [];
	if (!caja.length) {
		ws.addRow(["Sin movimientos de cuenta en el período."]);
	} else {
		ws.addRow(["Cuenta", "Método", "Activa", "Ingresos", "Egresos", "Transf. entrada", "Transf. salida", "Ajustes +", "Ajustes −", "Neto", "Mov."]).font = { bold: true };
		for (const c of caja) {
			const f = ws.addRow([
				c.accountName, methodLabels[c.paymentMethod] || c.paymentMethod || "", c.isActive ? "SI" : "NO",
				c.ingresos ?? 0, c.egresos ?? 0, c.transferenciasEntrada ?? 0, c.transferenciasSalida ?? 0,
				c.ajustesArriba ?? 0, c.ajustesAbajo ?? 0, c.neto ?? 0, c.movimientos ?? 0,
			]);
			for (let i = 4; i <= 10; i++) f.getCell(i).numFmt = PESOS;
		}
		ws.addRow([]);
		ws.addRow(["Las transferencias entre cuentas propias no son ingreso ni egreso del período."]);
	}
	ws.getColumn(1).width = 38;
	for (let i = 2; i <= 11; i++) ws.getColumn(i).width = 17;
};

/** Hojas que van después del detalle de pagos. */
const hojasDeCortes = (wb) => {
	const s = summary.value || {};

	hojaTabla(wb, "Por método", "Recaudo por método", ["Método", "Monto", "Pagos"],
		(s.byMethod || []).map((m) => [m.label, m.total ?? 0, m.count ?? 0]), { 1: PESOS });

	hojaTabla(wb, "Por vendedor", "Participación por vendedor",
		["Vendedor", "Vendido", "Costo", "Utilidad", "Participación (%)", "Recaudado", "Ventas"],
		(s.bySeller || []).map((v) => [v.sellerName, v.totalSold ?? 0, v.totalCost ?? 0, v.utilidad ?? 0, Number(v.participacion ?? 0), v.totalCollected ?? 0, v.salesCount ?? 0]),
		{ 1: PESOS, 2: PESOS, 3: PESOS, 4: PORCENTAJE, 5: PESOS });

	hojaTabla(wb, "Por marca", "Desglose por marca",
		["Marca", "Vendido", "Costo", "Utilidad", "Participación (%)"],
		(s.byBrand || []).map((b) => [b.brandName, b.totalSold ?? 0, b.totalCost ?? 0, b.utilidad ?? 0, Number(b.participacion ?? 0)]),
		{ 1: PESOS, 2: PESOS, 3: PESOS, 4: PORCENTAJE });

	// Inconsistencias: los tres tipos en una sola hoja, con su motivo
	const inc = s.inconsistencias;
	const filas = [];
	for (const p of inc?.pagosSinMovimiento || []) {
		filas.push(["Pago sin movimiento de cuenta", p.docNumber || "", methodLabels[p.method] || p.method || "", p.amount ?? 0, formatFechaHora(p.paymentDate), p.motivo || ""]);
	}
	for (const m of inc?.movimientosSinPago || []) {
		filas.push(["Ingreso de caja sin pago que lo respalde", m.accountName || "", m.reference || "", m.amount ?? 0, formatFechaHora(m.movementDate), m.motivo || ""]);
	}
	for (const c of inc?.saldosDescuadrados || []) {
		filas.push(["Saldo de cuenta descuadrado", c.accountName || "", c.isActive ? "" : "inactiva", c.diferencia ?? 0, "", `saldo ${formatCOP(c.currentBalance)} vs calculado ${formatCOP(c.calculado)}`]);
	}
	const ws = hojaTabla(wb, "Inconsistencias", `Inconsistencias detectadas (${inc?.total ?? 0})`,
		["Tipo", "Documento / Cuenta", "Detalle", "Monto", "Fecha", "Motivo"], filas, { 3: PESOS });
	if (!filas.length) {
		ws.addRow(["Los pagos del período tienen su movimiento de cuenta y los saldos cuadran."]);
	}
	ws.getColumn(1).width = 40;
	ws.getColumn(6).width = 60;
};

const onExporting = (e) =>
	exportGridToExcel(e, {
		sheetName: "Pagos",
		fileName: `cierre-diario_${fechaArchivoColombia()}.xlsx`,
		moneyFields: ["amount", "saleTotal"],
		prepararLibro: hojaResumen,
		completarLibro: hojasDeCortes,
	});


const formatMethod = (cellInfo) => {
	return methodLabels[cellInfo.value] || cellInfo.value || "";
};

const toISODate = (d) => {
	if (!d) return "";
	const dt = new Date(d);
	return `${dt.getFullYear()}-${String(dt.getMonth() + 1).padStart(2, "0")}-${String(dt.getDate()).padStart(2, "0")}`;
};

// ── Load ──
const loadAll = async () => {
	loading.value = true;
	const from = toISODate(dateFrom.value);
	const to = toISODate(dateTo.value);

	const params = new URLSearchParams();
	params.set("dateFrom", from);
	params.set("dateTo", to);
	if (sellerId.value) params.set("sellerId", sellerId.value);
	if (methodFilter.value) params.set("method", methodFilter.value);

	try {
		const r = await api().get(`/api/v1/admin/cash-closing/summary?${params.toString()}`);
		summary.value = r.data;

		// Populate sellers for filter (from first unfiltered call)
		if (!sellerId.value && r.data.bySeller && r.data.bySeller.length > 0) {
			sellers.value = r.data.bySeller.map(s => ({ value: s.sellerId, label: s.sellerName }));
		}
	} catch (e) {
		console.error("Error cargando resumen", e);
		summary.value = null;
	}

	// Rebuild grid data source with current filters
	const qs = params.toString();
	gridDataSource.value = buildDxCustomStore({
		endpoint: `/api/v1/admin/cash-closing/detail/dx?${qs}`,
		key: "id",
	});

	loading.value = false;
};

// ── Load sellers for filter on mount (wide range) ──
const loadSellers = async () => {
	try {
		const r = await api().get("/api/v1/admin/cash-closing/summary?dateFrom=2020-01-01&dateTo=2030-12-31");
		if (r.data.bySeller) {
			sellers.value = r.data.bySeller.map(s => ({ value: s.sellerId, label: s.sellerName }));
		}
	} catch {}
};

onMounted(async () => {
	await loadSellers();
	await loadAll();
});
// 2026-09-18 (H6): formateo único en hora Colombia — ver src/utils/fechas.js
const formatDate = celdaFecha;
</script>

<template>
	<div class="container content">
		<div class="card data" id="cash-closing">
			<div class="card-header main">
				<span>
					<i class="fa-solid fa-cash-register"></i>
					Ventas &raquo; Cierre Diario / Caja
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<!-- ── FILTERS ── -->
				<div class="row g-2 mb-3 align-items-end">
					<div class="col-md-2">
						<label class="form-label fw-bold">Fecha desde</label>
						<DxDateBox v-model="dateFrom" type="date" display-format="dd/MM/yyyy" />
					</div>
					<div class="col-md-2">
						<label class="form-label fw-bold">Fecha hasta</label>
						<DxDateBox v-model="dateTo" type="date" display-format="dd/MM/yyyy" />
					</div>
					<div class="col-md-3">
						<label class="form-label fw-bold">Vendedor</label>
						<DxSelectBox
							v-model="sellerId"
							:data-source="sellers"
							display-expr="label"
							value-expr="value"
							placeholder="Todos"
							:show-clear-button="true"
							:search-enabled="true"
							search-expr="label"
						/>
					</div>
					<div class="col-md-2">
						<label class="form-label fw-bold">Método pago</label>
						<DxSelectBox
							v-model="methodFilter"
							:data-source="methodOptions"
							display-expr="label"
							value-expr="value"
							placeholder="Todos"
							:show-clear-button="true"
						/>
					</div>
					<div class="col-md-2">
						<button class="btn btn-main w-100" @click.prevent="loadAll" :disabled="loading">
							<i class="fa-solid fa-magnifying-glass me-1"></i>
							{{ loading ? 'Cargando...' : 'CONSULTAR' }}
						</button>
					</div>
				</div>

				<!-- ── CARDS RESUMEN ── -->
				<div v-if="summary" class="row g-2 mb-3">
					<div class="col-md-3">
						<div class="border rounded p-3 text-center bg-white">
							<small class="text-muted d-block mb-1">Ventas del período</small>
							<h4 class="mb-0 fw-bold">{{ summary.salesCount }}</h4>
						</div>
					</div>
					<div class="col-md-3">
						<div class="border rounded p-3 text-center bg-white">
							<small class="text-muted d-block mb-1">Total Vendido</small>
							<h4 class="mb-0 fw-bold text-primary">{{ formatCOP(summary.totalSold) }}</h4>
						</div>
					</div>
					<div class="col-md-3">
						<div class="border rounded p-3 text-center bg-white">
							<small class="text-muted d-block mb-1">Total Recaudado</small>
							<h4 class="mb-0 fw-bold text-success">{{ formatCOP(summary.totalCollected) }}</h4>
						</div>
					</div>
					<div class="col-md-3">
						<div class="border rounded p-3 text-center bg-white">
							<small class="text-muted d-block mb-1">Pendiente de las ventas del período</small>
							<h4 class="mb-0 fw-bold text-danger">{{ formatCOP(summary.totalPending) }}</h4>
							<small class="text-muted">abonado a esas ventas: {{ formatCOP(summary.collectedForPeriodSales) }}</small>
						</div>
					</div>
				</div>

				<!-- ── RESUMEN DIARIO: rentabilidad del período (ventas/costo/utilidad/margen) ── -->
				<div v-if="summary" class="row g-2 mb-3">
					<div class="col-md-3">
						<div class="border rounded p-3 text-center bg-white">
							<small class="text-muted d-block mb-1">Costo del período</small>
							<h5 class="mb-0 fw-bold text-secondary">{{ formatCOP(summary.totalCost) }}</h5>
						</div>
					</div>
					<div class="col-md-3">
						<div class="border rounded p-3 text-center bg-white">
							<small class="text-muted d-block mb-1">Utilidad</small>
							<h5 class="mb-0 fw-bold text-success">{{ formatCOP(summary.utilidad) }}</h5>
						</div>
					</div>
					<div class="col-md-3">
						<div class="border rounded p-3 text-center bg-white">
							<small class="text-muted d-block mb-1">Margen (sobre venta)</small>
							<h5 class="mb-0 fw-bold text-success">{{ summary.margen }}%</h5>
						</div>
					</div>
				</div>

				<!-- ── Bloque 5 (H2/H5): INCONSISTENCIAS — el cierre no cuadra y lo dice ── -->
				<div v-if="summary && summary.inconsistencias && summary.inconsistencias.total > 0" class="alert alert-warning mb-3">
					<h6 class="fw-bold mb-2"><i class="fa-solid fa-triangle-exclamation me-1"></i> Inconsistencias detectadas ({{ summary.inconsistencias.total }})</h6>
					<div v-if="summary.inconsistencias.pagosSinMovimiento.length" class="mb-2">
						<strong>Pagos sin movimiento de cuenta</strong> — cobrados en la venta pero inexistentes en caja:
						<ul class="mb-1">
							<li v-for="p in summary.inconsistencias.pagosSinMovimiento" :key="p.paymentId">
								{{ p.docNumber }} · {{ methodLabels[p.method] || p.method }} · <strong>{{ formatCOP(p.amount) }}</strong> · {{ formatFechaHora(p.paymentDate) }}
								<small class="text-muted d-block">{{ p.motivo }}</small>
							</li>
						</ul>
					</div>
					<div v-if="summary.inconsistencias.movimientosSinPago.length" class="mb-2">
						<strong>Ingresos de caja sin pago que los respalde</strong>:
						<ul class="mb-1">
							<li v-for="m in summary.inconsistencias.movimientosSinPago" :key="m.movementId">
								{{ m.accountName }} · {{ formatCOP(m.amount) }} · {{ formatFechaHora(m.movementDate) }} <span v-if="m.reference">· ref {{ m.reference }}</span>
								<small class="text-muted d-block">{{ m.motivo }}</small>
							</li>
						</ul>
					</div>
					<div v-if="summary.inconsistencias.saldosDescuadrados.length">
						<strong>Saldo de cuenta distinto a la suma de sus movimientos</strong>:
						<ul class="mb-0">
							<li v-for="c in summary.inconsistencias.saldosDescuadrados" :key="c.accountId">
								{{ c.accountName }}<span v-if="!c.isActive" class="badge bg-secondary ms-1">inactiva</span>: saldo {{ formatCOP(c.currentBalance) }} vs calculado {{ formatCOP(c.calculado) }} (diferencia <strong>{{ formatCOP(c.diferencia) }}</strong>)
							</li>
						</ul>
					</div>
				</div>
				<div v-else-if="summary && summary.inconsistencias" class="alert alert-success py-2 mb-3">
					<i class="fa-solid fa-circle-check me-1"></i> Sin inconsistencias: los pagos del período tienen su movimiento de cuenta y los saldos cuadran con sus movimientos.
				</div>

				<!-- ── Bloque 5 (H5): CAJA del período desde el libro de cuentas ── -->
				<div v-if="summary && summary.caja" class="border rounded p-3 mb-3 bg-white">
					<h6 class="fw-bold mb-2"><i class="fa-solid fa-cash-register me-1"></i> Caja del período (libro de cuentas)
						<small class="text-muted fw-normal ms-2">ingresos por ventas en caja: {{ formatCOP(summary.cajaIngresosPorVentas) }} · recaudo según ventas: {{ formatCOP(summary.totalCollected) }}
							<span v-if="summary.cajaDiferenciaRecaudo !== 0" class="text-danger fw-bold">· diferencia {{ formatCOP(summary.cajaDiferenciaRecaudo) }}</span></small>
					</h6>
					<div v-if="!summary.caja.length" class="text-muted text-center py-2">Sin movimientos de cuenta en el período.</div>
					<table v-else class="table table-sm table-bordered mb-0">
						<thead class="table-light"><tr><th>Cuenta</th><th class="text-end">Ingresos</th><th class="text-end">Egresos</th><th class="text-end">Transf. entrada</th><th class="text-end">Transf. salida</th><th class="text-end">Ajustes +</th><th class="text-end">Ajustes −</th><th class="text-end">Neto</th><th class="text-center">Mov.</th></tr></thead>
						<tbody>
							<tr v-for="c in summary.caja" :key="c.accountId">
								<td>{{ c.accountName }} <small class="text-muted">{{ methodLabels[c.paymentMethod] || c.paymentMethod || '' }}</small><span v-if="!c.isActive" class="badge bg-secondary ms-1">inactiva</span></td>
								<td class="text-end">{{ formatCOP(c.ingresos) }}</td><td class="text-end">{{ formatCOP(c.egresos) }}</td>
								<td class="text-end text-muted">{{ formatCOP(c.transferenciasEntrada) }}</td><td class="text-end text-muted">{{ formatCOP(c.transferenciasSalida) }}</td>
								<td class="text-end">{{ formatCOP(c.ajustesArriba) }}</td><td class="text-end">{{ formatCOP(c.ajustesAbajo) }}</td>
								<td class="text-end fw-bold">{{ formatCOP(c.neto) }}</td><td class="text-center">{{ c.movimientos }}</td>
							</tr>
						</tbody>
					</table>
					<small class="text-muted">Las transferencias entre cuentas propias no son ingreso ni egreso del día (se muestran para seguimiento).</small>
				</div>

				<!-- ── TABLES: byMethod + bySeller ── -->
				<div v-if="summary" class="row g-3 mb-4">
					<!-- By Method -->
					<div class="col-md-5">
						<div class="border rounded p-3 bg-white h-100">
							<h6 class="fw-bold mb-2"><i class="fa-solid fa-wallet me-1"></i> Recaudo por Método</h6>
							<div v-if="!summary.byMethod || summary.byMethod.length === 0" class="text-muted text-center py-2">
								Sin recaudos en el período.
							</div>
							<table v-else class="table table-sm table-bordered mb-0">
								<thead class="table-light">
									<tr>
										<th>Método</th>
										<th class="text-end">Monto</th>
										<th class="text-center">Pagos</th>
									</tr>
								</thead>
								<tbody>
									<tr v-for="m in summary.byMethod" :key="m.method">
										<td>{{ m.label }}</td>
										<td class="text-end">{{ formatCOP(m.total) }}</td>
										<td class="text-center">{{ m.count }}</td>
									</tr>
								</tbody>
								<tfoot>
									<tr class="fw-bold">
										<td>Total</td>
										<td class="text-end">{{ formatCOP(summary.byMethod.reduce((s, m) => s + m.total, 0)) }}</td>
										<td class="text-center">{{ summary.byMethod.reduce((s, m) => s + m.count, 0) }}</td>
									</tr>
								</tfoot>
							</table>
						</div>
					</div>
					<!-- By Seller -->
					<div class="col-md-7">
						<div class="border rounded p-3 bg-white h-100">
							<h6 class="fw-bold mb-2"><i class="fa-solid fa-user-tie me-1"></i> Participación por Vendedor</h6>
							<div v-if="!summary.bySeller || summary.bySeller.length === 0" class="text-muted text-center py-2">
								Sin ventas en el período.
							</div>
							<table v-else class="table table-sm table-bordered mb-0">
								<thead class="table-light">
									<tr>
										<th>Vendedor</th>
										<th class="text-end">Vendido</th>
										<th class="text-end">Costo</th>
										<th class="text-end">Utilidad</th>
										<th class="text-end">Particip.</th>
										<th class="text-end">Recaudado</th>
										<th class="text-center">Ventas</th>
									</tr>
								</thead>
								<tbody>
									<tr v-for="s in summary.bySeller" :key="s.sellerId">
										<td>{{ s.sellerName }}</td>
										<td class="text-end">{{ formatCOP(s.totalSold) }}</td>
										<td class="text-end">{{ formatCOP(s.totalCost) }}</td>
										<td class="text-end text-success">{{ formatCOP(s.utilidad) }}</td>
										<td class="text-end">{{ s.participacion }}%</td>
										<td class="text-end">{{ formatCOP(s.totalCollected) }}</td>
										<td class="text-center">{{ s.salesCount }}</td>
									</tr>
								</tbody>
							</table>
						</div>
					</div>
				</div>

				<!-- ── DESGLOSE POR MARCA (Resumen Diario) ── -->
				<div v-if="summary" class="row g-3 mb-4">
					<div class="col-12">
						<div class="border rounded p-3 bg-white">
							<h6 class="fw-bold mb-2"><i class="fa-solid fa-tags me-1"></i> Desglose por Marca</h6>
							<div v-if="!summary.byBrand || summary.byBrand.length === 0" class="text-muted text-center py-2">
								Sin ventas en el período.
							</div>
							<table v-else class="table table-sm table-bordered mb-0">
								<thead class="table-light">
									<tr>
										<th>Marca</th>
										<th class="text-end">Vendido</th>
										<th class="text-end">Costo</th>
										<th class="text-end">Utilidad</th>
										<th class="text-end">Participación</th>
									</tr>
								</thead>
								<tbody>
									<tr v-for="b in summary.byBrand" :key="b.brandId || b.brandName">
										<td>{{ b.brandName }}</td>
										<td class="text-end">{{ formatCOP(b.totalSold) }}</td>
										<td class="text-end">{{ formatCOP(b.totalCost) }}</td>
										<td class="text-end text-success">{{ formatCOP(b.utilidad) }}</td>
										<td class="text-end">{{ b.participacion }}%</td>
									</tr>
								</tbody>
							</table>
						</div>
					</div>
				</div>

				<!-- ── DETAIL GRID ── -->
				<h6 class="fw-bold mb-2"><i class="fa-solid fa-list me-1"></i> Detalle de Pagos</h6>
				<DxDataGrid
					v-if="gridDataSource"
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
					<DxPaging :page-size="20" />
					<DxPager
						:visible="true"
						:show-info="true"
						:show-navigation-buttons="true"
						:show-page-size-selector="true"
						:allowed-page-sizes="[20, 50, 100]"
					/>
					<DxColumn data-field="paymentDate" caption="Fecha Pago" :width="120" :customize-text="formatDate" sort-order="desc" :allow-filtering="false" />
					<DxColumn data-field="docNumber" caption="Nro. Doc" :width="160" />
					<DxColumn data-field="customerName" caption="Cliente" :min-width="180" />
					<DxColumn data-field="sellerName" caption="Vendedor" :width="150" />
					<DxColumn data-field="method" caption="Método" :width="130" :customize-text="formatMethod" />
					<DxColumn data-field="amount" caption="Monto" :width="130" :allow-header-filtering="false" :customize-text="(c) => formatCOP(c.value)" alignment="right" />
					<DxColumn data-field="reference" caption="Referencia" :width="150" />
					<DxColumn data-field="saleTotal" caption="Total Venta" :width="130" :allow-header-filtering="false" :customize-text="(c) => formatCOP(c.value)" alignment="right" />
					<DxColumn data-field="createdBy" caption="Registrado por" :width="140" />
				</DxDataGrid>

				<div v-if="!summary" class="text-center text-muted py-3">
					<i class="fa-solid fa-info-circle me-1"></i>
					Seleccione un rango de fechas y presione <strong>CONSULTAR</strong>.
				</div>
			</div>
		</div>
	</div>
</template>
