<template>
	<div class="tenant-users-page">
		<div class="page-header">
			<div class="header-content">
				<h1>Usuarios del Tenant</h1>
				<div class="tenant-info" v-if="tenantActual">
					<span class="tenant-code">{{ tenantActual.code }}</span>
					<span class="tenant-name">{{ tenantActual.businessName }}</span>
				</div>
			</div>
			<div class="header-actions">
				<DxButton text="Nuevo Usuario" icon="plus" type="default" @click="nuevoUsuario" />
				<DxButton text="Importar Usuarios" icon="upload" @click="importarUsuarios" />
				<DxButton text="Exportar" icon="export" @click="exportarUsuarios" />
			</div>
		</div>

		<!-- Estadísticas del tenant -->
		<div class="tenant-stats" v-if="tenantActual">
			<div class="stat-item">
				<div class="stat-value">{{ tenantActual.maxUsers }}</div>
				<div class="stat-label">Máximo Usuarios</div>
			</div>
			<div class="stat-item">
				<div class="stat-value">{{ usuariosActivos.length }}</div>
				<div class="stat-label">Usuarios Activos</div>
			</div>
			<div class="stat-item">
				<div class="stat-value">{{ usuariosInactivos.length }}</div>
				<div class="stat-label">Usuarios Inactivos</div>
			</div>
			<div class="stat-item">
				<div class="stat-percentage">{{ Math.round((usuariosActivos.length / tenantActual.maxUsers) * 100) }}%</div>
				<div class="stat-label">Uso de Licencias</div>
			</div>
		</div>

		<!-- Filtros y búsqueda -->
		<div class="filters-section">
			<div class="filter-row">
				<div class="filter-item">
					<label>Estado:</label>
					<DxSelectBox
						v-model="filtroEstado"
						:data-source="estadosUsuario"
						display-expr="text"
						value-expr="value"
						placeholder="Todos"
						@value-changed="filtrarUsuarios"
					/>
				</div>
				<div class="filter-item">
					<label>Rol:</label>
					<DxSelectBox
						v-model="filtroRol"
						:data-source="rolesUsuario"
						display-expr="text"
						value-expr="value"
						placeholder="Todos"
						@value-changed="filtrarUsuarios"
					/>
				</div>
				<div class="filter-item search">
					<DxTextBox v-model="busqueda" placeholder="Buscar por nombre, email..." @value-changed="buscarUsuarios">
						<DxTextBoxButton name="search" location="after" :options="{ icon: 'search', onClick: buscarUsuarios }" />
					</DxTextBox>
				</div>
			</div>
		</div>

		<!-- Tabla de usuarios -->
		<div class="data-grid-container">
			<DxDataGrid
				ref="dataGridRef"
				:data-source="usuariosFiltrados"
				:show-borders="true"
				:show-row-lines="true"
				:show-column-lines="true"
				:hover-state-enabled="true"
				:allow-column-reordering="true"
				:allow-column-resizing="true"
				:column-auto-width="true"
				:word-wrap-enabled="true"
				@exporting="onExporting"
			>
				<DxColumn data-field="userName" caption="Usuario" :min-width="120" />
				<DxColumn data-field="email" caption="Email" :min-width="200" />
				<DxColumn data-field="firstName" caption="Nombre" :min-width="120" />
				<DxColumn data-field="lastName" caption="Apellido" :min-width="120" />
				<DxColumn data-field="phoneNumber" caption="Teléfono" :width="120" />
				<DxColumn data-field="isActive" caption="Estado" :width="80" alignment="center" data-type="boolean">
					<template #cell-template="{ data }">
						<span :class="data.value ? 'status-active' : 'status-inactive'">
							{{ data.value ? "Activo" : "Inactivo" }}
						</span>
					</template>
				</DxColumn>
				<DxColumn data-field="lastLoginAt" caption="Último Acceso" data-type="date" :customize-text="celdaFechaHora" :width="140" />
				<DxColumn data-field="createdAt" caption="Creado" data-type="date" :customize-text="celdaFecha" :width="100" />

				<!-- Columna de roles -->
				<DxColumn caption="Roles" :width="150" alignment="center">
					<template #cell-template="{ data }">
						<div class="user-roles">
							<span v-for="role in data.data.roles" :key="role" class="role-badge" :class="getRoleClass(role)">
								{{ getRoleDisplayName(role) }}
							</span>
						</div>
					</template>
				</DxColumn>

				<!-- Columna de acciones -->
				<DxColumn caption="Acciones" :width="140" alignment="center" :fixed="true" fixed-position="right" :allow-exporting="false">
					<template #cell-template="{ data }">
						<div class="action-buttons">
							<DxButton icon="edit" hint="Editar" @click="editarUsuario(data.data)" />
							<DxButton icon="key" hint="Resetear contraseña" @click="resetearPassword(data.data)" />
							<DxButton
								:icon="data.data.isActive ? 'hide' : 'show'"
								:hint="data.data.isActive ? 'Desactivar' : 'Activar'"
								@click="toggleEstadoUsuario(data.data)"
							/>
							<DxButton icon="trash" hint="Eliminar" @click="eliminarUsuario(data.data)" />
						</div>
					</template>
				</DxColumn>

				<!-- Configuración de la tabla -->
				<DxPaging :page-size="10" />
				<DxPager :show-page-size-selector="true" :allowed-page-sizes="[5, 10, 20, 50]" />
				<DxSearchPanel :visible="true" placeholder="Buscar..." />
				<DxSorting mode="multiple" />
				<DxColumnChooser :enabled="true" />
				<DxExport :enabled="true" />
				<DxLoadPanel :enabled="true" />
			</DxDataGrid>
		</div>

		<!-- Modal de usuario -->
		<DxPopup v-model:visible="showUsuarioModal" :title="modalTitle" :width="700" :height="500" :show-close-button="true">
			<UsuarioForm
				v-if="showUsuarioModal"
				:usuario="usuarioSeleccionado"
				:tenant="tenantActual"
				:is-editing="isEditing"
				@save="onUsuarioSaved"
				@cancel="closeUsuarioModal"
			/>
		</DxPopup>

		<!-- Modal de confirmación -->
		<DxPopup v-model:visible="showConfirmModal" title="Confirmar Acción" :width="400" :height="200" :show-close-button="true">
			<div class="confirm-content">
				<p>{{ confirmMessage }}</p>
				<div class="confirm-actions">
					<DxButton text="Cancelar" @click="showConfirmModal = false" />
					<DxButton text="Confirmar" type="danger" @click="executeConfirmAction" />
				</div>
			</div>
		</DxPopup>
	</div>
