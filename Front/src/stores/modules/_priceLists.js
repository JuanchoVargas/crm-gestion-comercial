import { defineStore } from "pinia";
import { ref } from "vue";
import api from "@/utils/api";
import { useAuthStore } from "@/stores";

export const usePriceListsStore = defineStore("priceLists", () => {
  const items = ref([]);
  const loading = ref(false);
  const error = ref(null);
  const authStore = useAuthStore();

  const getTenantId = () =>
    authStore?.user?.tenantId ||
    authStore?.user?.tenant_id ||
    authStore?.user?.TenantId ||
    import.meta.env.VITE_TENANT_ID ||
    window._tenantId;

  /**
   * Cargar lista de precios con filtros de DataGrid
   */
  const loadDx = async (loadOptions) => {
    loading.value = true;
    error.value = null;
    try {
      const response = await api({ tenantId: getTenantId() }).post(
        "/api/v1/admin/price-lists/dx",
        loadOptions,
      );
      items.value = response.data.data || [];
      return response.data;
    } catch (err) {
      error.value = err.message || "Error loading price lists";
      throw err;
    } finally {
      loading.value = false;
    }
  };

  /**
   * Obtener lista de precios por ID
   */
  const getById = async (id) => {
    loading.value = true;
    error.value = null;
    try {
      const response = await api({ tenantId: getTenantId() }).get(
        `/api/v1/admin/price-lists/${id}`,
      );
      return response.data;
    } catch (err) {
      error.value = err.message || "Error loading price list";
      throw err;
    } finally {
      loading.value = false;
    }
  };

  /**
   * Crear nueva lista de precios
   */
  const create = async (payload) => {
    loading.value = true;
    error.value = null;
    try {
      const response = await api({ tenantId: getTenantId() }).post(
        "/api/v1/admin/price-lists",
        payload,
      );
      items.value.push(response.data);
      return response.data;
    } catch (err) {
      error.value =
        err?.response?.data?.error ||
        err.message ||
        "Error creating price list";
      throw err;
    } finally {
      loading.value = false;
    }
  };

  /**
   * Actualizar lista de precios
   */
  const update = async (id, payload) => {
    loading.value = true;
    error.value = null;
    try {
      const response = await api({ tenantId: getTenantId() }).put(
        `/api/v1/admin/price-lists/${id}`,
        payload,
      );
      const index = items.value.findIndex((item) => item.id === id);
      if (index !== -1) {
        items.value[index] = { ...items.value[index], ...payload };
      }
      return response.data;
    } catch (err) {
      error.value =
        err?.response?.data?.error ||
        err.message ||
        "Error updating price list";
      throw err;
    } finally {
      loading.value = false;
    }
  };

  /**
   * Eliminar lista de precios
   */
  const deleteItem = async (id) => {
    loading.value = true;
    error.value = null;
    try {
      await api({ tenantId: getTenantId() }).delete(
        `/api/v1/admin/price-lists/${id}`,
      );
      items.value = items.value.filter((item) => item.id !== id);
    } catch (err) {
      error.value = err.message || "Error deleting price list";
      throw err;
    } finally {
      loading.value = false;
    }
  };

  /**
   * Lookup liviano de listas activas (dropdowns del simulador / Nuevo Precio)
   */
  const lookup = async () => {
    const response = await api({ tenantId: getTenantId() }).get(
      "/api/v1/admin/price-lists/lookup",
    );
    return response.data || [];
  };

  /**
   * Márgenes por marca de la lista (todas las marcas del tenant; pct null =
   * aplica el % general)
   */
  const getBrandMargins = async (id) => {
    const response = await api({ tenantId: getTenantId() }).get(
      `/api/v1/admin/price-lists/${id}/brand-margins`,
    );
    return response.data || [];
  };

  /**
   * Guarda el grid completo de márgenes por marca ([{brandId, pct}]; pct null
   * elimina el margen de esa marca)
   */
  const saveBrandMargins = async (id, rows) => {
    const response = await api({ tenantId: getTenantId() }).put(
      `/api/v1/admin/price-lists/${id}/brand-margins`,
      rows,
    );
    return response.data;
  };

  /**
   * Motor de resolución: precio final + desglose (nivel ganador, base,
   * fórmula). Lanza con err.response.status 422 cuando no hay precio
   * (sin costo vigente, sin %, lista vencida...).
   */
  const resolve = async (priceListId, productPresentationId) => {
    const response = await api({
      tenantId: getTenantId(),
      hideErrors: true,
    }).get(
      `/api/v1/admin/price-lists/${priceListId}/resolve/${productPresentationId}`,
    );
    return response.data;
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
    lookup,
    getBrandMargins,
    saveBrandMargins,
    resolve,
  };
});
