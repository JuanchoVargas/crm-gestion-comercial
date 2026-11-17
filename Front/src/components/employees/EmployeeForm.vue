<script setup>
import { ref, watch, computed } from "vue";
import { DxTextBox, DxNumberBox, DxSelectBox, DxCheckBox, DxValidationGroup } from "devextreme-vue";
import DxValidator, { DxRequiredRule, DxNumericRule, DxStringLengthRule } from "devextreme-vue/validator";

// Props
const props = defineProps({
	entity: { type: Object, default: null },
	isEditing: { type: Boolean, default: false },
	readonly: { type: Boolean, default: false },
});

// Emits
const emit = defineEmits(["save"]);

// Form data
const form = ref({
	firstName: "",
	lastName: "",
	role: "",
	baseSalary: 0,
	prestationalFactor: 0.53,
	isActive: true,
});

const validationGroup = ref(null);

// Opciones de roles
const roleOptions = ["Vendedor", "Conductor", "Auxiliar Contable", "Secretaria", "Administrador", "Gerente"];

// Computed
const totalCost = computed(() => {
	return form.value.baseSalary * (1 + form.value.prestationalFactor);
});

// Watchers
watch(
	() => props.entity,
	(newEntity) => {
		if (newEntity) {
			form.value = { ...newEntity };
		} else {
			form.value = {
				firstName: "",
				lastName: "",
				role: "",
				baseSalary: 0,
				prestationalFactor: 0.53,
				isActive: true,
			};
		}
	},
	{ immediate: true }
);

// Methods
const triggerSave = () => {
	if (validationGroup.value && validationGroup.value.instance) {
		const result = validationGroup.value.instance.validate();
		if (result.isValid) {
			emit("save", { ...form.value });
		}
	}
};

// Exponer métodos al componente padre
defineExpose({
	triggerSave,
});
</script>

<template>
	<DxValidationGroup ref="validationGroup">
		<div class="row">
			<div class="col-md-6">
				<div class="mb-3">
					<label class="form-label">Nombre *</label>
					<DxTextBox v-model:value="form.firstName" :readonly="readonly" placeholder="Ingrese el nombre">
						<DxValidator>
							<DxRequiredRule message="El nombre es requerido" />
							<DxStringLengthRule :min="2" message="Mínimo 2 caracteres" />
						</DxValidator>
					</DxTextBox>
				</div>
			</div>

			<div class="col-md-6">
				<div class="mb-3">
					<label class="form-label">Apellido *</label>
					<DxTextBox v-model:value="form.lastName" :readonly="readonly" placeholder="Ingrese el apellido">
						<DxValidator>
							<DxRequiredRule message="El apellido es requerido" />
							<DxStringLengthRule :min="2" message="Mínimo 2 caracteres" />
						</DxValidator>
					</DxTextBox>
				</div>
			</div>
		</div>

		<div class="row">
			<div class="col-md-6">
				<div class="mb-3">
					<label class="form-label">Rol *</label>
					<DxSelectBox v-model:value="form.role" :readonly="readonly" :data-source="roleOptions" placeholder="Seleccione el rol">
						<DxValidator>
							<DxRequiredRule message="El rol es requerido" />
						</DxValidator>
					</DxSelectBox>
				</div>
			</div>

			<div class="col-md-6">
				<div class="mb-3">
					<label class="form-label">Salario Base *</label>
					<DxNumberBox v-model:value="form.baseSalary" :readonly="readonly" format="currency" placeholder="0">
						<DxValidator>
							<DxRequiredRule message="El salario base es requerido" />
							<DxNumericRule message="Debe ser un número válido" />
						</DxValidator>
					</DxNumberBox>
				</div>
			</div>
		</div>

		<div class="row">
			<div class="col-md-6">
				<div class="mb-3">
					<label class="form-label">Factor Prestacional (%)</label>
					<DxNumberBox v-model:value="form.prestationalFactor" :readonly="readonly" :min="0" :max="1" format="percent" placeholder="0.53" />
					<small class="text-muted">Por defecto 53% (0.53)</small>
				</div>
			</div>

			<div class="col-md-6">
				<div class="mb-3">
					<label class="form-label">Costo Total Calculado</label>
					<DxNumberBox :value="totalCost" :readonly="true" format="currency" />
					<small class="text-muted">Salario Base + Factor Prestacional</small>
				</div>
			</div>
		</div>

		<div class="row">
			<div class="col-md-6">
				<div class="mb-3">
					<DxCheckBox v-model:value="form.isActive" :readonly="readonly" text="Empleado activo" />
				</div>
			</div>
		</div>
	</DxValidationGroup>
</template>
