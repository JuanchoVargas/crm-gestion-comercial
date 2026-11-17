<template>
  <div v-if="loading" class="chart-placeholder">Cargando...</div>
  <div v-else-if="!data.length" class="chart-placeholder">Sin datos de rentabilidad</div>
  <DxChart v-else :data-source="data" height="280" :animation="{ enabled: true }">
    <DxCommonSeriesSettings argument-field="date" type="area" />
    <DxSeries value-field="revenue" name="Ingresos" color="#4182ad"
      :border="{ visible: true, width: 2, color: '#4182ad' }" :opacity="0.12" />
    <DxSeries value-field="cost" name="Costo" color="#dc2626"
      :border="{ visible: true, width: 2, color: '#dc2626' }" :opacity="0.10" />
    <DxSeries value-field="grossProfit" name="Utilidad Bruta" color="#059669"
      :border="{ visible: true, width: 2, color: '#059669' }" :opacity="0.15" />
    <DxArgumentAxis :label="{ format: 'dd/MM' }" />
    <DxValueAxis :label="{ customizeText: fmtAxis }" :grid="{ visible: true, color: '#f3f4f6' }" />
    <DxTooltip :enabled="true" :shared="true" :customize-tooltip="customTooltip" />
    <DxLegend :visible="true" vertical-alignment="top" horizontal-alignment="right"
      :margin="{ top: 0, right: 0 }" :font="{ size: 11 }" />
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
  text: info.points.map((p) => `${p.seriesName}: ${formatCOP(p.value)}`).join("\n"),
});
</script>

<style scoped>
.chart-placeholder {
  display: flex; align-items: center; justify-content: center;
  height: 280px; color: #9ca3af; font-size: 0.85rem;
}
</style>
