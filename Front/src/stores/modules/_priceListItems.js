import { defineStore } from "pinia";
import { ref } from "vue";
import api from "@/utils/api";

export const usePriceListItemsStore = defineStore("priceListItems", () => {
  const items = ref([]);
  const loading = ref(false);
  const error = ref(null);
  const dataSourceUrl = "/api/v1/admin/price-list-items/dx";

  /**
   * Cargar items de lista de precios con filtros de DataGrid
   * @param {Object} loadOptions - Opciones de DataGrid
   * @param {string} [priceListId] - Filtrar por lista de precios específica
   * @param {string} [productId] - Filtrar por producto específico
   */
  const loadDx = async (loadOptions, priceListId = null, productId = null) => {
    loading.value = true;
    error.value = null;
    try {
      const params = new URLSearchParams();
      if (priceListId) {
        params.append("priceListId", priceListId);
      }
      if (productId) {
        params.append("productId", productId);
      }
      const queryString = params.toString();
      const url = queryString
        ? `${dataSourceUrl}?${queryString}`
        : dataSourceUrl;
      const response = await api().post(url, loadOptions);
      items.value = response.data.data || [];
      return response.data;
    } catch (err) {
      error.value = err.message || "Error loading price list items";
      throw err;
    } finally {
      loading.value = false;
    }
  };

  /**
   * Obtener item de lista de precios por ID
   */
  const getById = async (id) => {
    loading.value = true;
    error.value = null;
    try {
      const response = await api().get(`/api/v1/admin/price-list-items/${id}`);
      return response.data;
    } catch (err) {
      error.value = err.message || "Error loading price list item";
      throw err;
    } finally {
      loading.value = false;
    }
  };

  /**
   * Crear nuevo item de lista de precios
   */
  const create = async (payload) => {
    loading.value = true;
    error.value = null;
    try {
      console.log("_priceListItems.create payload:", payload);
      const response = await api().post(
        "/api/v1/admin/price-list-items",
        payload,
      );
      items.value.push(response.data);
      return response.data;
    } catch (err) {
      error.value = err.message || "Error creating price list item";
      throw err;
    } finally {
      loading.value = false;
    }
  };

  /**
   * Actualizar item de lista de precios
   */
  const update = async (id, payload) => {
    loading.value = true;
    error.value = null;
    try {
      const response = await api().put(
        `/api/v1/admin/price-list-items/${id}`,
        payload,
      );
      const index = items.value.findIndex((item) => item.id === id);
      if (index !== -1) {
        items.value[index] = { ...items.value[index], ...payload };
      }
      return response.data;
    } catch (err) {
      error.value = err.message || "Error updating price list item";
      throw err;
    } finally {
      loading.value = false;
    }
  };

  /**
   * Eliminar item de lista de precios
   */
  const deleteItem = async (id) => {
    loading.value = true;
    error.value = null;
    try {
      await api().delete(`/api/v1/admin/price-list-items/${id}`);
      items.value = items.value.filter((item) => item.id !== id);
    } catch (err) {
      error.value = err.message || "Error deleting price list item";
      throw err;
    } finally {
      loading.value = false;
    }
  };

  return {
    items,
    loading,
    error,
    loadDx,
    getById,
    create,
    update,
    deleteItem,
  };
});
