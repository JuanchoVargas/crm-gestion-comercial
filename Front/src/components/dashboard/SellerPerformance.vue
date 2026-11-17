<script setup>
import { formatCOP } from "@/utils/dx";

defineProps({
  data: { type: Array, default: () => [] },
  loading: { type: Boolean, default: false },
});

const progressColor = (pct) => {
  if (pct >= 100) return "#059669";
  if (pct >= 70) return "#d97706";
  return "#dc2626";
};
</script>

<template>
  <div>
    <div v-if="loading" class="table-placeholder">Cargando...</div>
    <div v-else-if="!data || data.length === 0" class="table-placeholder">Sin datos de vendedores</div>
    <div v-else class="table-responsive">
      <table class="table table-sm table-hover mb-0">
        <thead>
          <tr>
            <th>Vendedor</th>
            <th class="text-end">Ventas</th>
            <th class="text-end"># Docs</th>
            <th v-if="data[0] && data[0].targetAmount > 0">Meta</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="s in data" :key="s.sellerId">
            <td>
              <div class="seller-name">{{ s.sellerName }}</div>
            </td>
            <td class="text-end fw-semibold">{{ formatCOP(s.totalSold) }}</td>
            <td class="text-end">{{ s.salesCount }}</td>
            <td v-if="s.targetAmount > 0" style="min-width: 140px">
              <div class="d-flex align-items-center gap-2">
                <div class="progress flex-grow-1" style="height: 8px">
                  <div
                    class="progress-bar"
                    :style="{
                      width: Math.min(s.completionPct, 100) + '%',
                      backgroundColor: progressColor(s.completionPct),
                    }"
                  ></div>
                </div>
                <span class="pct-label" :style="{ color: progressColor(s.completionPct) }">
                  {{ s.completionPct.toFixed(0) }}%
                </span>
              </div>
            </td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>
</template>

<style scoped>
.table th {
  font-size: 0.78rem;
  text-transform: uppercase;
  color: #6b7280;
  font-weight: 600;
  letter-spacing: 0.3px;
  border-bottom: 2px solid #e5e7eb;
  padding: 0.5rem 0.75rem;
}
.table td {
  padding: 0.6rem 0.75rem;
  font-size: 0.85rem;
  vertical-align: middle;
}
.seller-name {
  font-weight: 500;
  color: #1f2937;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
  max-width: 180px;
}
.progress {
  border-radius: 4px;
  background-color: #f3f4f6;
}
.pct-label {
  font-size: 0.78rem;
  font-weight: 700;
  min-width: 36px;
  text-align: right;
}
.table-placeholder {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 120px;
  color: #9ca3af;
  font-size: 0.9rem;
}
</style>
