<script setup>
import { ref } from "vue";
import { celdaFecha, celdaFechaHora, formatFecha, formatFechaHora, inicioDiaZ, finDiaExclusivoZ, hoyColombia, primerDiaMesColombia, customizeCellFechas } from "@/utils/fechas";
import { DxDataGrid, DxColumn, DxPager, DxPaging, DxFilterRow } from "devextreme-vue/data-grid";
import { buildDxCustomStore, formatCOP } from "@/utils/dx";
import { useSalesStore } from "@/stores/modules/_sales";
import { printHtml, escapeHtml } from "@/utils/printDoc";

// Bloque 2 — Salidas de inventario = documento de la venta confirmada (SAL-).
// Vista de solo lectura: la salida NACE de la venta (Ventas » Salidas); aquí se
// consulta e imprime el comprobante. El grid reusa el endpoint de ventas.
const salesStore = useSalesStore();

const deliveryLabels = { MOSTRADOR: "Retira en tienda", DOMICILIO: "Domicilio", APP_EXTERNA: "App externa" };
const paymentLabels = { PENDING: "PENDIENTE", PARTIAL: "PARCIAL", PAID: "PAGADO" };

// Solo salidas CONFIRMADAS (las salidas reales de inventario)
const gridDataSource = buildDxCustomStore({
	endpoint: "/api/v1/admin/sales/dx",
	key: "id",
	extraParams: { status: "CONFIRMED" },
});

const resultMessage = ref(null);
const formatCurrency = formatCOP;
const formatDelivery = (c) => (c.value ? deliveryLabels[c.value] || c.value : "—");

const printSale = async (row) => {
	try {
		const doc = await salesStore.fetchById(row.id);
		const fecha = formatFechaHora(doc.date);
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
		resultMessage.value = "No se pudo generar el documento.";
	}
};
// 2026-09-18 (H6): formateo único en hora Colombia — ver src/utils/fechas.js
const formatDate = celdaFechaHora;
</script>

<template>
	<div class="container content">
		<div class="card data">
			<div class="card-header main">
				<span><i class="fa-solid fa-arrow-right-from-bracket"></i>&nbsp; Inventario &raquo; Salidas</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<div v-if="resultMessage" class="alert alert-danger mb-3">
					{{ resultMessage }}
					<button type="button" class="btn-close float-end" @click="resultMessage = null"></button>
				</div>
				<p class="text-muted mb-3" style="font-size: 0.85rem;">
					<i class="fa-solid fa-info-circle me-1"></i>
					Las salidas nacen de las ventas confirmadas (Ventas &raquo; Salidas). Aquí las consulta e imprime.
				</p>

				<DxDataGrid
					:data-source="gridDataSource"
					:remote-operations="true"
					:row-alternation-enabled="true"
					:show-borders="false"
					key-expr="id"
				>
					<DxFilterRow :visible="true" />
					<DxPaging :page-size="15" />
					<DxPager :visible="true" :show-info="true" :show-navigation-buttons="true" :show-page-size-selector="true" :allowed-page-sizes="[15, 30, 50]" />

					<DxColumn data-field="docNumber" caption="Nro. Salida" :width="160" />
					<DxColumn data-field="date" caption="Fecha" :width="150" :customize-text="formatDate" sort-order="desc" :allow-filtering="false" />
					<DxColumn data-field="customerName" caption="Cliente" :min-width="200" />
					<DxColumn data-field="sellerName" caption="Vendedor" :width="150" />
					<DxColumn data-field="warehouseName" caption="Bodega" :width="140" />
					<DxColumn data-field="deliveryType" caption="Entrega" :width="130" :customize-text="formatDelivery" />
					<DxColumn data-field="total" caption="Total" :width="130" :customize-text="formatCurrency" alignment="right" />
					<DxColumn :width="90" alignment="center" cell-template="accionesTpl" caption="Doc." />
					<template #accionesTpl="{ data }">
						<a title="Imprimir salida" class="cmd-item color-main-600" @click.prevent="printSale(data.data)" href="#">
							<i class="fa-solid fa-print fa-lg"></i>
						</a>
					</template>
				</DxDataGrid>
			</div>
		</div>
	</div>
</template>
