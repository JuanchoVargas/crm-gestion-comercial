import api from "@/utils/api";
import { defineStore } from "pinia";
import { useLocalStorage } from "@vueuse/core";
export const useGenericStore = defineStore({
	id: "generico",
	state: () => ({
		items: [],
	}),
	actions: {
		limpiar() {
			this.items = [];
		},
		post: async (endPoint, item) => {
			// Use the axios instance baseURL and pass relative endpoint.
			// endPoint is expected to start with '/api' or '/api/v1'.
			return await api()
				.post(endPoint, item)
				.then(async (r) => r.data);
		},
		get: async (endPoint, item) => {
			return await api()
				.get(endPoint, item)
				.then(async (r) => r.data);
		},
	},
});
