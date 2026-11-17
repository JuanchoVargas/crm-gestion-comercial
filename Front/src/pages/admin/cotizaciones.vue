<script setup>
import { ref, computed, nextTick, onMounted } from "vue";
import { celdaFecha, celdaFechaHora, formatFecha, formatFechaHora, inicioDiaZ, finDiaExclusivoZ, hoyColombia, primerDiaMesColombia, customizeCellFechas } from "@/utils/fechas";
import { DxSelectBox, DxDateBox, DxNumberBox, DxTextArea } from "devextreme-vue";
import { DxColumn, DxDataGrid, DxPager, DxPaging, DxSorting } from "devextreme-vue/data-grid";
import api from "@/utils/api";
import { buildDxCustomStore, formatCOP } from "@/utils/dx";
import { useQuotesStore } from "@/stores/modules/_quotes";
import ProductPresentationSearch from "@/components/shared/ProductPresentationSearch.vue";
import { useDocumentLines } from "@/composables/useDocumentLines";
import { confirmAction, showError } from "@/utils/confirm";

// Cierre de Ventas — Cotizaciones con precio EDITABLE por línea (REQ1) y lista de
// precios de CABECERA opcional (REQ2). Al aprobar, el precio (editado o de lista)
// queda CONGELADO y se genera el pedido.
// 2026-09-01 (Bloque 4): se retiraron Plantilla / Importar líneas / Recalcular
// precios del formulario. El recálculo sigue vivo pero AUTOMÁTICO: se dispara al
// cambiar el cliente o la lista de cabecera (y al agregar cada línea).
const quotesStore = useQuotesStore();

const customers = ref([]);
const priceLists = ref([]);

const statusLabels = { DRAFT: "BORRADOR", SENT: "ENVIADA", APPROVED: "APROBADA", REJECTED: "RECHAZADA" };
const statusClass = { DRAFT: "bg-secondary", SENT: "bg-primary", APPROVED: "bg-success", REJECTED: "bg-danger" };

let gridInstance = null;
const gridDataSource = buildDxCustomStore({ endpoint: "/api/v1/admin/quotes/dx", key: "id" });
const onGridInitialized = (e) => { gridInstance = e.component; };
const refreshGrid = () => { if (gridInstance) gridInstance.refresh(); };

const resultMessage = ref(null);

// ── Form ──
const showForm = ref(false);
const saving = ref(false);
const editingId = ref(null);
const emptyForm = () => ({
	date: new Date(),
	customerId: null,
	priceListId: null,
	validUntil: null,
	notes: "",
});
const form = ref(emptyForm());

// ── Líneas: mecánica compartida con Órdenes de Compra (Bloque 1, 2026-09-01) ──
// Cada línea tiene `_uid` único (key del v-for) y nace como objeto nuevo.
const { lines, addLine, removeLine, setLines, clear: clearLines, lineTotal, total: formTotal } =
	useDocumentLines({ qtyField: "quantity", priceField: "unitPrice" });

// Guarda contra marcar "editado" cuando el precio se setea programáticamente
let recalcing = false;

// El buscador es la ÚNICA forma de agregar líneas (sin cascada Marca/Grupo/Subgrupo)
const onQuickAdd = (item) => {
	addLine({
		productId: item.productId,
		productPresentationId: item.productPresentationId,
		productName: item.name,
		presentationName: item.presentationDisplayName,
		quantity: 1,
		unitPrice: null,
		_listPrice: null,
		_edited: false,
	});
	recalc(false);
};

// Precio editado manualmente (REQ1): se marca cuando el usuario cambia el número
const onPriceChanged = (line, e) => {
	if (recalcing) return;
	if (e.value == null) { line._edited = false; return; }
	line._edited = line._listPrice == null || Number(e.value) !== Number(line._listPrice);
};