</template>

<script setup>
import { ref, computed, onMounted, watch } from "vue";
import { celdaFecha, celdaFechaHora, fechaArchivoColombia } from "@/utils/fechas";
import { useRoute, useRouter } from "vue-router";
import { useTenantStore } from "@/stores";
import UsuarioForm from "@/components/tenants/user-form.vue";
import {
	DxDataGrid,
	DxColumn,
	DxPaging,
	DxPager,
	DxFilterRow,
	DxSearchPanel,
	DxSorting,
	DxColumnChooser,
	DxExport,
	DxLoadPanel,
} from "devextreme-vue/data-grid";
import { DxButton } from "devextreme-vue/button";
import { DxSelectBox } from "devextreme-vue/select-box";
import { DxTextBox, DxTextBoxButton } from "devextreme-vue/text-box";
import { DxPopup } from "devextreme-vue/popup";
import { exportGridToExcel } from "@/utils/exportGrid";

// Route y router
const route = useRoute();
const router = useRouter();

// Stores
const tenantStore = useTenantStore();

// Estado local
const dataGridRef = ref(null);
const showUsuarioModal = ref(false);
const showConfirmModal = ref(false);
const usuarioSeleccionado = ref(null);
const isEditing = ref(false);
const filtroEstado = ref(null);
const filtroRol = ref(null);
const busqueda = ref("");
const confirmMessage = ref("");
const confirmAction = ref(null);

