import { defineStore } from "pinia";
import { ref } from "vue";
import api from "@/utils/api";
import { dxLoad } from "@/utils/dx";

export const useInventoryMovementsStore = defineStore("inventoryMovements", () => {
    const loading = ref(false);
    const error = ref(null);

    const loadDx = (options = {}, extra = {}) =>
        dxLoad("/api/v1/admin/inventory-movements/dx", options, extra);

    const create = async (payload) => {
        loading.value = true;
        error.value = null;
        try {
            const r = await api().post("/api/v1/admin/inventory-movements", payload);
            return r.data;
        } catch (e) {
            error.value = e.response?.data?.error || e.message;
            throw e;
        } finally {
            loading.value = false;
        }
    };

    const getById = async (id) => {
        loading.value = true;
        error.value = null;
        try {
            const r = await api().get(`/api/v1/admin/inventory-movements/${id}`);
            return r.data;
        } catch (e) {
            error.value = e.response?.data?.error || e.message;
            throw e;
        } finally {
            loading.value = false;
        }
    };

    return { loading, error, loadDx, create, getById };
});
