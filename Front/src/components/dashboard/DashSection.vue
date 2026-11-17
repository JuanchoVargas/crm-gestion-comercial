<script setup>
defineProps({
  title: { type: String, required: true },
  icon: { type: String, default: "" },
  cols: { type: String, default: "col-12" },
});
</script>

<template>
  <div :class="cols">
    <div class="dash-section">
      <div class="dash-section-header">
        <i v-if="icon" :class="icon" class="me-2"></i>{{ title }}
      </div>
      <div class="dash-section-body">
        <slot />
      </div>
    </div>
  </div>
</template>

<style scoped>
.dash-section {
  background: #fff;
  border-radius: 10px;
  box-shadow: 0 1px 3px rgba(0, 0, 0, 0.08), 0 1px 2px rgba(0, 0, 0, 0.06);
  height: 100%;
  display: flex;
  flex-direction: column;
}
.dash-section-header {
  font-size: 0.9rem;
  font-weight: 600;
  color: #374151;
  padding: 1rem 1.25rem 0.5rem;
  border-bottom: 1px solid #f3f4f6;
}
.dash-section-body {
  padding: 1rem 1.25rem;
  flex: 1;
}
</style>
