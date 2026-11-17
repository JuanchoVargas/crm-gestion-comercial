import { defineStore } from 'pinia'
import { ref } from 'vue'
import api from '@/utils/api'
import { dxLoad } from '@/utils/dx'

export const useUserStore = defineStore('user', () => {
	const loading = ref(false)
	const error = ref(null)

	// Remote load for DevExtreme grid
	const loadUsersDx = async (options = {}, extra = {}) => dxLoad('/api/v1/usuario/todos/dx', options, extra)

	return { loading, error, loadUsersDx }
})
