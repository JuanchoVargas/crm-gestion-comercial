<script setup>
import { ref, computed, onMounted } from "vue";
import { useRoute } from "vue-router";
import { DxSelectBox, DxDateBox, DxNumberBox, DxTextBox, DxTextArea } from "devextreme-vue";
import { useInventoryMovementsStore } from "@/stores/modules/_inventoryMovements";
import { useKardexStore } from "@/stores/modules/_kardex";
import { useProductPresentationsStore } from "@/stores/modules/_productPresentations";
import ProductPresentationSearch from "@/components/shared/ProductPresentationSearch.vue";

const route = useRoute();

const movementsStore = useInventoryMovementsStore();
const kardexStore = useKardexStore();
const presentationsStore = useProductPresentationsStore();

// ── Lookups ──
const warehouses = computed(() => kardexStore.warehouses);

const adjustmentTypes = [
	{ value: "POSITIVE", text: "Ajuste positivo (entrada)" },
	{ value: "NEGATIVE", text: "Ajuste negativo (salida)" },
];

// ── Operation selection ──
const operationType = ref(null); // "ADJUST" | "TRANSFER"

const selectOperation = (op) => {
	operationType.value = op;
	form.value = emptyForm();
	validationErrors.value = [];
	resultMessage.value = null;
};

const backToSelection = () => {
	operationType.value = null;
	form.value = emptyForm();
	validationErrors.value = [];
	resultMessage.value = null;
	alertContext.value = null;
};

// ── Form ──
const saving = ref(false);
const resultMessage = ref(null);
const validationErrors = ref([]);

const emptyForm = () => ({
	date: new Date(),
	adjustmentType: "POSITIVE",
	warehouseId: null,
	warehouseToId: null,
	reason: "",
	notes: "",
	lines: [],
});

const form = ref(emptyForm());

// ── Line management (buscador único: agrega la línea ya resuelta) ──
const onQuickAdd = (item) => {
	form.value.lines.push({
		productId: item.productId,
		productPresentationId: item.productPresentationId,
		productName: item.name,
		presentationName: item.presentationDisplayName,
		brandName: item.brandName,
		quantity: null,
	});
};

const removeLine = (idx) => {
	form.value.lines.splice(idx, 1);
};

// ── Validation ──
const validate = () => {
	const errs = [];
	if (!form.value.warehouseId) errs.push("Bodega origen es requerida.");
	if (!form.value.reason || !form.value.reason.trim()) errs.push("Razón es requerida.");
	if (!form.value.lines || form.value.lines.length === 0) errs.push("Debe agregar al menos una línea.");

	if (operationType.value === "TRANSFER") {
		if (!form.value.warehouseToId) errs.push("Bodega destino es requerida.");
		if (form.value.warehouseId && form.value.warehouseToId && form.value.warehouseId === form.value.warehouseToId) {
			errs.push("Bodega origen y destino deben ser distintas.");
		}
	}

	form.value.lines.forEach((l, i) => {
		if (!l.productId) errs.push(`Línea ${i + 1}: Producto es requerido.`);
		if (l.quantity === null || l.quantity === undefined || l.quantity === "" || Number(l.quantity) <= 0) {
			errs.push(`Línea ${i + 1}: Cantidad debe ser mayor a 0.`);
		}
	});
	validationErrors.value = errs;
	return errs.length === 0;
};

