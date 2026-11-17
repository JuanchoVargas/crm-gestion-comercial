import { defineStore } from 'pinia'
import api from '@/utils/api'
import { dxLoad } from '@/utils/dx'

export const useUsuarioStore = defineStore('usuario', {
	state: () => ({ loading: false, error: null }),
	actions: {
		async loadUsersDx(loadOptions, { activeOnly = false, search = null } = {}) {
			try {
				return await dxLoad('/api/v1/usuario/todos/dx', loadOptions, { activeOnly, search });
			} catch (e) {
				this.error = e?.message || String(e);
				throw e;
			}
		},
		async saveUser(dto) {
			this.loading = true; this.error = null
			try {
				const r = await api().post('/api/v1/usuario/ed', dto)
				return r.data
			} catch (e) { this.error = e.message; throw e } finally { this.loading = false }
		},
		async toggleActive(user) {
			// expects object with id, isActive and other required fields by backend
			return await this.saveUser({ ...user, isActive: !user.isActive })
		}
	}
})
