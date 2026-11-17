<script setup>
import api from "@/utils/api";
import { ref, onMounted, toRaw, watch } from "vue";
import { useRouter, useRoute } from "vue-router";
import { buildDxCustomStore } from "@/utils/dx";
import { useClassifierStore, useClassifierTypeStore } from "@/stores";
import { getTypes, getClassifiersByTypeName, clearClassifierCache } from "@/utils/classifierCache";
import DxValidator, { DxRequiredRule } from "devextreme-vue/validator";
import { DxTextBox, DxList, DxNumberBox, DxTextArea, DxValidationGroup } from "devextreme-vue";
import {
	DxColumn,
	DxColumnChooser,
	DxExport,
	DxScrolling,
	DxDataGrid,
	DxGrouping,
	DxGroupItem,
	DxGroupPanel,
	DxLoadPanel,
	DxLookup,
	DxPager,
	DxFilterRow,
	DxPaging,
	DxSearchPanel,
	DxSorting,
	DxSummary,
} from "devextreme-vue/data-grid";
// Legacy store removed; using modern store + cache helper
const classifierStore = useClassifierStore();
const classifierTypeStore = useClassifierTypeStore();
const route = useRoute();
const router = useRouter();
let titAccion = ref("Crear"),
	tipos = null,
	mostrarId = ref(true),
	mostrarPadre = ref(false),
	permitirAgrupar = ref(false),
	clasificacion = ref("departamento"),
	tipoId = route.params.id,
	path = `/api/v1/admin/Classifiers/dx?typeId=${tipoId}`,
	grid = null,
	valGroup = ref(null),
	padres = ref([]),
	base = {
		id: 0,
		tipoId: tipoId,
		padreId: 0,
		nombre: null,
		activo: true,
		descripcion: null,
		orden: 0,
	},
	panelData = null,
	panelGrid = null,
	descriptionColumnName = ref("Descripción"),
	item = ref(Clone(base)),
	dxStore = ref(null),
	onInitialized = (o) => {
		// console.log("onInitialized =>", o);
		grid = o.component;
		// console.log("grid =>", grid);
		// let ds = grid.getDataSource();
		// console.log("ds =>", ds);
	},
	onReady = (o) => {
		// console.log("onReady =>", o);
		// grid = o.component;
		// console.log("grid =>", grid);
		// let ds = grid.getDataSource();
		// console.log("ds =>", ds);
		// if (panelGrid != null) panelGrid.unlock();
	},
	editorPreparing = (o) => {
		// console.clear();
		// console.log("editorPeparing =>", o);
		// grid = o.component;
		// console.log("grid =>", grid);
		// let ds = grid.getDataSource();
		// console.log("ds =>", ds);
		// if (panelGrid != null) panelGrid.unlock();
	},
	save = () => {
		let res = valGroup.value.instance.validate();
		console.clear();
		console.log("res =>", res);
		if (res.isValid) {
			let msg = `${item.id == 0 ? "Creando" : "Actualizando"}, un momento por favor`;
			// panelGrid.lock();
			panelData.lock(msg, async function (params) {
				console.log("ITEM =>", item.value);
				let dto = toRaw(item.value);
				console.log("dto =>", dto);
				try {
					// Build admin upsert payload
					const typeMeta = (tipos || []).find((t) => t.id == dto.tipoId);
					const payload = {
						typeCode: typeMeta ? typeMeta.codigo : null,
						name: dto.nombre?.trim() || "",
						code: dto.codigo?.trim() || null,
						parentId: dto.padreId ? dto.padreId : null,
						isActive: dto.activo,
						sortOrder: dto.orden || 0,
						description: dto.descripcion?.trim() || null,
					};
					if (!payload.typeCode) throw new Error("No se encontró el typeCode para el tipoId=" + dto.tipoId);

					if (dto.id === 0) {
						// Create
						await api().post("/api/v1/admin/Classifiers", payload);
					} else {
						// Update
						await api().put(`/api/v1/admin/Classifiers/${dto.id}`, payload);
					}
					clearClassifierCache();
				} catch (err) {
					console.error("Error guardando clasificador", err);
				} finally {
					addCancel(function () {
						panelData.unlock();
						grid.refresh();
					});
				}

				// 	},
				// 	true
				// );
			});
		}
	},
	active = (data, state) => {
		// console.clear();
		console.log("data =>", data);
		msg.confirm({
			// title: "otro",
			textCancel: "CANCELAR",
			textOk: data.activo ? "DESACTIVAR" : "ACTIVAR",
			text: `¿Realmente desea ${data.activo ? "desactivar" : "activar"} "${data.nombre}"?`,
			onConfirm: () => {
				panelGrid.lock(`${data.activo ? "Desactivando" : "Activando"}, un momento por favor`, async function (params) {
					try {
						if (data.activo) {
							await api().post(`/api/v1/admin/Classifiers/${data.id}/deactivate`);
						} else {
							await api().post(`/api/v1/admin/Classifiers/${data.id}/activate`);
						}
						data.activo = !data.activo; // local optimistic toggle
						clearClassifierCache();
					} catch (e) {
						console.error("Error cambiando estado", e);
					} finally {
						addCancel(function () {
							grid.refresh();
						});
					}
				});
			},
			onCancel: () => {},
		});
	},
	addStart = (data) => {
		// console.clear();
		console.log("data =>", data);
		panelGrid.fadeOut(function () {
			if (typeof data !== "undefined") {
				titAccion.value = "Editar";
				const clone = Clone(data);
				// Map grid row (sortOrder) to form (orden)
				if (clone.sortOrder != null && clone.orden == null) clone.orden = clone.sortOrder;
				item.value = clone;
			} else {
				titAccion.value = "Crear";
				item.value = Clone(base);
			}
			panelData.fadeIn(function () {});
		});
	},
	addCancel = (cb) => {
		// console.clear();
		// // console.log("data =>", );
		// panelData.hide();
		// panelGrid.show();
		panelData.fadeOut(function () {
			panelData.clear();
			panelGrid.fadeIn(function () {
				item.value = Clone(base);
				valGroup.value.instance.reset();
				if (typeof cb === "function") cb();
			});
		});
	},
	displayMode = "full",
	pageSizes = [15, 30, 50, "all"],
	showPageSizeSelector = true,
	showInfo = true,
	showNavButtons = true,
	customizeColumns = (columns) => {
		// console.log("customizeColumns!");
		// columns[0].width = 70;
	},
	isCompactMode = () => {
		return this.displayMode === "compact";
	},
	getData = () => {
		dxStore.value = buildDxCustomStore({
			endpoint: "/api/v1/admin/Classifiers/dx",
			key: "id",
			extraParams: () => ({ typeId: tipoId }),
			onLoading: () => {
				if (panelGrid) panelGrid.lock("Cargando");
			},
			onLoaded: () => {
				if (tipos && tipos.length) {
					const cl = tipos.filter((o) => o.id == tipoId)[0];
					if (cl) clasificacion.value = cl.nombre;
				}
				mostrarPadre.value = tipoId == "2";
				permitirAgrupar.value = tipoId == "2";
				descriptionColumnName.value = tipoId == "1" || tipoId == "2" ? "DIVIPOLA" : "Descripción";
				if (panelGrid) panelGrid.unlock();
			},
		});
	};