// Recalcular precios de todas las líneas con la lista de cabecera (o del cliente).
// Si hay ediciones manuales y no se fuerza, pide confirmación para sobrescribirlas.
// `ask=false` (reabrir un borrador): resuelve la lista sin preguntar y respeta
// los precios editados a mano — solo rellena los que estaban vacíos.
const recalc = async (force = false, ask = true) => {
	if (!form.value.customerId) return;
	const valid = lines.value.filter((l) => l.productPresentationId);
	if (!valid.length) return;
	if (!force && ask && lines.value.some((l) => l._edited)) {
		force = await confirmAction("Hay precios editados manualmente. ¿Recalcular y sobrescribir los precios editados?");
	}
	try {
		const res = await quotesStore.resolveLines(
			form.value.customerId, form.value.priceListId,
			valid.map((l) => ({ productPresentationId: l.productPresentationId, quantity: Number(l.quantity) || 1 })));
		const byPp = {};
		(res.rows || []).forEach((r) => { byPp[r.productPresentationId] = r; });
		recalcing = true;
		for (const l of lines.value) {
			if (!l.productPresentationId) continue;
			const r = byPp[l.productPresentationId];
			if (!r || !r.found) { l._listPrice = null; continue; }
			l._listPrice = r.listUnitPrice;
			if (force || !l._edited) { l.unitPrice = r.listUnitPrice; l._edited = false; }
		}
		await nextTick();
		recalcing = false;
	} catch (e) {
		recalcing = false;
		showError(e.response?.data?.error || "Error al recalcular precios.");
	}
};

// Al cambiar la lista de cabecera o el cliente → recalcular (REQ2)
const onHeaderPricingChanged = () => { recalc(false); };

const lineDiscount = (l) => {
	if (l._listPrice == null || l.unitPrice == null) return 0;
	return Math.max(0, Number(l._listPrice) - Number(l.unitPrice)) * (Number(l.quantity) || 0);
};

const openNew = () => { form.value = emptyForm(); clearLines(); editingId.value = null; preview.value = null; showForm.value = true; };
const openEdit = async (row) => {
	if (row.status !== "DRAFT") return;
	try {
		const doc = await quotesStore.fetchById(row.id);
		form.value = {
			date: new Date(doc.date),
			customerId: doc.customerId,
			priceListId: doc.priceListId || null,
			validUntil: doc.validUntil ? new Date(doc.validUntil) : null,
			notes: doc.notes || "",
		};
		setLines(doc.lines.map((l) => ({
			productId: l.productId,
			productPresentationId: l.productPresentationId,
			productName: l.productName,
			presentationName: l.presentationName,
			quantity: l.quantity,
			unitPrice: l.unitPrice,
			_listPrice: l.listUnitPrice,
			_edited: !!l.isPriceEdited,
		})));
		editingId.value = doc.id;
		preview.value = null;
		showForm.value = true;
		// 2026-09-03: en BORRADOR el API no persiste los precios no editados (se
		// congelan al aprobar), así que al reabrir se vuelven a resolver por lista
		// para que la línea no quede en "—" / "Sin precio de lista".
		await recalc(false, false);
	} catch { showError("Error al cargar la cotización."); }
};
const onCancelForm = () => { showForm.value = false; form.value = emptyForm(); clearLines(); editingId.value = null; };

const save = async () => {
	if (!form.value.customerId) { showError("Cliente es requerido."); return; }
	if (!lines.value.length) { showError("Agregue al menos un producto con el buscador."); return; }
	if (lines.value.some((l) => !l.productId || !l.productPresentationId || !l.quantity || Number(l.quantity) <= 0)) {
		showError("Todas las líneas necesitan cantidad mayor a 0.");
		return;
	}
	saving.value = true;
	try {
		const payload = {
			date: form.value.date,
			customerId: form.value.customerId,
			priceListId: form.value.priceListId || null,
			validUntil: form.value.validUntil || null,
			notes: form.value.notes || null,
			lines: lines.value.map((l) => ({
				productId: l.productId,
				productPresentationId: l.productPresentationId,
				quantity: Number(l.quantity),
				// REQ1: solo se manda el precio si fue editado manualmente
				unitPrice: l._edited ? Number(l.unitPrice) : null,
				priceEdited: !!l._edited,
			})),
		};
		if (editingId.value) await quotesStore.update(editingId.value, payload);
		else await quotesStore.create(payload);
		resultMessage.value = { text: "Cotización guardada como borrador.", type: "success" };
		onCancelForm();
		refreshGrid();
	} catch (e) {
		showError(e.response?.data?.error || "Error al guardar.");
	} finally { saving.value = false; }
};

// ── Vista previa de precios (motor, al vuelo, desde el grid) ──
const preview = ref(null);
const previewFor = ref(null);
const loadPreview = async (row) => {
	try {
		preview.value = await quotesStore.previewPrices(row.id);
		previewFor.value = row.docNumber || "(borrador)";
	} catch (e) { showError(e.response?.data?.error || "Error en la vista previa."); }
};

