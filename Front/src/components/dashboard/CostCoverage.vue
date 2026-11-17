<template>
  <div class="coverage-wrap">
    <div v-if="loading" class="chart-placeholder">Cargando...</div>
    <template v-else>
      <div class="coverage-bar-area">
        <div class="coverage-label">Cobertura de costo histórico</div>
        <div class="coverage-bar">
          <div class="coverage-fill" :style="{ width: pct + '%', background: barColor }"></div>
        </div>
        <div class="coverage-pct" :style="{ color: barColor }">{{ pct }}%</div>
      </div>
      <div class="coverage-stats">
        <div class="stat">
          <span class="stat-value ok">{{ linesWithCost }}</span>
          <span class="stat-label">Con costo</span>
        </div>
        <div class="stat">
          <span class="stat-value" :class="{ warn: linesWithoutCost > 0 }">{{ linesWithoutCost }}</span>
          <span class="stat-label">Sin costo</span>
        </div>
        <div class="stat">
          <span class="stat-value">{{ total }}</span>
          <span class="stat-label">Total líneas</span>
        </div>
      </div>
      <div v-if="linesWithoutCost > 0" class="coverage-note">
        <i class="fa-solid fa-circle-info"></i>
        Las líneas sin costo se incluyen con costo $0. El margen real puede ser menor al reportado.
      </div>
    </template>
  </div>
</template>

<script setup>
import { computed } from "vue";

const props = defineProps({
  linesWithCost: { type: Number, default: 0 },
  linesWithoutCost: { type: Number, default: 0 },
  loading: { type: Boolean, default: false },
});

const total = computed(() => props.linesWithCost + props.linesWithoutCost);
const pct = computed(() => total.value > 0 ? Math.round((props.linesWithCost / total.value) * 100) : 0);
const barColor = computed(() => pct.value >= 90 ? "#059669" : pct.value >= 70 ? "#d97706" : "#dc2626");
</script>

<style scoped>
.coverage-wrap { padding: 0.5rem 0; }
.coverage-bar-area { margin-bottom: 1rem; }
.coverage-label { font-size: 0.8rem; color: #6b7280; margin-bottom: 0.4rem; }
.coverage-bar { height: 12px; background: #f3f4f6; border-radius: 6px; overflow: hidden; }
.coverage-fill { height: 100%; border-radius: 6px; transition: width 0.6s ease; }
.coverage-pct { font-size: 1.1rem; font-weight: 700; margin-top: 0.3rem; }
.coverage-stats { display: flex; gap: 1.5rem; margin-bottom: 0.75rem; }
.stat { display: flex; flex-direction: column; align-items: center; }
.stat-value { font-size: 1.25rem; font-weight: 700; color: #374151; }
.stat-value.ok { color: #059669; }
.stat-value.warn { color: #dc2626; }
.stat-label { font-size: 0.75rem; color: #9ca3af; }
.coverage-note {
  font-size: 0.78rem; color: #d97706; background: #fffbeb;
  padding: 0.5rem 0.75rem; border-radius: 6px; line-height: 1.4;
}
.coverage-note i { margin-right: 0.35rem; }
.chart-placeholder {
  display: flex; align-items: center; justify-content: center;
  height: 120px; color: #9ca3af; font-size: 0.85rem;
}
</style>
