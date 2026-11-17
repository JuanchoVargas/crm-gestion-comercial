<template>
	<div class="tenant-form">
		<form @submit.prevent="guardarTenant">
			<DxValidationGroup ref="valGroup">
				<div class="form-grid">
					<!-- Información básica -->
					<div class="form-section">
						<h3>Información Básica</h3>

						<div class="form-row">
							<div class="form-field">
								<label class="tit">Código *</label>
								<DxTextBox v-model="formData.code" placeholder="Código único del tenant" :disabled="isReadonly || isEditing">
									<DxValidator>
										<DxRequiredRule message="Código es requerido" />
										<DxPatternRule pattern="^[A-Za-z0-9_-]+$" message="Sólo letras, números, guión y guión bajo" />
										<DxStringLengthRule :min="3" :max="32" message="Entre 3 y 32 caracteres" />
									</DxValidator>
								</DxTextBox>
							</div>

							<div class="form-field">
								<label class="tit">Tipo de Persona *</label>
								<DxSelectBox
									v-model="formData.personType"
									:data-source="personTypes"
									display-expr="name"
									value-expr="code"
									@value-changed="onTipoPersonaChange"
									:disabled="isReadonly"
								>
									<DxValidator>
										<DxRequiredRule message="Tipo de persona es requerido" />
									</DxValidator>
								</DxSelectBox>
							</div>
						</div>

						<div class="form-row">
							<div class="form-field">
								<label class="tit">Número de Identificación *</label>
								<DxTextBox v-model="formData.identificationNumber" placeholder="Ej: 999000001" :disabled="isReadonly">
									<DxValidator>
										<DxRequiredRule message="Número de identificación es requerido" />
										<!-- <DxPatternRule pattern="^\\d+$" message="Sólo números" /> -->
										<DxStringLengthRule :min="5" :max="15" message="Entre 5 y 15 dígitos" />
									</DxValidator>
								</DxTextBox>
							</div>

							<div class="form-field">
								<label class="tit">Dígito de Verificación</label>
								<DxTextBox v-model="formData.verificationDigit" placeholder="Ej: 1" :max-length="1" :disabled="isReadonly">
									<DxValidator>
										<DxCustomRule :validation-callback="(e) => !e.value || /^\d$/.test(e.value)" message="Sólo 1 dígito" />
									</DxValidator>
								</DxTextBox>
							</div>
						</div>

						<div class="form-row">
							<div class="form-field">
								<label class="tit">Tipo de Identificación</label>
								<DxSelectBox
									v-model="formData.identificationType"
									:data-source="identificationTypes"
									display-expr="name"
									value-expr="code"
									:disabled="isReadonly"
								/>
							</div>
						</div>

						<div class="form-row">
							<div class="form-field full-width">
								<label class="tit">Razón Social *</label>
								<DxTextBox v-model="formData.businessName" placeholder="Nombre legal de la empresa" :disabled="isReadonly">
									<DxValidator>
										<DxRequiredRule message="Razón social es requerida" />
										<DxStringLengthRule :min="3" :max="150" message="Entre 3 y 150 caracteres" />
									</DxValidator>
								</DxTextBox>
							</div>
						</div>

						<div class="form-row">
							<div class="form-field full-width">
								<label class="tit">Nombre Comercial</label>
								<DxTextBox v-model="formData.commercialName" placeholder="Nombre comercial (opcional)" :disabled="isReadonly" />
							</div>
						</div>
					</div>

					<!-- Información de contacto -->
					<div class="form-section">
						<h3>Información de Contacto</h3>

						<div class="form-row">
							<div class="form-field">
								<label class="tit">Nombre de Contacto *</label>
								<DxTextBox v-model="formData.contactName" :disabled="isReadonly">
									<DxValidator>
										<DxRequiredRule message="Nombre de contacto es requerido" />
										<DxStringLengthRule :min="3" :max="100" message="Entre 3 y 100 caracteres" />
									</DxValidator>
								</DxTextBox>
							</div>

							<div class="form-field">
								<label class="tit">Email de Contacto *</label>
								<DxTextBox v-model="formData.contactEmail" :disabled="isReadonly">
									<DxValidator>
										<DxRequiredRule message="Email de contacto es requerido" />
										<DxEmailRule message="Email inválido" />
									</DxValidator>
								</DxTextBox>
							</div>
						</div>

						<div class="form-row">
							<div class="form-field">
								<label class="tit">Teléfono de Contacto *</label>
								<DxTextBox v-model="formData.contactPhone" placeholder="Ej: +57 601 000 0000" :disabled="isReadonly">
									<DxValidator>
										<DxRequiredRule message="Teléfono es requerido" />
										<DxPatternRule pattern="^[0-9+()\-\s]{7,20}$" message="Formato de teléfono inválido" />
									</DxValidator>
								</DxTextBox>
							</div>

							<div class="form-field">
								<label class="tit">Teléfono Móvil</label>
								<DxTextBox v-model="formData.contactMobile" placeholder="Ej: +57 601 000 0000" :disabled="isReadonly">
									<DxValidator>
										<DxCustomRule :validation-callback="(e) => !e.value || /^[0-9+()\-\s]{7,20}$/.test(e.value)" message="Formato de móvil inválido" />
									</DxValidator>
								</DxTextBox>
							</div>
						</div>

						<div class="form-row">
							<div class="form-field full-width">
								<label class="tit">Sitio Web</label>
								<DxTextBox v-model="formData.website" placeholder="https://www.ejemplo.com" :disabled="isReadonly">
									<DxValidator>
										<DxCustomRule
											:validation-callback="(e) => !e.value || /^(https?:\/\/)?[\w.-]+(\.[\w\.-]+)+[\w\-\._~:\/?#\[\]@!$&'()*+,;=.]*$/.test(e.value)"
											message="URL inválida"
										/>
									</DxValidator>
								</DxTextBox>
							</div>
						</div>
					</div>

					<!-- Dirección -->
					<div class="form-section">
						<h3>Dirección</h3>

						<div class="form-row">
							<div class="form-field full-width">
								<label class="tit">Dirección *</label>
								<DxTextBox v-model="formData.address" :disabled="isReadonly">
									<DxValidator>
										<DxRequiredRule message="Dirección es requerida" />
										<DxStringLengthRule :min="5" :max="200" message="Entre 5 y 200 caracteres" />
									</DxValidator>
								</DxTextBox>
							</div>
						</div>

						<div class="form-row">
							<div class="form-field">
								<label class="tit">Complemento</label>
								<DxTextBox v-model="formData.addressComplement" placeholder="Apartamento, oficina, etc." :disabled="isReadonly" />
							</div>

							<div class="form-field">
								<label class="tit">Código Postal</label>
								<DxTextBox v-model="formData.postalCode" :disabled="isReadonly" />
							</div>
						</div>

						<div class="form-row">
							<div class="form-field">
								<label class="tit">País *</label>
								<DxSelectBox
									:data-source="countries"
									display-expr="name"
									value-expr="id"
									v-model="selectedCountryId"
									:disabled="isReadonly"
									:search-enabled="true"
									:show-clear-button="true"
								>
									<DxValidator>
										<DxRequiredRule message="País es requerido" />
									</DxValidator>
								</DxSelectBox>
							</div>

							<div class="form-field">
								<label class="tit">Departamento *</label>
								<DxSelectBox
									:data-source="states"
									display-expr="name"
									value-expr="id"
									v-model="selectedStateId"
									:disabled="isReadonly || !selectedCountryId"
									:search-enabled="true"
									:show-clear-button="true"
								>
									<DxValidator>
										<DxRequiredRule message="Departamento es requerido" />
									</DxValidator>
								</DxSelectBox>
							</div>

							<div class="form-field">
								<label class="tit">Ciudad *</label>
								<DxSelectBox
									:data-source="cities"
									display-expr="name"
									value-expr="id"
									v-model="selectedCityId"
									:disabled="isReadonly || !selectedStateId"
									:search-enabled="true"
									:show-clear-button="true"
								>
									<DxValidator>
										<DxRequiredRule message="Ciudad es requerida" />
									</DxValidator>
								</DxSelectBox>
							</div>
						</div>
					</div>

					<!-- Información tributaria -->
					<div class="form-section">
						<h3>Información Tributaria</h3>

						<div class="form-row">
							<div class="form-field">
								<label class="tit">¿Es contribuyente? *</label>
								<DxSelectBox v-model="formData.isTaxPayer" :data-source="opcionesSiNo" display-expr="text" value-expr="value" :disabled="isReadonly">
									<DxValidator>
										<DxRequiredRule message="Seleccione una opción" />
									</DxValidator>
								</DxSelectBox>
							</div>

							<div class="form-field">
								<label class="tit">Régimen Tributario</label>
								<DxSelectBox v-model="formData.taxRegime" :data-source="taxRegimes" display-expr="name" value-expr="code" :disabled="isReadonly" />
							</div>
						</div>

						<div class="form-row">
							<div class="form-field full-width">
								<label class="tit">Dirección Tributaria</label>
								<DxTextBox v-model="formData.taxAddress" placeholder="Dirección para efectos tributarios" :disabled="isReadonly" />
							</div>
						</div>

						<div class="form-row">
							<div class="form-field">
								<label class="tit">Ciudad Tributaria</label>
								<DxTextBox v-model="formData.taxCity" :disabled="isReadonly" />
							</div>

							<div class="form-field">
								<label class="tit">Departamento Tributario</label>
								<DxTextBox v-model="formData.taxDepartment" :disabled="isReadonly" />
							</div>
						</div>
					</div>

					<!-- Información bancaria -->
					<div class="form-section">
						<h3>Información Bancaria</h3>

						<div class="form-row">
							<div class="form-field">
								<label class="tit">Nombre del Banco</label>
								<DxTextBox v-model="formData.bankName" :disabled="isReadonly" />
							</div>

							<div class="form-field">
								<label class="tit">Número de Cuenta</label>
								<DxTextBox v-model="formData.bankAccountNumber" :disabled="isReadonly" />
							</div>
						</div>

						<div class="form-row">
							<div class="form-field">
								<label class="tit">Tipo de Cuenta</label>
								<DxSelectBox v-model="formData.bankAccountType" :data-source="bankAccountTypes" display-expr="name" value-expr="code" :disabled="isReadonly" />
							</div>

							<div class="form-field">
								<label class="tit">Términos de Pago</label>
								<DxTextBox v-model="formData.paymentTerms" placeholder="Ej: 30 días" :disabled="isReadonly" />
							</div>
						</div>
					</div>

					<!-- Representante legal -->
					<div class="form-section">
						<h3>Representante Legal</h3>

						<div class="form-row">
							<div class="form-field">
								<label class="tit">Nombre Completo *</label>
								<DxTextBox v-model="formData.legalRepresentativeName" :disabled="isReadonly">
									<DxValidator>
										<DxRequiredRule message="Nombre del representante es requerido" />
										<DxStringLengthRule :min="3" :max="100" message="Entre 3 y 100 caracteres" />
									</DxValidator>
								</DxTextBox>
							</div>

							<div class="form-field">
								<label class="tit">Identificación *</label>
								<DxTextBox v-model="formData.legalRepresentativeId" :disabled="isReadonly">
									<DxValidator>
										<DxRequiredRule message="Identificación es requerida" />
										<DxPatternRule pattern="^[A-Za-z0-9-]+$" message="Sólo letras, números y guión" />
										<DxStringLengthRule :min="5" :max="20" message="Entre 5 y 20 caracteres" />
									</DxValidator>
								</DxTextBox>
							</div>
						</div>

						<div class="form-row">
							<div class="form-field">
								<label class="tit">Email *</label>
								<DxTextBox v-model="formData.legalRepresentativeEmail" :disabled="isReadonly">
									<DxValidator>
										<DxRequiredRule message="Email del representante es requerido" />
										<DxEmailRule message="Email inválido" />
									</DxValidator>
								</DxTextBox>
							</div>

							<div class="form-field">
								<label class="tit">Teléfono *</label>
								<DxTextBox v-model="formData.legalRepresentativePhone" :disabled="isReadonly">
									<DxValidator>
										<DxRequiredRule message="Teléfono es requerido" />
										<DxPatternRule pattern="^[0-9+()\-\s]{7,20}$" message="Formato de teléfono inválido" />
									</DxValidator>
								</DxTextBox>
							</div>
						</div>
					</div>

					<!-- Configuración -->
					<div class="form-section">
						<h3>Configuración</h3>

						<div class="form-row">
							<div class="form-field">
								<label class="tit">Zona Horaria</label>
								<DxSelectBox v-model="formData.timeZone" :data-source="timeZones" display-expr="name" value-expr="code" :disabled="isReadonly" />
							</div>

							<div class="form-field">
								<label class="tit">Idioma</label>
								<DxSelectBox v-model="formData.language" :data-source="languages" display-expr="name" value-expr="code" :disabled="isReadonly" />
							</div>

							<div class="form-field">
								<label class="tit">Moneda</label>
								<DxSelectBox v-model="formData.currency" :data-source="currencies" display-expr="name" value-expr="code" :disabled="isReadonly" />
							</div>
						</div>

						<div class="form-row">
							<div class="form-field">
								<label class="tit">Máximo de Usuarios</label>
								<DxNumberBox v-model="formData.maxUsers" :min="1" :max="1000" :disabled="isReadonly" />
							</div>

							<div class="form-field">
								<label class="tit">Estado</label>
								<DxSelectBox v-model="formData.status" :data-source="tenantStatuses" display-expr="name" value-expr="code" :disabled="isReadonly" />
							</div>
						</div>
					</div>
				</div>

				<!-- Botones de acción -->
				<div class="form-actions" v-if="showActions">
					<DxButton text="Cancelar" type="normal" @click="$emit('cancel')" />
					<DxButton text="Guardar" type="default" :use-submit-behavior="true" :disabled="isReadonly" />
				</div>
			</DxValidationGroup>
		</form>
	</div>
