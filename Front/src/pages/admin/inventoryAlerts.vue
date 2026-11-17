<script setup>
import { onMounted } from "vue";
import { celdaFecha, celdaFechaHora, formatFecha, formatFechaHora, inicioDiaZ, finDiaExclusivoZ, hoyColombia, primerDiaMesColombia, customizeCellFechas } from "@/utils/fechas";
import { useRouter } from "vue-router";
import {
	DxColumn,
	DxDataGrid,
	DxFilterRow,
	DxPager,
	DxPaging,
} from "devextreme-vue/data-grid";
import { useInventoryAlertsStore } from "@/stores/modules/_inventoryAlerts";
import { confirmAction, showError, showSuccess } from "@/utils/confirm";

const router = useRouter();
const alertsStore = useInventoryAlertsStore();

const alertTypeMap = {
	NegativeStock: "Stock Negativo",
	LowStock: "Stock Bajo",
};

// ── Grid helpers ──

// ── Resolve alert ──
const alertMessages = {
	NegativeStock: (d) => `El producto "<b>${d.productName}</b>" tiene stock negativo en la bodega "<b>${d.warehouseName}</b>".<br><br>¿Desea ir a Ajustes de Inventario para registrar una corrección?`,
	LowStock: (d) => `El producto "<b>${d.productName}</b>" tiene stock bajo en la bodega "<b>${d.warehouseName}</b>".<br><br>¿Desea ir a Ajustes de Inventario para registrar una corrección?`,
};

const manualResolveMessages = {
	NegativeStock: "¿Desea intentar marcar la alerta como resuelta manualmente?<br><br><small>(Solo se resolverá si el stock ya no es negativo)</small>",
	LowStock: "¿Desea intentar marcar la alerta como resuelta manualmente?<br><br><small>(Solo se resolverá si el stock alcanza el mínimo configurado)</small>",
};

const tryResolveDirectly = async (alertData) => {
	try {
		await alertsStore.resolve(alertData.id);
		showSuccess("La alerta fue resuelta exitosamente. El stock ya se encuentra en niveles correctos.");
		await alertsStore.load();
		return true;
	} catch {
		return false;
	}
};

const onResolve = async (alertData) => {
	const msgFn = alertMessages[alertData.type];
	if (msgFn) {
		// First try to resolve directly — if stock is already corrected, no need for movement
		const resolved = await tryResolveDirectly(alertData);
		if (resolved) return;

		// Stock still has issues — offer guided flow
		const goToAdjustments = await confirmAction(msgFn(alertData));
		if (goToAdjustments) {
			router.push({
				name: "inventory-adjustments",
				query: {
					fromAlert: alertData.id,
					alertType: alertData.type,
					warehouseId: alertData.warehouseId,
					productId: alertData.productId,
					productPresentationId: alertData.productPresentationId || undefined,
					productName: alertData.productName,
					warehouseName: alertData.warehouseName,
				},
			});
			return;
		}
		// User chose not to go — do nothing (can't resolve manually since stock still bad)
	} else {
		const confirmed = await confirmAction("¿Desea marcar esta alerta como resuelta?");
		if (!confirmed) return;
		try {
			await alertsStore.resolve(alertData.id);
			showSuccess("Alerta resuelta exitosamente.");
			await alertsStore.load();
		} catch (err) {
			const msg = err.response?.data?.error || "Error al resolver la alerta.";
			showError(msg);
		}
	}
};

// ── Init ──
onMounted(async () => {
	await alertsStore.load();
});
// 2026-09-18 (H6): formateo único en hora Colombia — ver src/utils/fechas.js
const formatDate = formatFechaHora;
</script>

<template>
	<div class="container content">
		<div class="card data" id="inventory-alerts">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i class="fa-solid fa-triangle-exclamation"></i>
					Inventario &raquo; Alertas
				</span>
				<span class="d-flex gap-2 align-items-center">
					<button type="button" class="btn btn-trans" @click.prevent="alertsStore.load()" :disabled="alertsStore.loading">
						<i class="fa-solid fa-arrows-rotate"></i>&nbsp;ACTUALIZAR
					</button>
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<DxDataGrid
					:data-source="alertsStore.alerts"
					:remote-operations="false"
					:row-alternation-enabled="true"
					:show-borders="false"
					:word-wrap-enabled="true"
					key-expr="id"
				>
					<DxPaging :page-size="20" />
					<DxPager
						:visible="true"
						:show-info="true"
						:show-navigation-buttons="true"
						info-text="{2} alertas (p&aacute;gina {0} de {1})"
					/>

					<DxColumn data-field="type" caption="Tipo" :width="150" cell-template="typeTpl" />
					<template #typeTpl="{ data }">
						<span :class="data.data.type === 'NegativeStock' ? 'text-danger fw-bold' : 'text-warning fw-bold'">
							{{ alertTypeMap[data.data.type] || data.data.type }}
						</span>
					</template>
					<DxColumn data-field="warehouseName" caption="Bodega" :width="180" />
					<DxColumn data-field="productCode" caption="C&oacute;digo" :width="120" />
					<DxColumn data-field="brandName" caption="Marca" :width="140" />
					<DxColumn data-field="productName" caption="Producto" :width="200" />
					<DxColumn data-field="triggeredAt" caption="Fecha" :width="160" cell-template="dateTpl" />
					<template #dateTpl="{ data }">
						{{ formatDate(data.data.triggeredAt) }}
					</template>
					<DxColumn data-field="message" caption="Mensaje" :min-width="250" />
					<DxColumn data-field="isResolved" caption="Resuelta" :width="90" data-type="boolean" />
					<DxColumn :width="100" alignment="center" caption="Acci&oacute;n" cell-template="actionTpl" />
					<template #actionTpl="{ data }">
						<button
							v-if="!data.data.isResolved"
							class="btn btn-sm btn-outline-success"
							@click.prevent="onResolve(data.data)"
							title="Resolver alerta"
						>
							<i class="fa-solid fa-check"></i> Resolver
						</button>
						<span v-else class="text-muted"><i class="fa-solid fa-check-double"></i></span>
					</template>
				</DxDataGrid>

				<!-- ── PLACEHOLDER ── -->
				<div v-if="!alertsStore.loading && alertsStore.alerts.length === 0" class="text-center text-muted py-5">
					<i class="fa-solid fa-circle-check fa-3x mb-3 d-block text-success"></i>
					No hay alertas activas.
				</div>
			</div>
		</div>
	</div>
</template>
