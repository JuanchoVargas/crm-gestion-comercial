import { createCrudStore } from '@/stores/factory/crudStoreFactory'

// Crear store de empleados usando el factory
export const useEmployeeStore = createCrudStore(
	'employee',
	'/api/v1/payroll/employees',
	'Employee'
)

// Si necesitas métodos adicionales específicos de empleados, los puedes agregar:
/*
const baseStore = useEmployeeStore()

// Extender con métodos específicos
baseStore.calculateTotalCost = (baseSalary, prestationalFactor = 0.53) => {
	return baseSalary * (1 + prestationalFactor)
}

baseStore.getCostControl = async () => {
	try {
		const response = await api().get('/api/v1/payroll/cost-control')
		return response.data
	} catch (e) {
		baseStore.error = e.message
		throw e
	}
}
*/