import api from "@/utils/api";
import { defineStore } from "pinia";
import { dxLoad } from '@/utils/dx'

// Modern classifier store (DataSourceLoader remote pattern). Transitional: coexists with legacy _clasificador.js
export const useClassifierStore = defineStore({
	id: "classifier-modern",
	state: () => ({}),
	actions: {
		// Compatibility: fetch classifier types list (activeOnly by default)
		async fetchTypes(activeOnly = true) {
			const r = await api().get(`/api/v1/ClassifierTypes`, { params: { activeOnly } });
			return r.data?.items || [];
		},
		// Compatibility: simple list fetch by type code (and optional parent), returns raw items.
		// hideErrors: son dropdowns de apoyo — si fallan, el form degrada sin
		// diálogos bloqueantes (HOTFIX 2026-07-19: dos 403 en Clientes abrían
		// dos diálogos de error; los callers ya capturan y hacen console.warn).
		async fetchList({ type, parentId = null, activeOnly = true, q = null } = {}) {
			const params = new URLSearchParams();
			if (type) params.append('typeCode', type);
			if (parentId != null) params.append('parentId', String(parentId));
			if (activeOnly) params.append('activeOnly', 'true');
			if (q) params.append('q', q);
			const r = await api({ hideErrors: true }).get(`/api/v1/Classifiers?${params.toString()}`);
			return r.data?.items || [];
		},
		async loadClassifiersDx(loadOptions, extra = {}) {
			return await dxLoad('/api/v1/admin/Classifiers/dx', loadOptions, extra)
		},
		// Convenience methods for flat lookups by code used in forms
		async getFlat(typeCode) {
			const r = await api().get(`/api/v1/Classifiers`, { params: { typeCode, activeOnly: true } });
			// map to { id, code, name }
			return (r.data?.items || []).map(x => ({ id: x.id, code: x.code, name: x.name }));
		},
		async getCountries() {
			return await this.getFlat('country');
		},
		async getStates(countryId) {
			const r = await api().get(`/api/v1/Classifiers`, { params: { typeCode: 'state', parentId: countryId, activeOnly: true } });
			return (r.data?.items || []).map(x => ({ id: x.id, code: x.code, name: x.name }));
		},
		async getCities(stateId) {
			const r = await api().get(`/api/v1/Classifiers`, { params: { typeCode: 'city', parentId: stateId, activeOnly: true } });
			return (r.data?.items || []).map(x => ({ id: x.id, code: x.code, name: x.name }));
		}
	}
});
