import { defineStore } from 'pinia'
import { ref } from 'vue'
import api from '@/utils/api'

/**
 * Factory para crear stores CRUD siguiendo el patrón establecido
 * @param {string} storeName - Nombre del store (ej: 'employee', 'brand')
 * @param {string} endpoint - Endpoint base de la API (ej: '/api/v1/payroll/employees')
 * @param {string} entityName - Nombre de la entidad para los métodos (ej: 'Employee', 'Brand')
 */
export function createCrudStore(storeName, endpoint, entityName) {
	return defineStore(storeName, () => {
		// State
		const items = ref([]) // cached list (opcional)
		const currentItem = ref(null)
		const loading = ref(false)
		const error = ref(null)

		// Actions
		const fetchItems = async (params = {}) => {
			loading.value = true
			error.value = null
			try {
				const response = await api().get(endpoint, { params })
				items.value = response.data
				return response.data
			} catch (e) {
				error.value = e.message
				throw e
			} finally {
				loading.value = false
			}
		}

		const fetchById = async (id) => {
			loading.value = true
			error.value = null
			try {
				const response = await api().get(`${endpoint}/${id}`)
				currentItem.value = response.data
				return response.data
			} catch (e) {
				error.value = e.message
				throw e
			} finally {
				loading.value = false
			}
		}

		const createItem = async (data) => {
			loading.value = true
			error.value = null
			try {
				const response = await api().post(endpoint, data)
				items.value.push(response.data)
				return response.data
			} catch (e) {
				error.value = e.message
				throw e
			} finally {
				loading.value = false
			}
		}

		const updateItem = async (id, data) => {
			loading.value = true
			error.value = null
			try {
				await api().put(`${endpoint}/${id}`, { ...data, id })
				const idx = items.value.findIndex(item => item.id === id)
				if (idx !== -1) {
					items.value[idx] = { ...data, id }
				}
				return true
			} catch (e) {
				error.value = e.message
				throw e
			} finally {
				loading.value = false
			}
		}

		const activateItem = async (id) => {
			loading.value = true
			error.value = null
			try {
				await api().post(`${endpoint}/${id}/activate`)
				const idx = items.value.findIndex(item => item.id === id)
				if (idx !== -1) {
					items.value[idx].isActive = true
				}
			} catch (e) {
				error.value = e.message
				throw e
			} finally {
				loading.value = false
			}
		}

		const deactivateItem = async (id) => {
			loading.value = true
			error.value = null
			try {
				await api().post(`${endpoint}/${id}/deactivate`)
				const idx = items.value.findIndex(item => item.id === id)
				if (idx !== -1) {
					items.value[idx].isActive = false
				}
			} catch (e) {
				error.value = e.message
				throw e
			} finally {
				loading.value = false
			}
		}

		// Crear métodos con nombres específicos de la entidad
		const methods = {
			// Estado
			items,
			currentItem,
			loading,
			error,

			// Métodos genéricos
			fetchItems,
			fetchById,
			createItem,
			updateItem,
			activateItem,
			deactivateItem,
		}

		// Agregar métodos con nombres específicos
		methods[`fetch${entityName}s`] = fetchItems
		methods[`fetch${entityName}ById`] = fetchById
		methods[`create${entityName}`] = createItem
		methods[`update${entityName}`] = updateItem
		methods[`activate${entityName}`] = activateItem
		methods[`deactivate${entityName}`] = deactivateItem

		return methods
	})
}