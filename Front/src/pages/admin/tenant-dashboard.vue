<template>
	<div class="container content">
		<div class="card content" id="grid">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i class="fa-solid fa-gears"></i>
					<span v-html="titulo" />
				</span>
				<span>
					<DxButton text="Actualizar Datos" icon="refresh" @click="cargarDatos" />
					<DxButton text="Exportar tenants recientes" icon="export" @click="exportarReporte" />
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<!-- Métricas principales -->
				<div class="metrics-grid">
					<div class="metric-card total">
						<div class="metric-icon">
							<i class="icon-building"></i>
						</div>
						<div class="metric-content">
							<div class="metric-value">{{ metrics.totalTenants }}</div>
							<div class="metric-label">Total Tenants</div>
							<div class="metric-change positive">
								<i class="icon-arrow-up"></i>
								+{{ metrics.newThisMonth }} este mes
							</div>
						</div>
					</div>

					<div class="metric-card active">
						<div class="metric-icon">
							<i class="icon-check-circle"></i>
						</div>
						<div class="metric-content">
							<div class="metric-value">{{ metrics.activeTenants }}</div>
							<div class="metric-label">Tenants Activos</div>
							<div class="metric-percentage">{{ Math.round((metrics.activeTenants / metrics.totalTenants) * 100) }}% del total</div>
						</div>
					</div>

					<div class="metric-card users">
						<div class="metric-icon">
							<i class="icon-users"></i>
						</div>
						<div class="metric-content">
							<div class="metric-value">{{ metrics.totalUsers }}</div>
							<div class="metric-label">Usuarios Totales</div>
							<div class="metric-average">{{ Math.round(metrics.totalUsers / metrics.totalTenants) }} por tenant</div>
						</div>
					</div>

					<div class="metric-card revenue">
						<div class="metric-icon">
							<i class="icon-dollar"></i>
						</div>
						<div class="metric-content">
							<div class="metric-value">{{ formatCOP(metrics.totalRevenue) }}</div>
							<div class="metric-label">Ingresos Mensuales</div>
							<div class="metric-change positive">
								<i class="icon-arrow-up"></i>
								+12% vs mes anterior
							</div>
						</div>
					</div>
				</div>

				<!-- Gráficos y análisis -->
				<div class="charts-section">
					<div class="chart-row">
						<!-- Estado de tenants -->
						<div class="chart-card">
							<div class="chart-header">
								<h3>Estado de Tenants</h3>
							</div>
							<div class="chart-container">
								<DxPieChart :data-source="statusChartData" type="doughnut" :inner-radius="0.6">
									<DxSeries argument-field="status" value-field="count" />
									<DxLegend :visible="true" />
									<DxTooltip :enabled="true" />
								</DxPieChart>
							</div>
						</div>

						<!-- Tipo de persona -->
						<div class="chart-card">
							<div class="chart-header">
								<h3>Tipo de Persona</h3>
							</div>
							<div class="chart-container">
								<DxPieChart :data-source="personTypeChartData" palette="Soft Pastel">
									<DxSeries argument-field="type" value-field="count" />
									<DxLegend :visible="true" />
									<DxTooltip :enabled="true" />
								</DxPieChart>
							</div>
						</div>
					</div>

					<!-- Tenants por departamento -->
					<div class="chart-card full-width">
						<div class="chart-header">
							<h3>Tenants por Departamento</h3>
						</div>
						<div class="chart-container">
							<DxChart :data-source="departmentChartData">
								<DxSeries value-field="count" argument-field="department" type="bar" color="#007bff" />
								<DxArgumentAxis />
								<DxValueAxis />
								<DxTooltip :enabled="true" />
								<DxLegend :visible="false" />
							</DxChart>
						</div>
					</div>
				</div>

				<!-- Tabla de tenants recientes -->
				<div class="recent-tenants-section">
					<div class="section-header">
						<h3>Tenants Recientes</h3>
						<DxButton text="Ver Todos" type="default" @click="irAGestionTenants" />
					</div>

					<div class="recent-tenants-table">
						<DxDataGrid :data-source="recentTenants" :show-borders="true" :show-row-lines="false" :hover-state-enabled="true" :column-auto-width="true" @initialized="(e) => (recentGrid = e.component)">
							<DxColumn data-field="code" caption="Código" :width="100" />
							<DxColumn data-field="businessName" caption="Empresa" :min-width="200" />
							<DxColumn data-field="contactEmail" caption="Email" :min-width="180" />
							<DxColumn data-field="status" caption="Estado" :width="100">
								<DxLookup :data-source="statusLookup" display-expr="text" value-expr="value" />
							</DxColumn>
							<DxColumn data-field="createdAt" caption="Creado" data-type="date" :customize-text="celdaFecha" :width="100" />
							<DxColumn caption="Acciones" :width="120" alignment="center" :allow-exporting="false">
								<template #cell-template="{ data }">
									<DxButton icon="info" hint="Ver detalles" @click="verTenant(data.data)" />
								</template>
							</DxColumn>
						</DxDataGrid>
					</div>
				</div>

				<!-- Alertas y notificaciones -->
				<div class="alerts-section">
					<div class="section-header">
						<h3>Alertas</h3>
					</div>

					<div class="alerts-list">
						<div class="alert-item warning">
							<div class="alert-icon">
								<i class="icon-warning"></i>
							</div>
							<div class="alert-content">
								<div class="alert-title">3 tenants con suscripción próxima a vencer</div>
								<div class="alert-description">Revisar renovaciones para DEMO, TECHSOL y DATACORP</div>
							</div>
						</div>

						<div class="alert-item info">
							<div class="alert-icon">
								<i class="icon-info"></i>
							</div>
							<div class="alert-content">
								<div class="alert-title">5 tenants nuevos este mes</div>
								<div class="alert-description">Bienvenido a los nuevos clientes</div>
							</div>
						</div>

						<div class="alert-item success">
							<div class="alert-icon">
								<i class="icon-check"></i>
							</div>
							<div class="alert-content">
								<div class="alert-title">95% de tenants activos</div>
								<div class="alert-description">Excelente retención de clientes</div>
							</div>
						</div>
					</div>
				</div>
			</div>
		</div>
	</div>
