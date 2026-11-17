import { defineStore } from 'pinia'
import { ref } from 'vue'
import api from '@/utils/api'
import { dxLoad } from '@/utils/dx'

export const useSupplierStore = defineStore('supplier', () => {
	const suppliers = ref([]) // basic cached list (optional)
	const supplierActual = ref(null)
	const loading = ref(false)
	const error = ref(null)

	const fetchSuppliers = async (params = {}) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().get('/api/v1/admin/Suppliers')
			suppliers.value = r.data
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
			const r = await api().get(`/api/v1/admin/Suppliers/${id}`)
			supplierActual.value = r.data
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const createSupplier = async (data) => {
		loading.value = true
		error.value = null
		try {
			const r = await api().post('/api/v1/admin/Suppliers', data)
			suppliers.value.push(r.data)
			return r.data
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const updateSupplier = async (id, data) => {
		loading.value = true
		error.value = null
		try {
			await api().put(`/api/v1/admin/Suppliers/${id}`, { ...data, id })
			const idx = suppliers.value.findIndex(s => s.id === id)
			if (idx !== -1) suppliers.value[idx] = { ...suppliers.value[idx], ...data }
			if (supplierActual.value?.id === id) supplierActual.value = { ...supplierActual.value, ...data }
			return true
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const deactivateSupplier = async (id) => {
		loading.value = true
		error.value = null
		try {
			await api().post(`/api/v1/admin/Suppliers/${id}/deactivate`)
			const sup = suppliers.value.find(s => s.id === id)
			if (sup) sup.isActive = false
			if (supplierActual.value?.id === id) supplierActual.value.isActive = false
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	const activateSupplier = async (id) => {
		loading.value = true
		error.value = null
		try {
			await api().post(`/api/v1/admin/Suppliers/${id}/activate`)
			const sup = suppliers.value.find(s => s.id === id)
			if (sup) sup.isActive = true
			if (supplierActual.value?.id === id) supplierActual.value.isActive = true
		} catch (e) { error.value = e.message; throw e } finally { loading.value = false }
	}

	// ── Vínculo proveedor↔marcas (Bloque 5/6) ──────────────────────────────
	const fetchSupplierBrands = async (id) => {
		const r = await api().get(`/api/v1/admin/Suppliers/${id}/brands`)
		return r.data?.items ?? []
	}

	const setSupplierBrands = async (id, brandIds, primaryBrandIds = []) => {
		await api().put(`/api/v1/admin/Suppliers/${id}/brands`, {
			brandIds: brandIds || [],
			primaryBrandIds: primaryBrandIds || [],
		})
		return true
	}

	// DevExtreme remote load method
	// options shape example:
	// {
	//   skip: 0,
	//   take: 20,
	//   sort: [{ selector: 'name', desc: false }],
	//   filter: ['name','contains','ACME'],
	//   searchValue: null
	// }
	// extraParams: { activeOnly: true, search: 'text' }
	const loadSuppliersDx = async (options = {}, extraParams = {}) => dxLoad('/api/v1/admin/Suppliers/dx', options, extraParams)

	return {
		suppliers,
		supplierActual,
		loading,
		error,
		fetchSuppliers,
		fetchById,
		createSupplier,
		updateSupplier,
		activateSupplier,
		deactivateSupplier,
		fetchSupplierBrands,
		setSupplierBrands,
		loadSuppliersDx
	}
})
