import { defineStore } from "pinia";
import { ref } from "vue";
import api from "@/utils/api";

export const useProductCostsStore = defineStore("productCosts", () => {
  const items = ref([]);
  const loading = ref(false);
  const error = ref(null);

  const loadDx = async (loadOptions) => {
    loading.value = true;
    error.value = null;
    try {
      const response = await api().post(
        "/api/v1/admin/product-costs/dx",
        loadOptions,
      );
      items.value = response.data.data || [];
      return response.data;
    } catch (err) {
      error.value = err.message || "Error loading product costs";
      throw err;
    } finally {
      loading.value = false;
    }
  };

  const getById = async (id) => {
    try {
      const response = await api().get(`/api/v1/admin/product-costs/${id}`);
      return response.data;
    } catch (err) {
      throw err;
    }
  };

  const updateStandardCost = async (id, standardCost) => {
    try {
      const item = items.value.find((item) => item.id === id);
      const response = await api().put(`/api/v1/admin/product-costs/${id}`, {
        standardCost,
        suggestedRetailPrice: item?.suggestedRetailPrice ?? null,
      });
      const index = items.value.findIndex((item) => item.id === id);
      if (index !== -1) {
        items.value[index].standardCost = standardCost;
      }
      return response.data;
    } catch (err) {
      throw err;
    }
  };

  const updateProductCost = async (id, { standardCost, suggestedRetailPrice }) => {
    try {
      const response = await api().put(`/api/v1/admin/product-costs/${id}`, {
        standardCost,
        suggestedRetailPrice,
      });
      const index = items.value.findIndex((item) => item.id === id);
      if (index !== -1) {
        items.value[index].standardCost = standardCost;
        items.value[index].suggestedRetailPrice = suggestedRetailPrice;
      }
      return response.data;
    } catch (err) {
      throw err;
    }
  };

  const copyLastCost = async (id) => {
    try {
      const response = await api().post(
        `/api/v1/admin/product-costs/${id}/copy-last-cost`,
      );
      const index = items.value.findIndex((item) => item.id === id);
      if (index !== -1) {
        items.value[index].standardCost =
          items.value[index].lastPurchaseCost || 0;
      }
      return response.data;
    } catch (err) {
      throw err;
    }
  };

  const copyAllLastCosts = async () => {
    try {
      const response = await api().post(
        "/api/v1/admin/product-costs/copy-all-last-costs",
      );
      return response.data;
    } catch (err) {
      throw err;
    }
  };

  const lookup = async (productId, productPresentationId) => {
    try {
      const response = await api().get(
        `/api/v1/admin/product-costs/lookup?productId=${productId}&productPresentationId=${productPresentationId}`,
      );
      return response.data;
    } catch (err) {
      return { standardCost: null, lastPurchaseCost: null };
    }
  };

  return {
    items,
    loading,
    error,
    loadDx,
    getById,
    updateStandardCost,
    updateProductCost,
    copyLastCost,
    copyAllLastCosts,
    lookup,
  };
});