watch(
	() => route.params.id,
	(newId, oldId) => {
		// console.clear();
		console.log("newId, oldId =>", newId, oldId);
		tipoId = route.params.id;
		console.log("tipoId =>", tipoId);
		console.log("route.params.id =>", route.params.id);
		path = `/api/v1/admin/Classifiers/dx?typeId=${tipoId}`;
		console.log("path =>", path);
		// dxStore.endPoint = path;
		// let ds = grid.getDataSource();
		// console.log("ds =>", ds);
		// dxStore.load();
		// grid.refresh();
		getData();
		console.log("dxStore =>", dxStore);
	}
);

onMounted(async () => {
	// console.clear();
	console.log("Clasificador mounted");
	panelData = $("#data");
	panelGrid = $("#grid");
	// console.clear();
	console.log(_sep);
	panelGrid.lock("Cargando");
	tipoId = route.params.id;
	tipos = await getTypes();
	padres = await getClassifiersByTypeName("departamento");
	console.log("tipos =>", tipos);
	getData();
});
</script>
<template>
	<div class="container pt-2 pb-2 content">
		<div class="card data hidden" id="data">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i class="fa-solid fa-gears"></i>
					Administración &raquo; {{ clasificacion }} &raquo;
					<span title="tit-action">{{ titAccion }}</span>
				</span>
				<!-- <span>
						<button type="button" class="btn btn-trans" @click.prevent="addStart"><i class="fa-solid fa-square-plus"></i>NUEVO USUARIO</button>
						</span> -->
			</div>

			<DxValidationGroup ref="valGroup">
				<div class="card-body pt-2 pb-4">
					<div class="row">
						<div class="col-md-10 pb-2">
							<label class="tit">Nombre</label>
							<!-- <input class="form-control" type="text" placeholder="Nombre" id="nombre" name="nombre" v-model="item.nombre" /> -->
							<DxTextBox id="nombre" :show-clear-button="true" value-change-event="keyup" v-model:value="item.nombre" class="form-control" placeholder="Nombre">
								<DxValidator>
									<DxRequiredRule />
								</DxValidator>
							</DxTextBox>
						</div>
						<div class="col-md-2 pb-2">
							<label class="tit">Orden</label>
							<!-- <input class="form-control" type="text" placeholder="Nombre" id="nombre" name="nombre" v-model="item.nombre" /> -->
							<DxNumberBox
								id="orden"
								:show-clear-button="true"
								value-change-event="keyup"
								v-model:value="item.orden"
								:show-spin-buttons="true"
								:step="1"
								:min="0"
								class="form-control"
								placeholder="Orden"
							>
								<DxValidator>
									<DxRequiredRule />
								</DxValidator>
							</DxNumberBox>
						</div>
						<div class="col-md-12 pb-2">
							<label class="tit">{{ descriptionColumnName }}</label>
							<!-- <input class="form-control" type="text" placeholder="Descripción" id="descripcion" name="descripcion" v-model="item.descripcion" nonrequired /> -->
							<DxTextArea
								id="descripcion"
								:show-clear-button="true"
								value-change-event="keyup"
								:height="140"
								v-model:value="item.descripcion"
								class="form-control"
								placeholder="Descripción"
							>
								<DxValidator>
									<DxRequiredRule />
								</DxValidator>
							</DxTextArea>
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

		<div class="card content" id="grid">
			<div class="card-header main d-flex justify-content-between">
				<span>
					<i class="fa-solid fa-gears"></i>
					Administración &raquo; {{ clasificacion }}
				</span>
				<span>
					<button type="button" class="btn btn-trans" @click.prevent="addStart()" title="Nuevo..."><i class="fa-solid fa-square-plus"></i>NUEVO</button>
				</span>
			</div>
			<div class="card-body pt-3 pb-4">
				<div class="row">
					<div class="col">
						<DxDataGrid
							:customize-columns="customizeColumns"
							:data-source="dxStore"
							:hover-state-enabled="true"
							:remote-operations="true"
							:row-alternation-enabled="true"
							:show-borders="false"
							:word-wrap-enabled="false"
							@content-ready="onReady"
							@editor-preparing="editorPreparing"
							@initialized="onInitialized"
							id="gridContainer"
						>
							<DxPaging :page-size="15" />
							<DxLoadPanel :enabled="false" />
							<DxGrouping :auto-expand-all="true" />
							<DxScrolling row-rendering-mode="virtual" />
							<DxGroupPanel :visible="permitirAgrupar" :allow-column-dragging="true" />
							<DxSummary>
								<DxGroupItem summary-type="count" column="group_type_name" display-format="{0} municipios" />
							</DxSummary>
							<DxPager
								:allowed-page-sizes="pageSizes"
								:display-mode="displayMode"
								:show-info="showInfo"
								:show-navigation-buttons="showNavButtons"
								:show-page-size-selector="showPageSizeSelector"
								:visible="true"
							/>
							<DxColumn
								width="20%"
								data-field="padreId"
								caption="Departamento"
								data-type="number"
								alignment="left"
								:allow-sorting="true"
								v-if="mostrarPadre"
								:group-index="0"
							>
								<DxLookup :data-source="padres" value-expr="id" display-expr="nombre" />
							</DxColumn>
							<DxColumn
								data-field="id"
								caption="Id"
								data-type="number"
								alignment="center"
								:width="80"
								:allow-sorting="true"
								:allow-filtering="false"
								:visible="mostrarId"
							/>
							<DxColumn data-field="nombre" caption="Nombre" sort-order="asc" />
							<DxColumn :width="100" data-field="sortOrder" caption="Orden" alignment="center" />
							<DxColumn data-field="descripcion" :caption="descriptionColumnName" />
							<DxColumn :width="90" data-field="activo" caption="Activo" alignment="center" :visible="true">
								<DxLookup :data-source="$si_no" value-expr="value" display-expr="name" />
							</DxColumn>
							<DxColumn :width="100" alignment="center" cell-template="tpl" name="cmds" :fixed="true" fixed-position="right" />
							<template #tpl="{ data }">
								<span class="cmds">
									<a title="Modificar..." class="cmd-item color-main-600 me-2" @click.prevent="addStart(data.data)" href="#">
										<i class="fa-solid fa-pen-to-square fa-lg"></i>
									</a>
									<a v-if="data.data.activo" title="Desactivar..." class="cmd-item color-main-600" @click.prevent="active(data.data, false)" href="#">
										<i class="fa-regular fa-square-minus fa-lg"></i>
									</a>
									<a v-else title="Activar..." class="cmd-item color-main-600" @click.prevent="active(data.data, true)" href="#">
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
