import api from "@/utils/api";
import { defineStore } from "pinia";
import { dxLoad } from '@/utils/dx'

// Modern classifier types store
export const useClassifierTypeStore = defineStore({
	id: "classifier-type-modern",
	state: () => ({}),
	actions: {
		async loadClassifierTypesDx(loadOptions, extra = {}) {
			return await dxLoad('/api/v1/admin/ClassifierTypes/dx', loadOptions, extra)
		}
	}
});