</template>

<script setup>
import { ref, computed, watch, onMounted } from "vue";
import { useTenantStore, useClassifierStore } from "@/stores";
import { DxScrollView, DxSelectBox, DxTextBox, DxNumberBox, DxButton, DxValidationGroup } from "devextreme-vue";
import DxValidator, { DxRequiredRule, DxEmailRule, DxCustomRule, DxPatternRule, DxStringLengthRule } from "devextreme-vue/validator";

// Props
const props = defineProps({
	tenant: {
		type: Object,
		default: null,
	},
	isEditing: {
		type: Boolean,
		default: false,
	},
	readonly: {
		type: Boolean,
		default: false,
	},
	showActions: {
		type: Boolean,
		default: true,
	},
});

// Emits
const emit = defineEmits(["save", "cancel"]);

// Stores
const tenantStore = useTenantStore();
const classifierStore = useClassifierStore();

// Validation group ref
const valGroup = ref(null);

// Estado del formulario
const isReadonly = computed(() => props.readonly === true);
const formData = ref({
	code: "",
	personType: "Juridica",
	identificationType: "NIT",
	identificationNumber: "",
	verificationDigit: "",
	businessName: "",
	commercialName: "",
	contactName: "",
	contactEmail: "",
	contactPhone: "",
	contactMobile: "",
	website: "",
	address: "",
	addressComplement: "",
	postalCode: "",
	city: "",
	department: "",
	country: "Colombia",
	isTaxPayer: true,
	taxRegime: "Comun",
	taxAddress: "",
	taxCity: "",
	taxDepartment: "",
	bankName: "",
	bankAccountNumber: "",
	bankAccountType: "",
	paymentTerms: "",
	legalRepresentativeName: "",
	legalRepresentativeId: "",
	legalRepresentativeEmail: "",
	legalRepresentativePhone: "",
	timeZone: "America/Bogota",
	language: "es",
	currency: "COP",
	maxUsers: 10,
	status: "Active",
});

