import { defineStore } from "pinia";
import { ref } from "vue";
import api from "@/utils/api";

export const useKardexStore = defineStore("kardex", () => {
	const loading = ref(false);
	const error = ref(null);
	const result = ref(null);
	const warehouses = ref([]);

	const load = async (params = {}) => {
		loading.value = true;
		error.value = null;
		try {
			const r = await api().get("/api/v1/admin/kardex", { params });
			result.value = r.data;
			return r.data;
		} catch (e) {
			error.value = e.message;
			throw e;
		} finally {
			loading.value = false;
		}
	};

	const loadWarehouses = async () => {
		try {
			// Controller Warehouses (dentro del piloto). Antes: kardex/warehouses
			// (KardexController, fuera del piloto → 403 en Ajustes del piloto).
			const r = await api().get("/api/v1/admin/Warehouses", { params: { activeOnly: true } });
			warehouses.value = Array.isArray(r.data) ? r.data : r.data?.items ?? [];
			return warehouses.value;
		} catch (e) {
			error.value = e.message;
			throw e;
		}
	};

	return {
		loading,
		error,
		result,
		warehouses,
		load,
		loadWarehouses,
	};
});
