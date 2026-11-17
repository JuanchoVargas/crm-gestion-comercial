<script setup>
import { computed, onMounted, ref } from "vue";
import { celdaFecha, celdaFechaHora, formatFecha, formatFechaHora, fechaArchivoColombia } from "@/utils/fechas";
import {
	DxColumn,
	DxDataGrid,
	DxLoadPanel,
	DxMasterDetail,
	DxPaging,
	DxSorting,
} from "devextreme-vue/data-grid";
import { DxSelectBox } from "devextreme-vue/select-box";
import { exportGridToExcel } from "@/utils/exportGrid";
import api from "@/utils/api";
import { formatCOP } from "@/utils/dx";
import { showError } from "@/utils/confirm";

// ── Inventario valorizado (Bloque 3, sep 2026): "dónde está la plata invertida",
// navegando Marca → Grupo → Subgrupo → Producto. Cada nivel pide al servidor
// inventory/valuation?level=&brandId=&groupId=&subgroupId=[&warehouseId=]; el total
// del encabezado es el del nivel en que se está. ──
const GUID_EMPTY = "00000000-0000-0000-0000-000000000000";
const LEVELS = ["brand", "group", "subgroup", "product"];
const LEVEL_META = {
	brand: { title: "Marcas", column: "Marca", countCaption: "Productos" },
	group: { title: "Grupos", column: "Grupo", countCaption: "Productos" },
	subgroup: { title: "Subgrupos", column: "Subgrupo", countCaption: "Productos" },
	product: { title: "Productos", column: "Producto", countCaption: "Presentaciones" },
};
const COST_SOURCE_LABEL = {
	LAST_PURCHASE: "Último de compra",
	STANDARD: "Estándar",
	NONE: "Sin costo",
};

// path = niveles ya elegidos: [{ level:'brand', id, name }, { level:'group', ... }, ...]
const path = ref([]);
const level = computed(() => LEVELS[path.value.length]);
const meta = computed(() => LEVEL_META[level.value]);
const isProductLevel = computed(() => level.value === "product");

const warehouses = ref([]);
// "" = Todas (DxSelectBox no admite null como valor seleccionado)
const warehouseId = ref("");

const loading = ref(false);
const data = ref(null);
const rows = computed(() => (data.value?.rows || []).map((r) => ({ ...r, key: r.id || "none" })));

let gridInstance = null;
const onGridInitialized = (e) => { gridInstance = e.component; };

const loadWarehouses = async () => {
	try {
		const r = await api().get("/api/v1/admin/Warehouses", { params: { activeOnly: true } });
		warehouses.value = [{ id: "", name: "Todas" }, ...(r.data?.items || r.data || [])];
	} catch {
		warehouses.value = [{ id: "", name: "Todas" }];
	}
};

const load = async () => {
	loading.value = true;
	try {
		const params = { level: level.value };
		for (const p of path.value) {
			if (p.level === "brand") params.brandId = p.id ?? GUID_EMPTY;
			if (p.level === "group") params.groupId = p.id ?? GUID_EMPTY;
			if (p.level === "subgroup") params.subgroupId = p.id ?? GUID_EMPTY;
		}
		if (warehouseId.value) params.warehouseId = warehouseId.value;
		const r = await api().get("/api/v1/admin/inventory/valuation", { params });
		data.value = r.data;
	} catch (e) {
		showError(e.response?.data?.error || "No se pudo cargar el inventario valorizado.");
		data.value = null;
	} finally {
		loading.value = false;
	}
};

// Clic en una fila: baja un nivel (o expande el detalle en el nivel producto)
const onRowClick = (e) => {
	if (e.rowType !== "data" || !e.data) return;
	if (isProductLevel.value) {
		if (e.component.isRowExpanded(e.key)) e.component.collapseRow(e.key);
		else e.component.expandRow(e.key);
		return;
	}
	path.value = [...path.value, { level: level.value, id: e.data.id, name: e.data.name }];
	load();
};

// Migas de pan: volver a un nivel anterior (index -1 = raíz)
const goTo = (index) => {
	path.value = path.value.slice(0, index + 1);
	load();
};

const onWarehouseChanged = () => load();

// Fila resaltada cuando ese grupo tiene ítems sin costo (valorización incompleta)
const onRowPrepared = (e) => {
	if (e.rowType === "data" && e.data?.itemsWithoutCost > 0) e.rowElement.classList.add("row-without-cost");
};

const fmtUnits = (v) => Number(v || 0).toLocaleString("es-CO", { maximumFractionDigits: 2 });
const fmtPct = (v) => `${Number(v || 0).toLocaleString("es-CO", { minimumFractionDigits: 1, maximumFractionDigits: 1 })}%`;
const costSourceLabel = (s) => COST_SOURCE_LABEL[s] || s || "";

