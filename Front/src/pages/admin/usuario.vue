<script setup>
import api from "@/utils/api";
import { buildDxCustomStore } from "@/utils/dx";
import сBox from "devextreme/ui/check_box";
import { ref, toRaw, onMounted } from "vue";
import { useAuthStore } from "@/stores";
import { useTenantStore } from "@/stores/modules/_tenant";
import { DxSelectBox, DxTextBox, DxNumberBox, DxValidationGroup } from "devextreme-vue";
import DxValidator, { DxAsyncRule, DxRequiredRule, DxCustomRule, DxEmailRule, DxCompareRule, DxStringLengthRule } from "devextreme-vue/validator";
import {
	DxColumn,
	DxColumnChooser,
	DxColumnFixing,
	DxDataGrid,
	DxEditing,
	DxExport,
	DxRemoteOperations,
	DxFilterRow,
	DxSelection,
	DxGrouping,
	DxGroupItem,
	DxGroupPanel,
	DxLoadPanel,
	DxLookup,
	DxPager,
	DxPaging,
	DxScrolling,
	DxSearchPanel,
	DxSorting,
	DxStateStoring,
	DxSummary,
} from "devextreme-vue/data-grid";
import { confirmAction } from "@/utils/confirm";
import { useUsuarioStore } from "@/stores/modules/_usuario";
const g = window._config.general; // Configuraciones generales
const authStore = useAuthStore();
const tenantStore = useTenantStore();
const usuarioStore = useUsuarioStore();

// Separador para logs y config básica
const _sep = "--------------------------------";
const pwdMinLength = ref(8);
const editando = ref(false);
const esExterno = ref(false);

// Catálogos/Lookups (rellenados externamente)
const entidades = ref([]);
const territoriales = ref([]);
const dependencias = ref([]);
const convenios = ref([]);
const tiposDocumento = ref([]);

// Selección en la grilla
const selectionMode = "multiple";

// Modelo de usuario (mantener solo campos que usa el backend + roleId)
// Backend User: Id (string), TenantId (string), FirstName, LastName, IsActive, CreatedAt, LastLoginAt
// Además se usa Email, EmailConfirmed, PhoneNumber y roleId en los endpoints de administración
const item = ref({
	id: "",
	tenantId: null,
	roleId: null,
	email: null,
	firstName: null,
	lastName: null,
	phoneNumber: null,
	address: null,
	password: null,
	password1: null,
	isActive: true,
});

const item_copy = Clone(item.value);
const valGroup = ref(null);
let panelData = null;
let panelGrid = null;
const roles = ref([]);

// Botón de eliminar (clase CSS condicionada)
const getRemoveClass = (item) => {
	let cls = "cmd-item color-main-600";
	if (authStore.esAdmin) return cls;
	if (item.cursosInscritos > 0) cls += " disabled";
	return cls;
};

// Origen de datos para el DataGrid
const dxStore = buildDxCustomStore({
	endpoint: "/api/v1/usuario/todos/dx",
	key: "id",
	extraParams: (loadOptions) => ({
		activeOnly: false,
		search: loadOptions.searchValue,
	}),
	onLoading: () => {
		$("#grid").lock("Cargando");
	},
	onLoaded: () => {
		$("#data,#grid").unlock();
	},
});

const customizeColumns = () => {
	// columns[0].width = 70;
};

const passwordComparison = () => {
	if (item.value.password) return item.value.password;
	return null;
};

const emailRule = (e) => {
	if (item.value.companyId !== g.entidad_sso_id) return true;
	return e.value.toLowerCase().contains("@empresa.example.com");
};

let grid = null;
const onInitialized = (o) => {
	grid = o.component;
	console.log("grid =>", grid);
};

