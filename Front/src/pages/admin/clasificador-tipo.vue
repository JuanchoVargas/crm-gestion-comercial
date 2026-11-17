<script setup>
import { buildDxCustomStore } from "@/utils/dx";
import api from "@/utils/api";
import { ref, onMounted, toRaw } from "vue";
import { useClassifierTypeStore, useAuthStore } from "@/stores";
const auth = useAuthStore();
import DxValidator, { DxRequiredRule } from "devextreme-vue/validator";
import { DxTextBox, DxValidationGroup } from "devextreme-vue";
import { DxSelectBox } from "devextreme-vue/select-box";
import { DxColumn, DxScrolling, DxDataGrid, DxLoadPanel, DxPager, DxPaging, DxLookup } from "devextreme-vue/data-grid";

const grid = ref(null);
const valGroup = ref(null);
const panelDataRef = ref(null);
const panelGridRef = ref(null);

const base = {
	id: 0,
	code: "",
	name: "",
	isHierarchical: false,
	scope: 0, // 0=Global, 1=Tenant
	isActive: true,
};

const item = ref(Clone(base));
const tipos = ref([]);
let dxStore = null;
const classifierTypeStore = useClassifierTypeStore();

const scopeOptions = [
	{ value: 0, text: "Global" },
	{ value: 1, text: "Tenant" },
];

const siNo = [
	{ value: true, text: "Sí" },
	{ value: false, text: "No" },
];

const onInitialized = (o) => {
	grid.value = o.component;
};

const loadTipos = async () => {
	dxStore = buildDxCustomStore({
		endpoint: "/api/v1/admin/ClassifierTypes/dx",
		key: "id",
		extraParams: () => ({}),
	});
	tipos.value = dxStore;
};

const save = async () => {
	const res = valGroup.value.instance.validate();
	if (!res.isValid) return;
	const dto = toRaw(item.value);
	const panel = $("#data");
	panel.lock(`${dto.id === 0 ? "Creando" : "Actualizando"}, un momento por favor`, async function () {
		try {
			if (dto.id && dto.id > 0) {
				await api().put(`/api/v1/admin/ClassifierTypes/${dto.id}`, dto);
			} else {
				const r = await api().post(`/api/v1/admin/ClassifierTypes`, dto);
				if (r.data?.id) dto.id = r.data.id;
			}
			if (grid.value) grid.value.refresh();
			addCancel(() => panel.unlock());
		} catch (e) {
			console.error(e);
			panel.unlock();
		}
	});
};

const active = async (data) => {
	const isActive = !!data.isActive;
	msg.confirm({
		textCancel: "CANCELAR",
		textOk: isActive ? "DESACTIVAR" : "ACTIVAR",
		text: `¿Realmente desea ${isActive ? "desactivar" : "activar"} "${data.name}"?`,
		onConfirm: async () => {
			const panel = $("#grid");
			panel.lock(`${isActive ? "Desactivando" : "Activando"}, un momento por favor`, async function () {
				try {
					const url = `/api/v1/admin/ClassifierTypes/${data.id}/${isActive ? "deactivate" : "activate"}`;
					await api().post(url);
					if (grid.value) grid.value.refresh();
				} finally {
					panel.unlock();
				}
			});
		},
		onCancel: () => {},
	});
};

const addStart = (data) => {
	const panelGrid = $("#grid");
	const panelData = $("#data");
	panelGrid.fadeOut(function () {
		item.value = data ? Clone(data) : Clone(base);
		panelData.fadeIn(function () {});
	});
};

const addCancel = (cb) => {
	const panelGrid = $("#grid");
	const panelData = $("#data");
	panelData.fadeOut(function () {
		panelData.clear && panelData.clear();
		panelGrid.fadeIn(function () {
			item.value = Clone(base);
			valGroup.value.instance.reset();
			if (typeof cb === "function") cb();
		});
	});
};

const displayMode = "full";
const pageSizes = [5, 10, 30, 50, "all"];
const showPageSizeSelector = true;
const showInfo = true;
const showNavButtons = true;
const customizeColumns = (columns) => {};
const isCompactMode = () => displayMode === "compact";

