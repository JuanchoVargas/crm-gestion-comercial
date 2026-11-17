<script setup>
import { ref, onMounted } from "vue";
import { celdaFecha, celdaFechaHora, formatFecha, formatFechaHora, inicioDiaZ, finDiaExclusivoZ, hoyColombia, primerDiaMesColombia, customizeCellFechas } from "@/utils/fechas";
import { DxSelectBox, DxDateBox, DxTextArea } from "devextreme-vue";
import { DxColumn, DxDataGrid, DxPager, DxPaging, DxSorting } from "devextreme-vue/data-grid";
import { buildDxCustomStore, formatCOP } from "@/utils/dx";
import { useSalesOrdersStore } from "@/stores/modules/_salesOrders";
import { useSalesStore } from "@/stores/modules/_sales";
import { useKardexStore } from "@/stores/modules/_kardex";
import { confirmAction, showError } from "@/utils/confirm";

// Sprint 4 — Pedidos (spec §5.8): PENDIENTE→DESPACHADO→ENTREGADO→CERRADO
// (+ANULADO solo desde PENDIENTE). Nacen de cotizaciones aprobadas con el
// precio CONGELADO y la ruta heredada del cliente. Despachar genera la salida
// (OUT, MOSTRADOR/DOMICILIO) con utilidad visible. FUERA del piloto.
const ordersStore = useSalesOrdersStore();
const salesStore = useSalesStore();
const kardexStore = useKardexStore();

const statusLabels = { PENDING: "PENDIENTE", DISPATCHED: "DESPACHADO", DELIVERED: "ENTREGADO", CLOSED: "CERRADO", CANCELLED: "ANULADO" };
const statusClass = { PENDING: "bg-secondary", DISPATCHED: "bg-primary", DELIVERED: "bg-success", CLOSED: "bg-dark", CANCELLED: "bg-danger" };
const deliveryLabels = { MOSTRADOR: "Retira en tienda", DOMICILIO: "Domicilio", APP_EXTERNA: "App externa" };
const deliveryTypes = [
	{ value: "MOSTRADOR", label: "Retira en tienda" },
	{ value: "DOMICILIO", label: "Domicilio" },
	{ value: "APP_EXTERNA", label: "Pedido por app externa" },
];

// Vendedores (el despacho requiere vendedor: la salida lleva SellerId FK — Bloque 2)
const sellers = ref([]);
const defaultSellerId = ref(null);

let gridInstance = null;
const gridDataSource = buildDxCustomStore({ endpoint: "/api/v1/admin/sales-orders/dx", key: "id" });
const onGridInitialized = (e) => { gridInstance = e.component; };
const refreshGrid = () => { if (gridInstance) gridInstance.refresh(); };

const resultMessage = ref(null);

// ── Detalle ──
const viewDetail = ref(null);
const openDetail = async (row) => {
	try { viewDetail.value = await ordersStore.fetchById(row.id); }
	catch { showError("Error al cargar el pedido."); }
};

// ── Despacho ──
const dispatchOrder = ref(null);       // pedido en despacho
const dispatchForm = ref({ warehouseId: null, sellerId: null, deliveryType: "MOSTRADOR", date: new Date(), notes: "", allowInsufficientStock: false });
const dispatching = ref(false);
const dispatchResult = ref(null);      // utilidad de la última salida
const dispatchStockError = ref(null);  // detalle de stock insuficiente (para autorizar)

const openDispatch = async (row) => {
	viewDetail.value = null;
	dispatchStockError.value = null;
	try {
		dispatchOrder.value = await ordersStore.fetchById(row.id);
		dispatchForm.value = { warehouseId: null, sellerId: defaultSellerId.value, deliveryType: "MOSTRADOR", date: new Date(), notes: "", allowInsufficientStock: false };
	} catch { showError("Error al cargar el pedido."); }
};