const passwordRule = (e) => {
	// Actualizando usuario (id en backend es string, truthy cuando existe)
	if (item.value.id) {
		let i = toRaw(item.value);
		let pwd = i.password;
		if (typeof pwd !== "undefined" && pwd !== null) {
			if (pwd.length > 0) {
				if (e.value && e.value.length < pwdMinLength.value) {
					e.rule.message = `Debe tener más de ${pwdMinLength.value} caracteres`;
					return false;
				}
				return true;
			} else {
				return true;
			}
		} else {
			return true;
		}
	} else {
		// Creando nuevo usuario
		if (e.value == null || e.value.length <= 0) {
			e.rule.message = "La contraseña es requerida";
			return false;
		}
		if (e.value && e.value.length < pwdMinLength.value) {
			e.rule.message = `Debe tener más de ${pwdMinLength.value} caracteres`;
			return false;
		}
		return true;
	}
};

const save = async () => {
	let result = valGroup.value.instance.validate();
	if (result.isValid) {
		panelData.lock(`${!item.value.id ? "Creando" : "Actualizando"} usuario`, async function () {
			try {
				let dto = toRaw(item.value);
				if (!dto.hasOwnProperty("password")) dto["password"] = null;
				await usuarioStore.saveUser(dto);
				addCancel(function () {
					panelData.unlock();
					grid.refresh();
				});
			} catch (err) {
				panelData.unlock();
				const errMsg = err.response?.data?.message || err.message || "Error al guardar el usuario.";
				if (window.msg && window.msg.error) {
					window.msg.error("Error", errMsg);
				} else {
					console.error("Error guardando usuario:", errMsg);
				}
			}
		});
	}
};

const programaNombre = (item) => {
	if (item != null) {
		console.log("item =>", item);
		// cursoNombre.value = item.codigo + ' - ' + item.programaNombre;
		return item.codigo + " " + item.programaNombre;
		// return cursoNombre.value;
	}
};

const onRowClick = (e) => {
	/*
		const keys = e.component.getSelectedRowKeys();
		const index = keys.indexOf(e.key);
		if (index > -1) {
			keys.splice(index, 1);
		} else {
			keys.push(e.key);
		}
		e.component.selectRows(keys);
		*/
};

const itemSelected = async (e) => {
	console.log(_sep);
	console.log("itemSelected");
	console.log("e =>", e);
	let id = $(e.element).attr("id");
	console.log("id =>", id);
	let v = e.value;
	// let v = e.value ? e.value : e.event ? e.event.target.value : null;
	console.log("v =>", v);
	if (v !== null && v !== undefined) {
		if (id == "companyId") {
			esExterno.value = v != g.entidad_sso_id;
			if (!editando.value) item.value.email = v != g.entidad_sso_id ? null : "@empresa.example.com";
		}
	} else {
		// no-op
	}
};

const active = async (data) => {
	try {
		let warning = !data.isActive ? "\nNota: El usuario deberá confirmar el correo electrónico para ingresar." : "";
		const ok = await confirmAction(`¿Realmente desea ${data.isActive ? "desactivar" : "activar"} al usuario \"${data.name}\"?${warning}`);
		if (!ok) return;
		panelGrid = $("#grid");
		panelGrid.lock(`${data.isActive ? "Desactivando" : "Activando"} usuario, un momento por favor`, async function () {
			await usuarioStore.toggleActive(data).finally(() => {
				panelGrid.unlock();
				grid.refresh();
			});
		});
	} catch (e) {
		console.error("Error activando/desactivando usuario", e);
	}
};