// ── Submit ──
const onSubmit = async () => {
	if (!validate()) return;
	saving.value = true;
	resultMessage.value = null;
	try {
		let payload;

		if (operationType.value === "ADJUST") {
			const isPositive = form.value.adjustmentType === "POSITIVE";
			payload = {
				date: form.value.date,
				type: 2, // ADJUST
				warehouseId: form.value.warehouseId,
				warehouseToId: null,
				supplierId: null,
				reason: form.value.reason || null,
				notes: form.value.notes || null,
				referenceType: "ADJUSTMENT",
				referenceId: null,
				lines: form.value.lines.map((l) => ({
					productId: l.productId,
					productPresentationId: l.productPresentationId || null,
					quantity: isPositive ? Number(l.quantity) : -Number(l.quantity),
					unitCost: null,
				})),
			};
		} else {
			// TRANSFER
			payload = {
				date: form.value.date,
				type: 3, // TRANSFER
				warehouseId: form.value.warehouseId,
				warehouseToId: form.value.warehouseToId,
				supplierId: null,
				reason: form.value.reason || null,
				notes: form.value.notes || null,
				referenceType: "TRANSFER",
				referenceId: null,
				lines: form.value.lines.map((l) => ({
					productId: l.productId,
					productPresentationId: l.productPresentationId || null,
					quantity: Number(l.quantity),
					unitCost: null,
				})),
			};
		}

		const result = await movementsStore.create(payload);

		const opLabel = operationType.value === "ADJUST" ? "Ajuste" : "Transferencia";
		let msg = `${opLabel} registrado exitosamente.`;
		if (result.wasNegative) msg += " Se detectó stock negativo.";
		if (result.alertsGenerated > 0) msg += ` Se generaron ${result.alertsGenerated} alerta(s).`;
		if (result.alertsAutoResolved > 0) msg += ` Se resolvieron ${result.alertsAutoResolved} alerta(s) automáticamente.`;

		const type = result.wasNegative || result.alertsGenerated > 0 ? "warning" : "success";
		resultMessage.value = { text: msg, type };

		// Reset form but keep operation type
		form.value = emptyForm();
		validationErrors.value = [];
	} catch (e) {
		const serverError = e.response?.data?.error;
		const detail = e.response?.data?.detail;
		let errText = serverError || "Error al registrar la operación.";
		if (detail) errText += ` [${detail}]`;
		resultMessage.value = { text: errText, type: "danger" };
	} finally {
		saving.value = false;
	}
};

const onCancel = () => {
	form.value = emptyForm();
	validationErrors.value = [];
	resultMessage.value = null;
};

// ── Pre-fill from alert query params ──
const alertContext = ref(null);

const prefillFromAlert = async () => {
	const q = route.query;
	if (!q.fromAlert) return;

	// Default to ADJUST from alerts
	operationType.value = "ADJUST";

	alertContext.value = {
		alertType: q.alertType,
		productName: q.productName,
		warehouseName: q.warehouseName,
	};

	if (q.warehouseId) {
		form.value.warehouseId = q.warehouseId;
	}

	if (q.alertType === "NegativeStock") {
		form.value.reason = "Corrección por alerta de stock negativo";
	} else if (q.alertType === "LowStock") {
		form.value.reason = "Corrección por alerta de stock bajo";
	}

	if (q.productId) {
		let presentationName = "";
		try {
			const items = await presentationsStore.lookupByProduct(q.productId);
			presentationName = items.find((p) => p.id === q.productPresentationId)?.name || "";
		} catch (err) {
			console.error("Error cargando presentaciones desde alerta", err);
		}
		form.value.lines.push({
			productId: q.productId,
			productPresentationId: q.productPresentationId || null,
			productName: q.productName || "(producto de la alerta)",
			presentationName,
			brandName: null,
			quantity: null,
		});
	}
};

// ── Init ──
onMounted(async () => {
	await kardexStore.loadWarehouses();
	await prefillFromAlert();
});
</script>

