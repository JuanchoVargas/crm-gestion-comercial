<template>
	<div class="usuario-form">
		<form @submit.prevent="submitForm">
			<div class="form-grid">
				<!-- Información básica -->
				<div class="form-section">
					<h3>Información Básica</h3>

					<div class="form-row">
						<div class="form-field">
							<label for="userName">Nombre de Usuario *</label>
							<DxTextBox id="userName" v-model="formData.userName" :disabled="isEditing" placeholder="usuario.empresa" @value-changed="validateUserName" />
							<div v-if="errors.userName" class="error-message">{{ errors.userName }}</div>
						</div>

						<div class="form-field">
							<label for="email">Email *</label>
							<DxTextBox id="email" v-model="formData.email" placeholder="usuario@empresa.com" @value-changed="validateEmail" />
							<div v-if="errors.email" class="error-message">{{ errors.email }}</div>
						</div>
					</div>

					<div class="form-row">
						<div class="form-field">
							<label for="firstName">Nombre *</label>
							<DxTextBox id="firstName" v-model="formData.firstName" placeholder="Juan" @value-changed="validateFirstName" />
							<div v-if="errors.firstName" class="error-message">{{ errors.firstName }}</div>
						</div>

						<div class="form-field">
							<label for="lastName">Apellido *</label>
							<DxTextBox id="lastName" v-model="formData.lastName" placeholder="Pérez" @value-changed="validateLastName" />
							<div v-if="errors.lastName" class="error-message">{{ errors.lastName }}</div>
						</div>
					</div>

					<div class="form-row">
						<div class="form-field">
							<label for="phoneNumber">Teléfono</label>
							<DxTextBox id="phoneNumber" v-model="formData.phoneNumber" placeholder="+57 601 000 0000" @value-changed="validatePhone" />
							<div v-if="errors.phoneNumber" class="error-message">{{ errors.phoneNumber }}</div>
						</div>

						<div class="form-field">
							<label for="documentType">Tipo de Documento</label>
							<DxSelectBox
								id="documentType"
								v-model="formData.documentType"
								:data-source="documentTypes"
								display-expr="text"
								value-expr="value"
								placeholder="Seleccionar..."
							/>
						</div>
					</div>

					<div class="form-row">
						<div class="form-field">
							<label for="documentNumber">Número de Documento</label>
							<DxTextBox id="documentNumber" v-model="formData.documentNumber" placeholder="1234567890" @value-changed="validateDocumentNumber" />
							<div v-if="errors.documentNumber" class="error-message">{{ errors.documentNumber }}</div>
						</div>

						<div class="form-field">
							<label for="birthDate">Fecha de Nacimiento</label>
							<DxDateBox id="birthDate" v-model="formData.birthDate" type="date" display-format="dd/MM/yyyy" placeholder="Seleccionar fecha" />
						</div>
					</div>
				</div>

				<!-- Configuración de acceso -->
				<div class="form-section">
					<h3>Configuración de Acceso</h3>

					<div class="form-row">
						<div class="form-field">
							<label for="roles">Roles *</label>
							<DxTagBox
								id="roles"
								v-model="formData.roles"
								:data-source="availableRoles"
								display-expr="text"
								value-expr="value"
								placeholder="Seleccionar roles..."
								:show-selection-controls="true"
								:max-displayed-tags="3"
								@value-changed="validateRoles"
							/>
							<div v-if="errors.roles" class="error-message">{{ errors.roles }}</div>
						</div>

						<div class="form-field">
							<label for="isActive">Estado</label>
							<DxSwitch id="isActive" v-model="formData.isActive" switched-on-text="Activo" switched-off-text="Inactivo" />
						</div>
					</div>

					<div class="form-row" v-if="!isEditing">
						<div class="form-field">
							<label for="password">Contraseña *</label>
							<DxTextBox id="password" v-model="formData.password" mode="password" placeholder="Contraseña segura" @value-changed="validatePassword" />
							<div v-if="errors.password" class="error-message">{{ errors.password }}</div>
						</div>

						<div class="form-field">
							<label for="confirmPassword">Confirmar Contraseña *</label>
							<DxTextBox
								id="confirmPassword"
								v-model="formData.confirmPassword"
								mode="password"
								placeholder="Repetir contraseña"
								@value-changed="validateConfirmPassword"
							/>
							<div v-if="errors.confirmPassword" class="error-message">{{ errors.confirmPassword }}</div>
						</div>
					</div>

					<div class="form-row">
						<div class="form-field full-width">
							<DxCheckBox id="sendWelcomeEmail" v-model="formData.sendWelcomeEmail" text="Enviar email de bienvenida con credenciales" />
						</div>
					</div>
				</div>

				<!-- Información adicional -->
				<div class="form-section">
					<h3>Información Adicional</h3>

					<div class="form-row">
						<div class="form-field">
							<label for="department">Departamento</label>
							<DxSelectBox
								id="department"
								v-model="formData.department"
								:data-source="departments"
								display-expr="text"
								value-expr="value"
								placeholder="Seleccionar departamento..."
							/>
						</div>

						<div class="form-field">
							<label for="city">Ciudad</label>
							<DxTextBox id="city" v-model="formData.city" placeholder="Bogotá" />
						</div>
					</div>

					<div class="form-row">
						<div class="form-field">
							<label for="position">Cargo</label>
							<DxTextBox id="position" v-model="formData.position" placeholder="Gerente de Ventas" />
						</div>

						<div class="form-field">
							<label for="employeeId">ID Empleado</label>
							<DxTextBox id="employeeId" v-model="formData.employeeId" placeholder="EMP001" />
						</div>
					</div>

					<div class="form-row">
						<div class="form-field full-width">
							<label for="notes">Notas</label>
							<DxTextArea id="notes" v-model="formData.notes" :height="80" placeholder="Notas adicionales sobre el usuario..." />
						</div>
					</div>
				</div>
			</div>

			<!-- Botones de acción -->
			<div class="form-actions">
				<DxButton text="Cancelar" type="normal" @click="$emit('cancel')" />
				<DxButton text="Guardar" type="default" :disabled="!isFormValid" @click="submitForm" />
			</div>
		</form>
	</div>