const addStart = (data) => {
	console.clear();
	panelData = $("#data");
	panelGrid = $("#grid");
	console.log("data =>", data);
	panelGrid.fadeOut("slow", function () {
		console.log(typeof data);
		if (typeof data !== "undefined") {
			// Editando
			editando.value = true;
			emailTmp = data.email;
			documentTmp = data.documentNumber;
			item.value = Clone(data);
			// Defensive extraction of role name from different possible shapes
			let r = null;
			if (Array.isArray(data.roles) && data.roles.length > 0) r = data.roles[0];
			else if (Array.isArray(data.Roles) && data.Roles.length > 0) r = data.Roles[0];
			else if (typeof data.role === "string") r = data.role;
			else if (typeof data.Role === "string") r = data.Role;
			// Normalize roles array from authStore (it might be a ref from useLocalStorage)
			let authRoles = [];
			try {
				if (Array.isArray(authStore.roles)) authRoles = authStore.roles;
				else if (authStore.roles && Array.isArray(authStore.roles.value)) authRoles = authStore.roles.value;
			} catch (e) {
				console.warn("Could not read authStore.roles directly, defaulting to empty array", e);
			}
			const found = authRoles.find((x) => (x.name || "").toLowerCase() === (r || "").toLowerCase());
			console.log("r =>", r);
			console.log("found =>", found);
			if (found) item.value.roleId = found.id;
		} else {
			// Nuevo
			editando.value = false;
			item.value = Clone(item_copy);
			item.value.tenantId = authStore.user.tenantId;
		}
		panelData.fadeIn("slow", function () {
			console.log("item =>", item.value);
		});
	});
};

const addCancel = (cb) => {
	// console.clear();
	console.log("CANCEL!");
	panelData.fadeOut("slow", function () {
		panelData.clear();
		panelGrid.fadeIn("slow", function () {
			item.value = Clone(item_copy);
			console.log("item =>", item);
			valGroup.value.instance.reset();
			if (typeof cb === "function") cb();
		});
	});
};

// listarEventos/cerrarEventos removed with certificados component
let emailTmp = null;
const checkEmail = async (params) => {
	console.log("=============================");
	console.log("checkEmail");
	let e = params.value;
	if (e == "grupos@example.com" || (editando.value == true && emailTmp == e)) return true;
	console.log("e =>", e);
	console.log("emailTmp =>", emailTmp);
	console.log("item =>", toRaw(item.value));
	if (e !== emailTmp) {
		// Normalizar comparación usando el email actual del modelo
		let current = item.value && item.value.email ? item.value.email.trim().toLowerCase() : null;
		console.log("current =>", current);
		if (e == current) return true;
		let usr = await authStore.porEmail(e);
		console.log("usr =>", usr);
		let notExists = typeof usr.firstName === "undefined";
		if (notExists) emailTmp = e;
		return notExists;
	}
	return true;
};

let documentTmp = null;
const checkDocument = async (params) => {
	let e = params.value;
	if (editando.value == true && documentTmp == e) return true;
	console.log(_sep);
	if (e !== documentTmp) {
		let current = item.value.documentNumber;
		let currentDocumentType = typeof item.value.documentTypeId != "undefined" ? item.value.documentTypeId : 86;
		console.log("current =>", current);
		if (e == current) return true;
		let usr = await authStore.porDocumento({ id: currentDocumentType, nombre: e.toString() });
		console.log("usr =>", usr);
		// Backend responses may use different property names; check both
		let notExists = typeof usr?.documentNumber === "undefined" && typeof usr?.documentoNumero === "undefined";
		if (notExists) documentTmp = e;
		return notExists;
	}
	return true;
};

const remove = (data) => {
	console.log("data =>", data);
	var ms = `¿Realmente desea eliminar al usuario<br><span class="font-weight-semibold">"${data.name}"</span>?`;
	ms += `<span class="font-weight-semibold font-size-sm d-block mt-2 color-red">¡Eliminará toda la información asociada incluyendo el perfil<br>de usuario como también los cursos inscritos y certificados!</span>`;
	msg.confirm({
		title: "¡Atención!",
		textCancel: "CANCELAR",
		textOk: "ELIMINAR",
		text: ms,
		onConfirm: () => {
			$("#grid").lock(`Eliminando usuario,<br>un momento por favor`, async function (params) {
				await authStore
					.eliminarUsuario(data.email)
					.catch((error) => {
						console.error("ERROR!", error);
						var text = error.response.data.message;
						msg.error("¡Error en la operación!", text);
					})
					.then((response) => {
						console.log("response =>", response);
						setTimeout(function () {
							msg.success(
								"¡Usuario eliminado!",
								`El usuario <span class="font-weight-semibold">"${data.name}"</span>, fue eliminado de manera exitosa.</span>`,
								function () {
									grid.refresh();
								}
							);
						}, 1000);
					});
			});
		},
		onCancel: () => {},
	});
};

