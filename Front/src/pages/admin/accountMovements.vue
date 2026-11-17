<script setup>
import { ref, onMounted, computed, watch } from "vue";
import { celdaFecha, celdaFechaHora, formatFecha, formatFechaHora, inicioDiaZ, finDiaExclusivoZ, fechaArchivoColombia } from "@/utils/fechas";
import { exportGridToExcel } from "@/utils/exportGrid";
import { useRoute, useRouter } from "vue-router";
import { buildDxCustomStore, formatCOP } from "@/utils/dx";
import { DxTextBox, DxNumberBox, DxSelectBox, DxTextArea, DxValidationGroup, DxDateBox } from "devextreme-vue";
import DxValidator, { DxRequiredRule } from "devextreme-vue/validator";
import {
  DxColumn,
  DxColumnChooser,
  DxDataGrid,
  DxExport,
  DxFilterRow,
  DxLoadPanel,
  DxPager,
  DxPaging,
  DxSearchPanel,
  DxSorting,
  DxStateStoring,
} from "devextreme-vue/data-grid";
import { useAccountStore } from "@/stores";
import api from "@/utils/api";

const route = useRoute();
const router = useRouter();
const grid = ref(null);
// 4B (H6, 2026-09-18): rango de fechas arriba de la grilla (el filtro por fila en la columna
// fecha se desactivó en el Bloque 4 porque DevExtreme mandaba la fecha local sin zona).
const filterDateFrom = ref(null);
const filterDateTo = ref(null);
const rangoParams = () => ({
	dateFrom: filterDateFrom.value ? inicioDiaZ(filterDateFrom.value) : undefined,
	dateTo: filterDateTo.value ? finDiaExclusivoZ(filterDateTo.value) : undefined,
});
const limpiarRango = () => { filterDateFrom.value = null; filterDateTo.value = null; };
watch([filterDateFrom, filterDateTo], () => { if (grid.value) grid.value.refresh(); });

const movimientos = ref(null);
const formValidationGroup = ref(null);
const accountStore = useAccountStore();

// Account info
const cuenta = ref(null);
const balanceInfo = ref(null);
const loadingAccount = ref(true);

// Movement form state
const showForm = ref(false);
const movimiento = ref(null);

// Movement type options (Phase 1: manual only)
const movementTypeOptions = [
  { value: 0, text: "Ingreso", icon: "fa-arrow-down", color: "text-success" },
  { value: 1, text: "Egreso", icon: "fa-arrow-up", color: "text-danger" },
  { value: 4, text: "Ajuste (+)", icon: "fa-arrow-trend-up", color: "text-info" },
  { value: 5, text: "Ajuste (-)", icon: "fa-arrow-trend-down", color: "text-warning" },
];

const movementTypeLabel = (val) => {
  if (typeof val === "object" && val !== null) val = val.value;
  const labels = {
    INCOME: "Ingreso",
    EXPENSE: "Egreso",
    TRANSFER_IN: "Transfer. entrada",
    TRANSFER_OUT: "Transfer. salida",
    ADJUSTMENT_UP: "Ajuste (+)",
    ADJUSTMENT_DOWN: "Ajuste (-)",
  };
  return labels[val] || val;
};

const movementTypeBadgeClass = (type) => {
  const classes = {
    INCOME: "bg-success",
    EXPENSE: "bg-danger",
    TRANSFER_IN: "bg-info",
    TRANSFER_OUT: "bg-secondary",
    ADJUSTMENT_UP: "bg-primary",
    ADJUSTMENT_DOWN: "bg-warning text-dark",
  };
  return classes[type] || "bg-secondary";
};

const isCredit = (type) =>
  ["INCOME", "TRANSFER_IN", "ADJUSTMENT_UP"].includes(type);

const accountTypeLabel = (val) => {
  const labels = { CASH: "Efectivo", DIGITAL_WALLET: "Billetera Digital", BANK: "Banco" };
  return labels[val] || val;
};

const onInitialized = (o) => {
  grid.value = o.component;
};