// Datos locales
const usuarios = ref([]);
const tenantId = ref(route.params.tenantId);

// Computed
const tenantActual = computed(() => {
	return tenantStore.tenants.find((t) => t.id === tenantId.value);
});

const modalTitle = computed(() => {
	return isEditing.value ? "Editar Usuario" : "Nuevo Usuario";
});

const usuariosFiltrados = computed(() => {
	let filteredUsers = usuarios.value;

	if (filtroEstado.value !== null) {
		filteredUsers = filteredUsers.filter((u) => u.isActive === filtroEstado.value);
	}

	if (filtroRol.value) {
		filteredUsers = filteredUsers.filter((u) => u.roles && u.roles.includes(filtroRol.value));
	}

	return filteredUsers;
});

const usuariosActivos = computed(() => {
	return usuarios.value.filter((u) => u.isActive);
});

const usuariosInactivos = computed(() => {
	return usuarios.value.filter((u) => !u.isActive);
});

// Datos de lookup
const estadosUsuario = [
	{ value: true, text: "Activo" },
	{ value: false, text: "Inactivo" },
];

const rolesUsuario = [
	{ value: "SuperAdmin", text: "Super Administrador" },
	{ value: "Admin", text: "Administrador" },
	{ value: "User", text: "Usuario" },
];

// Métodos
const cargarTenant = async () => {
	if (!tenantId.value) return;

	try {
		await tenantStore.fetchTenantById(tenantId.value);
	} catch (error) {
		console.error("Error al cargar tenant:", error);
	}
};

const cargarUsuarios = async () => {
	if (!tenantId.value) return;

	try {
		// En un caso real, esto vendría de una API específica para usuarios por tenant
		// Por ahora simulamos datos
		usuarios.value = await simularCargaUsuarios();
	} catch (error) {
		console.error("Error al cargar usuarios:", error);
	}
};

const simularCargaUsuarios = async () => {
	// Simulación de datos de usuarios
	return [
		{
			id: "user-1",
			userName: "admin.demo",
			email: "admin@demo.example.com",
			firstName: "María",
			lastName: "González",
			phoneNumber: "+57 601 000 0000",
			isActive: true,
			lastLoginAt: new Date("2025-09-12T10:30:00"),
			createdAt: new Date("2025-01-15T09:00:00"),
			roles: ["Admin"],
		},
		{
			id: "user-2",
			userName: "user.demo",
			email: "user@demo.example.com",
			firstName: "Carlos",
			lastName: "Rodríguez",
			phoneNumber: "+57 601 234 5678",
			isActive: true,
			lastLoginAt: new Date("2025-09-10T14:20:00"),
			createdAt: new Date("2025-02-01T11:00:00"),
			roles: ["User"],
		},
		{
			id: "user-3",
			userName: "inactive.demo",
			email: "inactive@demo.example.com",
			firstName: "Ana",
			lastName: "Martínez",
			phoneNumber: "+57 601 345 6789",
			isActive: false,
			lastLoginAt: new Date("2025-08-15T16:45:00"),
			createdAt: new Date("2025-03-10T13:30:00"),
			roles: ["User"],
		},
	];
};

const nuevoUsuario = () => {
	usuarioSeleccionado.value = null;
	isEditing.value = false;
	showUsuarioModal.value = true;
};

const editarUsuario = (usuario) => {
	usuarioSeleccionado.value = { ...usuario };
	isEditing.value = true;
	showUsuarioModal.value = true;
};

const resetearPassword = (usuario) => {
	confirmMessage.value = `¿Está seguro de resetear la contraseña de ${usuario.firstName} ${usuario.lastName}?`;
	confirmAction.value = () => ejecutarResetPassword(usuario);
	showConfirmModal.value = true;
};

