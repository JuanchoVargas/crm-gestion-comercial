<script setup>
import { DxChart } from "devextreme-vue/chart";
import { formatCOP } from "@/utils/dx";

defineProps({
  data: { type: Array, default: () => [] },
  loading: { type: Boolean, default: false },
});
</script>

<template>
  <div class="chart-wrap">
    <div v-if="loading" class="chart-placeholder">Cargando...</div>
    <dx-chart
      v-else
      :data-source="data"
      :animation="{ enabled: true }"
      :argument-axis="{
        argumentType: 'datetime',
        label: { format: 'dd/MM' },
        grid: { visible: false },
      }"
      :value-axis="{
        label: { customizeText: (e) => formatCOP(e.value) },
        grid: { visible: true, color: '#f3f4f6' },
      }"
      :tooltip="{
        enabled: true,
        shared: true,
        customizeTooltip: (info) => ({
          text: `${info.argumentText}\n${formatCOP(info.value)}`,
        }),
      }"
      :legend="{ visible: true, position: 'inside', horizontalAlignment: 'right', verticalAlignment: 'top' }"
      :common-series-settings="{ type: 'area', argumentField: 'date' }"
      :size="{ height: 280 }"
    >
      <template #default>
        <dxSeries
          value-field="totalSold"
          name="Ventas"
          color="#4182ad"
          :opacity="0.15"
          :border="{ visible: true, color: '#4182ad', width: 2 }"
        />
        <dxSeries
          value-field="totalCollected"
          name="Cobrado"
          color="#059669"
          :opacity="0.1"
          :border="{ visible: true, color: '#059669', width: 2 }"
        />
      </template>
    </dx-chart>
  </div>
</template>

<script>
import { DxSeries } from "devextreme-vue/chart";
export default {
  components: { DxSeries, DxChart },
};
</script>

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
}
</style>
