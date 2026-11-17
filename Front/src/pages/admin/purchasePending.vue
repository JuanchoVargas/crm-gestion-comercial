<script setup>
import { ref, onMounted } from "vue";
import { celdaFecha, celdaFechaHora, formatFecha, formatFechaHora, inicioDiaZ, finDiaExclusivoZ, hoyColombia, primerDiaMesColombia, fechaArchivoColombia } from "@/utils/fechas";
import {
	DxColumn,
	DxDataGrid,
	DxExport,
	DxGrouping,
	DxGroupPanel,
	DxHeaderFilter,
	DxFilterRow,
	DxPager,
	DxPaging,
	DxSummary,
	DxGroupItem,
	DxTotalItem,
} from "devextreme-vue/data-grid";
import { exportGridToExcel } from "@/utils/exportGrid";
import { useRouter } from "vue-router";
import api from "@/utils/api";
import { formatCOP } from "@/utils/dx";
import { showError } from "@/utils/confirm";

const router = useRouter();
const rows = ref([]);
const loading = ref(false);

const load = async () => {
	loading.value = true;
	try {
		const r = await api().get("/api/v1/admin/purchase-orders/pending");
		rows.value = r.data || [];
	} catch (e) {
		showError("No se pudieron cargar los pendientes por ingresar.");
	} finally {
		loading.value = false;
	}
};


const antiguedadText = (cellInfo) => {
	const n = Number(cellInfo.value) || 0;
	return n <= 0 ? "hoy" : `hace ${n} día${n === 1 ? "" : "s"}`;
};

const onExporting = (e) =>
	exportGridToExcel(e, {
		sheetName: "Pendientes",
		fileName: `pendientes-por-ingresar_${fechaArchivoColombia()}.xlsx`,
		moneyFields: ["unitCost"],
		numberFields: ["orderedQuantity", "receivedQuantity", "pendingQuantity"],
	});

const irACompras = () => router.push({ name: "purchase-orders" });

onMounted(load);
// 2026-09-18 (H6): formateo único en hora Colombia — ver src/utils/fechas.js
const formatDate = celdaFecha;
</script>

<template>
	<div class="container content">
		<div class="card data">
			<div class="card-header main d-flex justify-content-between align-items-center">
				<span><i class="fa-solid fa-hourglass-half"></i>&nbsp; Compras &raquo; Pendientes por ingresar</span>
				<span class="d-flex gap-2">
					<button type="button" class="btn btn-trans" @click.prevent="load"><i class="fa-solid fa-rotate"></i>&nbsp;Actualizar</button>
					<button type="button" class="btn btn-trans" @click.prevent="irACompras"><i class="fa-solid fa-file-invoice"></i>&nbsp;Órdenes de compra</button>
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<p class="text-muted small mb-2">
					Lo que falta por recibir de las órdenes de compra abiertas (emitidas o con recepción parcial),
					agrupado por proveedor. La columna <strong>antigüedad</strong> indica hace cuánto está pendiente.
				</p>

				<div v-if="!rows.length && !loading" class="alert alert-success py-3">
					<i class="fa-solid fa-circle-check me-1"></i>
					No hay pendientes por ingresar: todas las órdenes de compra abiertas están al día.
				</div>

				<DxDataGrid
					v-show="rows.length"
					:data-source="rows"
					:row-alternation-enabled="true"
					:show-borders="true"
					:word-wrap-enabled="true"
					@exporting="onExporting"
				>
					<DxExport :enabled="true" />
					<DxHeaderFilter :visible="true" />
					<DxFilterRow :visible="true" />
					<DxGrouping :auto-expand-all="true" />
					<DxGroupPanel :visible="true" />
					<DxPaging :page-size="50" />
					<DxPager :visible="true" :show-info="true" :show-page-size-selector="true" :allowed-page-sizes="[50, 100]" />

					<DxColumn data-field="supplierName" caption="Proveedor" :group-index="0" />
					<DxColumn data-field="docNumber" caption="OC" :width="150" />
					<DxColumn data-field="date" caption="Fecha OC" :width="110" :customize-text="formatDate" />
					<DxColumn data-field="expectedDate" caption="Entrega esperada" :width="140" :customize-text="formatDate" />
					<DxColumn data-field="productCode" caption="Código" :width="110" />
					<DxColumn data-field="supplierCode" caption="Cód. prov." :width="110" />
					<DxColumn data-field="productName" caption="Producto" :min-width="200" />
					<DxColumn data-field="presentationName" caption="Presentación" :width="140" />
					<DxColumn data-field="orderedQuantity" caption="Pedida" data-type="number" :width="90" alignment="right" />
					<DxColumn data-field="receivedQuantity" caption="Recibida" data-type="number" :width="95" alignment="right" />
					<DxColumn data-field="pendingQuantity" caption="Pendiente" data-type="number" :width="100" alignment="right" css-class="col-pending" />
					<DxColumn data-field="daysOpen" caption="Antigüedad" :width="120" alignment="right" :customize-text="antiguedadText" sort-order="desc" />
					<DxColumn data-field="unitCost" caption="Costo OC" :width="120" alignment="right" :customize-text="formatCOP" />

					<DxSummary>
						<DxGroupItem column="pendingQuantity" summary-type="sum" display-format="Pendiente: {0}" :show-in-group-footer="false" :align-by-column="true" />
						<DxTotalItem column="pendingQuantity" summary-type="sum" display-format="Total pendiente: {0}" />
					</DxSummary>
				</DxDataGrid>
			</div>
		</div>
	</div>
</template>

<style scoped>
:deep(.col-pending) {
	font-weight: 700;
	color: #b02a37;
}
</style>
