import { defineStore } from "pinia";
import { ref } from "vue";
import api from "@/utils/api";

export const useBrandPresentationStore = defineStore("brandPresentation", () => {
  const items = ref([]);
  const groups = ref([]);
  const loading = ref(false);
  const error = ref(null);

  const fetchByBrand = async (brandId) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().get(`/api/v1/admin/Brands/${brandId}/presentations`);
      items.value = r.data;
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const create = async (brandId, data) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().post(`/api/v1/admin/Brands/${brandId}/presentations`, data);
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const update = async (brandId, id, data) => {
    loading.value = true;
    error.value = null;
    try {
      await api().put(`/api/v1/admin/Brands/${brandId}/presentations/${id}`, { ...data, id });
      return true;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const remove = async (brandId, id) => {
    loading.value = true;
    error.value = null;
    try {
      await api().delete(`/api/v1/admin/Brands/${brandId}/presentations/${id}`);
      return true;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const fetchBrandGroups = async (brandId) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().get(`/api/v1/admin/Brands/${brandId}/groups`);
      groups.value = r.data;
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const addBrandGroup = async (brandId, data) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().post(`/api/v1/admin/Brands/${brandId}/groups`, data);
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const removeBrandGroup = async (brandId, bgId) => {
    loading.value = true;
    error.value = null;
    try {
      await api().delete(`/api/v1/admin/Brands/${brandId}/groups/${bgId}`);
      return true;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  return {
    items,
    groups,
    loading,
    error,
    fetchByBrand,
    create,
    update,
    remove,
    fetchBrandGroups,
    addBrandGroup,
    removeBrandGroup,
  };
});
