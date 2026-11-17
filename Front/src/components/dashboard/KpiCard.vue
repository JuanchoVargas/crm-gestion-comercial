<script setup>
import { computed } from "vue";
import { formatCOP } from "@/utils/dx";

const props = defineProps({
  title: { type: String, required: true },
  value: { type: [Number, String], default: 0 },
  icon: { type: String, default: "fa-solid fa-chart-line" },
  color: { type: String, default: "#4182ad" },
  format: { type: String, default: "currency" }, // currency | number | percent
  subtitle: { type: String, default: "" },
  trend: { type: Number, default: null }, // positive = up, negative = down
  loading: { type: Boolean, default: false },
});

const formattedValue = computed(() => {
  if (props.loading) return "...";
  if (props.format === "currency") return formatCOP(props.value);
  if (props.format === "percent") return `${Number(props.value).toFixed(1)}%`;
  if (props.format === "number") return Number(props.value).toLocaleString("es-CO");
  return props.value;
});

const trendClass = computed(() => {
  if (props.trend === null) return "";
  return props.trend >= 0 ? "trend-up" : "trend-down";
});

const trendIcon = computed(() => {
  if (props.trend === null) return "";
  return props.trend >= 0 ? "fa-solid fa-arrow-up" : "fa-solid fa-arrow-down";
});
</script>

<template>
  <div class="kpi-card">
    <div class="kpi-icon-wrap" :style="{ backgroundColor: color + '15', color: color }">
      <i :class="icon"></i>
    </div>
    <div class="kpi-content">
      <div class="kpi-label">{{ title }}</div>
      <div class="kpi-value" :class="{ 'kpi-loading': loading }">{{ formattedValue }}</div>
      <div v-if="subtitle || trend !== null" class="kpi-subtitle">
        <span v-if="trend !== null" :class="trendClass">
          <i :class="trendIcon" class="me-1"></i>{{ Math.abs(trend).toFixed(1) }}%
        </span>
        <span v-if="subtitle" class="ms-1">{{ subtitle }}</span>
      </div>
    </div>
  </div>
</template>

<style scoped>
.kpi-card {
  background: #fff;
  border-radius: 10px;
  padding: 1.25rem;
  display: flex;
  align-items: flex-start;
  gap: 1rem;
  box-shadow: 0 1px 3px rgba(0, 0, 0, 0.08), 0 1px 2px rgba(0, 0, 0, 0.06);
  transition: box-shadow 0.2s ease, transform 0.2s ease;
  height: 100%;
}
.kpi-card:hover {
  box-shadow: 0 4px 12px rgba(0, 0, 0, 0.1);
  transform: translateY(-1px);
}
.kpi-icon-wrap {
  width: 48px;
  height: 48px;
  border-radius: 10px;
  display: flex;
  align-items: center;
  justify-content: center;
  font-size: 1.25rem;
  flex-shrink: 0;
}
.kpi-content {
  flex: 1;
  min-width: 0;
}
.kpi-label {
  font-size: 0.8rem;
  color: #6b7280;
  font-weight: 500;
  text-transform: uppercase;
  letter-spacing: 0.3px;
  margin-bottom: 0.25rem;
}
.kpi-value {
  font-size: 1.5rem;
  font-weight: 700;
  color: #1f2937;
  line-height: 1.2;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}
.kpi-loading {
  opacity: 0.4;
}
.kpi-subtitle {
  font-size: 0.78rem;
  color: #9ca3af;
  margin-top: 0.2rem;
}
.trend-up {
  color: #059669;
  font-weight: 600;
}
.trend-down {
  color: #dc2626;
  font-weight: 600;
}
</style>
