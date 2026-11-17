<script setup>
import { ref, onMounted, watch } from "vue";
import { celdaFecha, celdaFechaHora, inicioDiaZ, finDiaExclusivoZ } from "@/utils/fechas";
import { useRouter } from "vue-router";
import { buildDxCustomStore, formatCOP } from "@/utils/dx";
import { DxTextBox, DxTextArea, DxNumberBox, DxSelectBox, DxDateBox, DxValidationGroup } from "devextreme-vue";
import DxValidator, { DxRequiredRule } from "devextreme-vue/validator";
import {
  DxColumn,
  DxColumnChooser,
  DxDataGrid,
  DxFilterRow,
  DxLoadPanel,
  DxPager,
  DxPaging,
  DxSearchPanel,
  DxSorting,
  DxStateStoring,
} from "devextreme-vue/data-grid";
import { useAccountStore } from "@/stores";
import { confirmAction } from "@/utils/confirm";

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

const cuentas = ref(null);
const formValidationGroup = ref(null);
const accountStore = useAccountStore();

// Panel state
const cuentaSeleccionada = ref(null);
const isEditing = ref(false);
const viewOnly = ref(false);

// Lookups
const accountTypeOptions = [
  { value: 0, text: "Efectivo" },
  { value: 1, text: "Billetera Digital" },
  { value: 2, text: "Banco" },
];

const paymentMethodOptions = [
  { value: null, text: "(Ninguno)" },
  { value: "CASH", text: "Efectivo" },
  { value: "NEQUI", text: "Nequi" },
  { value: "DAVIPLATA", text: "Daviplata" },
  { value: "BANK_TRANSFER", text: "Transferencia Bancaria" },
];

const accountTypeLabel = (val) => {
  if (typeof val === "object" && val !== null) val = val.value;
  const opt = accountTypeOptions.find((o) => o.value === val);
  return opt ? opt.text : val;
};

const paymentMethodLabel = (val) => {
  if (typeof val === "object" && val !== null) val = val.value;
  if (!val) return "";
  const opt = paymentMethodOptions.find((o) => o.value === val);
  return opt ? opt.text : val;
};

const onInitialized = (o) => {
  grid.value = o.component;
};

const load = async () => {
  try {
    cuentas.value = buildDxCustomStore({
      key: "id",
      endpoint: "/api/v1/admin/accounts/dx",
      extraParams: () => rangoParams(), // 4B: cuentas con movimientos en el rango
    });
  } catch (error) {
    console.error("Error al cargar cuentas:", error);
  }
};

const start = (row = null, editar = false) => {
  if (row) {
    $("#tit-action").text(editar ? "Editar Cuenta" : "Ver Cuenta");
    cuentaSeleccionada.value = { ...row };
    isEditing.value = !!editar;
    viewOnly.value = !editar;
  } else {
    $("#tit-action").text("Nueva Cuenta");
    cuentaSeleccionada.value = {
      name: "",
      accountType: 0,
      paymentMethod: null,
      isDefaultForPaymentMethod: false,
      currency: "COP",
      initialBalance: 0,
      isActive: true,
    };
    isEditing.value = true;
    viewOnly.value = false;
  }
  $("#grid").fadeOut("normal", () => $("#data").fadeIn("normal"));
};

const cancel = (cb) => {
  $("#data").fadeOut("normal", () => {
    $("#grid").fadeIn("normal", () => {
      cuentaSeleccionada.value = null;
      isEditing.value = false;
      viewOnly.value = false;
      if (typeof cb === "function") cb();
    });
  });
};