// Exportar el nivel actual. Pasa por el helper común: la hoja lleva su encabezado propio
// (ruta, bodega, total) antes de la tabla, y el nombre usa la fecha de Colombia, no la del
// navegador — quien exporte desde otro huso tenía un archivo fechado otro día.
const exportExcel = () => {
	if (!gridInstance) return;
	exportGridToExcel({ component: gridInstance }, {
		sheetName: "Inventario valorizado",
		fileName: `inventario_valorizado_${level.value}_${fechaArchivoColombia()}.xlsx`,
		moneyFields: ["totalValue"],
		numberFields: ["totalUnits", "itemCount"],
		topLeftCell: { row: 5, column: 1 },
		prepararHoja: (ws) => {
			const crumbs = ["Inventario Valorizado", ...path.value.map((p) => p.name)].join(" › ");
			ws.addRow([crumbs]).font = { bold: true };
			ws.addRow([`Bodega: ${warehouses.value.find((w) => w.id === warehouseId.value)?.name || "Todas"}`]);
			ws.addRow([`Valor total: ${formatCOP(data.value?.totalValue || 0)}`, `Sin costo: ${data.value?.itemsWithoutCost || 0}`]);
			ws.addRow([]);
		},
	});
};

onMounted(async () => {
	await loadWarehouses();
	await load();
});
</script>

<template>
	<div class="container content">
		<div class="card data" id="inventory-valuation">
			<div class="card-header main d-flex justify-content-between align-items-center flex-wrap gap-2">
				<span>
					<i class="fa-solid fa-sack-dollar"></i>
					Inventario &raquo; Inventario Valorizado
				</span>
				<span class="d-flex gap-2 align-items-center">
					<label class="mb-0 text-nowrap">Bodega:</label>
					<DxSelectBox
						v-model:value="warehouseId"
						:data-source="warehouses"
						display-expr="name"
						value-expr="id"
						width="200"
						@value-changed="onWarehouseChanged"
					/>
					<button type="button" class="btn btn-trans" @click.prevent="exportExcel" :disabled="!rows.length" title="Exportar el nivel actual a Excel">
						<i class="fa-solid fa-file-excel"></i>&nbsp;EXPORTAR
					</button>
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<p class="text-muted small mb-3">
					Valor del inventario a costo (último costo de compra o, si no hay, costo estándar), navegable por
					marca, grupo, subgrupo y producto. Haga clic en una fila para entrar; use las migas de pan para volver.
				</p>

				<!-- Migas de pan -->
				<nav class="valuation-breadcrumb mb-3" aria-label="breadcrumb">
					<a href="#" @click.prevent="goTo(-1)" :class="{ current: path.length === 0 }">Inventario Valorizado</a>
					<template v-for="(p, i) in path" :key="i">
						<span class="sep">›</span>
						<a href="#" @click.prevent="goTo(i)" :class="{ current: i === path.length - 1 }">{{ p.name }}</a>
					</template>
				</nav>

				<!-- Totales del nivel -->
				<div class="valuation-summary mb-3">
					<div class="summary-item">
						<div class="label">Valor total</div>
						<div class="value">{{ formatCOP(data?.totalValue || 0) }}</div>
					</div>
					<div class="summary-item">
						<div class="label">Unidades</div>
						<div class="value">{{ fmtUnits(data?.totalUnits) }}</div>
					</div>
					<div class="summary-item">
						<div class="label">Ítems (producto × presentación × bodega)</div>
						<div class="value">{{ data?.itemCount || 0 }}</div>
					</div>
					<div class="summary-item" :class="{ warn: (data?.itemsWithoutCost || 0) > 0 }">
						<div class="label">Sin costo</div>
						<div class="value">
							<i v-if="(data?.itemsWithoutCost || 0) > 0" class="fa-solid fa-triangle-exclamation me-1"></i>
							{{ data?.itemsWithoutCost || 0 }}
						</div>
					</div>
				</div>
				<div v-if="(data?.itemsWithoutCost || 0) > 0" class="alert alert-warning py-2 small mb-3">
					<i class="fa-solid fa-triangle-exclamation me-1"></i>
					Hay <strong>{{ data.itemsWithoutCost }}</strong> ítem(s) con existencia pero sin costo registrado: su valor cuenta como
					$ 0 y la valorización está incompleta. Registre el costo en <strong>Precios &raquo; Costos de compra</strong>
					o mediante una entrada con costo. Las filas resaltadas contienen ítems sin costo.
				</div>

				<h6 class="fw-bold mb-2">{{ meta.title }}</h6>

				<DxDataGrid
					:data-source="rows"
					key-expr="key"
					:show-borders="false"
					:row-alternation-enabled="true"
					:hover-state-enabled="true"
					:word-wrap-enabled="true"
					:no-data-text="loading ? 'Cargando...' : 'Sin existencias en este nivel'"
					@initialized="onGridInitialized"
					@row-click="onRowClick"
					@row-prepared="onRowPrepared"
				>
					<DxLoadPanel :enabled="true" />
					<DxPaging :enabled="false" />
					<DxSorting mode="single" />

					<!-- :visible (no v-if): insertar/quitar columnas en caliente desfasa los encabezados de DevExtreme -->
				<DxColumn data-field="code" caption="C&oacute;digo" :width="130" :visible="isProductLevel" />
					<DxColumn data-field="name" :caption="meta.column" :min-width="200" cell-template="nameTpl" />
					<template #nameTpl="{ data }">
						<span class="name-cell">
							{{ data.data.name }}
							<i v-if="!isProductLevel" class="fa-solid fa-angle-right ms-2 text-muted"></i>
							<i v-else class="fa-solid fa-list ms-2 text-muted" title="Ver detalle por presentación"></i>
						</span>
					</template>
					<DxColumn data-field="itemCount" :caption="meta.countCaption" :width="120" alignment="right" />
					<DxColumn data-field="totalUnits" caption="Unidades" :width="110" alignment="right" :customize-text="(c) => fmtUnits(c.value)" />
					<DxColumn data-field="totalValue" caption="Valor" :width="150" alignment="right" :customize-text="formatCOP" sort-order="desc" />
					<DxColumn data-field="percentage" caption="%" :width="170" cell-template="pctTpl" />
					<template #pctTpl="{ data }">
						<div class="pct-bar" :title="fmtPct(data.data.percentage)">
							<div class="pct-fill" :style="{ width: Math.min(100, Math.max(0, data.data.percentage)) + '%' }"></div>
							<span class="pct-text">{{ fmtPct(data.data.percentage) }}</span>
						</div>
					</template>
					<DxColumn data-field="itemsWithoutCost" caption="Sin costo" :width="95" alignment="right" cell-template="noCostTpl" />
					<template #noCostTpl="{ data }">
						<span v-if="data.data.itemsWithoutCost > 0" class="badge bg-warning text-dark">{{ data.data.itemsWithoutCost }}</span>
						<span v-else class="text-muted">—</span>
					</template>

					<!-- Nivel producto: detalle por presentación × bodega -->
					<DxMasterDetail :enabled="isProductLevel" template="detailTpl" />
					<template #detailTpl="{ data }">
						<table class="table table-sm table-bordered mb-0 detail-table">
							<thead class="table-light">
								<tr>
									<th>Presentaci&oacute;n</th>
									<th>Bodega</th>
									<th class="text-end">Cantidad</th>
									<th class="text-end">Costo unitario</th>
									<th>Origen del costo</th>
									<th class="text-end">Valor</th>
								</tr>
							</thead>
							<tbody>
								<tr v-for="d in data.data.details || []" :key="d.productPresentationId + d.warehouseId" :class="d.costSource === 'NONE' ? 'table-warning' : ''">
									<td>{{ d.presentation || "Unidad base" }}</td>
									<td>{{ d.warehouse }}</td>
									<td class="text-end">{{ fmtUnits(d.quantity) }}</td>
									<td class="text-end">{{ d.costSource === "NONE" ? "—" : formatCOP(d.unitCost) }}</td>
									<td>
										<span class="badge" :class="d.costSource === 'LAST_PURCHASE' ? 'bg-success' : (d.costSource === 'STANDARD' ? 'bg-info text-dark' : 'bg-warning text-dark')">
											{{ costSourceLabel(d.costSource) }}
										</span>
									</td>
									<td class="text-end">{{ formatCOP(d.value) }}</td>
								</tr>
							</tbody>
						</table>
					</template>
				</DxDataGrid>
			</div>
		</div>
	</div>
