import { defineStore } from "pinia";
import { ref } from "vue";
import { dxLoad } from "@/utils/dx";

export const useInventoryStockStore = defineStore("inventoryStock", () => {
    const loading = ref(false);
    const error = ref(null);

    const loadDx = (options = {}, extra = {}) =>
        dxLoad("/api/v1/admin/inventory-movements/stock/dx", options, extra);

    return { loading, error, loadDx };
});
