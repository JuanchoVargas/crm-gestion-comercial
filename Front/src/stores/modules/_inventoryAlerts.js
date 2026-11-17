import { defineStore } from "pinia";
import { ref } from "vue";
import api from "@/utils/api";

export const useInventoryAlertsStore = defineStore("inventoryAlerts", () => {
    const alerts = ref([]);
    const loading = ref(false);
    const error = ref(null);

    const load = async () => {
        loading.value = true;
        error.value = null;
        try {
            const r = await api().get("/api/v1/admin/inventory-movements/alerts");
            alerts.value = r.data || [];
            return alerts.value;
        } catch (e) {
            error.value = e.response?.data?.error || e.message;
            throw e;
        } finally {
            loading.value = false;
        }
    };

    const resolve = async (id) => {
        loading.value = true;
        error.value = null;
        try {
            const r = await api().put(`/api/v1/admin/inventory-movements/alerts/${id}/resolve`);
            return r.data;
        } catch (e) {
            error.value = e.response?.data?.error || e.message;
            throw e;
        } finally {
            loading.value = false;
        }
    };

    return { alerts, loading, error, load, resolve };
});