const gridReset = () => {
	console.clear();
	console.log("gridReset!");
	console.log("grid =>", grid);
	grid.state(null);
	// grid.value.instance.state(null);
	// dataGridRef.value!.instance!.clearGrouping();
};
// 202409060056: https://supportcenter.devexpress.com/ticket/details/t497347/datagrid-how-to-disable-or-hide-selection-check-boxes-for-specific-rows
const onCellPrepared = (e) => {
	if (e.rowType === "data" && e.column.command === "select") {
		let data = e.row.data;
		console.log("onCellPrepared =>", data);
		if (data && !data.isActive) {
			console.log("cellElement =>", e.cellElement);
			e.cellElement.classList.add("disabled");
			var el = e.cellElement.getElementsByClassName("dx-select-checkbox")[0];
			// el.classList.add("hidden");
			var instance = сBox.getInstance(el);
			instance.option("disabled", true);
			// e.cellElement.off();
		}
	}
};

const onEditorPreparing = (e) => {
	// if (e.type !== "selection") return;
	// console.log("onEditorPreparing =>", e);
	if (e.parentType === "dataRow" && e.row) {
		let data = e.row.data;
		if (data && !data.isActive) {
			console.log("data =>", e.row.data);
			e.editorOptions.disabled = true;
		}
	}
	//
	/*
		if (e.parentType === "headerRow") {
			const dataGrid = e.component;
			e.editorOptions.value = isSelectAll(dataGrid);
			e.editorOptions.onInitialized = (e) => {
				if (e.component) selectAllCheckBox = e.component;
			};
			e.editorOptions.onValueChanged = (e) => {
				if (!e.event) {
					if (e.previousValue && !checkBoxUpdating) {
						e.component.option("value", e.previousValue);
					}
					return;
				}
				if (isSelectAll(dataGrid) === e.value) {
					return;
				}
				e.value ? dataGrid.selectAll() : dataGrid.deselectAll();
				e.event.preventDefault();
			};
		}
		*/
};
// Course association UI removed
const contentReady = (e) => {
	console.log(_sep);
	console.log("contentReady =>", e);
	// Determina si la grilla está filtrada
	var filtered = e.component.getCombinedFilter();
	console.log("filtered =>", filtered);
	// Determina si la grilla está agrupada
	let cols = e.component.getVisibleColumns();
	let grp = cols.filter((o) => o.groupIndex !== undefined).length;
	if (grp > 0 || filtered) {
		$("#btn-clear").fadeIn();
	} else {
		$("#btn-clear").fadeOut();
	}
};

// Requerido por el DataGrid pero no hacemos nada especial
const onSelectionChanged = () => {};
onMounted(async () => {
	await authStore.fetchRoles();
	console.debug("usuario.vue: authStore.roles after fetch =>", authStore.roles);
	// H7 (Bloque 7, 2026-09-18): la lista de tenants solo la usa la UI de SuperAdmin (selector
	// "Cliente" y columna "Tenant"). Para Admin no se pide: /admin/tenants está fuera del piloto
	// (403) y rompía la pantalla con un diálogo de error y un AxiosError sin capturar.
	if (authStore.esSuperAdmin) {
		try {
			await tenantStore.fetchTenants();
		} catch (e) {
			console.warn("usuario.vue: no se pudo cargar la lista de tenants", e?.response?.status || e);
		}
	}
	panelData = $("#data");
	panelGrid = $("#grid");
});
</script>

