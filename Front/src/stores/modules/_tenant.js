import { defineStore } from 'pinia'
import { ref, computed } from 'vue'
import api from '@/utils/api'
import { dxLoad } from '@/utils/dx'

export const useTenantStore = defineStore('tenant', () => {
  // Estado
  const tenants = ref([])
  const tenantActual = ref(null)
  const loading = ref(false)
  const error = ref(null)

  // Getters
  const tenantsActivos = computed(() =>
    tenants.value.filter(tenant => tenant.isActive && tenant.status === 'Active')
  )

  const tenantsPorTipoPersona = computed(() => (tipo) =>
    tenants.value.filter(tenant => tenant.personType === tipo)
  )

  const tenantsPorEstado = computed(() => (estado) =>
    tenants.value.filter(tenant => tenant.status === estado)
  )

  // Acciones
  const fetchTenants = async (params = {}) => {
    loading.value = true
    error.value = null
    try {
      const response = await api().get('/api/v1/admin/tenants', { params })
      tenants.value = response.data
      return response.data
    } catch (err) {
      error.value = err.message
      throw err
    } finally {
      loading.value = false
    }
  }

  const fetchTenantsActivos = async () => {
    loading.value = true
    error.value = null
    try {
      const response = await api().get('/api/v1/admin/tenants/active')
      tenants.value = response.data
      return response.data
    } catch (err) {
      error.value = err.message
      throw err
    } finally {
      loading.value = false
    }
  }

  const fetchTenantById = async (id) => {
    loading.value = true
    error.value = null
    try {
      const response = await api().get(`/api/v1/admin/tenants/${id}`)
      tenantActual.value = response.data
      return response.data
    } catch (err) {
      error.value = err.message
      throw err
    } finally {
      loading.value = false
    }
  }

  const createTenant = async (tenantData) => {
    loading.value = true
    error.value = null
    try {
      const response = await api().post('/api/v1/admin/tenants', tenantData)
      tenants.value.push(response.data)
      return response.data
    } catch (err) {
      error.value = err.message
      throw err
    } finally {
      loading.value = false
    }
  }

  const updateTenant = async (id, tenantData) => {
    loading.value = true
    error.value = null
    try {
      const response = await api().put(`/api/v1/admin/tenants/${id}`, tenantData)
      const index = tenants.value.findIndex(t => t.id === id)
      if (index !== -1) {
        tenants.value[index] = response.data
      }
      if (tenantActual.value?.id === id) {
        tenantActual.value = response.data
      }
      return response.data
    } catch (err) {
      error.value = err.message
      throw err
    } finally {
      loading.value = false
    }
  }

  const deleteTenant = async (id) => {
    loading.value = true
    error.value = null
    try {
      await api().delete(`/api/v1/admin/tenants/${id}`)
      tenants.value = tenants.value.filter(t => t.id !== id)
      if (tenantActual.value?.id === id) {
        tenantActual.value = null
      }
      return true
    } catch (err) {
      error.value = err.message
      throw err
    } finally {
      loading.value = false
    }
  }

  const searchTenants = async (query) => {
    loading.value = true
    error.value = null
    try {
      const response = await api().get('/api/v1/admin/tenants/search', {
        params: { q: query }
      })
      return response.data
    } catch (err) {
      // Fallback local: si el endpoint no existe o falla, filtra en memoria
      error.value = err.message
      const q = (query || '').toString().toLowerCase()
      if (!q) {
        return tenants.value
      }
      const fields = ['businessName', 'commercialName', 'code', 'identificationNumber', 'city', 'contactEmail', 'contactPhone']
      const results = tenants.value.filter(t =>
        fields.some(f => (t[f] || '').toString().toLowerCase().includes(q))
      )
      return results
    } finally {
      loading.value = false
    }
  }

  const activateTenant = async (id) => {
    loading.value = true
    error.value = null
    try {
      const response = await api().post(`/api/v1/admin/tenants/${id}/activate`)
      // API returns a message + TenantId; refresh current tenant or list
      await fetchTenants()
      return response.data
    } catch (err) {
      error.value = err.message
      throw err
    } finally {
      loading.value = false
    }
  }

  const deactivateTenant = async (id) => {
    loading.value = true
    error.value = null
    try {
      const response = await api().post(`/api/v1/admin/tenants/${id}/deactivate`)
      // API returns a message + TenantId; refresh list to reflect status
      await fetchTenants()
      return response.data
    } catch (err) {
      error.value = err.message
      throw err
    } finally {
      loading.value = false
    }
  }

  // Nuevo: carga remota para grids DevExtreme (CustomStore)
  const loadTenantsDx = async (options = {}, extra = {}) => dxLoad('/api/v1/admin/tenants/dx', options, extra)

  return {
    // Estado
    tenants,
    tenantActual,
    loading,
    error,

    // Getters
    tenantsActivos,
    tenantsPorTipoPersona,
    tenantsPorEstado,

    // Acciones
    fetchTenants,
    fetchTenantsActivos,
    fetchTenantById,
    createTenant,
    updateTenant,
    deleteTenant,
    searchTenants,
    activateTenant,
    deactivateTenant,
    loadTenantsDx
  }
})