const errors = ref({});

// Geo cascading selects state
const countries = ref([]);
const states = ref([]);
const cities = ref([]);
const selectedCountryId = ref(null);
const selectedStateId = ref(null);
const selectedCityId = ref(null);

// Datos de lookup
// Backend lookups
const personTypes = ref([]); // { code, name }
const identificationTypes = ref([]); // { code, name }
const taxRegimes = ref([]); // { code, name }
const bankAccountTypes = ref([]); // { code, name }
const timeZones = ref([]); // { code, name }
const languages = ref([]); // { code, name }
const currencies = ref([]); // { code, name }
const tenantStatuses = ref([]); // { code, name }

const opcionesSiNo = [
	{ value: true, text: "Sí" },
	{ value: false, text: "No" },
];

// Computed
const isFormValid = computed(() => {
	return (
		formData.value.businessName &&
		formData.value.identificationNumber &&
		formData.value.contactName &&
		formData.value.contactEmail &&
		formData.value.contactPhone &&
		formData.value.address &&
		formData.value.city &&
		formData.value.department &&
		formData.value.country &&
		formData.value.legalRepresentativeName &&
		formData.value.legalRepresentativeId &&
		formData.value.legalRepresentativeEmail &&
		formData.value.legalRepresentativePhone &&
		formData.value.isTaxPayer !== null
	);
});

