<script setup>
import { formatCOP } from "@/utils/dx";

defineProps({
  data: { type: Object, default: null },
  loading: { type: Boolean, default: false },
});
</script>

<template>
  <div>
    <div v-if="loading" class="table-placeholder">Cargando...</div>
    <div v-else-if="!data || !data.methods || data.methods.length === 0" class="table-placeholder">Sin datos de conciliación</div>
    <div v-else>
      <div class="table-responsive">
        <table class="table table-sm mb-0">
          <thead>
            <tr>
              <th>Método</th>
              <th class="text-end">Pagos</th>
              <th class="text-end">Cuentas</th>
              <th class="text-end">Diferencia</th>
              <th class="text-center">Estado</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="m in data.methods" :key="m.method">
              <td class="fw-medium">{{ m.label }}</td>
              <td class="text-end">{{ formatCOP(m.salesPaymentsTotal) }}</td>
              <td class="text-end">{{ formatCOP(m.accountMovementsTotal) }}</td>
              <td class="text-end" :class="m.isReconciled ? '' : 'text-danger fw-semibold'">
                {{ formatCOP(m.difference) }}
              </td>
              <td class="text-center">
                <span v-if="m.isReconciled" class="badge bg-success-subtle text-success">
                  <i class="fa-solid fa-check me-1"></i>OK
                </span>
                <span v-else class="badge bg-danger-subtle text-danger">
                  <i class="fa-solid fa-exclamation-triangle me-1"></i>Dif.
                </span>
              </td>
            </tr>
          </tbody>
          <tfoot>
            <tr class="fw-bold">
              <td>Total</td>
              <td class="text-end">{{ formatCOP(data.totalSalesPayments) }}</td>
              <td class="text-end">{{ formatCOP(data.totalAccountMovements) }}</td>
              <td class="text-end" :class="data.isFullyReconciled ? '' : 'text-danger'">
                {{ formatCOP(data.totalDifference) }}
              </td>
              <td class="text-center">
                <span v-if="data.isFullyReconciled" class="badge bg-success">Conciliado</span>
                <span v-else class="badge bg-danger">Pendiente</span>
              </td>
            </tr>
          </tfoot>
        </table>
      </div>
    </div>
  </div>
</template>

<style scoped>
.table th {
  font-size: 0.75rem;
  text-transform: uppercase;
  color: #6b7280;
  font-weight: 600;
  letter-spacing: 0.3px;
  border-bottom: 2px solid #e5e7eb;
  padding: 0.5rem 0.5rem;
}
.table td {
  padding: 0.5rem 0.5rem;
  font-size: 0.83rem;
  vertical-align: middle;
}
.table tfoot td {
  border-top: 2px solid #e5e7eb;
  font-size: 0.85rem;
}
.badge {
  font-size: 0.72rem;
  padding: 0.3em 0.6em;
}
.bg-success-subtle {
  background-color: #ecfdf5 !important;
}
.bg-danger-subtle {
  background-color: #fef2f2 !important;
}
.table-placeholder {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 100px;
  color: #9ca3af;
  font-size: 0.9rem;
}
</style>
