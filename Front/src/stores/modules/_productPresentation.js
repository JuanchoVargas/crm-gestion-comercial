import { defineStore } from "pinia";
import { ref } from "vue";
import api from "@/utils/api";

export const useProductPresentationStore = defineStore("productPresentation", () => {
  const items = ref([]);
  const available = ref([]);
  const loading = ref(false);
  const error = ref(null);

  const fetchByProduct = async (productId) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().get(`/api/v1/admin/Products/${productId}/presentations`);
      items.value = r.data;
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const add = async (productId, data) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().post(`/api/v1/admin/Products/${productId}/presentations`, data);
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  // Edición inline del "código proveedor" de una presentación existente.
  const updateSupplierCode = async (productId, ppId, supplierCode) => {
    const r = await api().put(
      `/api/v1/admin/Products/${productId}/presentations/${ppId}/supplier-code`,
      { supplierCode },
    );
    return r.data;
  };

  const remove = async (productId, ppId) => {
    loading.value = true;
    error.value = null;
    try {
      await api().delete(`/api/v1/admin/Products/${productId}/presentations/${ppId}`);
      return true;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const fetchAvailable = async (productId) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().get(`/api/v1/admin/Products/${productId}/available-presentations`);
      available.value = r.data;
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  return {
    items,
    available,
    loading,
    error,
    fetchByProduct,
    add,
    updateSupplierCode,
    remove,
    fetchAvailable,
  };
});
