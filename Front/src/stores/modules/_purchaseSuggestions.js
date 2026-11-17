import { defineStore } from "pinia";
import { ref } from "vue";
import api from "@/utils/api";

// Bloque 5/6 — Sugerido de compra: faltantes agrupados por proveedor y
// generación de OC en borrador.
export const usePurchaseSuggestionsStore = defineStore("purchaseSuggestions", () => {
	const loading = ref(false);
	const error = ref(null);

	const fetchSuggestions = async (warehouseId = null) => {
		loading.value = true;
		error.value = null;
		try {
			const params = {};
			if (warehouseId) params.warehouseId = warehouseId;
			const r = await api().get("/api/v1/admin/purchase-suggestions", { params });
			return r.data;
		} catch (e) {
			error.value = e.message;
			throw e;
		} finally {
			loading.value = false;
		}
	};

	// groups: [{ supplierId, warehouseId, expectedDate?, lines: [{productId, productPresentationId, quantity, unitCost}] }]
	// force=true genera aunque haya solapamiento con una OC borrador existente.
	const generateOrders = async (groups, force = false) => {
		loading.value = true;
		error.value = null;
		try {
			const r = await api().post("/api/v1/admin/purchase-suggestions/generate", { groups, force });
			return r.data;
		} catch (e) {
			error.value = e.message;
			throw e;
		} finally {
			loading.value = false;
		}
	};

	return { loading, error, fetchSuggestions, generateOrders };
});
