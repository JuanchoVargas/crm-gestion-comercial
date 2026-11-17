import { defineStore } from 'pinia'
import { ref } from 'vue'
import api from '@/utils/api'
import { dxLoad } from '@/utils/dx'

export const usePurchaseOrdersStore = defineStore('purchaseOrders', () => {
	const loading = ref(false)
	const error = ref(null)

	const create = async (data) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().post('/api/v1/admin/purchase-orders', data)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const update = async (id, data) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().put(`/api/v1/admin/purchase-orders/${id}`, data)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const fetchById = async (id) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().get(`/api/v1/admin/purchase-orders/${id}`)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const deleteDraft = async (id) => {
		loading.value = true
		error.value = null
		try {
			await api().delete(`/api/v1/admin/purchase-orders/${id}`)
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const issue = async (id) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().post(`/api/v1/admin/purchase-orders/${id}/issue`)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const receive = async (id, data) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().post(`/api/v1/admin/purchase-orders/${id}/receive`, data)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const cancel = async (id) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().post(`/api/v1/admin/purchase-orders/${id}/cancel`)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	// Sprint 3: RECEIVED → CLOSED (CERRADA de la spec §5.5)
	const close = async (id) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().post(`/api/v1/admin/purchase-orders/${id}/close`)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const loadDx = async (options = {}, extraParams = {}) => dxLoad('/api/v1/admin/purchase-orders/dx', options, extraParams)

	return {
		loading,
		error,
		create,
		update,
		fetchById,
		deleteDraft,
		issue,
		receive,
		cancel,
		close,
		loadDx
	}
})
