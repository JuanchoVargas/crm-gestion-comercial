import { defineStore } from 'pinia'
import { ref } from 'vue'
import api from '@/utils/api'
import { dxLoad } from '@/utils/dx'

export const useProductStore = defineStore('product', () => {
	const loading = ref(false)
	const error = ref(null)

	// CRUD minimal (placeholder; adjust if backend has dedicated endpoints different from admin route)
	const createProduct = async (data) => {
		loading.value = true; error.value = null
		try {
			const r = await api().post('/api/v1/admin/Products', data)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}
	const updateProduct = async (id, data) => {
		loading.value = true; error.value = null
		try {
			await api().put(`/api/v1/admin/Products/${id}`, { ...data, id })
			return true
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}
	const activateProduct = async (id) => {
		loading.value = true; error.value = null
		try { await api().post(`/api/v1/admin/Products/${id}/activate`) } catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}
	const deactivateProduct = async (id) => {
		loading.value = true; error.value = null
		try { await api().post(`/api/v1/admin/Products/${id}/deactivate`) } catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	// DevExtreme remote load
	const loadProductsDx = async (options = {}, extra = {}) => dxLoad('/api/v1/admin/Products/dx', options, extra)

	return {
		loading, error,
		createProduct, updateProduct, activateProduct, deactivateProduct,
		loadProductsDx
	}
})