// Métodos
const onTipoPersonaChange = () => {
	// Ajustar campos según el tipo de persona
	if (formData.value.personType === "Natural") {
		formData.value.identificationType = "CC";
	} else {
		formData.value.identificationType = "NIT";
	}
};

const guardarTenant = async () => {
	const result = valGroup.value?.instance?.validate();
	if (!result || !result.isValid) {
		if (window.$ && $.scrollTo) {
			$.scrollTo($(".dx-invalid:first"), { duration: 600, offset: -200 });
		}
		return;
	}

	try {
		// Map selected IDs to names for backend DTO (keeps current API contract)
		// Find names from cached lists
		const c = countries.value.find((x) => x.id === selectedCountryId.value);
		const s = states.value.find((x) => x.id === selectedStateId.value);
		const ci = cities.value.find((x) => x.id === selectedCityId.value);
		if (c) formData.value.country = c.name;
		if (s) formData.value.department = s.name;
		if (ci) formData.value.city = ci.name;

		if (props.isEditing && props.tenant) {
			await tenantStore.updateTenant(props.tenant.id, formData.value);
		} else {
			await tenantStore.createTenant(formData.value);
		}

		emit("save");
	} catch (error) {
		console.error("Error al guardar tenant:", error);
	}
};

// Exponer método para que el padre pueda disparar el guardado
defineExpose({
	triggerSave: () => guardarTenant(),
});

