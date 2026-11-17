import { defineStore } from "pinia";
import api from "@/utils/api";

export const useProductPresentationsStore = defineStore(
  "productPresentations",
  {
    state: () => ({
      presentations: [],
      loading: false,
      error: null,
    }),

    getters: {
      getPresentations: (state) => state.presentations,
      isLoading: (state) => state.loading,
      getError: (state) => state.error,
    },

    actions: {
      async load(productId, loadOptions = {}) {
        if (!productId) {
          this.presentations = [];
          return [];
        }

        this.loading = true;
        this.error = null;
        try {
          const response = await api().get(
            `/api/v1/admin/products/${productId}/presentations`,
          );
          this.presentations = response.data?.items || [];
          return this.presentations;
        } catch (e) {
          this.error = e.message;
          console.error("Error loading presentations:", e);
          throw e;
        } finally {
          this.loading = false;
        }
      },

      async loadDx(productId, loadOptions) {
        if (!productId) return { data: [], totalCount: 0 };

        try {
          const response = await api().post(
            `/api/v1/admin/products/${productId}/presentations/dx`,
            loadOptions,
          );
          return response.data;
        } catch (e) {
          console.error("Error loading presentations dx:", e);
          throw e;
        }
      },

      async lookupByProduct(productId) {
        if (!productId) return [];

        try {
          const response = await api().get(
            `/api/v1/admin/products/${productId}/presentations/lookup`,
          );
          return response.data || [];
        } catch (e) {
          console.error("Error looking up presentations:", e);
          return [];
        }
      },

      async create(productId, data) {
        try {
          const response = await api().post(
            `/api/v1/admin/products/${productId}/presentations`,
            data,
          );
          await this.load(productId);
          return response.data;
        } catch (e) {
          this.error = e.message;
          console.error("Error creating presentation:", e);
          throw e;
        }
      },

      async getById(productId, id) {
        try {
          const response = await api().get(
            `/api/v1/admin/products/${productId}/presentations/${id}`,
          );
          return response.data;
        } catch (e) {
          console.error("Error loading presentation by id:", e);
          throw e;
        }
      },

      async update(productId, id, data) {
        try {
          const response = await api().put(
            `/api/v1/admin/products/${productId}/presentations/${id}`,
            data,
          );
          await this.load(productId);
          return response.data;
        } catch (e) {
          this.error = e.message;
          console.error("Error updating presentation:", e);
          throw e;
        }
      },

      async remove(productId, id) {
        try {
          await api().delete(
            `/api/v1/admin/products/${productId}/presentations/${id}`,
          );
          await this.load(productId);
        } catch (e) {
          this.error = e.message;
          console.error("Error deleting presentation:", e);
          throw e;
        }
      },
    },
  },
);
