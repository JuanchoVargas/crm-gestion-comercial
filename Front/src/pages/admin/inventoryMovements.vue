<script setup>
import { ref, onMounted } from "vue";
import { celdaFecha, celdaFechaHora, formatFecha, formatFechaHora, inicioDiaZ, finDiaExclusivoZ, hoyColombia, primerDiaMesColombia, fechaArchivoColombia } from "@/utils/fechas";
import { DxSelectBox, DxDateBox } from "devextreme-vue";
import {
	DxColumn,
	DxDataGrid,
	DxExport,
	DxFilterRow,
	DxHeaderFilter,
	DxLookup,
	DxPager,
	DxPaging,
} from "devextreme-vue/data-grid";
import { exportGridToExcel } from "@/utils/exportGrid";
import api from "@/utils/api";
import { buildDxCustomStore } from "@/utils/dx";

// ── Lookups ──
const products = ref([]);
const warehouses = ref([]);
const creators = ref([]);

const gridMovementTypes = [
	{ value: "IN", text: "Entrada" },
	{ value: "OUT", text: "Salida" },
	{ value: "ADJUST", text: "Ajuste" },
	{ value: "TRANSFER", text: "Transferencia" },
	{ value: "RETURN", text: "Devolución" },
];
const movementTypeMap = Object.fromEntries(gridMovementTypes.map((t) => [t.value, t.text]));

// De dónde viene el movimiento. Se guarda como código interno; en pantalla y en el Excel
// se muestra en español. La clave se normaliza (sin guiones bajos, en mayúsculas) porque en
// la base conviven los nombres viejos (SalesDocument, PurchaseOrder) con los de hoy.
const REFERENCIA_LABEL = {
	SALE: "Venta",
	SALESDOCUMENT: "Venta",
	SALEVOID: "Anulación de venta",
	SALESORDER: "Pedido",
	PURCHASEORDER: "Orden de compra",
	STOCKIMPORT: "Carga de existencias",
	ADJUSTMENT: "Ajuste",
	TRANSFER: "Transferencia",
};
const referenciaTexto = (v) => (v ? REFERENCIA_LABEL[String(v).toUpperCase().replace(/_/g, "")] || v : "");
const referenciaCelda = (c) => referenciaTexto(c.value);

const movementTypeFilter = [{ value: null, text: "Todos" }, ...gridMovementTypes];

// ── Filters ──
const showFilters = ref(false);
const filterProductId = ref(null);
const filterDateFrom = ref(null);
const filterDateTo = ref(null);
const filterType = ref(null);
const filterWarehouseId = ref(null);
const filterCreatedBy = ref(null);

// ── Grid ──
let gridInstance = null;
const gridDataSource = ref(null);

const onGridInitialized = (e) => { gridInstance = e.component; };

const onExporting = (e) =>
	exportGridToExcel(e, {
		sheetName: "Movimientos Inventario",
		fileName: `movimientos-inventario_${fechaArchivoColombia()}.xlsx`,
	});

const buildEndpoint = () => {
	const params = new URLSearchParams();
	if (filterProductId.value) params.set("productId", filterProductId.value);
	if (filterDateFrom.value) {
		params.set("dateFrom", inicioDiaZ(filterDateFrom.value)); // H6: instante "Z" del inicio del día en Colombia
	}
	if (filterDateTo.value) {
		params.set("dateTo", finDiaExclusivoZ(filterDateTo.value)); // H6: fin de día exclusivo en Colombia
	}
	if (filterType.value != null) params.set("type", filterType.value);
	if (filterWarehouseId.value) params.set("warehouseId", filterWarehouseId.value);
	if (filterCreatedBy.value) params.set("createdBy", filterCreatedBy.value);
	const qs = params.toString();
	return `/api/v1/admin/inventory-movements/history/dx${qs ? "?" + qs : ""}`;
};

const search = () => {
	gridDataSource.value = buildDxCustomStore({ endpoint: buildEndpoint(), key: "id" });
};

const clearFilters = () => {
	filterProductId.value = null;
	filterDateFrom.value = null;
	filterDateTo.value = null;
	filterType.value = null;
	filterWarehouseId.value = null;
	filterCreatedBy.value = null;
	search();
};

// ── Detail modal ──
const detailVisible = ref(false);
const detailData = ref(null);
const detailLoading = ref(false);

const openDetail = async (movementId) => {
	detailLoading.value = true;
	detailVisible.value = true;
	detailData.value = null;
	try {
		const r = await api().get(`/api/v1/admin/inventory-movements/${movementId}`);
		detailData.value = r.data;
	} catch (e) {
		console.error("Error cargando detalle", e);
	} finally {
		detailLoading.value = false;
	}
};