// ── Transiciones ──
const doAction = async (fn, msg) => {
	resultMessage.value = null;
	try {
		const r = await fn();
		resultMessage.value = { text: msg(r), type: "success" };
		refreshGrid();
	} catch (e) {
		const detail = e.response?.data?.details?.map((d) => d.error).join(" | ");
		resultMessage.value = { text: detail || e.response?.data?.error || "Error.", type: "danger" };
	}
};
const onSend = async (row) => {
	if (!(await confirmAction("¿Enviar la cotización? Se generará el número COT."))) return;
	await doAction(() => quotesStore.send(row.id), (r) => `Cotización enviada: ${r.docNumber}`);
};
const onApprove = async (row) => {
	if (!(await confirmAction("¿Aprobar la cotización?<br>El precio de cada línea quedará CONGELADO y se generará el pedido."))) return;
	await doAction(() => quotesStore.approve(row.id), (r) => `Cotización aprobada. Pedido generado: ${r.orderDocNumber} (ruta ${r.route || "—"}).`);
};
const onReject = async (row) => {
	if (!(await confirmAction("¿Rechazar la cotización?"))) return;
	await doAction(() => quotesStore.reject(row.id), () => "Cotización rechazada.");
};
const onDelete = async (row) => {
	if (!(await confirmAction("¿Eliminar este borrador de cotización?"))) return;
	await doAction(() => quotesStore.deleteDraft(row.id), () => "Borrador eliminado.");
};


onMounted(async () => {
	try {
		const c = await api().get("/api/v1/admin/customers", { params: { activeOnly: true } });
		customers.value = c.data?.items || c.data || [];
	} catch (e) { console.error("Error cargando clientes", e); }
	try {
		const r = await api().get("/api/v1/admin/price-lists/lookup");
		priceLists.value = r.data?.items || r.data || [];
	} catch (e) { console.error("Error cargando listas de precios", e); }
});
// 2026-09-18 (H6): formateo único en hora Colombia — ver src/utils/fechas.js
const formatDate = celdaFecha;
</script>