</template>

<script setup>
import { ref, onMounted, computed } from "vue";
import { celdaFecha, celdaFechaHora, fechaArchivoColombia } from "@/utils/fechas";
import { exportGridToExcel } from "@/utils/exportGrid";
import { useTenantStore } from "@/stores";
import { formatCOP } from "@/utils/dx";
import { useRouter } from "vue-router";
import { DxDataGrid, DxColumn, DxLookup } from "devextreme-vue/data-grid";
import { DxButton } from "devextreme-vue/button";
import { DxPieChart, DxSeries, DxLegend, DxTooltip } from "devextreme-vue/pie-chart";
import { DxChart, DxArgumentAxis, DxValueAxis } from "devextreme-vue/chart";

// Stores y router
const titulo = "Administración &raquo; Tenants &raquo; Tablero";
const tenantStore = useTenantStore();
const router = useRouter();

// Estado
const metrics = ref({
	totalTenants: 0,
	activeTenants: 0,
	totalUsers: 0,
	totalRevenue: 0,
	newThisMonth: 0,
});

const statusChartData = ref([]);
const personTypeChartData = ref([]);
const departmentChartData = ref([]);
const recentTenants = ref([]);

// Datos de lookup
const statusLookup = [
	{ value: "Active", text: "Activo" },
	{ value: "Inactive", text: "Inactivo" },
	{ value: "Suspended", text: "Suspendido" },
	{ value: "PendingApproval", text: "Pendiente" },
	{ value: "Rejected", text: "Rechazado" },
];

// Computed
const recentTenantsFiltered = computed(() => {
	return recentTenants.value.slice(0, 5); // Mostrar solo los 5 más recientes
});

// Métodos
const cargarDatos = async () => {
	try {
		await tenantStore.fetchTenants();
		calcularMetricas();
		prepararDatosGraficos();
		cargarTenantsRecientes();
	} catch (error) {
		console.error("Error al cargar datos del dashboard:", error);
	}
};