// Watchers
watch(
	() => props.tenant,
	(nuevoTenant) => {
		if (nuevoTenant) {
			formData.value = { ...nuevoTenant };
			// Try preselect cascade based on names
			(async () => {
				countries.value = await classifierStore.getCountries();
				const c = countries.value.find((x) => (x.name || "").toLowerCase() === (formData.value.country || "").toLowerCase());
				selectedCountryId.value = c?.id || null;
				if (selectedCountryId.value) {
					states.value = await classifierStore.getStates(selectedCountryId.value);
					const s = states.value.find((x) => (x.name || "").toLowerCase() === (formData.value.department || "").toLowerCase());
					selectedStateId.value = s?.id || null;
					if (selectedStateId.value) {
						cities.value = await classifierStore.getCities(selectedStateId.value);
						const ci = cities.value.find((x) => (x.name || "").toLowerCase() === (formData.value.city || "").toLowerCase());
						selectedCityId.value = ci?.id || null;
					}
				}
			})();
		} else {
			// Resetear formulario
			formData.value = {
				code: "",
				personType: "Juridica",
				identificationType: "NIT",
				identificationNumber: "",
				verificationDigit: "",
				businessName: "",
				commercialName: "",
				contactName: "",
				contactEmail: "",
				contactPhone: "",
				contactMobile: "",
				website: "",
				address: "",
				addressComplement: "",
				postalCode: "",
				city: "",
				department: "",
				country: "Colombia",
				isTaxPayer: true,
				taxRegime: "Comun",
				taxAddress: "",
				taxCity: "",
				taxDepartment: "",
				bankName: "",
				bankAccountNumber: "",
				bankAccountType: "",
				paymentTerms: "",
				legalRepresentativeName: "",
				legalRepresentativeId: "",
				legalRepresentativeEmail: "",
				legalRepresentativePhone: "",
				timeZone: "America/Bogota",
				language: "es",
				currency: "COP",
				maxUsers: 10,
				status: "Active",
			};
			// Reset cascade
			selectedCountryId.value = null;
			selectedStateId.value = null;
			selectedCityId.value = null;
			states.value = [];
			cities.value = [];
		}
		errors.value = {};
	},
	{ immediate: true }
);

