<script setup>
import { formatCOP } from "@/utils/dx";

defineProps({
  stockValue: { type: Number, default: 0 },
  lowStockCount: { type: Number, default: 0 },
  negativeStockCount: { type: Number, default: 0 },
  totalProducts: { type: Number, default: 0 },
  loading: { type: Boolean, default: false },
});
</script>

<template>
  <div>
    <div v-if="loading" class="table-placeholder">Cargando...</div>
    <div v-else class="inv-grid">
      <div class="inv-stat">
        <div class="inv-stat-icon" style="background: #eff6ff; color: #2563eb">
          <i class="fa-solid fa-boxes-stacked"></i>
        </div>
        <div>
          <div class="inv-stat-value">{{ totalProducts.toLocaleString("es-CO") }}</div>
          <div class="inv-stat-label">Productos activos</div>
        </div>
      </div>

      <div class="inv-stat">
        <div class="inv-stat-icon" style="background: #ecfdf5; color: #059669">
          <i class="fa-solid fa-coins"></i>
        </div>
        <div>
          <div class="inv-stat-value">{{ formatCOP(stockValue) }}</div>
          <div class="inv-stat-label">Valor del inventario</div>
        </div>
      </div>

      <div class="inv-stat">
        <div class="inv-stat-icon" :style="lowStockCount > 0 ? 'background: #fffbeb; color: #d97706' : 'background: #f3f4f6; color: #9ca3af'">
          <i class="fa-solid fa-triangle-exclamation"></i>
        </div>
        <div>
          <div class="inv-stat-value" :class="{ 'text-warning': lowStockCount > 0 }">{{ lowStockCount }}</div>
          <div class="inv-stat-label">Stock bajo</div>
        </div>
      </div>

      <div class="inv-stat">
        <div class="inv-stat-icon" :style="negativeStockCount > 0 ? 'background: #fef2f2; color: #dc2626' : 'background: #f3f4f6; color: #9ca3af'">
          <i class="fa-solid fa-circle-exclamation"></i>
        </div>
        <div>
          <div class="inv-stat-value" :class="{ 'text-danger': negativeStockCount > 0 }">{{ negativeStockCount }}</div>
          <div class="inv-stat-label">Stock negativo</div>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.inv-grid {
  display: grid;
  grid-template-columns: repeat(2, 1fr);
  gap: 1rem;
}
@media (min-width: 768px) {
  .inv-grid {
    grid-template-columns: repeat(4, 1fr);
  }
}
.inv-stat {
  display: flex;
  align-items: center;
  gap: 0.75rem;
}
.inv-stat-icon {
  width: 40px;
  height: 40px;
  border-radius: 8px;
  display: flex;
  align-items: center;
  justify-content: center;
  font-size: 1rem;
  flex-shrink: 0;
}
.inv-stat-value {
  font-size: 1.1rem;
  font-weight: 700;
  color: #1f2937;
  line-height: 1.2;
}
.inv-stat-label {
  font-size: 0.75rem;
  color: #9ca3af;
}
.table-placeholder {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 80px;
  color: #9ca3af;
  font-size: 0.9rem;
}
</style>