const calcularMetricas = () => {
	const tenants = tenantStore.tenants;

	metrics.value = {
		totalTenants: tenants.length,
		activeTenants: tenants.filter((t) => t.status === "Active").length,
		totalUsers: tenants.reduce((sum, tenant) => sum + (tenant.maxUsers || 0), 0),
		totalRevenue: tenants.reduce((sum, tenant) => sum + calcularIngresoTenant(tenant), 0),
		newThisMonth: tenants.filter((t) => {
			const createdDate = new Date(t.createdAt);
			const now = new Date();
			return createdDate.getMonth() === now.getMonth() && createdDate.getFullYear() === now.getFullYear();
		}).length,
	};
};

const calcularIngresoTenant = (tenant) => {
	// Lógica simplificada para calcular ingresos por tenant
	// En un caso real, esto vendría de las suscripciones activas
	const baseRevenue = tenant.maxUsers * 50000; // $50.000 por usuario
	return tenant.status === "Active" ? baseRevenue : 0;
};

const prepararDatosGraficos = () => {
	const tenants = tenantStore.tenants;

	// Datos para gráfico de estado
	const statusCounts = {};
	tenants.forEach((tenant) => {
		statusCounts[tenant.status] = (statusCounts[tenant.status] || 0) + 1;
	});

	statusChartData.value = Object.entries(statusCounts).map(([status, count]) => ({
		status: statusLookup.find((s) => s.value === status)?.text || status,
		count,
	}));

	// Datos para gráfico de tipo de persona
	const personTypeCounts = {};
	tenants.forEach((tenant) => {
		const typeText = tenant.personType === "Juridica" ? "Jurídica" : "Natural";
		personTypeCounts[typeText] = (personTypeCounts[typeText] || 0) + 1;
	});

	personTypeChartData.value = Object.entries(personTypeCounts).map(([type, count]) => ({
		type,
		count,
	}));

	// Datos para gráfico de departamentos
	const departmentCounts = {};
	tenants.forEach((tenant) => {
		departmentCounts[tenant.department] = (departmentCounts[tenant.department] || 0) + 1;
	});

	departmentChartData.value = Object.entries(departmentCounts)
		.map(([department, count]) => ({ department, count }))
		.sort((a, b) => b.count - a.count)
		.slice(0, 10); // Top 10 departamentos
};

const cargarTenantsRecientes = () => {
	const tenants = [...tenantStore.tenants].sort((a, b) => new Date(b.createdAt) - new Date(a.createdAt)).slice(0, 10);

	recentTenants.value = tenants;
};

const verTenant = (tenant) => {
	router.push(`/admin/tenants/${tenant.id}`);
};

const irAGestionTenants = () => {
	router.push("/admin/tenants");
};

// "Exportar Reporte" (oct 2026): antes solo hacía console.log y el botón no hacía nada.
// Exporta la tabla de tenants del panel, con el mismo helper que el resto de exportaciones.
const recentGrid = ref(null);
const exportarReporte = () => {
	if (!recentGrid.value) return;
	// Esta tabla es solo la de los 10 tenants más recientes (cargarTenantsRecientes), así que el
	// archivo lo dice: "reporte_tenants" hacía pensar que traía todos. El listado completo se
	// exporta desde Gestión de Tenants.
	exportGridToExcel({ component: recentGrid.value }, { sheetName: "Tenants", fileName: `tenants_recientes_${fechaArchivoColombia()}.xlsx` });
};

// Lifecycle
onMounted(() => {
	cargarDatos();
});
</script>

<style scoped>
.tenant-dashboard {
	padding: 20px;
}

.dashboard-header {
	display: flex;
	justify-content: space-between;
	align-items: center;
	margin-bottom: 30px;
}

.dashboard-header h1 {
	margin: 0;
	color: #333;
	font-size: 28px;
}

.header-actions {
	display: flex;
	gap: 10px;
}

/* Métricas principales */
.metrics-grid {
	display: grid;
	grid-template-columns: repeat(auto-fit, minmax(280px, 1fr));
	gap: 20px;
	margin-bottom: 30px;
}