</template>

<script setup>
import { ref, computed, watch, onMounted } from "vue";
import { DxTextBox, DxTextArea, DxSelectBox, DxTagBox, DxDateBox, DxSwitch, DxCheckBox, DxButton } from "devextreme-vue";

// Props
const props = defineProps({
	usuario: {
		type: Object,
		default: null,
	},
	tenant: {
		type: Object,
		required: true,
	},
	isEditing: {
		type: Boolean,
		default: false,
	},
});

// Emits
const emit = defineEmits(["save", "cancel"]);

// Estado del formulario
const formData = ref({
	userName: "",
	email: "",
	firstName: "",
	lastName: "",
	phoneNumber: "",
	documentType: "",
	documentNumber: "",
	birthDate: null,
	roles: [],
	isActive: true,
	password: "",
	confirmPassword: "",
	sendWelcomeEmail: true,
	department: "",
	city: "",
	position: "",
	employeeId: "",
	notes: "",
});

const errors = ref({});

// Datos de lookup
const documentTypes = [
	{ value: "CC", text: "Cédula de Ciudadanía" },
	{ value: "CE", text: "Cédula de Extranjería" },
	{ value: "TI", text: "Tarjeta de Identidad" },
	{ value: "NIT", text: "NIT" },
	{ value: "PAS", text: "Pasaporte" },
];

const availableRoles = [
	{ value: "SuperAdmin", text: "Super Administrador" },
	{ value: "Admin", text: "Administrador" },
	{ value: "User", text: "Usuario" },
	{ value: "Viewer", text: "Visualizador" },
	{ value: "Manager", text: "Gerente" },
];