// Oct 2026: las columnas Ingreso y Egreso comparten data-field="amount" y el reparto
// solo existía en las plantillas de la grid, que el Excel no usa: el mismo monto salía
// en las dos columnas y el Tipo como código en inglés. Ahora el monto va solo en la
// columna que corresponde, como número, y el Tipo con su nombre.
const onExporting = (e) =>
  exportGridToExcel(e, {
    sheetName: "Movimientos",
    fileName: `movimientos_cuenta_${fechaArchivoColombia()}.xlsx`,
    moneyFields: ["balanceAfter"],
    customizeCell: ({ gridCell, excelCell }) => {
      if (gridCell?.rowType !== "data") return;
      const tipo = gridCell.data?.movementType;
      const caption = gridCell.column?.caption;
      if (gridCell.column?.dataField === "movementType") excelCell.value = movementTypeLabel(tipo);
      if (caption === "Ingreso" || caption === "Egreso") {
        const corresponde = caption === "Ingreso" ? isCredit(tipo) : !isCredit(tipo);
        const monto = Number(gridCell.data?.amount);
        excelCell.value = corresponde && Number.isFinite(monto) ? monto : null;
        excelCell.numFmt = '"$" #,##0';
      }
    },
  });

const loadAccount = async () => {
  const accountId = route.params.id;
  if (!accountId) {
    router.push({ name: "accounts" });
    return;
  }

  loadingAccount.value = true;
  try {
    cuenta.value = await accountStore.fetchById(accountId);
    balanceInfo.value = await accountStore.getBalance(accountId);

    movimientos.value = buildDxCustomStore({
      key: "id",
      endpoint: "/api/v1/admin/account-movements/dx",
      extraParams: () => ({ accountId, ...rangoParams() }),
    });
  } catch (e) {
    console.error("Error cargando cuenta:", e);
    if (window.msg) msg.error("Error", "No se pudo cargar la cuenta");
    router.push({ name: "accounts" });
  } finally {
    loadingAccount.value = false;
  }
};

const openMovementForm = () => {
  movimiento.value = {
    accountId: route.params.id,
    movementType: 0, // INCOME
    amount: 0,
    movementDate: new Date().toISOString(),
    description: "",
    reference: "",
  };
  showForm.value = true;
};

const cancelForm = () => {
  showForm.value = false;
  movimiento.value = null;
};

const saveMovement = async () => {
  if (!formValidationGroup.value || !formValidationGroup.value.instance) return;
  const valid = await formValidationGroup.value.instance.validate();
  if (!valid.isValid) {
    if (window.msg) msg.error("Validación", "Completa todos los campos requeridos");
    return;
  }

  try {
    const payload = {
      accountId: movimiento.value.accountId,
      movementType: movimiento.value.movementType,
      amount: movimiento.value.amount,
      movementDate: movimiento.value.movementDate,
      description: movimiento.value.description,
      reference: movimiento.value.reference || null,
    };

    const result = await accountStore.createMovement(payload);

    if (window.msg) msg.success("Éxito", "Movimiento registrado");

    // Refresh data
    balanceInfo.value = await accountStore.getBalance(route.params.id);
    cuenta.value.currentBalance = balanceInfo.value.currentBalance;
    if (grid.value) grid.value.refresh();
    cancelForm();
  } catch (e) {
    console.error("Error guardando movimiento", e);
    if (window.msg)
      msg.error("Error", e.response?.data?.error || "No se pudo registrar el movimiento");
  }
};

const goBack = () => {
  router.push({ name: "accounts" });
};

onMounted(loadAccount);
</script>