const toggleEstadoUsuario = (usuario) => {
	const accion = usuario.isActive ? "desactivar" : "activar";
	confirmMessage.value = `¿Está seguro de ${accion} al usuario ${usuario.firstName} ${usuario.lastName}?`;
	confirmAction.value = () => ejecutarToggleEstado(usuario);
	showConfirmModal.value = true;
};

const eliminarUsuario = (usuario) => {
	confirmMessage.value = `¿Está seguro de eliminar al usuario ${usuario.firstName} ${usuario.lastName}? Esta acción no se puede deshacer.`;
	confirmAction.value = () => ejecutarEliminarUsuario(usuario);
	showConfirmModal.value = true;
};

const executeConfirmAction = () => {
	if (confirmAction.value) {
		confirmAction.value();
	}
	showConfirmModal.value = false;
};

const ejecutarResetPassword = async (usuario) => {
	try {
		// Lógica para resetear contraseña
		console.log("Reseteando contraseña para:", usuario.email);
		// Aquí iría la llamada a la API
	} catch (error) {
		console.error("Error al resetear contraseña:", error);
	}
};

const ejecutarToggleEstado = async (usuario) => {
	try {
		usuario.isActive = !usuario.isActive;
		// Aquí iría la llamada a la API para actualizar el estado
		console.log("Cambiando estado del usuario:", usuario.email, "a", usuario.isActive);
	} catch (error) {
		console.error("Error al cambiar estado del usuario:", error);
	}
};

const ejecutarEliminarUsuario = async (usuario) => {
	try {
		usuarios.value = usuarios.value.filter((u) => u.id !== usuario.id);
		// Aquí iría la llamada a la API para eliminar el usuario
		console.log("Eliminando usuario:", usuario.email);
	} catch (error) {
		console.error("Error al eliminar usuario:", error);
	}
};

const importarUsuarios = () => {
	// Lógica para importar usuarios desde Excel
	console.log("Importando usuarios...");
};

// Botón "Exportar" de la barra y el ícono "Exportar todo a Excel" de la grid (que
// antes no tenía handler y no hacía nada) usan la misma exportación (oct 2026).
const exportarUsuarios = () => exportarUsuariosDe(dataGridRef.value.instance);
const onExporting = (e) => exportarUsuariosDe(e.component);

const exportarUsuariosDe = (dataGrid) =>
	exportGridToExcel({ component: dataGrid }, {
		sheetName: "Usuarios",
		fileName: `usuarios_tenant_${fechaArchivoColombia()}.xlsx`,
		customizeCell: ({ gridCell, excelCell }) => {
			if (gridCell.rowType !== "data") return;
			if (gridCell.column.dataField === "isActive") {
				excelCell.value = gridCell.value ? "Activo" : "Inactivo";
			}
			// La columna Roles no tiene data-field (se pinta con plantilla): se toma de la fila
			if (gridCell.column.dataField === "roles" || gridCell.column.caption === "Roles") {
				const roles = gridCell.data?.roles || [];
				excelCell.value = roles.map((r) => getRoleDisplayName(r)).join(", ");
			}
		},
	});

const closeUsuarioModal = () => {
	showUsuarioModal.value = false;
	usuarioSeleccionado.value = null;
};

const onUsuarioSaved = () => {
	closeUsuarioModal();
	cargarUsuarios();
};

const filtrarUsuarios = () => {
	// Los filtros se aplican automáticamente en el computed usuariosFiltrados
};

const buscarUsuarios = async () => {
	if (busqueda.value.trim()) {
		// Lógica de búsqueda
		console.log("Buscando usuarios:", busqueda.value);
	}
};

const getRoleClass = (role) => {
	const classes = {
		SuperAdmin: "role-super-admin",
		Admin: "role-admin",
		User: "role-user",
	};
	return classes[role] || "role-default";
};