const departments = [
	{ value: "ANTIOQUIA", text: "Antioquia" },
	{ value: "ATLANTICO", text: "Atlántico" },
	{ value: "BOGOTA", text: "Bogotá D.C." },
	{ value: "BOLIVAR", text: "Bolívar" },
	{ value: "BOYACA", text: "Boyacá" },
	{ value: "CALDAS", text: "Caldas" },
	{ value: "CAQUETA", text: "Caquetá" },
	{ value: "CASANARE", text: "Casanare" },
	{ value: "CAUCA", text: "Cauca" },
	{ value: "CESAR", text: "Cesar" },
	{ value: "CHOCO", text: "Chocó" },
	{ value: "CORDOBA", text: "Córdoba" },
	{ value: "CUNDINAMARCA", text: "Cundinamarca" },
	{ value: "GUAINIA", text: "Guainía" },
	{ value: "GUAVIARE", text: "Guaviare" },
	{ value: "HUILA", text: "Huila" },
	{ value: "LA_GUAJIRA", text: "La Guajira" },
	{ value: "MAGDALENA", text: "Magdalena" },
	{ value: "META", text: "Meta" },
	{ value: "NARINO", text: "Nariño" },
	{ value: "NORTE_DE_SANTANDER", text: "Norte de Santander" },
	{ value: "PUTUMAYO", text: "Putumayo" },
	{ value: "QUINDIO", text: "Quindío" },
	{ value: "RISARALDA", text: "Risaralda" },
	{ value: "SAN_ANDRES", text: "San Andrés y Providencia" },
	{ value: "SANTANDER", text: "Santander" },
	{ value: "SUCRE", text: "Sucre" },
	{ value: "TOLIMA", text: "Tolima" },
	{ value: "VALLE_DEL_CAUCA", text: "Valle del Cauca" },
	{ value: "VAUPES", text: "Vaupés" },
	{ value: "VICHADA", text: "Vichada" },
];

// Computed
const isFormValid = computed(() => {
	const requiredFields = ["userName", "email", "firstName", "lastName"];
	const hasRequiredFields = requiredFields.every((field) => formData.value[field]?.trim());

	if (!props.isEditing) {
		const hasPassword = formData.value.password?.trim() && formData.value.confirmPassword?.trim();
		const passwordsMatch = formData.value.password === formData.value.confirmPassword;
		return hasRequiredFields && hasPassword && passwordsMatch && formData.value.roles.length > 0;
	}

	return hasRequiredFields && formData.value.roles.length > 0 && Object.keys(errors.value).length === 0;
});

// Métodos de validación
const validateUserName = () => {
	const value = formData.value.userName?.trim();
	if (!value) {
		errors.value.userName = "El nombre de usuario es requerido";
	} else if (value.length < 3) {
		errors.value.userName = "El nombre de usuario debe tener al menos 3 caracteres";
	} else if (!/^[a-zA-Z0-9._]+$/.test(value)) {
		errors.value.userName = "El nombre de usuario solo puede contener letras, números, puntos y guiones bajos";
	} else {
		delete errors.value.userName;
	}
};

const validateEmail = () => {
	const value = formData.value.email?.trim();
	if (!value) {
		errors.value.email = "El email es requerido";
	} else if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value)) {
		errors.value.email = "El email no tiene un formato válido";
	} else {
		delete errors.value.email;
	}
};

const validateFirstName = () => {
	const value = formData.value.firstName?.trim();
	if (!value) {
		errors.value.firstName = "El nombre es requerido";
	} else if (value.length < 2) {
		errors.value.firstName = "El nombre debe tener al menos 2 caracteres";
	} else {
		delete errors.value.firstName;
	}
};

const validateLastName = () => {
	const value = formData.value.lastName?.trim();
	if (!value) {
		errors.value.lastName = "El apellido es requerido";
	} else if (value.length < 2) {
		errors.value.lastName = "El apellido debe tener al menos 2 caracteres";
	} else {
		delete errors.value.lastName;
	}
};

const validatePhone = () => {
	const value = formData.value.phoneNumber?.trim();
	if (value && !/^\+?[\d\s\-\(\)]+$/.test(value)) {
		errors.value.phoneNumber = "El teléfono no tiene un formato válido";
	} else {
		delete errors.value.phoneNumber;
	}
};

const validateDocumentNumber = () => {
	const value = formData.value.documentNumber?.trim();
	if (value && !/^\d+$/.test(value)) {
		errors.value.documentNumber = "El número de documento debe contener solo números";
	} else {
		delete errors.value.documentNumber;
	}
};

const validateRoles = () => {
	if (!formData.value.roles || formData.value.roles.length === 0) {
		errors.value.roles = "Debe seleccionar al menos un rol";
	} else {
		delete errors.value.roles;
	}
};

const validatePassword = () => {
	const value = formData.value.password;
	if (!props.isEditing && !value) {
		errors.value.password = "La contraseña es requerida";
	} else if (!props.isEditing && value && value.length < 8) {
		errors.value.password = "La contraseña debe tener al menos 8 caracteres";
	} else if (!props.isEditing && value && !/(?=.*[a-z])(?=.*[A-Z])(?=.*\d)/.test(value)) {
		errors.value.password = "La contraseña debe contener mayúsculas, minúsculas y números";
	} else {
		delete errors.value.password;
	}
};