.metric-card {
	background: white;
	border-radius: 12px;
	padding: 24px;
	box-shadow: 0 4px 6px rgba(0, 0, 0, 0.07);
	display: flex;
	align-items: center;
	gap: 20px;
	transition: transform 0.2s ease;
}

.metric-card:hover {
	transform: translateY(-2px);
}

.metric-card.total {
	background: linear-gradient(135deg, #667eea 0%, #764ba2 100%);
	color: white;
}

.metric-card.active {
	background: linear-gradient(135deg, #4facfe 0%, #00f2fe 100%);
	color: white;
}

.metric-card.users {
	background: linear-gradient(135deg, #43e97b 0%, #38f9d7 100%);
	color: white;
}

.metric-card.revenue {
	background: linear-gradient(135deg, #fa709a 0%, #fee140 100%);
	color: white;
}

.metric-icon {
	font-size: 48px;
	opacity: 0.8;
}

.metric-content {
	flex: 1;
}

.metric-value {
	font-size: 32px;
	font-weight: bold;
	margin-bottom: 4px;
}

.metric-label {
	font-size: 14px;
	opacity: 0.9;
	margin-bottom: 8px;
}

.metric-change {
	font-size: 12px;
	display: flex;
	align-items: center;
	gap: 4px;
}

.metric-change.positive {
	color: #28a745;
}

.metric-percentage,
.metric-average {
	font-size: 12px;
	opacity: 0.8;
}

/* Gráficos */
.charts-section {
	margin-bottom: 30px;
}

.chart-row {
	display: grid;
	grid-template-columns: repeat(auto-fit, minmax(400px, 1fr));
	gap: 20px;
	margin-bottom: 20px;
}

.chart-card {
	background: white;
	border-radius: 12px;
	box-shadow: 0 4px 6px rgba(0, 0, 0, 0.07);
	overflow: hidden;
}

.chart-card.full-width {
	grid-column: 1 / -1;
}

.chart-header {
	padding: 20px;
	border-bottom: 1px solid #e9ecef;
}

.chart-header h3 {
	margin: 0;
	color: #333;
	font-size: 18px;
}

.chart-container {
	padding: 20px;
	height: 300px;
}

/* Tenants recientes */
.recent-tenants-section {
	background: white;
	border-radius: 12px;
	box-shadow: 0 4px 6px rgba(0, 0, 0, 0.07);
	margin-bottom: 30px;
}

.section-header {
	display: flex;
	justify-content: space-between;
	align-items: center;
	padding: 20px;
	border-bottom: 1px solid #e9ecef;
}

.section-header h3 {
	margin: 0;
	color: #333;
	font-size: 18px;
}

.recent-tenants-table {
	padding: 0;
}

/* Alertas */
.alerts-section {
	background: white;
	border-radius: 12px;
	box-shadow: 0 4px 6px rgba(0, 0, 0, 0.07);
}

.alerts-list {
	padding: 20px;
}

.alert-item {
	display: flex;
	align-items: center;
	gap: 15px;
	padding: 15px;
	border-radius: 8px;
	margin-bottom: 10px;
}

.alert-item:last-child {
	margin-bottom: 0;
}

.alert-item.warning {
	background: #fff3cd;
	border-left: 4px solid #ffc107;
}

.alert-item.info {
	background: #d1ecf1;
	border-left: 4px solid #17a2b8;
}

.alert-item.success {
	background: #d4edda;
	border-left: 4px solid #28a745;
}

.alert-icon {
	font-size: 24px;
	color: #666;
}

.alert-content {
	flex: 1;
}

.alert-title {
	font-weight: 600;
	color: #333;
	margin-bottom: 4px;
}

.alert-description {
	font-size: 14px;
	color: #666;
}

/* Responsive */
@media (max-width: 768px) {
	.metrics-grid {
		grid-template-columns: 1fr;
	}

	.chart-row {
		grid-template-columns: 1fr;
	}

	.metric-card {
		padding: 20px;
	}

	.metric-value {
		font-size: 28px;
	}
}
</style>