const closeDetail = () => {
	detailVisible.value = false;
	detailData.value = null;
};

// ── Helpers ──

const movementTypeClass = (type) => {
	switch (type) {
		case "IN": return "movement-type-in";
		case "OUT": return "movement-type-out";
		case "ADJUST": return "movement-type-adjust";
		case "TRANSFER": return "movement-type-transfer";
		case "RETURN": return "movement-type-return";
		default: return "";
	}
};

const rowTypeClassMap = {
	IN: "row-type-in", OUT: "row-type-out", ADJUST: "row-type-adjust",
	TRANSFER: "row-type-transfer", RETURN: "row-type-return",
};

const onRowPrepared = (e) => {
	if (e.rowType !== "data" || !e.data) return;
	const cls = rowTypeClassMap[e.data.type];
	if (cls) e.rowElement.classList.add(cls);
	if (e.data.wasNegative) e.rowElement.classList.add("row-negative-stock");
};

// ── Load lookups ──
const loadProducts = async () => {
	try {
		const r = await api().get("/api/v1/admin/Products", { params: { activeOnly: false } });
		const items = r.data?.items || r.data || [];
		products.value = items.map(p => ({
			...p,
			displayName: p.brandName ? `${p.name} [${p.brandName}]` : p.name
		}));
	} catch (e) {
		console.error("Error cargando productos", e);
	}
};

const loadWarehouses = async () => {
	try {
		const r = await api().get("/api/v1/admin/kardex/warehouses");
		warehouses.value = r.data || [];
	} catch (e) {
		console.error("Error cargando bodegas", e);
	}
};

const loadCreators = async () => {
	try {
		const r = await api().get("/api/v1/admin/inventory-movements/creators");
		creators.value = (r.data || []).map(c => ({ value: c, text: c }));
	} catch (e) {
		console.error("Error cargando creadores", e);
	}
};

// ── Init ──
onMounted(async () => {
	await Promise.all([loadProducts(), loadWarehouses(), loadCreators()]);
	search(); // Initial load without filters
});
// 2026-09-18 (H6): formateo único en hora Colombia — ver src/utils/fechas.js
const formatDateColombia = formatFechaHora;
</script>

