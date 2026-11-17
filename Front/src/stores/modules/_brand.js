import { defineStore } from "pinia";
import { ref } from "vue";
import api from "@/utils/api";
import { dxLoad } from "@/utils/dx";

export const useBrandStore = defineStore("brand", () => {
  const brands = ref([]); // basic cached list (optional)
  const brandActual = ref(null);
  const loading = ref(false);
  const error = ref(null);

  const fetchBrands = async (params = {}) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().get("/api/v1/admin/Brands");
      brands.value = r.data;
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  /**
   * Lookup de marcas para desplegables, con filtros del servidor
   * (configuredOnly / withProductsOnly / includeBrandId).
   * NO toca la caché `brands`: esa lista completa se usa para resolver nombres y
   * políticas de marcas viejas, y filtrarla dejaría celdas en blanco en las grids.
   */
  // opts.hideErrors: la pantalla muestra su propio aviso (evita el doble aviso)
  const lookupBrands = async (params = {}, opts = {}) => {
    const r = await api(opts.hideErrors ? { hideErrors: true } : {}).get("/api/v1/admin/Brands", { params });
    return r.data;
  };

  const fetchById = async (id) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().get(`/api/v1/admin/Brands/${id}`);
      brandActual.value = r.data;
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const createBrand = async (data) => {
    loading.value = true;
    error.value = null;
    try {
      const r = await api().post("/api/v1/admin/Brands", data);
      brands.value.push(r.data);
      return r.data;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const updateBrand = async (id, data) => {
    loading.value = true;
    error.value = null;
    try {
      await api().put(`/api/v1/admin/Brands/${id}`, { ...data, id });
      const idx = brands.value.findIndex((b) => b.id === id);
      if (idx !== -1) brands.value[idx] = { ...brands.value[idx], ...data };
      if (brandActual.value?.id === id)
        brandActual.value = { ...brandActual.value, ...data };
      return true;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const deactivateBrand = async (id) => {
    loading.value = true;
    error.value = null;
    try {
      await api().put(`/api/v1/admin/Brands/${id}/deactivate`);
      const brand = brands.value.find((b) => b.id === id);
      if (brand) brand.isActive = false;
      if (brandActual.value?.id === id) brandActual.value.isActive = false;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const activateBrand = async (id) => {
    loading.value = true;
    error.value = null;
    try {
      await api().put(`/api/v1/admin/Brands/${id}/activate`);
      const brand = brands.value.find((b) => b.id === id);
      if (brand) brand.isActive = true;
      if (brandActual.value?.id === id) brandActual.value.isActive = true;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  const deleteBrand = async (id) => {
    loading.value = true;
    error.value = null;
    try {
      await api().delete(`/api/v1/admin/Brands/${id}`);
      const idx = brands.value.findIndex((b) => b.id === id);
      if (idx !== -1) brands.value.splice(idx, 1);
      if (brandActual.value?.id === id) brandActual.value = null;
    } catch (e) {
      error.value = e.message;
      throw e;
    } finally {
      loading.value = false;
    }
  };

  // DevExtreme remote load method
  // options shape example:
  // {
  //   skip: 0,
  //   take: 20,
  //   sort: [{ selector: 'name', desc: false }],
  //   filter: ['name','contains','ACME'],
  //   searchValue: null
  // }
  // extraParams: { activeOnly: true, search: 'text' }
  const loadBrandsDx = async (options = {}, extraParams = {}) =>
    dxLoad("/api/v1/admin/Brands/dx", options, extraParams);

  return {
    brands,
    brandActual,
    loading,
    error,
    fetchBrands,
    lookupBrands,
    fetchById,
    createBrand,
    updateBrand,
    activateBrand,
    deactivateBrand,
    deleteBrand,
    loadBrandsDx,
  };
});