const executeDispatch = async () => {
	if (!dispatchForm.value.warehouseId) { showError("Seleccione la bodega."); return; }
	if (!dispatchForm.value.sellerId) { showError("Seleccione el vendedor."); return; }
	if (!(await confirmAction(`¿Despachar el pedido <b>${dispatchOrder.value.docNumber}</b>?<br>Se generará la salida de bodega (movimiento OUT) con el precio congelado.`))) return;
	dispatching.value = true;
	try {
		const r = await ordersStore.dispatch(dispatchOrder.value.id, {
			warehouseId: dispatchForm.value.warehouseId,
			sellerId: dispatchForm.value.sellerId,
			deliveryType: dispatchForm.value.deliveryType,
			allowInsufficientStock: dispatchForm.value.allowInsufficientStock,
			date: dispatchForm.value.date,
			notes: dispatchForm.value.notes || null,
		});
		dispatchResult.value = r;
		dispatchStockError.value = null;
		resultMessage.value = { text: `Salida ${r.salesDocNumber} generada (${deliveryLabels[r.deliveryType] || r.deliveryType}). Utilidad: ${formatCOP(r.utilidad)} (${r.margen}%).`, type: "success" };
		dispatchOrder.value = null;
		refreshGrid();
	} catch (e) {
		const data = e.response?.data;
		// Stock insuficiente: el backend permite autorizar explícitamente
		if (data?.canAuthorize && data?.stockErrors) {
			dispatchStockError.value = data.stockErrors;
			resultMessage.value = { text: "Stock insuficiente. Revise el detalle y autorice si desea despachar en negativo.", type: "warning" };
		} else {
			resultMessage.value = { text: data?.error || "Error al despachar.", type: "danger" };
		}
	} finally { dispatching.value = false; }
};

// ── Transiciones simples ──
const doAction = async (fn, confirmMsg, okMsg) => {
	if (!(await confirmAction(confirmMsg))) return;
	resultMessage.value = null;
	try { await fn(); resultMessage.value = { text: okMsg, type: "success" }; refreshGrid(); }
	catch (e) { resultMessage.value = { text: e.response?.data?.error || "Error.", type: "danger" }; }
};
const onDeliver = (row) => doAction(() => ordersStore.deliver(row.id), "¿Marcar el pedido como ENTREGADO?", "Pedido entregado.");
const onClose = (row) => doAction(() => ordersStore.close(row.id), "¿CERRAR el pedido?", "Pedido cerrado.");
const onCancel = (row) => doAction(() => ordersStore.cancel(row.id), "¿ANULAR el pedido?", "Pedido anulado.");

const formatDelivery = (c) => (c.value ? deliveryLabels[c.value] || c.value : "—");

onMounted(async () => {
	await kardexStore.loadWarehouses();
	try {
		sellers.value = await salesStore.listSellers(true);
		const me = await salesStore.mySeller();
		defaultSellerId.value = me?.id || null;
	} catch (e) { console.error("Error cargando vendedores", e); }
});
// 2026-09-18 (H6): formateo único en hora Colombia — ver src/utils/fechas.js
const formatDate = celdaFecha;
</script>

