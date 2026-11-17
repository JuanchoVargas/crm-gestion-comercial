import { defineStore } from "pinia";
import { ref } from "vue";
import api from "@/utils/api";
import { dxLoad } from "@/utils/dx";

export const usePresentationStore = defineStore("presentation", () => {
  const items = ref([]);
  const loading = ref(false);
  const error = ref(null);

  const fetchAll = async (params = {}) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().get("/api/v1/admin/presentations", { params });
      items.value = r.data;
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
      const r = await api().get(`/api/v1/admin/presentations/${id}`);
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const create = async (data) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().post("/api/v1/admin/presentations", data);
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const update = async (id, data) => {
    loading.value = true;
    error.value = null;
    try {
      await api().put(`/api/v1/admin/presentations/${id}`, { ...data, id });
      return true;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const remove = async (id) => {
    loading.value = true;
    error.value = null;
    try {
      await api().delete(`/api/v1/admin/presentations/${id}`);
      return true;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const loadDx = async (options = {}, extraParams = {}) =>
    dxLoad("/api/v1/admin/presentations/dx", options, extraParams);

  return { items, loading, error, fetchAll, fetchById, create, update, remove, loadDx };
});