const save = async () => {
  if (!formValidationGroup.value || !formValidationGroup.value.instance) return;
  const valid = await formValidationGroup.value.instance.validate();
  if (!valid.isValid) {
    if (window.msg) msg.error("Validación", "Completa todos los campos requeridos");
    return;
  }

  try {
    const payload = {
      name: cuentaSeleccionada.value.name,
      accountType: cuentaSeleccionada.value.accountType,
      paymentMethod: cuentaSeleccionada.value.paymentMethod || null,
      isDefaultForPaymentMethod: !!cuentaSeleccionada.value.isDefaultForPaymentMethod,
      currency: cuentaSeleccionada.value.currency || "COP",
      initialBalance: cuentaSeleccionada.value.initialBalance || 0,
      isActive: cuentaSeleccionada.value.isActive,
    };

    if (cuentaSeleccionada.value.id) {
      await accountStore.updateAccount(cuentaSeleccionada.value.id, payload);
      if (window.msg) msg.success("Éxito", "Cuenta actualizada");
    } else {
      await accountStore.createAccount(payload);
      if (window.msg) msg.success("Éxito", "Cuenta creada");
    }

    if (grid.value) grid.value.refresh();
    cancel();
  } catch (e) {
    console.error("Error guardando cuenta", e);
    if (window.msg) msg.error("Error", e.response?.data?.error || "No se pudo guardar la cuenta");
  }
};

const deleteCuenta = async (row) => {
  try {
    const ok = await confirmAction(`¿Eliminar la cuenta "${row.name}"?`);
    if (!ok) return;

    await accountStore.deleteAccount(row.id);
    if (window.msg) msg.success("Éxito", "Cuenta eliminada");
    if (grid.value) grid.value.refresh();
  } catch (e) {
    console.error("Error eliminando cuenta", e);
    if (window.msg) msg.error("Error", e.response?.data?.error || "No se pudo eliminar la cuenta");
  }
};

const verMovimientos = (row) => {
  router.push({ name: "account-movements", params: { id: row.id } });
};

// ── Transfer ──
const showTransfer = ref(false);
const transferValidationGroup = ref(null);
const transferData = ref(null);
const activeAccounts = ref([]);

const openTransfer = async () => {
  try {
    const all = await accountStore.fetchAccounts({ activeOnly: true });
    activeAccounts.value = all;
  } catch (e) {
    console.error("Error cargando cuentas activas", e);
  }
  transferData.value = {
    fromAccountId: null,
    toAccountId: null,
    amount: 0,
    description: "",
    reference: "",
    movementDate: new Date().toISOString(),
  };
  showTransfer.value = true;
};

const cancelTransfer = () => {
  showTransfer.value = false;
  transferData.value = null;
};

const selectedFromAccount = () =>
  activeAccounts.value.find((a) => a.id === transferData.value?.fromAccountId);

const executeTransfer = async () => {
  if (!transferValidationGroup.value || !transferValidationGroup.value.instance) return;
  const valid = await transferValidationGroup.value.instance.validate();
  if (!valid.isValid) {
    if (window.msg) msg.error("Validación", "Completa todos los campos requeridos");
    return;
  }

  if (transferData.value.fromAccountId === transferData.value.toAccountId) {
    if (window.msg) msg.error("Error", "La cuenta origen y destino no pueden ser iguales");
    return;
  }

  try {
    const ok = await confirmAction(
      `¿Transferir ${formatCOP(transferData.value.amount)} de "${selectedFromAccount()?.name}" a "${activeAccounts.value.find((a) => a.id === transferData.value.toAccountId)?.name}"?`
    );
    if (!ok) return;

    await accountStore.transfer({
      fromAccountId: transferData.value.fromAccountId,
      toAccountId: transferData.value.toAccountId,
      amount: transferData.value.amount,
      description: transferData.value.description,
      reference: transferData.value.reference || null,
      movementDate: transferData.value.movementDate,
    });

    if (window.msg) msg.success("Éxito", "Transferencia realizada");
    if (grid.value) grid.value.refresh();
    cancelTransfer();
  } catch (e) {
    console.error("Error en transferencia", e);
    if (window.msg) msg.error("Error", e.response?.data?.error || "No se pudo realizar la transferencia");
  }
};

onMounted(load);
</script>