const getRoleDisplayName = (role) => {
	const names = {
		SuperAdmin: "Super Admin",
		Admin: "Admin",
		User: "Usuario",
	};
	return names[role] || role;
};

// Watchers
watch(
	() => route.params.tenantId,
	(newTenantId) => {
		tenantId.value = newTenantId;
		cargarTenant();
		cargarUsuarios();
	}
);

// Lifecycle
onMounted(() => {
	cargarTenant();
	cargarUsuarios();
});
</script>

<style scoped>
.tenant-users-page {
	padding: 20px;
}

.page-header {
	display: flex;
	justify-content: space-between;
	align-items: flex-start;
	margin-bottom: 20px;
	gap: 20px;
}

.header-content h1 {
	margin: 0 0 10px 0;
	color: #333;
}

.tenant-info {
	display: flex;
	flex-direction: column;
	gap: 4px;
}

.tenant-code {
	font-size: 18px;
	font-weight: bold;
	color: #007bff;
}

.tenant-name {
	font-size: 14px;
	color: #666;
}

.header-actions {
	display: flex;
	gap: 10px;
	flex-shrink: 0;
}

/* Estadísticas del tenant */
.tenant-stats {
	display: flex;
	gap: 30px;
	margin-bottom: 20px;
	padding: 20px;
	background: white;
	border-radius: 8px;
	box-shadow: 0 2px 4px rgba(0, 0, 0, 0.1);
}

.stat-item {
	text-align: center;
}

.stat-value {
	font-size: 24px;
	font-weight: bold;
	color: #007bff;
	margin-bottom: 4px;
}

.stat-label {
	font-size: 12px;
	color: #666;
	text-transform: uppercase;
	letter-spacing: 0.5px;
}

.stat-percentage {
	font-size: 24px;
	font-weight: bold;
	color: #28a745;
	margin-bottom: 4px;
}

/* Filtros */
.filters-section {
	background: #f8f9fa;
	padding: 15px;
	border-radius: 8px;
	margin-bottom: 20px;
}

.filter-row {
	display: flex;
	gap: 15px;
	align-items: end;
}

.filter-item {
	display: flex;
	flex-direction: column;
	gap: 5px;
}

.filter-item label {
	font-weight: 500;
	color: #555;
	font-size: 14px;
}

.filter-item.search {
	flex: 1;
	max-width: 300px;
}

/* Tabla */
.data-grid-container {
	background: white;
	border-radius: 8px;
	box-shadow: 0 2px 4px rgba(0, 0, 0, 0.1);
	overflow: hidden;
}

.user-roles {
	display: flex;
	flex-wrap: wrap;
	gap: 4px;
	justify-content: center;
}

.role-badge {
	padding: 2px 8px;
	border-radius: 12px;
	font-size: 11px;
	font-weight: 500;
	text-transform: uppercase;
}

.role-super-admin {
	background: #dc3545;
	color: white;
}

.role-admin {
	background: #ffc107;
	color: #333;
}

.role-user {
	background: #28a745;
	color: white;
}

.role-default {
	background: #6c757d;
	color: white;
}

.action-buttons {
	display: flex;
	gap: 5px;
	justify-content: center;
}

.status-active {
	color: #28a745;
	font-weight: 500;
}

.status-inactive {
	color: #dc3545;
	font-weight: 500;
}

/* Modal de confirmación */
.confirm-content {
	padding: 20px;
	text-align: center;
}

.confirm-content p {
	margin-bottom: 20px;
	color: #333;
}

.confirm-actions {
	display: flex;
	justify-content: center;
	gap: 10px;
}

/* Responsive */
@media (max-width: 768px) {
	.page-header {
		flex-direction: column;
		align-items: stretch;
	}

	.header-actions {
		justify-content: center;
	}

	.tenant-stats {
		flex-direction: column;
		gap: 15px;
	}

	.filter-row {
		flex-direction: column;
		align-items: stretch;
	}

	.filter-item.search {
		max-width: none;
	}
}
</style>
