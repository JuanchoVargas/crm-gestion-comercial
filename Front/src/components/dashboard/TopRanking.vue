<script setup>
import { formatCOP } from "@/utils/dx";

defineProps({
  data: { type: Array, default: () => [] },
  loading: { type: Boolean, default: false },
  nameField: { type: String, default: "name" },
  valueField: { type: String, default: "total" },
  secondaryField: { type: String, default: "" },
  secondaryLabel: { type: String, default: "" },
  valueFormat: { type: String, default: "currency" }, // currency | number
  maxItems: { type: Number, default: 10 },
  emptyText: { type: String, default: "Sin datos" },
});

const fmt = (val, format) => {
  if (format === "currency") return formatCOP(val);
  return Number(val).toLocaleString("es-CO");
};
</script>

<template>
  <div>
    <div v-if="loading" class="table-placeholder">Cargando...</div>
    <div v-else-if="!data || data.length === 0" class="table-placeholder">{{ emptyText }}</div>
    <div v-else class="ranking-list">
      <div v-for="(item, idx) in data.slice(0, maxItems)" :key="idx" class="ranking-item">
        <div class="ranking-pos">{{ idx + 1 }}</div>
        <div class="ranking-info">
          <div class="ranking-name">{{ item[nameField] }}</div>
          <div v-if="secondaryField && item[secondaryField]" class="ranking-secondary">
            {{ secondaryLabel }} {{ item[secondaryField] }}
          </div>
        </div>
        <div class="ranking-value">{{ fmt(item[valueField], valueFormat) }}</div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.ranking-list {
  display: flex;
  flex-direction: column;
  gap: 0;
}
.ranking-item {
  display: flex;
  align-items: center;
  gap: 0.75rem;
  padding: 0.55rem 0;
  border-bottom: 1px solid #f9fafb;
}
.ranking-item:last-child {
  border-bottom: none;
}
.ranking-pos {
  width: 24px;
  height: 24px;
  border-radius: 6px;
  background: #f3f4f6;
  color: #6b7280;
  font-size: 0.75rem;
  font-weight: 700;
  display: flex;
  align-items: center;
  justify-content: center;
  flex-shrink: 0;
}
.ranking-item:nth-child(1) .ranking-pos {
  background: #fef3c7;
  color: #d97706;
}
.ranking-item:nth-child(2) .ranking-pos {
  background: #f3f4f6;
  color: #4b5563;
}
.ranking-item:nth-child(3) .ranking-pos {
  background: #fef3f2;
  color: #c2410c;
}
.ranking-info {
  flex: 1;
  min-width: 0;
}
.ranking-name {
  font-size: 0.85rem;
  font-weight: 500;
  color: #1f2937;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
.ranking-secondary {
  font-size: 0.75rem;
  color: #9ca3af;
}
.ranking-value {
  font-size: 0.85rem;
  font-weight: 600;
  color: #1f2937;
  white-space: nowrap;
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
