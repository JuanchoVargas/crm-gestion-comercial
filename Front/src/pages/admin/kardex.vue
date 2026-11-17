<script setup>
import { ref, computed, onMounted } from "vue";
import { celdaFecha, celdaFechaHora, formatFecha, formatFechaHora, inicioDiaZ, finDiaExclusivoZ, hoyColombia, primerDiaMesColombia, customizeCellFechas } from "@/utils/fechas";
import { DxSelectBox, DxDateBox } from "devextreme-vue";
import {
	DxColumn,
	DxDataGrid,
	DxFilterRow,
	DxLoadPanel,
	DxPager,
	DxPaging,
	DxSorting,
} from "devextreme-vue/data-grid";
import api from "@/utils/api";
import { formatCOP } from "@/utils/dx";
import { useKardexStore } from "@/stores/modules/_kardex";
import { useProductPresentationsStore } from "@/stores/modules/_productPresentations";

const kardexStore = useKardexStore();
const presentationsStore = useProductPresentationsStore();

// ── Lookups ──
const products = ref([]);
const presentations = ref([]);

// Mismos nombres que Inventario » Movimientos. "value" lo envía el filtro; "code" es lo que devuelve el API en movementType.
const movementTypes = [
	{ value: 0, code: "IN", text: "Entrada" },
	{ value: 1, code: "OUT", text: "Salida" },
	{ value: 2, code: "ADJUST", text: "Ajuste" },
	{ value: 3, code: "TRANSFER", text: "Transferencia" },
	{ value: 4, code: "RETURN", text: "Devolución" },
];
const movementTypeLabel = Object.fromEntries(movementTypes.map((t) => [t.code, t.text]));
// Oct 2026: la columna Tipo mostraba el código (ADJUST, IN...); ahora el nombre en español
const formatMovementType = (cellInfo) => movementTypeLabel[cellInfo.value] || cellInfo.value || "";

const balanceModes = [
	{ value: "real", text: "Real (todos los movimientos)" },
	{ value: "filtered", text: "Filtrado (solo el tipo seleccionado)" },
];

// ── Filters ──
const now = new Date();
const filterProductId = ref(null);
const filterWarehouseId = ref(null);
const filterFrom = ref(primerDiaMesColombia()); // H6: mes en curso en Colombia, no del navegador
const filterTo = ref(hoyColombia());
const filterPresentationId = ref(null);
const filterMovementType = ref(null);
const filterBalanceMode = ref("real");

// ── Computed ──
const showBalanceMode = computed(() => filterMovementType.value !== null && filterMovementType.value !== undefined);
const canSearch = computed(() => !!filterProductId.value && !!filterWarehouseId.value);

// ── Load products for lookup ──
const loadProducts = async () => {
	try {
		const r = await api().get("/api/v1/admin/Products", { params: { activeOnly: true } });
		products.value = r.data?.items || r.data || [];
	} catch (e) {
		console.error("Error cargando productos", e);
	}
};

// ── Load presentations when product changes ──
const onProductChanged = async (e) => {
	filterPresentationId.value = null;
	presentations.value = [];
	const productId = e.value;
	if (!productId) return;
	try {
		// Solo presentaciones reales: toda línea de movimiento tiene presentación (NOT NULL + FK);
		// la opción "Unidad base" (Guid.Empty) ya no existe y con el filtro arreglado daría 0 filas.
		const items = await presentationsStore.lookupByProduct(productId);
		if (filterProductId.value !== productId) return; // respuesta de un producto anterior
		presentations.value = items;
	} catch (err) {
		console.error("Error cargando presentaciones", err);
	}
};

// ── Search ──
const buscar = async () => {
	if (!canSearch.value) return;
	const params = {
		productId: filterProductId.value,
		warehouseId: filterWarehouseId.value,
	};
	if (filterFrom.value) params.from = inicioDiaZ(filterFrom.value); // instante "Z" del inicio del día en Colombia
	if (filterTo.value) params.to = finDiaExclusivoZ(filterTo.value); // fin de día exclusivo (antes: la hora actual del navegador, dejaba fuera lo del resto del día)
	// Oct 2026: el API lee productPresentationId (id de ProductPresentation, el que trae el selector);
	// antes se mandaba "presentationId" y el filtro no filtraba.
	if (filterPresentationId.value) params.productPresentationId = filterPresentationId.value;
	if (filterMovementType.value !== null && filterMovementType.value !== undefined) {
		params.movementType = filterMovementType.value;
		params.balanceMode = filterBalanceMode.value;
	}

	try {
		await kardexStore.load(params);
	} catch (e) {
		console.error("Error consultando kardex", e);
	}
};

