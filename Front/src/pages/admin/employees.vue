<script setup>
import CrudBasePage from "@/components/crud/CrudBasePage.vue";
import EmployeeForm from "@/components/employees/EmployeeForm.vue";
import { useEmployeeStore } from "@/stores/modules/_employee";

// Store
const employeeStore = useEmployeeStore();

// Configuración del CRUD
const crudConfig = {
	entityName: "employee",
	endpoint: "/api/v1/payroll/employees",
	displayName: "Empleado",
	store: employeeStore,
	adminSection: "Nómina",
	icon: "fa-solid fa-users",
	formComponent: EmployeeForm,
	defaultEntity: () => ({
		firstName: "",
		lastName: "",
		role: "",
		baseSalary: 0,
		prestationalFactor: 0.53,
		isActive: true,
	}),
};

// Configuración de columnas del grid
const columns = [
	{
		dataField: "firstName",
		caption: "Nombre",
		minWidth: 150,
		fixed: true,
		fixedPosition: "left",
	},
	{
		dataField: "lastName",
		caption: "Apellido",
		minWidth: 150,
	},
	{
		dataField: "role",
		caption: "Rol",
		width: 150,
	},
	{
		dataField: "baseSalary",
		caption: "Salario Base",
		width: 120,
		format: "currency",
	},
	{
		dataField: "totalCost",
		caption: "Costo Total",
		width: 120,
		format: "currency",
	},
	{
		dataField: "isActive",
		caption: "Activo",
		width: 90,
		alignment: "center",
	},
];
</script>

<template>
	<CrudBasePage v-bind="crudConfig" :columns="columns" />
</template>
