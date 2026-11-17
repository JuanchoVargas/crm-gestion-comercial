<script setup>
import { formatCOP } from "@/utils/dx";

defineProps({
  data: { type: Array, default: () => [] },
  loading: { type: Boolean, default: false },
});

const typeLabel = (t) => {
  const map = { CASH: "Efectivo", DIGITAL_WALLET: "Billetera Digital", BANK: "Banco" };
  return map[t] || t;
};

const typeIcon = (t) => {
  const map = { CASH: "fa-solid fa-money-bill-wave", DIGITAL_WALLET: "fa-solid fa-mobile-screen", BANK: "fa-solid fa-building-columns" };
  return map[t] || "fa-solid fa-wallet";
};

const typeColor = (t) => {
  const map = { CASH: "#059669", DIGITAL_WALLET: "#7c3aed", BANK: "#2563eb" };
  return map[t] || "#6b7280";
};
</script>

<template>
  <div>
    <div v-if="loading" class="table-placeholder">Cargando...</div>
    <div v-else-if="!data || data.length === 0" class="table-placeholder">Sin cuentas configuradas</div>
    <div v-else class="accounts-list">
      <div v-for="acc in data" :key="acc.id" class="account-row">
        <div class="acc-icon" :style="{ color: typeColor(acc.accountType) }">
          <i :class="typeIcon(acc.accountType)"></i>
        </div>
        <div class="acc-info">
          <div class="acc-name">{{ acc.name }}</div>
          <div class="acc-type">{{ typeLabel(acc.accountType) }}</div>
        </div>
        <div class="acc-balance" :class="{ 'text-danger': acc.currentBalance < 0 }">
          {{ formatCOP(acc.currentBalance) }}
        </div>
      </div>
      <div class="account-total">
        <span>Total</span>
        <span class="fw-bold">{{ formatCOP(data.reduce((s, a) => s + (a.currentBalance || 0), 0)) }}</span>
      </div>
    </div>
  </div>
</template>

<style scoped>
.accounts-list {
  display: flex;
  flex-direction: column;
  gap: 0;
}
.account-row {
  display: flex;
  align-items: center;
  gap: 0.75rem;
  padding: 0.6rem 0;
  border-bottom: 1px solid #f9fafb;
}
.account-row:last-child {
  border-bottom: none;
}
.acc-icon {
  font-size: 1.1rem;
  width: 32px;
  text-align: center;
  flex-shrink: 0;
}
.acc-info {
  flex: 1;
  min-width: 0;
}
.acc-name {
  font-size: 0.85rem;
  font-weight: 500;
  color: #1f2937;
}
.acc-type {
  font-size: 0.75rem;
  color: #9ca3af;
}
.acc-balance {
  font-size: 0.9rem;
  font-weight: 700;
  color: #1f2937;
  white-space: nowrap;
}
.account-total {
  display: flex;
  justify-content: space-between;
  padding: 0.75rem 0 0;
  margin-top: 0.25rem;
  border-top: 2px solid #e5e7eb;
  font-size: 0.9rem;
  color: #374151;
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