<template>
	<div class="container content">
		<div class="card data" id="pedidos">
			<div class="card-header main d-flex justify-content-between">
				<span><i class="fa-solid fa-clipboard-list"></i> Ventas &raquo; Pedidos</span>
				<span class="text-muted" style="font-size: 0.8rem;">Nacen de cotizaciones aprobadas (precio congelado)</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<div v-if="resultMessage" class="alert mb-3" :class="`alert-${resultMessage.type}`">
					<span style="white-space: pre-line;">{{ resultMessage.text }}</span>
					<button type="button" class="btn-close float-end" @click="resultMessage = null"></button>
				</div>

				<!-- Utilidad de la última salida -->
				<div v-if="dispatchResult" class="border rounded p-3 mb-4" style="background-color: #e8f5e9;">
					<div class="d-flex justify-content-between align-items-center mb-2">
						<h6 class="fw-bold mb-0"><i class="fa-solid fa-sack-dollar me-1"></i> Salida {{ dispatchResult.salesDocNumber }} — valorización</h6>
						<button type="button" class="btn-close" @click="dispatchResult = null"></button>
					</div>
					<div class="d-flex gap-4 mb-2">
						<span><strong>Venta:</strong> {{ formatCOP(dispatchResult.ventaTotal) }}</span>
						<span><strong>Costo:</strong> {{ formatCOP(dispatchResult.costoTotal) }}</span>
						<span><strong>Utilidad:</strong> {{ formatCOP(dispatchResult.utilidad) }}</span>
						<span><strong>Margen:</strong> {{ dispatchResult.margen }}%</span>
						<span><strong>Entrega:</strong> {{ dispatchResult.deliveryType }}</span>
					</div>
					<table class="table table-sm table-bordered mb-0">
						<thead class="table-light"><tr><th class="text-end">Cant.</th><th class="text-end">Precio (congelado)</th><th class="text-end">Costo (al despacho)</th><th class="text-end">Utilidad</th></tr></thead>
						<tbody>
							<tr v-for="(l, i) in dispatchResult.lineas" :key="i">
								<td class="text-end">{{ l.quantity }}</td>
								<td class="text-end">{{ formatCOP(l.unitPrice) }}</td>
								<td class="text-end">{{ formatCOP(l.unitCost) }}</td>
								<td class="text-end fw-bold">{{ formatCOP(l.utilidad) }}</td>
							</tr>
						</tbody>
					</table>
				</div>

				<!-- Despacho -->
				<div v-if="dispatchOrder" class="border rounded p-3 mb-4 bg-light">
					<h6 class="fw-bold mb-1"><i class="fa-solid fa-truck-fast me-1"></i> Despachar pedido {{ dispatchOrder.docNumber }} — {{ dispatchOrder.customerName }} <span class="badge bg-info text-dark ms-2">Ruta {{ dispatchOrder.route || "—" }}</span></h6>
					<p class="text-muted mb-3" style="font-size: 0.8rem;">La salida usa el precio CONGELADO del pedido y el costo VIGENTE al despacho.</p>
					<div class="row g-2 mb-3">
						<div class="col-md-3">
							<label class="form-label fw-bold">Bodega *</label>
							<DxSelectBox v-model="dispatchForm.warehouseId" :data-source="kardexStore.warehouses" display-expr="name" value-expr="id" placeholder="Seleccione..." />
						</div>
						<div class="col-md-3">
							<label class="form-label fw-bold">Vendedor *</label>
							<DxSelectBox v-model="dispatchForm.sellerId" :data-source="sellers" display-expr="name" value-expr="id" :search-enabled="true" search-expr="name" placeholder="Seleccione..." />
						</div>
						<div class="col-md-3">
							<label class="form-label fw-bold">Tipo de entrega *</label>
							<DxSelectBox v-model="dispatchForm.deliveryType" :data-source="deliveryTypes" display-expr="label" value-expr="value" />
						</div>
						<div class="col-md-3">
							<label class="form-label">Fecha</label>
							<DxDateBox v-model="dispatchForm.date" type="date" display-format="dd/MM/yyyy" />
						</div>
						<div class="col-md-8">
							<label class="form-label">Notas</label>
							<DxTextArea v-model="dispatchForm.notes" :height="36" placeholder="Opcional" />
						</div>
					</div>

					<!-- Stock insuficiente: autorización explícita -->
					<div v-if="dispatchStockError" class="alert alert-warning">
						<i class="fa-solid fa-triangle-exclamation me-1"></i>
						<strong>Stock insuficiente</strong> en la bodega:
						<ul class="mb-2 mt-1">
							<li v-for="(s, i) in dispatchStockError" :key="i">{{ s.error }}</li>
						</ul>
						<div class="form-check">
							<input class="form-check-input" type="checkbox" id="authDispatch" v-model="dispatchForm.allowInsufficientStock" />
							<label class="form-check-label" for="authDispatch">Autorizo despachar sin stock suficiente (inventario quedará en negativo).</label>
						</div>
					</div>
					<table class="table table-sm table-bordered mb-3">
						<thead class="table-light"><tr><th>Producto</th><th>Presentación</th><th class="text-end">Cant.</th><th class="text-end">Precio congelado</th><th class="text-end">Total</th></tr></thead>
						<tbody>
							<tr v-for="l in dispatchOrder.lines" :key="l.id">
								<td>{{ l.productName }}</td>
								<td>{{ l.presentationName }}</td>
								<td class="text-end">{{ l.quantity }}</td>
								<td class="text-end">{{ formatCOP(l.unitPrice) }}</td>
								<td class="text-end">{{ formatCOP(l.lineTotal) }}</td>
							</tr>
						</tbody>
					</table>
					<div class="d-flex justify-content-between">
						<button class="btn btn-gray" @click.prevent="dispatchOrder = null" :disabled="dispatching"><i class="fa-solid fa-circle-xmark"></i>&nbsp;&nbsp;CANCELAR</button>
						<button class="btn btn-success" @click.prevent="executeDispatch" :disabled="dispatching">
							{{ dispatching ? "DESPACHANDO..." : "DESPACHAR" }}&nbsp;&nbsp;<i class="fa-solid fa-truck-fast"></i>
						</button>
					</div>
				</div>

				<!-- Detalle -->
				<div v-if="viewDetail" class="border rounded p-3 mb-4 bg-light">
					<div class="d-flex justify-content-between align-items-center mb-2">
						<h6 class="fw-bold mb-0">
							Pedido {{ viewDetail.docNumber }}
							<span class="badge ms-2" :class="statusClass[viewDetail.status]">{{ statusLabels[viewDetail.status] }}</span>
							<span class="badge bg-info text-dark ms-2">Ruta {{ viewDetail.route || "—" }}</span>
						</h6>
						<button class="btn btn-sm btn-outline-secondary" @click="viewDetail = null"><i class="fa-solid fa-times"></i> Cerrar</button>
					</div>
					<div class="row g-2 mb-2">
						<div class="col-md-3"><strong>Cliente:</strong> {{ viewDetail.customerName }}</div>
						<div class="col-md-3"><strong>Cotización:</strong> {{ viewDetail.quoteDocNumber }}</div>
						<div class="col-md-3"><strong>Salida:</strong> {{ viewDetail.salesDocNumber || "—" }}</div>
						<div class="col-md-3"><strong>Entrega:</strong> {{ viewDetail.deliveryType || "—" }}</div>
					</div>
					<table class="table table-sm table-bordered mb-0">
						<thead class="table-light"><tr><th>Producto</th><th>Presentación</th><th class="text-end">Cant.</th><th class="text-end">Precio congelado</th><th class="text-end">Total</th><th>Desglose</th></tr></thead>
						<tbody>
							<tr v-for="l in viewDetail.lines" :key="l.id">
								<td>{{ l.productName }}</td>
								<td>{{ l.presentationName }}</td>
								<td class="text-end">{{ l.quantity }}</td>
								<td class="text-end">{{ formatCOP(l.unitPrice) }}</td>
								<td class="text-end">{{ formatCOP(l.lineTotal) }}</td>
								<td><small class="text-muted">{{ l.priceFormula }}</small></td>
							</tr>
						</tbody>
					</table>
				</div>

				<!-- Grid -->
				<DxDataGrid :data-source="gridDataSource" :remote-operations="true" :row-alternation-enabled="true" :show-borders="false" :word-wrap-enabled="true" key-expr="id" @initialized="onGridInitialized">
					<DxSorting mode="single" />
					<DxPaging :page-size="15" />
					<DxPager :visible="true" :show-info="true" :show-navigation-buttons="true" />
					<DxColumn data-field="docNumber" caption="Nro. Pedido" :width="145" />
					<DxColumn data-field="date" caption="Fecha" :width="105" :customize-text="formatDate" />
					<DxColumn data-field="customerName" caption="Cliente" :min-width="170" />
					<DxColumn data-field="route" caption="Ruta" :width="110" />
					<DxColumn data-field="status" caption="Estado" :width="125" cell-template="statusTpl" />
					<template #statusTpl="{ data }">
						<span class="badge" :class="statusClass[data.data.status] || 'bg-secondary'">{{ statusLabels[data.data.status] || data.data.status }}</span>
					</template>
					<DxColumn data-field="total" caption="Total" :width="125" :allow-header-filtering="false" :customize-text="formatCOP" alignment="right" />
					<DxColumn data-field="quoteDocNumber" caption="Cotización" :width="140" />
					<DxColumn data-field="salesDocNumber" caption="Salida" :width="140" />
					<DxColumn data-field="deliveryType" caption="Entrega" :width="120" :customize-text="formatDelivery" />
					<DxColumn :width="150" alignment="center" cell-template="accionesTpl" caption="Acciones" />
					<template #accionesTpl="{ data }">
						<span class="cmds">
							<a v-if="data.data.status === 'PENDING'" title="Despachar" class="cmd-item text-success me-2" @click.prevent="openDispatch(data.data)" href="#"><i class="fa-solid fa-truck-fast fa-lg"></i></a>
							<a v-if="data.data.status === 'PENDING'" title="Anular" class="cmd-item text-danger me-2" @click.prevent="onCancel(data.data)" href="#"><i class="fa-solid fa-ban fa-lg"></i></a>
							<a v-if="data.data.status === 'DISPATCHED'" title="Marcar entregado" class="cmd-item text-primary me-2" @click.prevent="onDeliver(data.data)" href="#"><i class="fa-solid fa-box-open fa-lg"></i></a>
							<a v-if="data.data.status === 'DELIVERED'" title="Cerrar" class="cmd-item text-dark me-2" @click.prevent="onClose(data.data)" href="#"><i class="fa-solid fa-lock fa-lg"></i></a>
							<a title="Ver detalle" class="cmd-item text-secondary" @click.prevent="openDetail(data.data)" href="#"><i class="fa-solid fa-eye fa-lg"></i></a>
						</span>
					</template>
				</DxDataGrid>
			</div>
		</div>
	</div>
</template>