onMounted(async () => {
	await loadTipos();
});
</script>
<template>
	<div class="container pt-2 pb-2 content">
		<div class="card data hidden" id="data">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i class="fa-solid fa-gears"></i>
					Administración &raquo; Tipos de Clasificadores &raquo; <span title="tit-action">Nuevo tipo</span>
				</span>
				<!-- <span>
						<button type="button" class="btn btn-trans" @click.prevent="addStart"><i class="fa-solid fa-square-plus"></i>NUEVO USUARIO</button>
						</span> -->
			</div>

			<DxValidationGroup ref="valGroup">
				<div class="card-body pt-3 pb-4">
					<div class="row">
						<div class="col-md-3">
							<label class="tit">Código</label>
							<DxTextBox
								id="code"
								:show-clear-button="true"
								value-change-event="keyup"
								v-model:value="item.code"
								class="form-control"
								placeholder="p.ej. country"
							>
								<DxValidator>
									<DxRequiredRule />
								</DxValidator>
							</DxTextBox>
						</div>
						<div class="col-md-5">
							<label class="tit">Nombre</label>
							<DxTextBox id="name" :show-clear-button="true" value-change-event="keyup" v-model:value="item.name" class="form-control" placeholder="Nombre">
								<DxValidator>
									<DxRequiredRule />
								</DxValidator>
							</DxTextBox>
						</div>
						<div class="col-md-2">
							<label class="tit">Jerárquico</label>
							<DxSelectBox :data-source="siNo" value-expr="value" display-expr="text" v-model:value="item.isHierarchical" class="form-control" />
						</div>
						<!-- Ámbito oculto al usuario -->
						<input type="hidden" v-model="item.scope" />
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

		<div class="card content" id="grid">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i class="fa-solid fa-gears"></i>
					Administración &raquo; Tipos de Clasificadores
				</span>
				<span v-if="auth.esSuperAdmin">
					<button type="button" class="btn btn-trans" @click.prevent="addStart()" title="Nuevo..."><i class="fa-solid fa-square-plus"></i>NUEVO</button>
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<div class="row">
					<div class="col">
						<!-- <h2 class="font-weight-normal text-7 mb-2 color-main"><strong class="font-weight-semibold">Usuarios</strong> Principal o Interna</h2> -->
						<DxDataGrid
							:customize-columns="customizeColumns"
							:data-source="tipos"
							:hover-state-enabled="true"
							:remote-operations="true"
							:row-alternation-enabled="true"
							:show-borders="false"
							:word-wrap-enabled="false"
							id="gridContainer"
							width="100%"
							@initialized="onInitialized"
						>
							<DxLoadPanel :enabled="false" />
							<DxScrolling row-rendering-mode="virtual" />
							<DxPaging :page-size="15" />
							<DxPager
								:allowed-page-sizes="pageSizes"
								:display-mode="displayMode"
								:show-info="showInfo"
								:show-navigation-buttons="showNavButtons"
								:show-page-size-selector="showPageSizeSelector"
								:visible="true"
							/>
							<DxColumn data-field="id" caption="Id" data-type="number" alignment="center" :width="90" />
							<DxColumn data-field="code" caption="Código" :width="150" />
							<DxColumn data-field="name" caption="Nombre" :width="250" :sort-index="0" sort-order="asc" />
							<DxColumn data-field="isHierarchical" caption="Jerárquico" :width="120" alignment="center">
								<DxLookup :data-source="siNo" value-expr="value" display-expr="text" />
							</DxColumn>
							<!-- Columna Ámbito oculta -->
							<DxColumn data-field="isActive" caption="Activo" :width="100" alignment="center">
								<DxLookup :data-source="siNo" value-expr="value" display-expr="text" />
							</DxColumn>
							<DxColumn v-if="auth.esSuperAdmin" :width="100" alignment="center" cell-template="tpl" name="cmds" :fixed="true" fixed-position="right" />
							<template #tpl="{ data }">
								<span class="cmds">
									<a title="Modificar..." class="cmd-item color-main-600 me-2" @click.prevent="addStart(data.data)" href="#">
										<i class="fa-solid fa-pen-to-square fa-lg"></i>
									</a>
									<a v-if="data.data.isActive" title="Desactivar..." class="cmd-item color-main-600" @click.prevent="active(data.data)" href="#">
										<i class="fa-regular fa-square-minus fa-lg"></i>
									</a>
									<a v-else title="Activar..." class="cmd-item color-main-600" @click.prevent="active(data.data)" href="#">
										<i class="fa-regular fa-square-check fa-lg"></i>
									</a>
								</span>
							</template>
						</DxDataGrid>
					</div>
				</div>
			</div>
		</div>

		<div class="card mt-4" v-if="$conf.debug">
			<div class="card-body"><span class="font-weight-semibold">item:</span> {{ item }}</div>
		</div>
	</div>
</template>
