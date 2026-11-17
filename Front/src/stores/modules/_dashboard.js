import { defineStore } from "pinia";
import { ref } from "vue";
import api from "@/utils/api";

export const useDashboardStore = defineStore("dashboard", () => {
  const loading = ref(false);
  const error = ref(null);
  const data = ref(null);
  const sellers = ref([]);
  const warehouses = ref([]);
  const brands = ref([]);

  const fetchCommercial = async (params = {}) => {
    loading.value = true;
    error.value = null;
    try {
      const qs = new URLSearchParams();
      if (params.dateFrom) qs.set("dateFrom", params.dateFrom);
      if (params.dateTo) qs.set("dateTo", params.dateTo);
      if (params.sellerId) qs.set("sellerId", params.sellerId);
      if (params.warehouseId) qs.set("warehouseId", params.warehouseId);
      if (params.brandId) qs.set("brandId", params.brandId);
      const q = qs.toString();
      const r = await api().get(`/api/v1/admin/dashboard/commercial${q ? "?" + q : ""}`);
      data.value = r.data;
      return r.data;
    } catch (e) {
      error.value = e.response?.data?.error || e.message || "Error al cargar dashboard";
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const fetchSellers = async () => {
    try {
      const r = await api().get("/api/v1/admin/dashboard/sellers");
      sellers.value = r.data;
    } catch (e) {
      console.error("Error cargando vendedores:", e);
    }
  };

  const fetchWarehouses = async () => {
    try {
      const r = await api().get("/api/v1/admin/kardex/warehouses");
      warehouses.value = r.data;
    } catch (e) {
      console.error("Error cargando bodegas:", e);
    }
  };

  const fetchBrands = async () => {
    try {
      const r = await api().get("/api/v1/admin/Brands?activeOnly=true");
      brands.value = r.data;
    } catch (e) {
      console.error("Error cargando marcas:", e);
    }
  };

  // ── Profitability ──
  const profitLoading = ref(false);
  const profitError = ref(null);
  const profitData = ref(null);

  const fetchProfitability = async (params = {}) => {
    profitLoading.value = true;
    profitError.value = null;
    try {
      const qs = new URLSearchParams();
      if (params.dateFrom) qs.set("dateFrom", params.dateFrom);
      if (params.dateTo) qs.set("dateTo", params.dateTo);
      if (params.sellerId) qs.set("sellerId", params.sellerId);
      if (params.warehouseId) qs.set("warehouseId", params.warehouseId);
      if (params.brandId) qs.set("brandId", params.brandId);
      const q = qs.toString();
      const r = await api().get(`/api/v1/admin/dashboard/profitability${q ? "?" + q : ""}`);
      profitData.value = r.data;
      return r.data;
    } catch (e) {
      profitError.value = e.response?.data?.error || e.message || "Error al cargar rentabilidad";
      throw e;
    } finally {
      profitLoading.value = false;
    }
  };

  return {
    loading,
    error,
    data,
    sellers,
    warehouses,
    brands,
    fetchCommercial,
    fetchSellers,
    fetchWarehouses,
    fetchBrands,
    profitLoading,
    profitError,
    profitData,
    fetchProfitability,
  };
});
