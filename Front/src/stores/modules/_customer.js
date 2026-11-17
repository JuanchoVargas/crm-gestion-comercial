import { defineStore } from 'pinia'
import { ref } from 'vue'
import api from '@/utils/api'
import { dxLoad } from '@/utils/dx'

export const useCustomerStore = defineStore('customer', () => {
	const customers = ref([])
	const customerActual = ref(null)
	const loading = ref(false)
	const error = ref(null)

	const fetchCustomers = async (params = {}) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().get('/api/v1/admin/customers')
			customers.value = r.data
			return r.data
		} catch (e) {
			error.value = e.message
			throw e
		} finally { loading.value = false }
	}

	const fetchById = async (id) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().get(`/api/v1/admin/customers/${id}`)
			customerActual.value = r.data
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const createCustomer = async (data) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().post('/api/v1/admin/customers', data)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const updateCustomer = async (id, data) => {
		loading.value = true
		error.value = null
		try {
			await api().put(`/api/v1/admin/customers/${id}`, { ...data, id })
			return true
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const deactivateCustomer = async (id) => {
		loading.value = true
		error.value = null
		try {
			await api().post(`/api/v1/admin/customers/${id}/deactivate`)
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const activateCustomer = async (id) => {
		loading.value = true
		error.value = null
		try {
			await api().post(`/api/v1/admin/customers/${id}/activate`)
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const deleteCustomer = async (id) => {
		loading.value = true
		error.value = null
		try {
			await api().delete(`/api/v1/admin/customers/${id}`)
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const loadCustomersDx = async (options = {}, extraParams = {}) => dxLoad('/api/v1/admin/customers/dx', options, extraParams)

	return {
		customers,
		customerActual,
		loading,
		error,
		fetchCustomers,
		fetchById,
		createCustomer,
		updateCustomer,
		activateCustomer,
		deactivateCustomer,
		deleteCustomer,
		loadCustomersDx
	}
})
