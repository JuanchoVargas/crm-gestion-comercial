import { ref, computed } from 'vue'
import { buildDxCustomStore } from '@/utils/dx'
import { confirmAction } from '@/utils/confirm'

/**
 * Composable base para páginas CRUD siguiendo el patrón establecido
 * @param {Object} config - Configuración del CRUD
 * @param {string} config.entityName - Nombre de la entidad (ej: 'supplier', 'employee')
 * @param {string} config.endpoint - Endpoint base de la API (ej: '/api/v1/admin/Suppliers')
 * @param {string} config.displayName - Nombre para mostrar (ej: 'Proveedor', 'Empleado')
 * @param {Object} config.store - Store de Pinia asociado
 * @param {Function} config.defaultEntity - Función que retorna entidad vacía por defecto
 */
export function useCrudBase(config) {
	const {
		entityName,
		endpoint,
		displayName,
		store,
		defaultEntity = () => ({}),
		dxEndpoint = null
	} = config

	// Refs del grid y paneles
	const grid = ref(null)
	const dataSource = ref(null)

	// Estado del formulario
	const selectedEntity = ref(null)
	const isEditing = ref(false)
	const viewOnly = ref(false)
	const formRef = ref(null)

	// Variables de panel (jQuery legacy support)
	let panelData = null
	let panelGrid = null

	// Computed
	const isCreating = computed(() => isEditing.value && !selectedEntity.value?.id)
	const actionTitle = computed(() => {
		if (isCreating.value) return `Nuevo ${displayName.toLowerCase()}`
		if (viewOnly.value) return `Ver ${displayName.toLowerCase()}`
		return `Editar ${displayName.toLowerCase()}`
	})

	// Inicialización del grid
	const onInitialized = (gridComponent) => {
		grid.value = gridComponent.component
	}

	// Cargar datos
	const load = async () => {
		const dxEndpointUrl = dxEndpoint || `${endpoint}/dx`
		dataSource.value = buildDxCustomStore({
			key: 'id',
			endpoint: dxEndpointUrl,
			extraParams: (loadOptions) => ({
				activeOnly: false,
				search: loadOptions.searchValue,
			}),
			onLoading: function (loadOptions) {
				if (panelGrid) panelGrid.lock('Cargando...')
			},
			onLoaded: function (result) {
				if (panelGrid) panelGrid.unlock()
			},
		})
	}

	// Navegación entre paneles
	const start = (row, editar = false) => {
		panelData = $('#data')
		panelGrid = $('#grid')

		if (row) {
			selectedEntity.value = { ...row }
			isEditing.value = !!editar
			viewOnly.value = !editar
		} else {
			selectedEntity.value = defaultEntity()
			isEditing.value = true
			viewOnly.value = false
		}

		panelGrid.fadeOut('normal', () => panelData.fadeIn('normal'))
	}

	const cancel = (callback) => {
		panelData = $('#data')
		panelGrid = $('#grid')

		panelData.fadeOut('normal', () => {
			panelGrid.fadeIn('normal', () => {
				selectedEntity.value = null
				isEditing.value = false
				viewOnly.value = false
				if (typeof callback === 'function') callback()
			})
		})
	}

	// Acciones CRUD
	const edit = (row) => start(row, true)
	const view = (row) => start(row, false)
	const create = () => start(null, false)

	const toggleActive = async (row) => {
		try {
			const activar = !row.isActive
			const ok = await confirmAction(
				`¿Confirma ${activar ? 'activar' : 'desactivar'} el ${displayName.toLowerCase()} "${row.name || row.code || row.id}"?`
			)
			if (!ok) return

			if (row.isActive) {
				await store[`deactivate${entityName.charAt(0).toUpperCase() + entityName.slice(1)}`](row.id)
			} else {
				await store[`activate${entityName.charAt(0).toUpperCase() + entityName.slice(1)}`](row.id)
			}

			if (grid.value) grid.value.refresh()
		} catch (e) {
			console.error(`Error toggle activo ${entityName}`, e)
		}
	}

	const save = () => {
		if (formRef.value && typeof formRef.value.triggerSave === 'function') {
			formRef.value.triggerSave()
		}
	}

	const onEntitySaved = async (payload) => {
		try {
			if (payload.id) {
				await store[`update${entityName.charAt(0).toUpperCase() + entityName.slice(1)}`](payload.id, payload)
			} else {
				const created = await store[`create${entityName.charAt(0).toUpperCase() + entityName.slice(1)}`](payload)
				selectedEntity.value = created
			}

			if (grid.value) grid.value.refresh()
			cancel()
		} catch (e) {
			console.error(`Error guardando ${entityName}`, e)
		}
	}

	return {
		// State
		grid,
		dataSource,
		selectedEntity,
		isEditing,
		viewOnly,
		formRef,

		// Computed
		isCreating,
		actionTitle,

		// Methods
		onInitialized,
		load,
		start,
		cancel,
		edit,
		view,
		create,
		toggleActive,
		save,
		onEntitySaved
	}
}