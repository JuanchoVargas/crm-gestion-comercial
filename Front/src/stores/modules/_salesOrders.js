import { defineStore } from 'pinia'
import { ref } from 'vue'
import api from '@/utils/api'
import { dxLoad } from '@/utils/dx'

// Sprint 4 — pedidos (spec §5.8): PENDIENTE→DESPACHADO→ENTREGADO→CERRADO
// (+ANULADO solo desde PENDIENTE). Despachar genera la salida de bodega.
export const useSalesOrdersStore = defineStore('salesOrders', () => {
	const loading = ref(false)
	const error = ref(null)

	const wrap = async (fn) => {
		loading.value = true
		error.value = null
		try { return await fn() }
		catch (e) { error.value = e.message; throw e }
		finally { loading.value = false }
	}

	const loadDx = (loadOptions, extra = {}) => dxLoad('/api/v1/admin/sales-orders/dx', loadOptions, extra)
	const fetchById = (id) => wrap(async () => (await api().get(`/api/v1/admin/sales-orders/${id}`)).data)
	const dispatch = (id, data) => wrap(async () => (await api().post(`/api/v1/admin/sales-orders/${id}/dispatch`, data)).data)
	const deliver = (id) => wrap(async () => (await api().post(`/api/v1/admin/sales-orders/${id}/deliver`)).data)
	const close = (id) => wrap(async () => (await api().post(`/api/v1/admin/sales-orders/${id}/close`)).data)
	const cancel = (id) => wrap(async () => (await api().post(`/api/v1/admin/sales-orders/${id}/cancel`)).data)

	return { loading, error, loadDx, fetchById, dispatch, deliver, close, cancel }
})