<template>
	<div class="container content">
		<div class="card data" id="cotizaciones">
			<div class="card-header main d-flex justify-content-between">
				<span><i class="fa-solid fa-file-signature"></i> Ventas &raquo; Cotizaciones</span>
				<span>
					<button v-if="!showForm" type="button" class="btn btn-trans" @click.prevent="openNew">
						<i class="fa-solid fa-square-plus"></i>&nbsp;NUEVA COTIZACIÓN
					</button>
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<div v-if="resultMessage" class="alert mb-3" :class="`alert-${resultMessage.type}`">
					<span style="white-space: pre-line;">{{ resultMessage.text }}</span>
					<button type="button" class="btn-close float-end" @click="resultMessage = null"></button>
				</div>

				<!-- Vista previa de precios del motor (desde el grid) -->
				<div v-if="preview" class="border rounded p-3 mb-4" style="background-color: #fff8e1;">
					<div class="d-flex justify-content-between align-items-center mb-2">
						<h6 class="fw-bold mb-0"><i class="fa-solid fa-calculator me-1"></i> Precios calculados — {{ previewFor }}</h6>
						<button type="button" class="btn-close" @click="preview = null"></button>
					</div>
					<table class="table table-sm table-bordered mb-2">
						<thead class="table-light">
							<tr><th>Producto</th><th>Presentación</th><th class="text-end">Cant.</th><th class="text-end">Lista</th><th class="text-end">Cotizado</th><th class="text-end">Descuento</th><th class="text-end">Total</th></tr>
						</thead>
						<tbody>
							<tr v-for="(l, i) in preview.lines" :key="i" :class="{ 'table-danger': !l.found }">
								<td>{{ l.productName }}</td>
								<td>{{ l.presentationName }}</td>
								<td class="text-end">{{ l.quantity }}</td>
								<td class="text-end">{{ l.found ? formatCOP(l.listUnitPrice) : "—" }}</td>
								<td class="text-end">{{ l.found ? formatCOP(l.unitPrice) : "—" }}<span v-if="l.isPriceEdited" class="badge bg-info text-dark ms-1">editado</span></td>
								<td class="text-end">{{ l.found ? formatCOP(l.descuento) : "—" }}</td>
								<td class="text-end">{{ l.found ? formatCOP(l.lineTotal) : "—" }}<small v-if="!l.found" class="text-muted d-block">{{ l.error }}</small></td>
							</tr>
						</tbody>
						<tfoot>
							<tr class="fw-bold"><td colspan="6" class="text-end">Total:</td><td class="text-end">{{ formatCOP(preview.total) }}</td></tr>
						</tfoot>
					</table>
					<small class="text-muted">El precio queda CONGELADO al aprobar; hasta entonces esta vista se calcula en el momento.</small>
				</div>

				<!-- Form -->
				<div v-if="showForm" class="border rounded p-3 mb-4 bg-light">
					<h6 class="fw-bold mb-2">{{ editingId ? "Editar Cotización (Borrador)" : "Nueva Cotización" }}</h6>
					<div class="row g-2 mb-3">
						<div class="col-md-4">
							<label class="form-label fw-bold">Cliente *</label>
							<DxSelectBox v-model="form.customerId" :data-source="customers" display-expr="name" value-expr="id" :search-enabled="true" search-expr="name" placeholder="Buscar cliente..." :show-clear-button="true" @value-changed="onHeaderPricingChanged" />
						</div>
						<div class="col-md-3">
							<label class="form-label fw-bold">Lista de precios</label>
							<DxSelectBox v-model="form.priceListId" :data-source="priceLists" display-expr="name" value-expr="id" placeholder="(La del cliente)" :show-clear-button="true" @value-changed="onHeaderPricingChanged" />
						</div>
						<div class="col-md-2">
							<label class="form-label">Válida hasta</label>
							<DxDateBox v-model="form.validUntil" type="date" display-format="dd/MM/yyyy" :show-clear-button="true" />
						</div>
						<div class="col-md-3">
							<label class="form-label">Notas</label>
							<DxTextArea v-model="form.notes" :height="36" placeholder="Opcional" />
						</div>
					</div>
					<p v-if="form.priceListId" class="text-muted mb-2" style="font-size: 0.8rem;">
						<i class="fa-solid fa-circle-info me-1"></i>Esta cotización usa una lista distinta a la del cliente. Todas las líneas se resuelven con la lista elegida.
					</p>

					<!-- Buscador rápido — agrega una línea directo, sin cascada Marca→Grupo→Subgrupo -->
					<div class="mb-2">
						<label class="form-label mb-1 small fw-bold">Buscar y agregar producto</label>
						<ProductPresentationSearch @select="onQuickAdd" />
					</div>

					<h6 class="fw-bold mt-2 mb-2">Líneas <small class="text-muted fw-normal">— precio automático por lista (se recalcula al cambiar cliente o lista), editable por línea</small></h6>

					<!-- Líneas: producto + presentación (agregados por el buscador) + cantidad + precio editable -->
					<p v-if="!lines.length" class="text-muted fst-italic mb-2">Aún no ha agregado productos. Use el buscador de arriba.</p>
					<div v-for="(line, idx) in lines" :key="line._uid" class="border rounded p-2 mb-2">
						<div class="row g-2 align-items-end">
							<div class="col-md-7">
								<label v-if="idx === 0" class="form-label fw-bold small">Producto</label>
								<div class="fw-bold">{{ line.productName }}</div>
								<div class="text-muted small">{{ line.presentationName }}</div>
							</div>
							<div class="col-md-2">
								<label v-if="idx === 0" class="form-label fw-bold small">Cantidad *</label>
								<DxNumberBox v-model="line.quantity" :min="1" :step="1" :show-spin-buttons="true" format="#,##0" />
							</div>
							<div class="col-md-2">
								<label v-if="idx === 0" class="form-label fw-bold small">Precio</label>
								<DxNumberBox v-model="line.unitPrice" format="#,##0" :min="0" placeholder="—" @value-changed="(e) => onPriceChanged(line, e)" />
								<small v-if="line._listPrice != null && lineDiscount(line) > 0" class="text-success">Dcto: {{ formatCOP(lineDiscount(line)) }}</small>
								<small v-else-if="line._listPrice != null" class="text-muted">Lista: {{ formatCOP(line._listPrice) }}</small>
								<small v-else-if="form.customerId" class="text-warning">Sin precio de lista</small>
							</div>
							<div class="col-md-1">
								<button class="btn btn-sm btn-outline-danger" @click.prevent="removeLine(line._uid)" title="Quitar línea"><i class="fa-solid fa-trash"></i></button>
							</div>
						</div>
					</div>

					<!-- F4: total en vivo, visible mientras se arman las líneas -->
					<div class="d-flex justify-content-between align-items-center mt-2 mb-3 px-3 py-2 rounded border" style="position: sticky; bottom: 0; background-color: #eef5fa; z-index: 1;">
						<span class="fw-bold fs-5">Total Cotización <small class="text-muted fw-normal">({{ lines.length }} línea{{ lines.length === 1 ? "" : "s" }})</small></span>
						<span class="fw-bold fs-4 color-main-700">{{ formatCOP(formTotal) }}</span>
					</div>

					<div class="d-flex justify-content-between mt-3">
						<a class="btn btn-gray" @click.prevent="onCancelForm"><i class="fa-solid fa-circle-xmark"></i>&nbsp;&nbsp;CANCELAR</a>
						<a class="btn btn-main" @click.prevent="save" :class="{ disabled: saving }">
							{{ saving ? "GUARDANDO..." : "GUARDAR BORRADOR" }}&nbsp;&nbsp;<i class="fa-solid fa-floppy-disk"></i>
						</a>
					</div>
				</div>

				<!-- Grid -->
				<DxDataGrid :data-source="gridDataSource" :remote-operations="true" :row-alternation-enabled="true" :show-borders="false" :word-wrap-enabled="true" key-expr="id" @initialized="onGridInitialized">
					<DxSorting mode="single" />
					<DxPaging :page-size="15" />
					<DxPager :visible="true" :show-info="true" :show-navigation-buttons="true" />
					<DxColumn data-field="docNumber" caption="Nro. Cotización" :width="150" />
					<DxColumn data-field="date" caption="Fecha" :width="105" :customize-text="formatDate" />
					<DxColumn data-field="customerName" caption="Cliente" :min-width="180" />
					<DxColumn data-field="status" caption="Estado" :width="120" cell-template="statusTpl" />
					<template #statusTpl="{ data }">
						<span class="badge" :class="statusClass[data.data.status] || 'bg-secondary'">{{ statusLabels[data.data.status] || data.data.status }}</span>
					</template>
					<DxColumn data-field="total" caption="Total" :width="125" :allow-header-filtering="false" :customize-text="formatCOP" alignment="right" />
					<DxColumn data-field="orderDocNumber" caption="Pedido" :width="140" />
					<DxColumn data-field="validUntil" caption="Válida hasta" :width="115" :customize-text="formatDate" />
					<DxColumn :width="170" alignment="center" cell-template="accionesTpl" caption="Acciones" />
					<template #accionesTpl="{ data }">
						<span class="cmds">
							<a title="Ver precios calculados" class="cmd-item color-main-600 me-2" @click.prevent="loadPreview(data.data)" href="#"><i class="fa-solid fa-calculator fa-lg"></i></a>
							<a v-if="data.data.status === 'DRAFT'" title="Editar" class="cmd-item color-main-600 me-2" @click.prevent="openEdit(data.data)" href="#"><i class="fa-solid fa-pen-to-square fa-lg"></i></a>
							<a v-if="data.data.status === 'DRAFT'" title="Enviar" class="cmd-item text-primary me-2" @click.prevent="onSend(data.data)" href="#"><i class="fa-solid fa-paper-plane fa-lg"></i></a>
							<a v-if="data.data.status === 'SENT'" title="Aprobar (genera pedido)" class="cmd-item text-success me-2" @click.prevent="onApprove(data.data)" href="#"><i class="fa-solid fa-circle-check fa-lg"></i></a>
							<a v-if="data.data.status === 'DRAFT' || data.data.status === 'SENT'" title="Rechazar" class="cmd-item text-danger me-2" @click.prevent="onReject(data.data)" href="#"><i class="fa-solid fa-ban fa-lg"></i></a>
							<a v-if="data.data.status === 'DRAFT'" title="Eliminar" class="cmd-item text-danger" @click.prevent="onDelete(data.data)" href="#"><i class="fa-solid fa-trash fa-lg"></i></a>
						</span>
					</template>
				</DxDataGrid>
			</div>
		</div>
	</div>
</template>
