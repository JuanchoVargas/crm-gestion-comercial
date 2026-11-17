<script setup>
import { DxPieChart, DxSeries, DxLabel, DxLegend, DxTooltip, DxConnector } from "devextreme-vue/pie-chart";
import { formatCOP } from "@/utils/dx";

defineProps({
  data: { type: Array, default: () => [] },
  loading: { type: Boolean, default: false },
});

const methodColors = {
  CASH: "#059669",
  NEQUI: "#7c3aed",
  DAVIPLATA: "#e11d48",
  BANK_TRANSFER: "#2563eb",
};

const getColor = (item) => methodColors[item.method] || "#6b7280";
</script>

<template>
  <div class="chart-wrap">
    <div v-if="loading" class="chart-placeholder">Cargando...</div>
    <div v-else-if="!data || data.length === 0" class="chart-placeholder">Sin datos de cobro</div>
    <dx-pie-chart
      v-else
      :data-source="data"
      type="doughnut"
      :inner-radius="0.65"
      :animation="{ enabled: true }"
      :customize-point="(p) => ({ color: getColor(p.data) })"
      :size="{ height: 280 }"
      palette="Soft"
    >
      <dx-series argument-field="label" value-field="total">
        <dx-label :visible="false" />
      </dx-series>
      <dx-legend
        :visible="true"
        orientation="vertical"
        horizontal-alignment="right"
        vertical-alignment="center"
        :column-count="1"
        item-text-position="right"
      />
      <dx-tooltip
        :enabled="true"
        :customize-tooltip="(info) => ({
          text: `${info.argumentText}\n${formatCOP(info.value)} (${info.percentText})`,
        })"
      />
    </dx-pie-chart>
  </div>
</template>

<style scoped>
.chart-wrap {
  min-height: 280px;
}
.chart-placeholder {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 280px;
  color: #9ca3af;
  font-size: 0.9rem;
}
</style>