<template>
	<div class="container pt-2 pb-2 content">
		<div class="card data hidden" id="data">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i class="fa-solid fa-gears"></i>
					Administración &raquo; Usuarios &raquo;
					<span title="tit-action">Nuevo usuario</span>
				</span>
			</div>

			<DxValidationGroup ref="valGroup">
				<div class="card-body pt-3 pb-4">
					<span v-if="$env == 'development'">
						Editando: {{ editando }}<br />
						roles: {{ authStore.roles }}<br />
						item: {{ item }}<br />
						<!-- user: {{ authStore.user }}<br /> -->
						<hr />
					</span>
					<div class="row">
						<div class="col-md-3 mb-3" v-if="authStore.esSuperAdmin">
							<label class="tit">Cliente</label>
							<DxSelectBox
								id="tenantId"
								:data-source="tenantStore.tenants"
								:grouped="false"
								:min-search-length="3"
								:search-enabled="true"
								:show-clear-button="true"
								:show-data-before-search="true"
								v-model="item.tenantId"
								class="form-control"
								display-expr="businessName"
								placeholder="Elija un cliente"
								value-expr="id"
							>
								<DxValidator>
									<DxStringLengthRule :min="3" message="El cliente es requerido" />
								</DxValidator>
							</DxSelectBox>
						</div>

						<div class="col-md-3 mb-3">
							<label class="tit">Rol</label>
							<DxSelectBox
								id="roleId"
								:data-source="
									(Array.isArray(authStore.roles) ? authStore.roles : (authStore.roles && authStore.roles.value) || []).filter(
										(r) => authStore.esSuperAdmin || (r.name || '').toLowerCase() !== 'superadmin'
									)
								"
								:grouped="false"
								:min-search-length="3"
								:search-enabled="true"
								:show-clear-button="true"
								:show-data-before-search="true"
								v-model="item.roleId"
								class="form-control"
								display-expr="description"
								placeholder="Rol"
								value-expr="id"
								@value-changed="itemSelected"
							>
								<DxValidator>
									<DxRequiredRule message="El rol es requerido" />
								</DxValidator>
							</DxSelectBox>
						</div>

						<div class="col-md-3 mb-3">
							<label class="tit">Nombre(s)</label>
							<DxTextBox
								id="firstName"
								value-change-event="keyup"
								:show-clear-button="true"
								v-model="item.firstName"
								class="form-control"
								placeholder="Nombre(s)"
								@focus-out="
									$capitalizeAll($event);
									itemSelected($event);
								"
							>
								<DxValidator>
									<DxRequiredRule message="El nombre es requerido" />
								</DxValidator>
							</DxTextBox>
						</div>

						<div class="col-md-3 mb-3">
							<label class="tit">Apellido(s)</label>
							<DxTextBox
								id="lastName"
								value-change-event="keyup"
								:show-clear-button="true"
								v-model="item.lastName"
								class="form-control"
								placeholder="Apellido(s)"
								@focus-out="
									$capitalizeAll($event);
									itemSelected($event);
								"
							>
								<DxValidator>
									<DxRequiredRule message="El apellido es requerido" />
								</DxValidator>
							</DxTextBox>
						</div>

						<div :class="`col-md-${authStore.esSuperAdmin ? '4' : '3'} mb-3`">
							<label class="tit">Correo electrónico</label>
							<DxTextBox
								id="email"
								value-change-event="keyup"
								:show-clear-button="true"
								v-model="item.email"
								class="form-control"
								placeholder="Correo electrónico"
								@focus-out="
									$lowerCase($event);
									itemSelected($event);
								"
							>
								<DxValidator>
									<DxEmailRule message="Correo inválido" />
									<DxRequiredRule />
									<DxCustomRule :validationCallback="emailRule" message="El correo debe ser del dominio corporativo (@empresa.example.com)" />
									<DxAsyncRule :validation-callback="checkEmail" message="El correo ya se encuentra registrado" />
								</DxValidator>
							</DxTextBox>
						</div>

						<div class="col mb-3">
							<label class="tit">Celular</label>
							<DxTextBox
								id="phoneNumber"
								value-change-event="keyup"
								:show-clear-button="true"
								v-model="item.phoneNumber"
								class="form-control"
								placeholder="Celular"
								mask="+57 000 000 0000"
							/>
						</div>

						<div class="col">
							<label class="tit" id="pwd">Contraseña</label>
							<DxTextBox
								id="password"
								mode="password"
								value-change-event="keyup"
								:show-clear-button="true"
								v-model="item.password"
								class="form-control"
								placeholder="Contraseña"
							>
								<DxValidator>
									<DxCustomRule :validationCallback="passwordRule" />
								</DxValidator>
							</DxTextBox>
						</div>

						<div class="col">
							<label class="tit">Confirmar contraseña</label>
							<DxTextBox
								id="password1"
								mode="password"
								value-change-event="keyup"
								:show-clear-button="true"
								v-model="item.password1"
								class="form-control"
								placeholder="Confirmar contraseña"
							>
								<DxValidator>
									<DxCompareRule :comparison-target="passwordComparison" message="Las contraseñas no coinciden" />
								</DxValidator>
							</DxTextBox>
						</div>

						<div class="col col-md-1 mb-3">
							<label class="tit">Activo</label>
							<DxSelectBox
								id="isActive"
								:data-source="[
									{ value: true, text: 'SI' },
									{ value: false, text: 'NO' },
								]"
								display-expr="text"
								value-expr="value"
								v-model="item.isActive"
								class="form-control"
							/>
						</div>
					</div>
				</div>
			</DxValidationGroup>

			<div class="card-footer">
				<div class="d-flex justify-content-between align-items-center">
					<a class="btn btn-gray" @click.prevent="addCancel"><i class="fa-solid fa-circle-xmark"></i>&nbsp;&nbsp;CANCELAR</a>
					<a class="btn btn-main" @click.prevent="save">GUARDAR&nbsp;&nbsp;<i class="fa-solid fa-floppy-disk"></i></a>
				</div>
			</div>
		</div>

		<div class="card content mh3" id="grid">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i class="fa-solid fa-gears"></i>
					Administración &raquo; Usuarios
				</span>
				<span>
					<a href="#" id="btn-clear" @click.prevent="gridReset" class="btn btn-trans me-4 hidden" title="Limpiar agrupaciones y filtros..."
						><i class="fa-solid fa-arrows-rotate me-2"></i>LIMPIAR AGRUPACIONES Y FILTROS</a
					>
					<button v-if="authStore.esAdmin" id="btn-add-user" type="button" class="btn btn-trans" @click.prevent="addStart()" title="Nuevo usuario...">
						<i class="fa-solid fa-square-plus"></i>NUEVO USUARIO
					</button>
				</span>
			</div>

			<div class="card-body pt-3 pb-4">
				<div class="row" id="tr-data">
					<div class="col">
						<DxDataGrid
							witdh="100%"
							:customize-columns="customizeColumns"
							:data-source="dxStore"
							@selection-changed="onSelectionChanged"
							@cell-prepared="onCellPrepared"
							@editor-preparing="onEditorPreparing"
							@row-click="onRowClick"
							:allow-column-reordering="true"
							:hover-state-enabled="true"
							:remote-operations="true"
							@content-ready="contentReady"
							:row-alternation-enabled="true"
							:show-borders="false"
							:word-wrap-enabled="true"
							id="gridContainer"
							@initialized="onInitialized"
						>
							<DxColumnFixing :enabled="false" />
							<!-- <DxRemoteOperations :paging="true" /> -->
							<!-- <DxSelection :allow-select-all="false" select-all-mode="page" show-check-boxes-mode="always" :mode="selectionMode" /> -->
							<DxColumnChooser :enabled="false" mode="dragAndDrop" title="Columnas" />
							<DxStateStoring :enabled="true" type="localStorage" storage-key="gridUsuarios" />
							<DxEditing :allow-updating="false" :allow-deleting="false" :allow-adding="false" mode="cell" />
							<DxExport :enabled="false" />
							<DxGrouping :auto-expand-all="false" />
							<DxGroupPanel :visible="true" :allow-sorting="true" :allow-column-dragging="true" />
							<DxLoadPanel :enabled="false" />
							<DxScrolling row-rendering-mode="virtual" />
							<DxSearchPanel :visible="false" :highlight-case-sensitive="false" />
							<DxSorting mode="single" /><!-- single, multiple, none" -->
							<DxSummary>
								<DxGroupItem summary-type="count" column="group_type_name" display-format="{0} usuarios" />
							</DxSummary>
							<DxPaging :page-size="15" />
							<DxPager
								:visible="true"
								:allow-sorting="true"
								:show-info="true"
								:show-page-size-selector="true"
								:show-navigation-buttons="true"
								:allowed-page-sizes="[15, 30, 50]"
								info-text="{2} usuarios (página {0} de {1})"
							/>

							<DxColumn
								data-field="id"
								caption="Id"
								width="70"
								alignment="center"
								:fixed="true"
								fixed-position="left"
								:sort-index="0"
								sort-order="desc"
								:visible="false"
							/>
							<DxColumn data-field="name" caption="Nombre" :fixed="true" fixed-position="left" />
							<DxColumn data-field="roleId" caption="Rol" :allow-filtering="true">
								<DxLookup
									:data-source="Array.isArray(authStore.roles) ? authStore.roles : (authStore.roles && authStore.roles.value) || []"
									value-expr="id"
									display-expr="description"
								/>
							</DxColumn>
							<DxColumn data-field="email" caption="Correo (usuario)" />
							<DxColumn v-if="authStore.esSuperAdmin" data-field="tenantId" caption="Tenant" width="160" :allow-filtering="true">
								<DxLookup :data-source="tenantStore.tenants" value-expr="id" display-expr="code" />
							</DxColumn>
							<DxColumn width="120" data-field="isActive" caption="Activo" alignment="center" cell-template="tpl1">
								<DxLookup :data-source="$si_no" value-expr="value" display-expr="name" />
							</DxColumn>
							<template #tpl1="{ data }">
								<span v-if="data.data.isActive">SI</span>
								<span v-else>NO</span>
							</template>
							<DxColumn
								:width="authStore.esAdmin ? 120 : 50"
								alignment="center"
								cell-template="tpl"
								caption=""
								name="cmds"
								:fixed="true"
								fixed-position="right"
							/>
							<template #tpl="{ data }">
								<span class="cmds">
									<a v-if="authStore.esAdmin" title="Modificar..." class="cmd-item color-main-600 me-2" @click.prevent="addStart(data.data)" href="#">
										<i class="fa-solid fa-pen-to-square"></i>
									</a>
									<a
										v-if="authStore.esAdmin && data.data.isActive"
										title="Desactivar..."
										class="cmd-item color-main-600 me-2"
										@click.prevent="active(data.data, false)"
										href="#"
									>
										<i class="fa-regular fa-square-check"></i>
									</a>
									<a
										v-if="authStore.esAdmin && !data.data.isActive"
										title="Activar..."
										class="cmd-item color-main-600 me-2"
										@click.prevent="active(data.data, true)"
										href="#"
									>
										<i class="fa-regular fa-square-minus"></i>
									</a>
									<a title="Eliminar..." :class="getRemoveClass(data.data)" @click.prevent="remove(data.data)" href="#">
										<i class="fa-regular fa-trash-can"></i>
									</a>
								</span>
							</template>
						</DxDataGrid>
					</div>
				</div>
			</div>
		</div>

		<div class="card mt-4" v-if="$conf.debug">
			<div class="card-body">
				<span class="font-weight-semibold">item:</span> {{ item }}<br /><span class="font-weight-semibold">item_copy:</span>
				{{ item_copy }}
			</div>
		</div>
	</div>
</template>
