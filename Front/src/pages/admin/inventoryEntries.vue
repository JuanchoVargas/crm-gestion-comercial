<script setup>
import { DxColumn, DxDataGrid, DxExport, DxHeaderFilter, DxPager, DxPaging, DxFilterRow } from "devextreme-vue/data-grid";
import { celdaFecha, celdaFechaHora, formatFecha, formatFechaHora, inicioDiaZ, finDiaExclusivoZ, hoyColombia, primerDiaMesColombia, customizeCellFechas, fechaArchivoColombia } from "@/utils/fechas";
import { useRouter } from "vue-router";
import api from "@/utils/api";
import { buildDxCustomStore, formatCOP } from "@/utils/dx";
import { printHtml, escapeHtml } from "@/utils/printDoc";
import { showError } from "@/utils/confirm";
import { exportGridToExcel } from "@/utils/exportGrid";

const router = useRouter();

const gridDataSource = buildDxCustomStore({
	endpoint: "/api/v1/admin/inventory-movements/entries/dx",
	key: "id",
});

// "Exportar todo a Excel" (oct 2026): el botón existía sin handler y no hacía nada.
const onExporting = (e) =>
	exportGridToExcel(e, { sheetName: "Entradas", fileName: `entradas_${fechaArchivoColombia()}.xlsx`, moneyFields: ["total"] });


const irARecepcion = () => router.push({ name: "purchase-orders" });

const verDocumento = async (row) => {
	try {
		const r = await api().get(`/api/v1/admin/inventory-movements/entries/${row.id}`);
		const e = r.data;
		const lines = (e.lines || [])
			.map(
				(l) => `<tr>
					<td>${escapeHtml(l.supplierCode || "")}</td>
					<td>${escapeHtml(l.productCode || "")}</td>
					<td>${escapeHtml(l.productName || "")}</td>
					<td>${escapeHtml(l.presentationName || "")}</td>
					<td class="num">${Number(l.quantity).toLocaleString("es-CO")}</td>
					<td class="num">${formatCOP(l.unitCost)}</td>
					<td class="num">${formatCOP(l.lineTotal)}</td>
				</tr>`
			)
			.join("");
		const total = (e.lines || []).reduce((s, l) => s + Number(l.lineTotal || 0), 0);
		const html = `
			<div class="doc-head">
				<div>
					<div class="doc-title">COMERCIAL DEMO S.A.S.</div>
					<div class="muted">Comprobante de entrada de inventario</div>
				</div>
				<div class="doc-meta">
					<div><strong>Entrada:</strong> ${escapeHtml(e.docNumber || "")}</div>
					<div><strong>Fecha:</strong> ${escapeHtml(formatDate(e.date))}</div>
					<div><strong>OC:</strong> ${escapeHtml(e.ocReference || "—")}</div>
					<div><strong>Factura:</strong> ${escapeHtml(e.invoiceNumber || "—")}</div>
				</div>
			</div>
			<h2>Proveedor: ${escapeHtml(e.supplierName || "—")} &nbsp;·&nbsp; Bodega: ${escapeHtml(e.warehouseName || "—")}</h2>
			<table>
				<thead><tr>
					<th>Cód. prov.</th><th>Código</th><th>Producto</th><th>Presentación</th>
					<th class="num">Cantidad</th><th class="num">Costo unit.</th><th class="num">Total</th>
				</tr></thead>
				<tbody>${lines}</tbody>
				<tfoot><tr><td colspan="6" class="num">TOTAL</td><td class="num">${formatCOP(total)}</td></tr></tfoot>
			</table>
			<p class="muted">Recibido por: ${escapeHtml(e.createdBy || "")}</p>`;
		printHtml(`Entrada ${e.docNumber || ""}`, html);
	} catch (err) {
		showError("No se pudo abrir el documento de entrada.");
	}
};
// 2026-09-18 (H6): formateo único en hora Colombia — ver src/utils/fechas.js
const formatDate = formatFechaHora;
</script>

<template>
	<div class="container content">
		<div class="card data">
			<div class="card-header main d-flex justify-content-between align-items-center">
				<span><i class="fa-solid fa-arrow-right-to-bracket"></i>&nbsp; Inventario &raquo; Entradas</span>
				<button type="button" class="btn btn-trans" title="Recepción" @click.prevent="irARecepcion">
					<i class="fa-solid fa-truck-ramp-box"></i>&nbsp;Ir a Recepción
				</button>
			</div>
			<div class="card-body pt-3 pb-4">
				<div class="alert alert-info py-2 small mb-2">
					<i class="fa-solid fa-circle-info me-1"></i>
					Las entradas nacen al recibir una orden de compra con su factura (Compras &raquo; Órdenes de compra &raquo; Recibir).
					Aquí quedan los comprobantes <strong>ENT-</strong> consultables e imprimibles.
				</div>

				<DxDataGrid :data-source="gridDataSource" :remote-operations="true" :row-alternation-enabled="true" :show-borders="false" key-expr="id" @exporting="onExporting">
					<DxExport :enabled="true" />
					<DxFilterRow :visible="true" />
					<DxHeaderFilter :visible="true" />
					<DxPaging :page-size="20" />
					<DxPager :visible="true" :show-info="true" :show-navigation-buttons="true" :show-page-size-selector="true" :allowed-page-sizes="[20, 50, 100]" />

					<DxColumn data-field="docNumber" caption="Entrada (ENT-)" :width="160" sort-order="desc" />
					<DxColumn data-field="date" caption="Fecha" :width="150" cell-template="dateTpl" :allow-filtering="false" />
					<template #dateTpl="{ data }">{{ formatDate(data.data.date) }}</template>
					<DxColumn data-field="invoiceNumber" caption="Factura" :width="140" />
					<DxColumn data-field="ocReference" caption="OC" :width="150" />
					<DxColumn data-field="supplierName" caption="Proveedor" :min-width="180" />
					<DxColumn data-field="warehouseName" caption="Bodega" :width="150" />
					<DxColumn data-field="total" caption="Total" :width="130" alignment="right" :customize-text="formatCOP" />
					<DxColumn data-field="createdBy" caption="Recibido por" :width="160" />
					<DxColumn :width="90" alignment="center" caption="Documento" cell-template="docTpl" :allow-exporting="false" />
					<template #docTpl="{ data }">
						<a title="Ver / imprimir documento" class="cmd-item color-main-600" @click.prevent="verDocumento(data.data)" href="#">
							<i class="fa-solid fa-print"></i>
						</a>
					</template>
				</DxDataGrid>
			</div>
		</div>
	</div>
</template>
