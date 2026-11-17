import { defineStore } from 'pinia'
import { ref } from 'vue'
import api from '@/utils/api'
import { dxLoad } from '@/utils/dx'

// Sprint 4 — cotizaciones (spec §5.7): BORRADOR→ENVIADA→APROBADA (+RECHAZADA).
// Aprobar congela los precios del motor y genera el pedido.
export const useQuotesStore = defineStore('quotes', () => {
	const loading = ref(false)
	const error = ref(null)

	const wrap = async (fn) => {
		loading.value = true
		error.value = null
		try { return await fn() }
		catch (e) { error.value = e.message; throw e }
		finally { loading.value = false }
	}

	const loadDx = (loadOptions, extra = {}) => dxLoad('/api/v1/admin/quotes/dx', loadOptions, extra)
	const fetchById = (id) => wrap(async () => (await api().get(`/api/v1/admin/quotes/${id}`)).data)
	const create = (data) => wrap(async () => (await api().post('/api/v1/admin/quotes', data)).data)
	const update = (id, data) => wrap(async () => (await api().put(`/api/v1/admin/quotes/${id}`, data)).data)
	const deleteDraft = (id) => wrap(async () => (await api().delete(`/api/v1/admin/quotes/${id}`)).data)
	const previewPrices = (id) => wrap(async () => (await api().post(`/api/v1/admin/quotes/${id}/preview-prices`)).data)
	const send = (id) => wrap(async () => (await api().post(`/api/v1/admin/quotes/${id}/send`)).data)
	const reject = (id) => wrap(async () => (await api().post(`/api/v1/admin/quotes/${id}/reject`)).data)
	const approve = (id) => wrap(async () => (await api().post(`/api/v1/admin/quotes/${id}/approve`)).data)

	// Cierre de Ventas: recalcular precios de líneas (lista cabecera/cliente) sin guardar
	const resolveLines = (customerId, priceListId, lines) => wrap(async () =>
		(await api().post(`/api/v1/admin/quotes/resolve-lines`, lines, { params: { customerId, priceListId: priceListId || undefined } })).data)
	// 2026-09-01 (Bloque 4): importLines/import-template retirados del formulario y del API.

	return { loading, error, loadDx, fetchById, create, update, deleteDraft, previewPrices, send, reject, approve, resolveLines }
})
