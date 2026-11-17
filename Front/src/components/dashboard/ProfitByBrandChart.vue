<template>
  <div v-if="loading" class="chart-placeholder">Cargando...</div>
  <div v-else-if="!data.length" class="chart-placeholder">Sin datos de marca</div>
  <DxChart v-else :data-source="data" height="280" :rotated="true" :animation="{ enabled: true }">
    <DxCommonSeriesSettings argument-field="brandName" type="stackedBar" />
    <DxSeries value-field="cost" name="Costo" color="#dc2626" />
    <DxSeries value-field="grossProfit" name="Utilidad" color="#059669" />
    <DxArgumentAxis :label="{ font: { size: 11 } }" />
    <DxValueAxis :label="{ customizeText: fmtAxis }" :grid="{ visible: true, color: '#f3f4f6' }" />
    <DxTooltip :enabled="true" :customize-tooltip="customTooltip" />
    <DxLegend :visible="true" vertical-alignment="bottom" horizontal-alignment="center"
      :margin="{ top: 8 }" :font="{ size: 11 }" />
  </DxChart>
</template>

<script setup>
import { DxChart, DxSeries, DxCommonSeriesSettings, DxArgumentAxis, DxValueAxis, DxTooltip, DxLegend } from "devextreme-vue/chart";
import { formatCOP } from "@/utils/dx";

defineProps({
  data: { type: Array, default: () => [] },
  loading: { type: Boolean, default: false },
});

const fmtAxis = ({ value }) => formatCOP(value);
const customTooltip = (info) => ({
  text: `${info.seriesName}: ${formatCOP(info.value)}`,
});
</script>

<style scoped>
.chart-placeholder {
  display: flex; align-items: center; justify-content: center;
  height: 280px; color: #9ca3af; font-size: 0.85rem;
}
</style>