<template>
  <div class="container content">
    <!-- Loading -->
    <div v-if="loadingAccount" class="text-center py-5">
      <i class="fa-solid fa-spinner fa-spin fa-2x"></i>
      <p class="mt-2">Cargando cuenta...</p>
    </div>

    <template v-else-if="cuenta">
      <!-- Account Summary Card -->
      <div class="card content mb-3">
        <div class="card-header main d-flex justify-content-between align-items-center">
          <span>
            <a href="#" @click.prevent="goBack" class="me-2 text-white" title="Volver a Cuentas">
              <i class="fa-solid fa-arrow-left"></i>
            </a>
            <i class="fa-solid fa-building-columns me-1"></i>
            {{ cuenta.name }}
          </span>
          <div>
            <button class="btn btn-main btn-sm" @click="openMovementForm" :disabled="!cuenta.isActive">
              <i class="fa-solid fa-plus"></i>
              Nuevo Movimiento
            </button>
          </div>
        </div>
        <div class="card-body">
          <div class="row">
            <div class="col-md-3">
              <small class="text-muted d-block">Tipo</small>
              <strong>{{ accountTypeLabel(cuenta.accountType) }}</strong>
            </div>
            <div class="col-md-3">
              <small class="text-muted d-block">Método de Pago</small>
              <strong>{{ cuenta.paymentMethod || '—' }}</strong>
            </div>
            <div class="col-md-3">
              <small class="text-muted d-block">Estado</small>
              <span :class="cuenta.isActive ? 'badge bg-success' : 'badge bg-secondary'">
                {{ cuenta.isActive ? 'Activa' : 'Inactiva' }}
              </span>
            </div>
            <div class="col-md-3 text-end">
              <small class="text-muted d-block">Saldo Actual</small>
              <h4 :class="balanceInfo?.currentBalance >= 0 ? 'text-success mb-0' : 'text-danger mb-0'">
                {{ formatCOP(balanceInfo?.currentBalance ?? cuenta.currentBalance) }}
              </h4>
              <small v-if="balanceInfo && !balanceInfo.isConsistent" class="text-danger">
                <i class="fa-solid fa-triangle-exclamation"></i>
                Inconsistencia detectada (calculado: {{ formatCOP(balanceInfo.calculatedBalance) }})
              </small>
            </div>
          </div>
        </div>
      </div>

      <!-- Movement Form (inline, shown above grid) -->
      <div v-if="showForm" class="card content mb-3">
        <div class="card-header main d-flex justify-content-between align-items-center">
          <span>
            <i class="fa-solid fa-plus-circle me-1"></i>
            Nuevo Movimiento
          </span>
          <button class="btn btn-trans btn-sm" @click="cancelForm">
            <i class="fa-solid fa-times"></i>
            Cancelar
          </button>
        </div>
        <div class="card-body pt-3 pb-3">
          <dx-validation-group ref="formValidationGroup">
            <div class="row">
              <!-- Tipo -->
              <div class="col-md-3 mb-3">
                <label class="form-label">Tipo de Movimiento</label>
                <dx-select-box
                  v-model:value="movimiento.movementType"
                  :items="movementTypeOptions"
                  display-expr="text"
                  value-expr="value"
                />
              </div>
              <!-- Monto -->
              <div class="col-md-3 mb-3">
                <label class="form-label">Monto</label>
                <dx-number-box
                  v-model:value="movimiento.amount"
                  format="currency"
                  :min="1"
                  :show-spin-buttons="true"
                >
                  <dx-required-rule message="El monto es requerido" />
                </dx-number-box>
              </div>
              <!-- Fecha -->
              <div class="col-md-3 mb-3">
                <label class="form-label">Fecha</label>
                <dx-date-box
                  v-model:value="movimiento.movementDate"
                  type="datetime"
                  display-format="dd/MM/yyyy HH:mm"
                />
              </div>
              <!-- Referencia -->
              <div class="col-md-3 mb-3">
                <label class="form-label">Referencia</label>
                <dx-text-box
                  v-model:value="movimiento.reference"
                  placeholder="Nro. recibo, factura, etc."
                />
              </div>
            </div>
            <!-- Descripción -->
            <div class="mb-3">
              <label class="form-label">Descripción</label>
              <dx-text-area
                v-model:value="movimiento.description"
                :height="60"
                placeholder="Describe el motivo del movimiento"
              >
                <dx-required-rule message="La descripción es obligatoria" />
              </dx-text-area>
            </div>
            <!-- Botones -->
            <div>
              <button class="btn btn-main me-2" @click="saveMovement">
                <i class="fa-solid fa-save"></i>
                Registrar Movimiento
              </button>
              <button class="btn btn-gray" @click="cancelForm">
                <i class="fa-solid fa-times"></i>
                Cancelar
              </button>
            </div>
          </dx-validation-group>
        </div>
      </div>

      <!-- Movements Grid -->
      <div class="card content">
        <div class="card-header main">
          <span>
            <i class="fa-solid fa-list me-1"></i>
            Movimientos
          </span>
        </div>
        <div class="card-body pt-3 pb-4">
          <!-- 4B: rango de fechas (hora Colombia) -->
          <div class="row g-2 align-items-end mb-3 rango-fechas">
          	<div class="col-md-2"><label class="form-label fw-bold small mb-1">Fecha desde</label><DxDateBox v-model="filterDateFrom" type="date" display-format="dd/MM/yyyy" :show-clear-button="true" /></div>
          	<div class="col-md-2"><label class="form-label fw-bold small mb-1">Fecha hasta</label><DxDateBox v-model="filterDateTo" type="date" display-format="dd/MM/yyyy" :show-clear-button="true" /></div>
          	<div class="col-md-2"><button class="btn btn-sm btn-gray" @click.prevent="limpiarRango" :disabled="!filterDateFrom && !filterDateTo"><i class="fa-solid fa-eraser me-1"></i>LIMPIAR</button></div>
          </div>
          <dx-data-grid
            :data-source="movimientos"
            key-expr="id"
            :remote-operations="true"
            :row-alternation-enabled="true"
            :show-borders="false"
            @initialized="onInitialized"
            @exporting="onExporting"
          >
            <dx-export :enabled="true" />
            <dx-load-panel :enabled="false" />
            <dx-sorting mode="single" />
            <dx-paging :page-size="20" />
            <dx-pager
              :visible="true"
              :show-info="true"
              :show-navigation-buttons="true"
              :show-page-size-selector="false"
            />
            <dx-search-panel :visible="true" />
            <dx-column-chooser :enabled="true" />
            <dx-state-storing
              :enabled="true"
              type="localStorage"
              storage-key="dxDataGridAccountMovements"
            />

            <dx-column
              data-field="movementDate"
              caption="Fecha"
              :allow-filtering="false"
              :width="160"
              data-type="datetime"
              :customize-text="celdaFechaHora"
              sort-order="desc"
            />
            <dx-column
              data-field="movementType"
              caption="Tipo"
              :width="130"
              cell-template="typeTpl"
            />
            <dx-column data-field="description" caption="Descripción" :min-width="200" />
            <dx-column data-field="reference" caption="Referencia" :width="150" />
            <dx-column
              data-field="amount"
              caption="Ingreso"
              :width="130"
              alignment="right"
              cell-template="ingresoTpl"
            />
            <dx-column
              data-field="amount"
              caption="Egreso"
              :width="130"
              alignment="right"
              cell-template="egresoTpl"
            />
            <dx-column
              data-field="balanceAfter"
              caption="Saldo"
              :width="140"
              alignment="right"
              :allow-header-filtering="false"
              :customize-text="formatCOP"
            />
            <dx-column data-field="createdBy" caption="Registrado por" :width="150" />

            <template #typeTpl="{ data }">
              <span :class="'badge ' + movementTypeBadgeClass(data.data.movementType)">
                {{ movementTypeLabel(data.data.movementType) }}
              </span>
            </template>
            <template #ingresoTpl="{ data }">
              <span v-if="isCredit(data.data.movementType)" class="text-success fw-bold">
                {{ formatCOP(data.data.amount) }}
              </span>
              <span v-else></span>
            </template>
            <template #egresoTpl="{ data }">
              <span v-if="!isCredit(data.data.movementType)" class="text-danger fw-bold">
                {{ formatCOP(data.data.amount) }}
              </span>
              <span v-else></span>
            </template>
          </dx-data-grid>
        </div>
      </div>
    </template>
  </div>
</template>

<style scoped>
.card {
  margin-bottom: 1rem;
}
</style>