<template>
	<div class="container content">
		<div class="card data" id="inventory-adjustments">
			<div class="card-header main">
				<span>
					<i class="fa-solid fa-sliders"></i>
					Inventario &raquo; Ajustes de Inventario
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<!-- ── ADVERTENCIA PERMANENTE (Bloque 5/6): lo excepcional ── -->
				<div class="alert alert-warning py-2 small mb-3" role="alert">
					<i class="fa-solid fa-triangle-exclamation me-1"></i>
					<strong>Solo para correcciones:</strong> conteo físico, merma, daño.
					Las <strong>compras entran por Órdenes de Compra</strong> (Compras &raquo; Órdenes de compra) y las
					<strong>ventas salen por Salidas</strong>. No use ajustes para registrar compras ni ventas.
				</div>

				<!-- ── RESULTADO ── -->
				<div v-if="resultMessage" class="alert mb-3" :class="`alert-${resultMessage.type}`" role="alert">
					{{ resultMessage.text }}
					<button type="button" class="btn-close float-end" @click="resultMessage = null"></button>
				</div>

				<!-- ── ALERTA CONTEXTO ── -->
				<div v-if="alertContext" class="alert alert-info mb-3 d-flex align-items-start" role="alert">
					<i class="fa-solid fa-circle-info me-2 mt-1"></i>
					<div>
						<strong>Ajuste sugerido desde alerta:</strong>
						{{ alertContext.alertType === "NegativeStock" ? "Stock negativo" : "Stock bajo" }}
						del producto <strong>{{ alertContext.productName }}</strong>
						en bodega <strong>{{ alertContext.warehouseName }}</strong>.<br>
						<small class="text-muted">Verifique la causa antes de aplicar el ajuste. Puede cambiar la operación si es necesario.</small>
						<button type="button" class="btn-close float-end" @click="alertContext = null" style="font-size: 0.65rem;"></button>
					</div>
				</div>

				<!-- ══════════════════════════════════════════ -->
				<!-- ── PASO 1: SELECCIÓN DE OPERACIÓN ──      -->
				<!-- ══════════════════════════════════════════ -->
				<div v-if="!operationType" class="py-4">
					<h6 class="fw-bold text-center mb-4">
						<i class="fa-solid fa-hand-pointer me-2"></i>
						¿Qué operación desea realizar?
					</h6>
					<div class="row g-3 justify-content-center">
						<div class="col-md-5">
							<div class="card h-100 border-2 operation-card" role="button" @click="selectOperation('ADJUST')">
								<div class="card-body text-center py-4">
									<i class="fa-solid fa-scale-balanced fa-2x mb-3 text-warning"></i>
									<h6 class="fw-bold">Ajuste de inventario</h6>
									<p class="text-muted mb-0" style="font-size: 0.82rem;">
										Corrección manual de cantidades por conteo físico, merma, daño, regularización o corrección excepcional.
									</p>
								</div>
							</div>
						</div>
						<div class="col-md-5">
							<div class="card h-100 border-2 operation-card" role="button" @click="selectOperation('TRANSFER')">
								<div class="card-body text-center py-4">
									<i class="fa-solid fa-arrow-right-arrow-left fa-2x mb-3 text-primary"></i>
									<h6 class="fw-bold">Transferencia entre bodegas</h6>
									<p class="text-muted mb-0" style="font-size: 0.82rem;">
										Trasladar productos de una bodega origen a una bodega destino sin alterar la cantidad total.
									</p>
								</div>
							</div>
						</div>
					</div>
				</div>

				<!-- ══════════════════════════════════════════ -->
				<!-- ── PASO 2: FORMULARIO (AJUSTE)  ──        -->
				<!-- ══════════════════════════════════════════ -->
				<div v-if="operationType === 'ADJUST'" class="border rounded p-3 mb-4 bg-light">
					<div class="d-flex justify-content-between align-items-start mb-1">
						<h6 class="fw-bold mb-0"><i class="fa-solid fa-scale-balanced me-1 text-warning"></i> Ajuste de Inventario</h6>
						<button class="btn btn-sm btn-outline-secondary" @click="backToSelection" title="Cambiar operación">
							<i class="fa-solid fa-arrow-left me-1"></i>Cambiar operación
						</button>
					</div>
					<p class="text-muted mb-3" style="font-size: 0.8rem;">
						Use esta opción solo para correcciones manuales: conteo físico, merma, daño, regularización o ajuste excepcional.
						No reemplaza compras ni ventas.
					</p>

					<!-- Validation errors -->
					<div v-if="validationErrors.length" class="alert alert-danger mb-3">
						<ul class="mb-0">
							<li v-for="(err, i) in validationErrors" :key="i">{{ err }}</li>
						</ul>
					</div>

					<!-- Header -->
					<div class="row g-2 mb-3">
						<div class="col-md-3">
							<label class="form-label fw-bold">Fecha *</label>
							<DxDateBox v-model="form.date" type="date" display-format="dd/MM/yyyy" />
						</div>
						<div class="col-md-3">
							<label class="form-label fw-bold">Tipo de Ajuste *</label>
							<DxSelectBox
								v-model="form.adjustmentType"
								:data-source="adjustmentTypes"
								display-expr="text"
								value-expr="value"
							/>
						</div>
						<div class="col-md-3">
							<label class="form-label fw-bold">Bodega *</label>
							<DxSelectBox
								v-model="form.warehouseId"
								:data-source="warehouses"
								display-expr="name"
								value-expr="id"
								placeholder="Seleccione..."
								:search-enabled="true"
								search-expr="name"
								:show-clear-button="true"
							/>
						</div>
					</div>
					<div class="row g-2 mb-3">
						<div class="col-md-4">
							<label class="form-label fw-bold">Razón del ajuste *</label>
							<DxTextBox v-model="form.reason" placeholder="Ej: Conteo físico, Merma, Daño..." />
						</div>
						<div class="col-md-4">
							<label class="form-label">Notas</label>
							<DxTextArea v-model="form.notes" placeholder="Observaciones adicionales (opcional)" :height="60" />
						</div>
					</div>

					<!-- Lines -->
					<h6 class="fw-bold mt-3 mb-2">Líneas</h6>
					<div class="mb-2">
						<label class="form-label mb-1 small fw-bold">Buscar y agregar producto</label>
						<ProductPresentationSearch @select="onQuickAdd" />
					</div>
					<p v-if="!form.lines.length" class="text-muted fst-italic mb-2">Aún no ha agregado productos. Use el buscador de arriba.</p>
					<div v-for="(line, idx) in form.lines" :key="idx" class="border rounded p-2 mb-2 bg-white">
						<div class="row g-2 align-items-end">
							<div class="col-md-7">
								<label v-if="idx === 0" class="form-label fw-bold small">Producto</label>
								<div class="fw-bold">{{ line.productName }} <span v-if="line.brandName" class="text-muted fw-normal">[{{ line.brandName }}]</span></div>
								<div class="text-muted small">{{ line.presentationName || "—" }}</div>
							</div>
							<div class="col-md-3">
								<label v-if="idx === 0" class="form-label fw-bold small">Cantidad *</label>
								<DxNumberBox v-model="line.quantity" :show-spin-buttons="true" placeholder="0" format="#,##0" :step="1" :min="1" />
							</div>
							<div class="col-md-2 d-flex gap-1 justify-content-end">
								<button class="btn btn-sm btn-outline-danger" @click.prevent="removeLine(idx)" title="Quitar línea">
									<i class="fa-solid fa-trash"></i>
								</button>
							</div>
						</div>
					</div>

					<!-- Actions -->
					<div class="d-flex justify-content-between mt-3">
						<button class="btn btn-gray" @click.prevent="onCancel">
							<i class="fa-solid fa-circle-xmark"></i>&nbsp;&nbsp;LIMPIAR
						</button>
						<button class="btn btn-main" @click.prevent="onSubmit" :disabled="saving">
							{{ saving ? "GUARDANDO..." : "GUARDAR AJUSTE" }}&nbsp;&nbsp;<i class="fa-solid fa-floppy-disk"></i>
						</button>
					</div>
				</div>

				<!-- ══════════════════════════════════════════ -->
				<!-- ── PASO 2: FORMULARIO (TRANSFERENCIA)  ── -->
				<!-- ══════════════════════════════════════════ -->
				<div v-if="operationType === 'TRANSFER'" class="border rounded p-3 mb-4 bg-light">
					<div class="d-flex justify-content-between align-items-start mb-1">
						<h6 class="fw-bold mb-0"><i class="fa-solid fa-arrow-right-arrow-left me-1 text-primary"></i> Transferencia entre Bodegas</h6>
						<button class="btn btn-sm btn-outline-secondary" @click="backToSelection" title="Cambiar operación">
							<i class="fa-solid fa-arrow-left me-1"></i>Cambiar operación
						</button>
					</div>
					<p class="text-muted mb-3" style="font-size: 0.8rem;">
						Traslade productos de una bodega a otra. El stock se descuenta en origen y se agrega en destino.
					</p>

					<!-- Validation errors -->
					<div v-if="validationErrors.length" class="alert alert-danger mb-3">
						<ul class="mb-0">
							<li v-for="(err, i) in validationErrors" :key="i">{{ err }}</li>
						</ul>
					</div>

					<!-- Header -->
					<div class="row g-2 mb-3">
						<div class="col-md-3">
							<label class="form-label fw-bold">Fecha *</label>
							<DxDateBox v-model="form.date" type="date" display-format="dd/MM/yyyy" />
						</div>
						<div class="col-md-3">
							<label class="form-label fw-bold">Bodega origen *</label>
							<DxSelectBox
								v-model="form.warehouseId"
								:data-source="warehouses"
								display-expr="name"
								value-expr="id"
								placeholder="Seleccione origen..."
								:search-enabled="true"
								search-expr="name"
								:show-clear-button="true"
							/>
						</div>
						<div class="col-md-3">
							<label class="form-label fw-bold">Bodega destino *</label>
							<DxSelectBox
								v-model="form.warehouseToId"
								:data-source="warehouses"
								display-expr="name"
								value-expr="id"
								placeholder="Seleccione destino..."
								:search-enabled="true"
								search-expr="name"
								:show-clear-button="true"
							/>
						</div>
					</div>
					<div class="row g-2 mb-3">
						<div class="col-md-4">
							<label class="form-label fw-bold">Razón / Observación *</label>
							<DxTextBox v-model="form.reason" placeholder="Ej: Reabastecimiento, Redistribución..." />
						</div>
						<div class="col-md-4">
							<label class="form-label">Notas</label>
							<DxTextArea v-model="form.notes" placeholder="Observaciones adicionales (opcional)" :height="60" />
						</div>
					</div>

					<!-- Lines -->
					<h6 class="fw-bold mt-3 mb-2">Productos a transferir</h6>
					<div class="mb-2">
						<label class="form-label mb-1 small fw-bold">Buscar y agregar producto</label>
						<ProductPresentationSearch @select="onQuickAdd" />
					</div>
					<p v-if="!form.lines.length" class="text-muted fst-italic mb-2">Aún no ha agregado productos. Use el buscador de arriba.</p>
					<div v-for="(line, idx) in form.lines" :key="idx" class="border rounded p-2 mb-2 bg-white">
						<div class="row g-2 align-items-end">
							<div class="col-md-7">
								<label v-if="idx === 0" class="form-label fw-bold small">Producto</label>
								<div class="fw-bold">{{ line.productName }} <span v-if="line.brandName" class="text-muted fw-normal">[{{ line.brandName }}]</span></div>
								<div class="text-muted small">{{ line.presentationName || "—" }}</div>
							</div>
							<div class="col-md-3">
								<label v-if="idx === 0" class="form-label fw-bold small">Cantidad *</label>
								<DxNumberBox v-model="line.quantity" :show-spin-buttons="true" placeholder="0" format="#,##0" :step="1" :min="1" />
							</div>
							<div class="col-md-2 d-flex gap-1 justify-content-end">
								<button class="btn btn-sm btn-outline-danger" @click.prevent="removeLine(idx)" title="Quitar línea">
									<i class="fa-solid fa-trash"></i>
								</button>
							</div>
						</div>
					</div>

					<!-- Actions -->
					<div class="d-flex justify-content-between mt-3">
						<button class="btn btn-gray" @click.prevent="onCancel">
							<i class="fa-solid fa-circle-xmark"></i>&nbsp;&nbsp;LIMPIAR
						</button>
						<button class="btn btn-main" @click.prevent="onSubmit" :disabled="saving">
							{{ saving ? "GUARDANDO..." : "GUARDAR TRANSFERENCIA" }}&nbsp;&nbsp;<i class="fa-solid fa-floppy-disk"></i>
						</button>
					</div>
				</div>

				<div class="text-center text-muted py-2" style="font-size: 0.85rem;">
					<i class="fa-solid fa-info-circle me-1"></i>
					Para consultar el historial de movimientos visite
					<router-link :to="{ name: 'inventory-movements' }">Movimientos de Inventario</router-link>.
				</div>
			</div>
		</div>
	</div>
</template>

<style scoped>
.operation-card {
	cursor: pointer;
	transition: border-color 0.2s, box-shadow 0.2s;
}
.operation-card:hover {
	border-color: #4182ad !important;
	box-shadow: 0 0 0 2px rgba(65, 130, 173, 0.25);
}
</style>
