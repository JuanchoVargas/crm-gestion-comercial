<script setup>
import { ref, onMounted, computed } from "vue";
import { DxSelectBox } from "devextreme-vue/select-box";
import {
	DxDataGrid,
	DxColumn,
	DxEditing,
	DxSelection,
	DxSummary,
	DxTotalItem,
	DxSorting,
	DxPaging,
	DxScrolling,
	DxLoadPanel,
} from "devextreme-vue/data-grid";
import { useRouter } from "vue-router";
import { usePurchaseSuggestionsStore } from "@/stores/modules/_purchaseSuggestions";
import api from "@/utils/api";
import { confirmAction, showSuccess, showError, showWarning } from "@/utils/confirm";

const store = usePurchaseSuggestionsStore();
const router = useRouter();

const CHOOSE = "Elegir proveedor";
const NONE = "Sin proveedor asignado";

const rows = ref([]);
const warehouses = ref([]);
const warehouseFilter = ref(null);
const skippedNoMin = ref(0);
const loading = ref(false);
const gridRef = ref(null);

const hayFaltantes = computed(() => rows.value.length > 0);
const haySinProveedor = computed(() => rows.value.some((r) => r.supplierName === NONE));
const hayElegir = computed(() => rows.value.some((r) => r.supplierName === CHOOSE));

const formatCOP = (v) =>
	new Intl.NumberFormat("es-CO", { style: "currency", currency: "COP", maximumFractionDigits: 0 }).format(v || 0);

const loadWarehouses = async () => {
	try {
		const r = await api().get("/api/v1/admin/Warehouses", { params: { activeOnly: true } });
		warehouses.value = [{ id: null, name: "Todas las bodegas" }, ...(r.data || [])];
	} catch (e) {
		console.warn("No se pudieron cargar bodegas", e);
	}
};

const toRow = (l, supplierId, supplierName) => ({
	key: `${l.productPresentationId}|${l.warehouseId}`,
	supplierId,
	supplierName,
	candidateSuppliers: l.candidateSuppliers || [],
	inDraftOc: !!l.inDraftOc,
	productId: l.productId,
	productPresentationId: l.productPresentationId,
	productCode: l.productCode,
	productName: l.productName,
	presentationName: l.presentationName,
	supplierCode: l.supplierCode,
	brandName: l.brandName,
	warehouseId: l.warehouseId,
	warehouseName: l.warehouseName,
	currentStock: l.currentStock,
	minStock: l.minStock,
	maxStock: l.maxStock,
	suggestedQty: l.suggestedQty,
	unitCost: l.unitCost,
});

const loadSuggestions = async () => {
	loading.value = true;
	try {
		const data = await store.fetchSuggestions(warehouseFilter.value);
		skippedNoMin.value = data.skippedNoMinStock || 0;
		const flat = [];
		for (const g of data.groups || []) {
			for (const l of g.lines) flat.push(toRow(l, g.supplierId, g.supplierName));
		}
		for (const l of data.chooseSupplier?.lines || []) flat.push(toRow(l, null, CHOOSE));
		for (const l of data.unassigned?.lines || []) flat.push(toRow(l, null, NONE));
		rows.value = flat;
	} catch (e) {
		showError("No se pudo cargar el sugerido de compra.");
	} finally {
		loading.value = false;
	}
};

const onInitialized = (e) => (gridRef.value = e.component);

// Reasignar proveedor de una línea (dropdown por fila con solo los candidatos).
const onSupplierPick = (row, supplierId) => {
	const sup = (row.candidateSuppliers || []).find((s) => s.id === supplierId);
	row.supplierId = supplierId || null;
	row.supplierName = sup ? sup.name : (row.candidateSuppliers.length > 1 ? CHOOSE : NONE);
	if (gridRef.value) gridRef.value.refresh();
};

const rowClass = (e) => {
	if (e.rowType === "data" && e.data?.inDraftOc) e.rowElement.classList.add("row-in-draft");
};

const buildGroups = (selected) => {
	const map = new Map();
	for (const r of selected) {
		const k = `${r.supplierId}|${r.warehouseId}`;
		if (!map.has(k)) map.set(k, { supplierId: r.supplierId, warehouseId: r.warehouseId, lines: [] });
		map.get(k).lines.push({
			productId: r.productId,
			productPresentationId: r.productPresentationId,
			quantity: r.suggestedQty,
			unitCost: r.unitCost || 0,
		});
	}
	return [...map.values()];
};