const validateConfirmPassword = () => {
	const password = formData.value.password;
	const confirm = formData.value.confirmPassword;
	if (!props.isEditing && !confirm) {
		errors.value.confirmPassword = "Debe confirmar la contraseña";
	} else if (!props.isEditing && password !== confirm) {
		errors.value.confirmPassword = "Las contraseñas no coinciden";
	} else {
		delete errors.value.confirmPassword;
	}
};

// Métodos del formulario
const submitForm = async () => {
	// Validar todos los campos
	validateUserName();
	validateEmail();
	validateFirstName();
	validateLastName();
	validatePhone();
	validateDocumentNumber();
	validateRoles();
	validatePassword();
	validateConfirmPassword();

	if (!isFormValid.value) {
		return;
	}

	try {
		const userData = {
			...formData.value,
			tenantId: props.tenant.id,
			createdAt: props.isEditing ? props.usuario.createdAt : new Date(),
			lastLoginAt: props.isEditing ? props.usuario.lastLoginAt : null,
		};

		// Remover campos que no se deben enviar
		delete userData.confirmPassword;
		if (props.isEditing) {
			delete userData.password;
		}

		emit("save", userData);
	} catch (error) {
		console.error("Error al guardar usuario:", error);
	}
};

// Inicializar formulario
const initializeForm = () => {
	if (props.usuario) {
		// Modo edición
		formData.value = {
			userName: props.usuario.userName || "",
			email: props.usuario.email || "",
			firstName: props.usuario.firstName || "",
			lastName: props.usuario.lastName || "",
			phoneNumber: props.usuario.phoneNumber || "",
			documentType: props.usuario.documentType || "",
			documentNumber: props.usuario.documentNumber || "",
			birthDate: props.usuario.birthDate ? new Date(props.usuario.birthDate) : null,
			roles: props.usuario.roles || [],
			isActive: props.usuario.isActive !== undefined ? props.usuario.isActive : true,
			password: "",
			confirmPassword: "",
			sendWelcomeEmail: false,
			department: props.usuario.department || "",
			city: props.usuario.city || "",
			position: props.usuario.position || "",
			employeeId: props.usuario.employeeId || "",
			notes: props.usuario.notes || "",
		};
	} else {
		// Modo creación
		formData.value = {
			userName: "",
			email: "",
			firstName: "",
			lastName: "",
			phoneNumber: "",
			documentType: "",
			documentNumber: "",
			birthDate: null,
			roles: [],
			isActive: true,
			password: "",
			confirmPassword: "",
			sendWelcomeEmail: true,
			department: "",
			city: "",
			position: "",
			employeeId: "",
			notes: "",
		};
	}

	// Limpiar errores
	errors.value = {};
};

// Watchers
watch(
	() => props.usuario,
	() => {
		initializeForm();
	},
	{ immediate: true }
);

// Lifecycle
onMounted(() => {
	initializeForm();
});
</script>

<style scoped>
.usuario-form {
	padding: 20px;
}

.form-grid {
	display: flex;
	flex-direction: column;
	gap: 30px;
}

.form-section {
	border: 1px solid #e0e0e0;
	border-radius: 8px;
	padding: 20px;
	background: #fafafa;
}

.form-section h3 {
	margin: 0 0 20px 0;
	color: #333;
	font-size: 16px;
	font-weight: 600;
	border-bottom: 2px solid #007bff;
	padding-bottom: 8px;
}

.form-row {
	display: flex;
	gap: 15px;
	margin-bottom: 15px;
}

.form-field {
	flex: 1;
	display: flex;
	flex-direction: column;
	gap: 5px;
}

.form-field.full-width {
	flex: 1 1 100%;
}

.form-field label {
	font-weight: 500;
	color: #555;
	font-size: 14px;
}

.error-message {
	color: #dc3545;
	font-size: 12px;
	margin-top: 2px;
}

.form-actions {
	display: flex;
	justify-content: flex-end;
	gap: 10px;
	margin-top: 30px;
	padding-top: 20px;
	border-top: 1px solid #e0e0e0;
}

/* Responsive */
@media (max-width: 768px) {
	.form-row {
		flex-direction: column;
		gap: 10px;
	}

	.form-section {
		padding: 15px;
	}

	.form-actions {
		flex-direction: column;
	}

	.form-actions .dx-button {
		width: 100%;
	}
}
</style>