// Lifecycle
onMounted(() => {
	if (!props.isEditing) {
		onTipoPersonaChange();
	}
	// Load countries and preselect based on existing formData names
	(async () => {
		countries.value = await classifierStore.getCountries();
		// If form has a country name, try to resolve ID
		if (formData.value.country) {
			const match = countries.value.find((x) => (x.name || "").toLowerCase() === formData.value.country.toLowerCase());
			if (match) selectedCountryId.value = match.id;
		}
		// Load backend lookups
		const [pt, it, tr, bat, tz, lang, cur, sts] = await Promise.all([
			classifierStore.getFlat("person_type"),
			classifierStore.getFlat("identification_type"),
			classifierStore.getFlat("tax_regime"),
			classifierStore.getFlat("bank_account_type"),
			classifierStore.getFlat("time_zone"),
			classifierStore.getFlat("language"),
			classifierStore.getFlat("currency"),
			classifierStore.getFlat("tenant_status"),
		]);
		personTypes.value = pt;
		identificationTypes.value = it;
		taxRegimes.value = tr;
		bankAccountTypes.value = bat;
		timeZones.value = tz;
		languages.value = lang;
		currencies.value = cur;
		tenantStatuses.value = sts;

		// Apply defaults once lookups are ready (only if creating or values invalid)
		const ensureIn = (arr, code) => Array.isArray(arr) && arr.some((x) => x.code === code);
		const firstCode = (arr) => (Array.isArray(arr) && arr.length ? arr[0].code : null);

		if (!props.isEditing) {
			// Person type
			if (!formData.value.personType || !ensureIn(personTypes.value, formData.value.personType)) {
				formData.value.personType = ensureIn(personTypes.value, "Juridica") ? "Juridica" : firstCode(personTypes.value);
			}
			// Identification type depends on person type
			const desiredIdType = formData.value.personType === "Natural" ? "CC" : "NIT";
			if (!formData.value.identificationType || !ensureIn(identificationTypes.value, formData.value.identificationType)) {
				formData.value.identificationType = ensureIn(identificationTypes.value, desiredIdType) ? desiredIdType : firstCode(identificationTypes.value);
			}
			// Tax regime
			if (!formData.value.taxRegime || !ensureIn(taxRegimes.value, formData.value.taxRegime)) {
				formData.value.taxRegime = ensureIn(taxRegimes.value, "Comun") ? "Comun" : firstCode(taxRegimes.value);
			}
			// Time zone
			if (!formData.value.timeZone || !ensureIn(timeZones.value, formData.value.timeZone)) {
				formData.value.timeZone = ensureIn(timeZones.value, "America/Bogota") ? "America/Bogota" : firstCode(timeZones.value);
			}
			// Language
			if (!formData.value.language || !ensureIn(languages.value, formData.value.language)) {
				formData.value.language = ensureIn(languages.value, "es") ? "es" : firstCode(languages.value);
			}
			// Currency
			if (!formData.value.currency || !ensureIn(currencies.value, formData.value.currency)) {
				formData.value.currency = ensureIn(currencies.value, "COP") ? "COP" : firstCode(currencies.value);
			}
			// Status
			if (!formData.value.status || !ensureIn(tenantStatuses.value, formData.value.status)) {
				formData.value.status = ensureIn(tenantStatuses.value, "Active") ? "Active" : firstCode(tenantStatuses.value);
			}
		}
	})();
});

// React to selectedCountryId -> load states and reset downstream
watch(selectedCountryId, async (newVal) => {
	states.value = [];
	cities.value = [];
	selectedStateId.value = null;
	selectedCityId.value = null;
	if (newVal) {
		states.value = await classifierStore.getStates(newVal);
		// If form has a department name from pre-existing tenant, try to resolve
		if (formData.value.department) {
			const match = states.value.find((x) => (x.name || "").toLowerCase() === formData.value.department.toLowerCase());
			if (match) selectedStateId.value = match.id;
		}
	}
});

// React to selectedStateId -> load cities and reset downstream
watch(selectedStateId, async (newVal) => {
	cities.value = [];
	selectedCityId.value = null;
	if (newVal) {
		cities.value = await classifierStore.getCities(newVal);
		// If form has a city name from pre-existing tenant, try to resolve
		if (formData.value.city) {
			const match = cities.value.find((x) => (x.name || "").toLowerCase() === formData.value.city.toLowerCase());
			if (match) selectedCityId.value = match.id;
		}
	}
});
</script>