const doGenerate = async (groups, force) => {
	const res = await store.generateOrders(groups, force);
	const n = res.created?.length || 0;
	showSuccess(`${n} orden(es) de compra creada(s) en BORRADOR. Revíselas en Compras → Órdenes de compra.`);
	await loadSuggestions();
};

const generar = async () => {
	const grid = gridRef.value;
	if (!grid) return;
	const selected = grid.getSelectedRowsData();
	if (!selected.length) {
		showWarning("Seleccione al menos una línea para generar la orden.");
		return;
	}
	const sinProveedor = selected.filter((r) => !r.supplierId);
	const conProveedor = selected.filter((r) => r.supplierId && r.suggestedQty > 0);
	if (!conProveedor.length) {
		showWarning("Las líneas seleccionadas no tienen proveedor. Elija el proveedor en la columna Proveedor (o vincule la marca a un proveedor).");
		return;
	}

	const groups = buildGroups(conProveedor);
	let msg = `Se generarán ${groups.length} orden(es) de compra en BORRADOR.`;
	if (sinProveedor.length) msg += ` ${sinProveedor.length} línea(s) sin proveedor se omitirán.`;
	msg += " ¿Continuar?";
	if (!(await confirmAction(msg))) return;

	try {
		await doGenerate(groups, false);
	} catch (e) {
		// #3 — solapamiento con OC borrador existente → confirmar y forzar
		if (e?.response?.status === 409 && e.response.data?.warning === "duplicate") {
			const conflicts = e.response.data.conflicts || [];
			const detalle = conflicts
				.map((c) => `• ${c.supplierName}: ${c.products.join(", ")}`)
				.join("<br>");
			const ok = await confirmAction(
				`Ya existe una orden en borrador con algunos de estos productos:<br>${detalle}<br><br>¿Generar de todas formas?`
			);
			if (!ok) return;
			try {
				await doGenerate(groups, true);
			} catch (e2) {
				showError(e2?.response?.data?.error || "No se pudieron generar las órdenes.");
			}
		} else {
			showError(e?.response?.data?.error || "No se pudieron generar las órdenes.");
		}
	}
};

const irACompras = () => router.push({ name: "purchase-orders" });

onMounted(async () => {
	await loadWarehouses();
	await loadSuggestions();
});
</script>