<template>
  <div class="container content">
    <!-- Grid de cuentas -->
    <div class="card content" id="grid">
      <div class="card-header main d-flex justify-content-between align-items-center">
        <span>
          <i class="fa-solid fa-building-columns"></i>
          Cuentas
        </span>
        <div>
          <button class="btn btn-outline-primary me-2" @click="openTransfer">
            <i class="fa-solid fa-right-left"></i>
            Transferir
          </button>
          <button class="btn btn-main" @click="() => start()">
            <i class="fa-solid fa-plus"></i>
            Nueva Cuenta
          </button>
        </div>
      </div>
      <div class="card-body pt-3 pb-4">
        <!-- 4B: rango de fechas (hora Colombia) -->
        <div class="row g-2 align-items-end mb-3 rango-fechas">
        	<div class="col-md-2"><label class="form-label fw-bold small mb-1">Fecha desde</label><DxDateBox v-model="filterDateFrom" type="date" display-format="dd/MM/yyyy" :show-clear-button="true" /></div>
        	<div class="col-md-2"><label class="form-label fw-bold small mb-1">Fecha hasta</label><DxDateBox v-model="filterDateTo" type="date" display-format="dd/MM/yyyy" :show-clear-button="true" /></div>
        	<div class="col-md-2"><button class="btn btn-sm btn-gray" @click.prevent="limpiarRango" :disabled="!filterDateFrom && !filterDateTo"><i class="fa-solid fa-eraser me-1"></i>LIMPIAR</button></div>
        </div>
        <dx-data-grid
          :data-source="cuentas"
          key-expr="id"
          :remote-operations="true"
          :row-alternation-enabled="true"
          :show-borders="false"
          @initialized="onInitialized"
        >
          <dx-load-panel :enabled="false" />
          <dx-sorting mode="single" />
          <dx-paging :page-size="15" />
          <dx-pager
            :visible="true"
            :show-info="true"
            :show-navigation-buttons="true"
            :show-page-size-selector="false"
          />
          <dx-search-panel :visible="true" />
          <dx-column-chooser :enabled="true" />
          <dx-state-storing :enabled="true" type="localStorage" storage-key="dxDataGridCuentas" />

          <dx-column data-field="name" caption="Nombre" :min-width="200" />
          <dx-column
            data-field="accountType"
            caption="Tipo"
            :width="150"
            :customize-text="accountTypeLabel"
          />
          <dx-column
            data-field="paymentMethod"
            caption="Método de Pago"
            :width="160"
            :customize-text="paymentMethodLabel"
          />
          <dx-column
            data-field="isDefaultForPaymentMethod"
            caption="Predeterminada"
            :width="120"
            alignment="center"
            data-type="boolean"
            :customize-text="(c) => (c.value ? 'Sí' : '')"
          />
          <dx-column
            data-field="currentBalance"
            caption="Saldo Actual"
            :width="160"
            alignment="right"
            :allow-header-filtering="false"
            :customize-text="formatCOP"
          />
          <dx-column data-field="currency" caption="Moneda" :width="80" alignment="center" />
          <dx-column
            data-field="isActive"
            caption="Activo"
            :width="80"
            alignment="center"
            data-type="boolean"
            :customize-text="(c) => (c.value ? 'Sí' : 'No')"
          />
          <dx-column
            data-field="lastMovementDate"
            caption="Último Mov."
            :allow-filtering="false"
            :width="140"
            data-type="datetime"
            :customize-text="celdaFechaHora"
          />
          <dx-column
            :width="120"
            alignment="center"
            cell-template="accionesTpl"
            :fixed="true"
            fixed-position="right"
          />
          <template #accionesTpl="{ data }">
            <span class="cmds">
              <a
                title="Movimientos"
                class="cmd-item color-main-600 me-2"
                @click.prevent="verMovimientos(data.data)"
                href="#"
              >
                <i class="fa-solid fa-list fa-lg"></i>
              </a>
              <a
                title="Editar"
                class="cmd-item color-main-600 me-2"
                @click.prevent="start(data.data, true)"
                href="#"
              >
                <i class="fa-solid fa-pen-to-square fa-lg"></i>
              </a>
              <a
                title="Eliminar"
                class="cmd-item text-danger"
                @click.prevent="deleteCuenta(data.data)"
                href="#"
              >
                <i class="fa-solid fa-trash fa-lg"></i>
              </a>
            </span>
          </template>
        </dx-data-grid>
      </div>
    </div>

    <!-- Panel de formulario -->
    <div class="card content" id="data" style="display: none">
      <div class="card-header main d-flex justify-content-between align-items-center">
        <span>
          <i class="fa-solid fa-building-columns"></i>
          <span id="tit-action">Nueva Cuenta</span>
        </span>
        <button class="btn btn-trans" @click="cancel">
          <i class="fa-solid fa-times"></i>
          Cerrar
        </button>
      </div>
      <div v-if="cuentaSeleccionada" class="card-body pt-3 pb-3">
        <dx-validation-group ref="formValidationGroup">
          <!-- Nombre -->
          <div class="mb-3">
            <label class="form-label">Nombre</label>
            <dx-text-box
              v-model:value="cuentaSeleccionada.name"
              :read-only="viewOnly"
              placeholder="Ej. Caja Principal, Nequi Ventas, Bancolombia 1234"
            >
              <dx-required-rule message="El nombre es requerido" />
            </dx-text-box>
          </div>

          <!-- Tipo de cuenta -->
          <div class="mb-3">
            <label class="form-label">Tipo de Cuenta</label>
            <dx-select-box
              v-model:value="cuentaSeleccionada.accountType"
              :items="accountTypeOptions"
              display-expr="text"
              value-expr="value"
              :read-only="viewOnly"
            />
          </div>

          <!-- Método de pago asociado -->
          <div class="mb-3">
            <label class="form-label">Método de Pago Asociado</label>
            <dx-select-box
              v-model:value="cuentaSeleccionada.paymentMethod"
              :items="paymentMethodOptions"
              display-expr="text"
              value-expr="value"
              :read-only="viewOnly"
              placeholder="(Opcional - para integración futura con ventas)"
            />
            <small class="text-muted">
              Vincular esta cuenta a un método de pago permite la integración automática con ventas.
            </small>
          </div>

          <!-- Cuenta predeterminada para método de pago -->
          <div v-if="cuentaSeleccionada.paymentMethod" class="mb-3 form-check">
            <input
              type="checkbox"
              class="form-check-input"
              id="chkDefault"
              v-model="cuentaSeleccionada.isDefaultForPaymentMethod"
              :disabled="viewOnly"
            />
            <label class="form-check-label" for="chkDefault">
              Cuenta predeterminada para este método de pago
            </label>
            <br />
            <small class="text-muted">
              Solo una cuenta puede ser predeterminada por método de pago. Se usará automáticamente al registrar pagos de ventas.
            </small>
          </div>

          <div class="row mb-3">
            <!-- Moneda -->
            <div class="col-md-6">
              <label class="form-label">Moneda</label>
              <dx-text-box
                v-model:value="cuentaSeleccionada.currency"
                :read-only="viewOnly || !!cuentaSeleccionada.id"
                placeholder="COP"
              />
            </div>
            <!-- Saldo Inicial -->
            <div class="col-md-6">
              <label class="form-label">Saldo Inicial</label>
              <dx-number-box
                v-model:value="cuentaSeleccionada.initialBalance"
                format="currency"
                :read-only="viewOnly || !!cuentaSeleccionada.id"
                :min="0"
              />
              <small v-if="cuentaSeleccionada.id" class="text-muted">
                El saldo inicial no se puede modificar después de crear la cuenta.
              </small>
            </div>
          </div>

          <!-- Activo -->
          <div class="mb-3 form-check">
            <input
              type="checkbox"
              class="form-check-input"
              id="chkActivo"
              v-model="cuentaSeleccionada.isActive"
              :disabled="viewOnly"
            />
            <label class="form-check-label" for="chkActivo">
              ¿Cuenta activa?
            </label>
          </div>

          <!-- Botones -->
          <div v-if="!viewOnly" class="mb-3">
            <button class="btn btn-main me-2" @click="save">
              <i class="fa-solid fa-save"></i>
              Guardar
            </button>
            <button class="btn btn-gray" @click="cancel">
              <i class="fa-solid fa-times"></i>
              Cancelar
            </button>
          </div>
        </dx-validation-group>
      </div>
    </div>
    <!-- Transfer panel (modal-like overlay) -->
    <div v-if="showTransfer" class="transfer-overlay">
      <div class="card transfer-card">
        <div class="card-header main d-flex justify-content-between align-items-center">
          <span>
            <i class="fa-solid fa-right-left me-1"></i>
            Transferir entre Cuentas
          </span>
          <button class="btn btn-trans btn-sm" @click="cancelTransfer">
            <i class="fa-solid fa-times"></i>
          </button>
        </div>
        <div v-if="transferData" class="card-body pt-3 pb-3">
          <dx-validation-group ref="transferValidationGroup">
            <!-- Cuenta Origen -->
            <div class="mb-3">
              <label class="form-label">Cuenta Origen</label>
              <dx-select-box
                v-model:value="transferData.fromAccountId"
                :items="activeAccounts"
                display-expr="name"
                value-expr="id"
                placeholder="Seleccione cuenta origen"
                :search-enabled="true"
              >
                <dx-required-rule message="La cuenta origen es requerida" />
              </dx-select-box>
              <small v-if="selectedFromAccount()" class="text-muted">
                Saldo disponible: <strong>{{ formatCOP(selectedFromAccount()?.currentBalance) }}</strong>
              </small>
            </div>

            <!-- Cuenta Destino -->
            <div class="mb-3">
              <label class="form-label">Cuenta Destino</label>
              <dx-select-box
                v-model:value="transferData.toAccountId"
                :items="activeAccounts"
                display-expr="name"
                value-expr="id"
                placeholder="Seleccione cuenta destino"
                :search-enabled="true"
              >
                <dx-required-rule message="La cuenta destino es requerida" />
              </dx-select-box>
            </div>

            <div class="row">
              <!-- Monto -->
              <div class="col-md-6 mb-3">
                <label class="form-label">Monto</label>
                <dx-number-box
                  v-model:value="transferData.amount"
                  format="currency"
                  :min="1"
                  :show-spin-buttons="true"
                >
                  <dx-required-rule message="El monto es requerido" />
                </dx-number-box>
              </div>
              <!-- Fecha -->
              <div class="col-md-6 mb-3">
                <label class="form-label">Fecha</label>
                <dx-date-box
                  v-model:value="transferData.movementDate"
                  type="datetime"
                  display-format="dd/MM/yyyy HH:mm"
                />
              </div>
            </div>

            <!-- Descripción -->
            <div class="mb-3">
              <label class="form-label">Descripción</label>
              <dx-text-area
                v-model:value="transferData.description"
                :height="50"
                placeholder="Motivo de la transferencia"
              >
                <dx-required-rule message="La descripción es obligatoria" />
              </dx-text-area>
            </div>

            <!-- Referencia -->
            <div class="mb-3">
              <label class="form-label">Referencia</label>
              <dx-text-box
                v-model:value="transferData.reference"
                placeholder="Nro. comprobante (opcional)"
              />
            </div>

            <!-- Botones -->
            <div>
              <button class="btn btn-main me-2" @click="executeTransfer">
                <i class="fa-solid fa-right-left"></i>
                Transferir
              </button>
              <button class="btn btn-gray" @click="cancelTransfer">
                <i class="fa-solid fa-times"></i>
                Cancelar
              </button>
            </div>
          </dx-validation-group>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.card {
  margin-bottom: 1rem;
}
.transfer-overlay {
  position: fixed;
  top: 0;
  left: 0;
  right: 0;
  bottom: 0;
  background: rgba(0, 0, 0, 0.5);
  display: flex;
  align-items: center;
  justify-content: center;
  z-index: 1050;
}
.transfer-card {
  width: 100%;
  max-width: 550px;
  max-height: 90vh;
  overflow-y: auto;
}
</style>