<template>
	<div class="container content">
		<div class="card data" id="inventory-movements">
			<div class="card-header main d-flex justify-content-between align-items-center">
				<span>
					<i class="fa-solid fa-arrows-turn-to-dots"></i>
					Inventario &raquo; Movimientos
				</span>
				<button class="btn btn-sm btn-outline-light" @click="showFilters = !showFilters">
					<i class="fa-solid fa-filter me-1"></i>
					{{ showFilters ? 'Ocultar filtros' : 'Filtros avanzados' }}
				</button>
			</div>
			<div class="card-body pt-3 pb-4">
				<!-- ── PANEL DE FILTROS AVANZADOS (colapsable) ── -->
				<div v-show="showFilters" class="border rounded p-3 mb-3 bg-light">
					<h6 class="fw-bold mb-2"><i class="fa-solid fa-filter me-1"></i> Filtros de búsqueda</h6>
					<div class="row g-2 mb-2">
						<div class="col-md-4">
							<label class="form-label fw-bold">Producto</label>
							<DxSelectBox
								v-model="filterProductId"
								:data-source="products"
								display-expr="displayName"
								value-expr="id"
								placeholder="Todos los productos"
								:search-enabled="true"
								:search-expr="['name', 'brandName']"
								:show-clear-button="true"
							/>
						</div>
						<div class="col-md-2">
							<label class="form-label fw-bold">Fecha desde</label>
							<DxDateBox v-model="filterDateFrom" type="date" display-format="dd/MM/yyyy" :show-clear-button="true" />
						</div>
						<div class="col-md-2">
							<label class="form-label fw-bold">Fecha hasta</label>
							<DxDateBox v-model="filterDateTo" type="date" display-format="dd/MM/yyyy" :show-clear-button="true" />
						</div>
						<div class="col-md-2">
							<label class="form-label fw-bold">Tipo</label>
							<DxSelectBox
								v-model="filterType"
								:data-source="movementTypeFilter"
								display-expr="text"
								value-expr="value"
								placeholder="Todos"
								:show-clear-button="true"
							/>
						</div>
						<div class="col-md-2">
							<label class="form-label fw-bold">Bodega</label>
							<DxSelectBox
								v-model="filterWarehouseId"
								:data-source="warehouses"
								display-expr="name"
								value-expr="id"
								placeholder="Todas"
								:search-enabled="true"
								:show-clear-button="true"
							/>
						</div>
					</div>
					<div class="row g-2 mb-2">
						<div class="col-md-3">
							<label class="form-label fw-bold">Creado por</label>
							<DxSelectBox
								v-model="filterCreatedBy"
								:data-source="creators"
								display-expr="text"
								value-expr="value"
								placeholder="Todos"
								:search-enabled="true"
								:show-clear-button="true"
							/>
						</div>
					</div>
					<div class="d-flex justify-content-end gap-2">
						<button class="btn btn-sm btn-gray" @click.prevent="clearFilters">
							<i class="fa-solid fa-eraser me-1"></i>LIMPIAR
						</button>
						<button class="btn btn-sm btn-main" @click.prevent="search">
							<i class="fa-solid fa-magnifying-glass me-1"></i>BUSCAR
						</button>
					</div>
				</div>

				<!-- ── GRID DE MOVIMIENTOS ── -->
				<DxDataGrid
					v-if="gridDataSource"
					:data-source="gridDataSource"
					:remote-operations="true"
					:row-alternation-enabled="true"
					:show-borders="false"
					:word-wrap-enabled="true"
					key-expr="id"
					@initialized="onGridInitialized"
					@row-prepared="onRowPrepared"
					@exporting="onExporting"
				>
					<DxExport :enabled="true" :allow-export-selected-data="false" />
					<DxHeaderFilter :visible="true" />
					<DxPaging :page-size="20" />
					<DxPager
						:visible="true"
						:show-info="true"
						:show-navigation-buttons="true"
						:show-page-size-selector="true"
						:allowed-page-sizes="[20, 50, 100]"
						info-text="{2} movimientos (página {0} de {1})"
					/>

					<DxColumn data-field="date" caption="Fecha" :width="180" sort-order="desc" cell-template="dateTpl" :allow-filtering="false" />
					<DxColumn data-field="type" caption="Tipo" :width="140" data-type="string" cell-template="typeTpl"
						:header-filter="{ dataSource: gridMovementTypes.map(t => ({ text: t.text, value: ['type', '=', t.value] })) }">
						<DxLookup :data-source="gridMovementTypes" value-expr="value" display-expr="text" />
					</DxColumn>
					<DxColumn data-field="productsSummary" caption="Productos" :min-width="200" />
					<DxColumn data-field="linesCount" caption="# Líneas" :width="70" alignment="center" />
					<DxColumn data-field="warehouseName" caption="Bodega" :width="150" />
					<DxColumn data-field="warehouseToName" caption="Bod. Destino" :width="140" />
					<DxColumn data-field="supplierName" caption="Proveedor" :width="150" />
					<DxColumn data-field="reason" caption="Razón" :min-width="150" />
					<DxColumn data-field="referenceType" caption="Tipo Ref." :width="120" :customize-text="referenciaCelda" />
					<DxColumn data-field="referenceId" caption="ID Ref." :width="100" />
					<DxColumn data-field="wasNegative" caption="Stock -" :width="80" data-type="boolean" />
					<DxColumn data-field="createdBy" caption="Creado por" :width="130" />
					<DxColumn data-field="createdAt" caption="Creado" :width="180" cell-template="createdAtTpl" :allow-filtering="false" />
					<!-- Botones: no van al Excel (salían como una columna sin título y vacía) -->
					<DxColumn caption="" :width="50" cell-template="actionsTpl" :allow-filtering="false" :allow-sorting="false" :allow-exporting="false" />

					<template #typeTpl="{ data }">
						<span :class="movementTypeClass(data.data.type)">
							{{ movementTypeMap[data.data.type] || data.data.type }}
						</span>
					</template>
					<template #dateTpl="{ data }">{{ formatDateColombia(data.data.date) }}</template>
					<template #createdAtTpl="{ data }">{{ formatDateColombia(data.data.createdAt) }}</template>
					<template #actionsTpl="{ data }">
						<button class="btn btn-sm btn-outline-secondary border-0" @click.prevent="openDetail(data.data.id)" title="Ver detalle">
							<i class="fa-solid fa-eye"></i>
						</button>
					</template>
				</DxDataGrid>

				<div class="text-center text-muted py-3" style="font-size: 0.85rem;">
					<i class="fa-solid fa-info-circle me-1"></i>
					Para ajustar inventario use
					<router-link :to="{ name: 'inventory-adjustments' }">Ajustes de Inventario</router-link>.
				</div>
			</div>
		</div>

		<!-- ── DETALLE MODAL ── -->
		<div v-if="detailVisible" class="modal show d-block" tabindex="-1" style="background: rgba(0,0,0,.4);" @click.self="closeDetail">
			<div class="modal-dialog modal-lg modal-dialog-centered modal-dialog-scrollable">
				<div class="modal-content">
					<div class="modal-header">
						<h6 class="modal-title fw-bold"><i class="fa-solid fa-magnifying-glass me-2"></i>Detalle del Movimiento</h6>
						<button type="button" class="btn-close" @click="closeDetail"></button>
					</div>
					<div class="modal-body">
						<div v-if="detailLoading" class="text-center py-4">
							<i class="fa-solid fa-spinner fa-spin me-2"></i>Cargando...
						</div>
						<div v-else-if="detailData">
							<!-- Header info -->
							<div class="row g-3 mb-3">
								<div class="col-md-4">
									<small class="text-muted d-block">Fecha</small>
									<strong>{{ formatDateColombia(detailData.date) }}</strong>
								</div>
								<div class="col-md-4">
									<small class="text-muted d-block">Tipo</small>
									<span :class="movementTypeClass(detailData.type)">
										<strong>{{ movementTypeMap[detailData.type] || detailData.type }}</strong>
									</span>
								</div>
								<div class="col-md-4">
									<small class="text-muted d-block">Registrado por</small>
									<strong>{{ detailData.createdBy }}</strong>
								</div>
							</div>
							<div class="row g-3 mb-3">
								<div class="col-md-4">
									<small class="text-muted d-block">Bodega origen</small>
									<strong>{{ detailData.warehouseName || '—' }}</strong>
								</div>
								<div class="col-md-4">
									<small class="text-muted d-block">Bodega destino</small>
									<strong>{{ detailData.warehouseToName || '—' }}</strong>
								</div>
								<div class="col-md-4">
									<small class="text-muted d-block">Proveedor</small>
									<strong>{{ detailData.supplierName || '—' }}</strong>
								</div>
							</div>
							<div class="row g-3 mb-3">
								<div class="col-md-4">
									<small class="text-muted d-block">Razón</small>
									<strong>{{ detailData.reason || '—' }}</strong>
								</div>
								<div class="col-md-4">
									<small class="text-muted d-block">Documento origen</small>
									<strong>{{ detailData.referenceType ? `${referenciaTexto(detailData.referenceType)} / ${detailData.referenceId || '—'}` : '—' }}</strong>
								</div>
								<div class="col-md-4">
									<small class="text-muted d-block">Stock negativo</small>
									<span :class="detailData.wasNegative ? 'text-danger fw-bold' : ''">{{ detailData.wasNegative ? 'Sí' : 'No' }}</span>
								</div>
							</div>
							<div v-if="detailData.notes" class="mb-3">
								<small class="text-muted d-block">Notas</small>
								<span>{{ detailData.notes }}</span>
							</div>
							<div class="row g-3 mb-3">
								<div class="col-md-6">
									<small class="text-muted d-block">Fecha de creación</small>
									<span>{{ formatDateColombia(detailData.createdAt) }}</span>
								</div>
							</div>

							<!-- Lines -->
							<h6 class="fw-bold mt-3 mb-2"><i class="fa-solid fa-list me-1"></i> Productos afectados</h6>
							<table class="table table-sm table-bordered mb-0">
								<thead class="table-light">
									<tr>
										<th>Producto</th>
										<th>Marca</th>
										<th>Presentación</th>
										<th class="text-end">Cantidad</th>
										<th class="text-end">Costo Unit.</th>
										<th class="text-center">Factor Conv.</th>
									</tr>
								</thead>
								<tbody>
									<tr v-for="line in detailData.lines" :key="line.id">
										<td>
											<span class="text-muted me-1" v-if="line.productCode">[{{ line.productCode }}]</span>
											{{ line.productName || line.productId }}
										</td>
										<td>{{ line.brandName || '—' }}</td>
										<td>{{ line.presentationName || 'Unidad base' }}</td>
										<td class="text-end">{{ line.quantity }}</td>
										<td class="text-end">{{ line.unitCost != null ? `$${Number(line.unitCost).toLocaleString('es-CO')}` : '—' }}</td>
										<td class="text-center">{{ line.conversionFactor }}</td>
									</tr>
								</tbody>
							</table>
						</div>
					</div>
					<div class="modal-footer">
						<button type="button" class="btn btn-gray" @click="closeDetail">Cerrar</button>
					</div>
				</div>
			</div>
		</div>
	</div>
</template>