</template>

<style scoped>
.valuation-breadcrumb {
	font-size: 1rem;
}
.valuation-breadcrumb a {
	text-decoration: none;
	color: #0d6efd;
}
.valuation-breadcrumb a.current {
	color: #212529;
	font-weight: 600;
	pointer-events: none;
}
.valuation-breadcrumb .sep {
	margin: 0 8px;
	color: #6c757d;
}
.valuation-summary {
	display: flex;
	flex-wrap: wrap;
	gap: 12px;
}
.summary-item {
	flex: 1 1 180px;
	border: 1px solid #dee2e6;
	border-radius: 6px;
	padding: 10px 14px;
	background: #f8f9fa;
}
.summary-item .label {
	font-size: 0.78rem;
	color: #6c757d;
	text-transform: uppercase;
}
.summary-item .value {
	font-size: 1.3rem;
	font-weight: 700;
}
.summary-item.warn {
	border-color: #ffc107;
	background: #fff3cd;
}
.summary-item.warn .value {
	color: #856404;
}
.name-cell {
	cursor: pointer;
	font-weight: 500;
}
.pct-bar {
	position: relative;
	height: 20px;
	background: #e9ecef;
	border-radius: 4px;
	overflow: hidden;
}
.pct-fill {
	height: 100%;
	background: #0d6efd;
	opacity: 0.55;
}
.pct-text {
	position: absolute;
	inset: 0;
	display: flex;
	align-items: center;
	justify-content: center;
	font-size: 0.8rem;
	font-weight: 600;
}
.row-without-cost {
	background-color: #fff3cd !important;
}
.detail-table {
	font-size: 0.9rem;
}
:deep(.dx-datagrid-rowsview .dx-row.dx-data-row) {
	cursor: pointer;
}
</style>