// ── Grid helpers ──

const formatNum = (cellInfo) => {
	if (cellInfo.value === null || cellInfo.value === undefined) return "";
	return Number(cellInfo.value).toLocaleString("es-CO", { minimumFractionDigits: 0, maximumFractionDigits: 0 });
};

const formatCost = formatCOP;

// ── Init ──
onMounted(async () => {
	kardexStore.result = null; // al entrar desde el menú, no mostrar el kardex anterior con los filtros vacíos
	await Promise.all([
		loadProducts(),
		kardexStore.loadWarehouses(),
	]);
});
// 2026-09-18 (H6): formateo único en hora Colombia — ver src/utils/fechas.js
const formatDate = celdaFechaHora;
</script>

<template>
	<div class="container content">
		<div class="card data" id="kardex">
			<div class="card-header main">
				<span>
					<i class="fa-solid fa-clock-rotate-left"></i>
					Inventario &raquo; Kardex
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<!-- ── FILTROS ── -->
				<div class="row g-2 mb-3">
					<div class="col-md-4">
						<label class="form-label fw-bold">Producto *</label>
						<DxSelectBox
							v-model="filterProductId"
							:data-source="products"
							display-expr="name"
							value-expr="id"
							placeholder="Seleccione un producto..."
							:search-enabled="true"
							search-expr="name"
							:show-clear-button="true"
							@value-changed="onProductChanged"
						/>
					</div>
					<div class="col-md-4">
						<label class="form-label fw-bold">Bodega *</label>
						<DxSelectBox
							v-model="filterWarehouseId"
							:data-source="kardexStore.warehouses"
							display-expr="name"
							value-expr="id"
							placeholder="Seleccione una bodega..."
							:search-enabled="true"
							search-expr="name"
							:show-clear-button="true"
						/>
					</div>
					<div class="col-md-2">
						<label class="form-label fw-bold">Desde</label>
						<DxDateBox
							v-model="filterFrom"
							type="date"
							display-format="dd/MM/yyyy"
						/>
					</div>
					<div class="col-md-2">
						<label class="form-label fw-bold">Hasta</label>
						<DxDateBox
							v-model="filterTo"
							type="date"
							display-format="dd/MM/yyyy"
						/>
					</div>
				</div>
				<div class="row g-2 mb-3">
					<div class="col-md-4">
						<label class="form-label">Presentaci&oacute;n</label>
						<DxSelectBox
							v-model="filterPresentationId"
							:data-source="presentations"
							display-expr="name"
							value-expr="id"
							placeholder="Todas"
							:show-clear-button="true"
							:disabled="!filterProductId"
						/>
					</div>
					<div class="col-md-3">
						<label class="form-label">Tipo de movimiento</label>
						<DxSelectBox
							v-model="filterMovementType"
							:data-source="movementTypes"
							display-expr="text"
							value-expr="value"
							placeholder="Todos"
							:show-clear-button="true"
						/>
					</div>
					<div class="col-md-3" v-if="showBalanceMode">
						<label class="form-label">Modo de saldo</label>
						<DxSelectBox
							v-model="filterBalanceMode"
							:data-source="balanceModes"
							display-expr="text"
							value-expr="value"
						/>
					</div>
					<div class="col-md-2 d-flex align-items-end">
						<button
							class="btn btn-main w-100"
							:disabled="!canSearch || kardexStore.loading"
							@click.prevent="buscar"
						>
							<i class="fa-solid fa-magnifying-glass me-1"></i>
							{{ kardexStore.loading ? "Consultando..." : "Buscar" }}
						</button>
					</div>
				</div>

				<!-- ── RESULTADO: HEADER ── -->
				<div v-if="kardexStore.result" class="mb-3 p-3 bg-light border rounded">
					<div class="row">
						<div class="col-md-3">
							<strong>Producto:</strong><br />
							{{ kardexStore.result.productCode }} &mdash; {{ kardexStore.result.productName }}
						</div>
						<div class="col-md-3">
							<strong>Bodega:</strong><br />
							{{ kardexStore.result.warehouseName }}
						</div>
						<div class="col-md-2">
							<strong>Saldo inicial:</strong><br />
							{{ Number(kardexStore.result.initialBalance).toLocaleString("es-CO", { minimumFractionDigits: 2 }) }}
							<span v-if="kardexStore.result.baseUnitName" class="text-muted d-block" style="font-size:0.8rem;">
								Base: {{ Number(kardexStore.result.initialBalanceBase).toLocaleString("es-CO", { minimumFractionDigits: 2 }) }} {{ kardexStore.result.baseUnitName }}
							</span>
						</div>
						<div class="col-md-2">
							<strong>Modo saldo:</strong><br />
							{{ kardexStore.result.balanceMode === "real" ? "Real" : "Filtrado" }}
						</div>
						<div class="col-md-2">
							<strong>Registros:</strong><br />
							{{ kardexStore.result.rows?.length || 0 }}
						</div>
					</div>
				</div>

				<!-- ── RESULTADO: GRID ── -->
				<div v-if="kardexStore.result">
					<DxDataGrid
						:data-source="kardexStore.result.rows"
						:remote-operations="false"
						:row-alternation-enabled="true"
						:show-borders="false"
						:word-wrap-enabled="true"
						key-expr="movementId"
					>
						<DxLoadPanel :enabled="false" />
						<DxSorting mode="none" />
						<DxPaging :page-size="25" />
						<DxPager
							:visible="true"
							:show-info="true"
							:show-navigation-buttons="true"
							:show-page-size-selector="true"
							:allowed-page-sizes="[25, 50, 100]"
							info-text="{2} movimientos (p&aacute;gina {0} de {1})"
						/>

						<DxColumn data-field="date" caption="Fecha" :width="150" :customize-text="formatDate" sort-order="asc" />
						<DxColumn data-field="movementType" caption="Tipo" :width="120" :customize-text="formatMovementType" />
						<DxColumn data-field="presentationName" caption="Presentaci&oacute;n" :width="150" cell-template="presentationTpl" />
						<template #presentationTpl="{ data }">
							{{ data.data.presentationName || "Unidad base" }}
						</template>
						<DxColumn data-field="entrada" caption="Entrada" :width="100" alignment="right" :customize-text="formatNum" />
						<DxColumn data-field="salida" caption="Salida" :width="100" alignment="right" :customize-text="formatNum" />
						<DxColumn data-field="balance" caption="Saldo" :width="100" alignment="right" :customize-text="formatNum" />
						<DxColumn data-field="entradaBase" :caption="'Ent. (' + (kardexStore.result?.baseUnitName || 'base') + ')'" :width="110" alignment="right" :customize-text="formatNum" />
						<DxColumn data-field="salidaBase" :caption="'Sal. (' + (kardexStore.result?.baseUnitName || 'base') + ')'" :width="110" alignment="right" :customize-text="formatNum" />
						<DxColumn data-field="balanceBase" :caption="'Saldo (' + (kardexStore.result?.baseUnitName || 'base') + ')'" :width="120" alignment="right" :customize-text="formatNum" />
						<DxColumn data-field="unitCost" caption="Costo Unit." :width="130" alignment="right" :customize-text="formatCost" />
						<DxColumn data-field="totalLinea" caption="Total L&iacute;nea" :width="140" alignment="right" :customize-text="formatCost" />
						<DxColumn data-field="reason" caption="Raz&oacute;n" :min-width="180" />
						<DxColumn data-field="supplierName" caption="Proveedor" :width="160" />
						<DxColumn data-field="createdBy" caption="Creado por" :width="150" />
					</DxDataGrid>
				</div>

				<!-- ── PLACEHOLDER ── -->
				<div v-else-if="!kardexStore.loading" class="text-center text-muted py-5">
					<i class="fa-solid fa-clock-rotate-left fa-3x mb-3 d-block"></i>
					Seleccione un producto y una bodega, luego presione <strong>Buscar</strong> para consultar el kardex.
				</div>
			</div>
		</div>
	</div>
</template>
