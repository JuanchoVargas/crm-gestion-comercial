import { defineStore } from 'pinia'
import { ref } from 'vue'
import api from '@/utils/api'
import { dxLoad } from '@/utils/dx'

export const useSalesStore = defineStore('sales', () => {
	const loading = ref(false)
	const error = ref(null)

	const create = async (data) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().post('/api/v1/admin/sales', data)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const update = async (id, data) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().put(`/api/v1/admin/sales/${id}`, data)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const fetchById = async (id) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().get(`/api/v1/admin/sales/${id}`)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const deleteDraft = async (id) => {
		loading.value = true
		error.value = null
		try {
			await api().delete(`/api/v1/admin/sales/${id}`)
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const lookupPrices = async (id) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().post(`/api/v1/admin/sales/${id}/lookup-prices`)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	// Bloque 2 — el confirm acepta override de precio cobrado por línea (descuento
	// otorgado) y autorización explícita de venta sin stock suficiente.
	const confirm = async (id, body = {}) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().post(`/api/v1/admin/sales/${id}/confirm`, body)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const listSellers = async (activeOnly = true) => {
		const r = await api().get('/api/v1/admin/sellers', { params: { activeOnly } })
		return r.data
	}

	// Vendedor vinculado al usuario logueado (para preasignar la salida); null si el
	// usuario no es un vendedor (p.ej. un admin).
	const mySeller = async () => {
		const r = await api().get('/api/v1/admin/sellers/me')
		return r.data || null
	}

	const fetchPayments = async (saleId) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().get(`/api/v1/admin/sales/${saleId}/payments`)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const createPayment = async (saleId, data) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().post(`/api/v1/admin/sales/${saleId}/payments`, data)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const voidPayment = async (paymentId) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().delete(`/api/v1/admin/sales/payments/${paymentId}`)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	// 2026-09-17 (auditoría, Bloque 2B): anulación completa de la venta. El backend
	// revierte inventario (RETURN), pagos y movimientos de cuenta en una transacción
	// y es idempotente; la UI no tenía cómo llamarlo.
	const voidSale = async (saleId) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().post(`/api/v1/admin/sales/${saleId}/void`)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const loadDx = async (options = {}, extraParams = {}) => dxLoad('/api/v1/admin/sales/dx', options, extraParams)

	return {
		loading,
		error,
		create,
		update,
		fetchById,
		deleteDraft,
		lookupPrices,
		confirm,
		listSellers,
		mySeller,
		fetchPayments,
		createPayment,
		voidPayment,
		voidSale,
		loadDx
	}
})
