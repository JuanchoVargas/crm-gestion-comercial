import { defineStore } from "pinia";
import { ref } from "vue";
import api from "@/utils/api";
import { dxLoad } from "@/utils/dx";

export const useWarehouseStore = defineStore("warehouse", () => {
  const warehouses = ref([]);
  const warehouseActual = ref(null);
  const loading = ref(false);
  const error = ref(null);

  const fetchWarehouses = async (params = {}) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().get("/api/v1/admin/Warehouses");
      warehouses.value = r.data;
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const fetchById = async (id) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().get(`/api/v1/admin/Warehouses/${id}`);
      warehouseActual.value = r.data;
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const createWarehouse = async (data) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().post("/api/v1/admin/Warehouses", data);
      warehouses.value.push(r.data);
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const updateWarehouse = async (id, data) => {
    loading.value = true;
    error.value = null;
    try {
      await api().put(`/api/v1/admin/Warehouses/${id}`, { ...data, id });
      const idx = warehouses.value.findIndex((w) => w.id === id);
      if (idx !== -1) warehouses.value[idx] = { ...warehouses.value[idx], ...data };
      if (warehouseActual.value?.id === id)
        warehouseActual.value = { ...warehouseActual.value, ...data };
      return true;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const deactivateWarehouse = async (id) => {
    loading.value = true;
    error.value = null;
    try {
      await api().put(`/api/v1/admin/Warehouses/${id}/deactivate`);
      const w = warehouses.value.find((w) => w.id === id);
      if (w) w.isActive = false;
      if (warehouseActual.value?.id === id) warehouseActual.value.isActive = false;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const activateWarehouse = async (id) => {
    loading.value = true;
    error.value = null;
    try {
      await api().put(`/api/v1/admin/Warehouses/${id}/activate`);
      const w = warehouses.value.find((w) => w.id === id);
      if (w) w.isActive = true;
      if (warehouseActual.value?.id === id) warehouseActual.value.isActive = true;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const deleteWarehouse = async (id) => {
    loading.value = true;
    error.value = null;
    try {
      await api().delete(`/api/v1/admin/Warehouses/${id}`);
      const idx = warehouses.value.findIndex((w) => w.id === id);
      if (idx !== -1) warehouses.value.splice(idx, 1);
      if (warehouseActual.value?.id === id) warehouseActual.value = null;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const loadWarehousesDx = async (options = {}, extraParams = {}) =>
    dxLoad("/api/v1/admin/Warehouses/dx", options, extraParams);

  return {
    warehouses,
    warehouseActual,
    loading,
    error,
    fetchWarehouses,
    fetchById,
    createWarehouse,
    updateWarehouse,
    activateWarehouse,
    deactivateWarehouse,
    deleteWarehouse,
    loadWarehousesDx,
  };
});