<template>
	<div class="container content">
		<div class="card content">
			<div class="card-header main d-flex justify-content-between align-items-center">
				<span><i class="fa-solid fa-lightbulb"></i>&nbsp; Compras &raquo; Sugerido de compra</span>
				<span class="d-flex gap-2 align-items-center">
					<DxSelectBox
						:data-source="warehouses"
						v-model="warehouseFilter"
						display-expr="name"
						value-expr="id"
						:width="220"
						@value-changed="loadSuggestions"
					/>
					<button type="button" class="btn btn-trans" title="Recalcular" @click.prevent="loadSuggestions">
						<i class="fa-solid fa-rotate"></i>&nbsp;Recalcular
					</button>
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<p class="text-muted small mb-2">
					El sistema propone qué comprar a partir de los faltantes (stock por debajo del mínimo). Cada línea trae
					su <strong>proveedor</strong> (el de la marca); si la marca tiene varios, elíjalo en la columna
					<strong>Proveedor</strong>. Ajuste cantidades/costos, seleccione y genere las órdenes en borrador
					(una por proveedor).
				</p>

				<div v-if="skippedNoMin > 0" class="alert alert-info py-2 small">
					<i class="fa-solid fa-circle-info me-1"></i>
					{{ skippedNoMin }} producto(s) sin stock mínimo definido no se sugieren. Defínalo en
					<strong>Inventario &raquo; Existencias</strong> (columna Stock mínimo, editable) para que aparezcan aquí.
				</div>

				<div v-if="hayElegir" class="alert alert-primary py-2 small">
					<i class="fa-solid fa-hand-pointer me-1"></i>
					Hay líneas en <strong>"{{ CHOOSE }}"</strong>: su marca tiene varios proveedores. Elija el proveedor en
					la columna <strong>Proveedor</strong> de cada línea antes de generar la orden.
				</div>

				<div v-if="haySinProveedor" class="alert alert-warning py-2 small">
					<i class="fa-solid fa-triangle-exclamation me-1"></i>
					Hay líneas en <strong>"{{ NONE }}"</strong>: su marca no tiene proveedor vinculado, por eso no se pueden
					convertir en orden de compra. Vincule la marca a un proveedor en
					<strong>Proveedores &raquo; (editar) &raquo; Marcas que le compro</strong> y pulse Recalcular.
				</div>

				<div v-if="!hayFaltantes && !loading" class="alert alert-success py-3">
					<i class="fa-solid fa-circle-check me-1"></i>
					No hay faltantes: todo el inventario con mínimo definido está por encima de su nivel mínimo.
				</div>

				<div v-show="hayFaltantes">
					<div class="d-flex justify-content-end mb-2 gap-2">
						<button type="button" class="btn btn-gray" @click.prevent="irACompras">
							<i class="fa-solid fa-file-invoice me-1"></i>Ir a Compras
						</button>
						<button type="button" class="btn btn-main" @click.prevent="generar">
							<i class="fa-solid fa-cart-plus me-1"></i>Generar órdenes de compra
						</button>
					</div>

					<DxDataGrid
						:data-source="rows"
						key-expr="key"
						:show-borders="true"
						:row-alternation-enabled="true"
						:column-auto-width="true"
						@initialized="onInitialized"
						@row-prepared="rowClass"
					>
						<DxLoadPanel :enabled="true" />
						<DxScrolling mode="standard" />
						<DxSorting mode="multiple" />
						<DxPaging :page-size="50" />
						<DxSelection mode="multiple" :allow-select-all="true" show-check-boxes-mode="always" />
						<DxEditing :allow-updating="true" mode="cell" :use-icons="true" />

						<DxColumn
							data-field="supplierName"
							caption="Proveedor"
							:width="220"
							:allow-editing="false"
							sort-order="asc"
							cell-template="supplierTpl"
						/>
						<template #supplierTpl="{ data }">
							<div class="d-flex align-items-center gap-1">
								<DxSelectBox
									v-if="data.data.candidateSuppliers.length > 1"
									:value="data.data.supplierId"
									:data-source="data.data.candidateSuppliers"
									display-expr="name"
									value-expr="id"
									:show-clear-button="false"
									width="100%"
									placeholder="Elegir proveedor..."
									@value-changed="(e) => onSupplierPick(data.data, e.value)"
								/>
								<span v-else :class="{ 'text-warning fw-bold': data.data.supplierName === NONE }">
									{{ data.data.supplierName }}
								</span>
							</div>
						</template>

						<DxColumn data-field="inDraftOc" caption="OC" :width="60" :allow-editing="false" alignment="center" cell-template="dupTpl" />
						<template #dupTpl="{ data }">
							<i
								v-if="data.data.inDraftOc"
								class="fa-solid fa-triangle-exclamation text-warning"
								title="Este producto ya está en una orden de compra en borrador — evite duplicar."
							></i>
						</template>

						<DxColumn data-field="brandName" caption="Marca" :width="120" :allow-editing="false" />
						<DxColumn data-field="productCode" caption="Código" :width="110" :allow-editing="false" />
						<DxColumn data-field="supplierCode" caption="Cód. prov." :width="110" :allow-editing="false" />
						<DxColumn data-field="productName" caption="Producto" :min-width="200" :allow-editing="false" />
						<DxColumn data-field="presentationName" caption="Presentación" :width="150" :allow-editing="false" />
						<DxColumn data-field="warehouseName" caption="Bodega" :width="130" :allow-editing="false" />
						<DxColumn data-field="currentStock" caption="Stock" data-type="number" :width="80" :allow-editing="false" />
						<DxColumn data-field="minStock" caption="Mín." data-type="number" :width="70" :allow-editing="false" />
						<DxColumn data-field="maxStock" caption="Máx." data-type="number" :width="70" :allow-editing="false" />
						<DxColumn data-field="suggestedQty" caption="Sugerido" data-type="number" :width="100" alignment="right" />
						<DxColumn data-field="unitCost" caption="Costo unit." data-type="number" format="currency" :width="120" alignment="right" />

						<DxSummary>
							<DxTotalItem column="productName" summary-type="count" display-format="Líneas: {0}" />
							<DxTotalItem column="suggestedQty" summary-type="sum" display-format="Cantidad total: {0}" />
						</DxSummary>
					</DxDataGrid>
				</div>
			</div>
		</div>
	</div>
</template>

<style scoped>
:deep(.row-in-draft) {
	background-color: #fff3cd !important;
}
</style>
