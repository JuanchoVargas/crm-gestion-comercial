<script setup>
import api from "@/utils/api";
import DxStore from "@/utils/dx";
import { useClasificadorStore, useClassifierStore, useAuthStore } from "@/stores";
import { ref, onMounted, toRaw, computed } from "vue";
import DataSource from "devextreme/data/data_source";
import DxValidator, { DxRequiredRule } from "devextreme-vue/validator";
import {
  DxSelectBox,
  DxTextBox,
  DxTextArea,
  DxValidationGroup,
} from "devextreme-vue";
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
const store = useClasificadorStore();
const classifierStore = useClassifierStore();
const auth = useAuthStore();
// Admin tenant solo ve estos tipos; SuperAdmin ve todos
const ADMIN_ALLOWED_TYPE_CODES = ['group', 'subgroup', 'unit_of_measure'];
let tipoId = 0; // Todos
let tipos = ref([]),
  padres = ref([]),
  grid = null,
  padreId = ref(null),
  valGroup = ref(null),
  selectedTypeId = ref(null),
  selectedParentId = ref(null),
  searchTerm = ref(""),
  base = {
    id: 0,
    parentId: null,
    typeId: null,
    typeCode: "", // for admin upsert
    name: "",
    code: "",
    sortOrder: 0,
    isActive: true,
  },
  item = ref(Clone(base)),
  dxStore = DxStore({
    endPoint: "/api/v1/admin/Classifiers/dx",
    userData: { typeId: null, parentId: null },
    onLoading: function (loadOptions) {
      $("#grid").lock("Cargando");
    },
    onLoaded: function () {
      if ($("#data") != null) $("#data").unlock();
      if ($("#grid") != null) $("#grid").unlock();
    },
  }),
  resolveTypeCode = async (typeId) => {
    if (!typeId) return null;
    try {
      const r = await api().get(`/api/v1/admin/ClassifierTypes/${typeId}`);
      return r.data?.code || null;
    } catch (e) {
      console.error("Failed to resolve type code", e);
      return null;
    }
  },
  edit = (data) => {
    // console.clear();
  },
  valueChanged = async (e) => {
    // console.clear();
    let el = $(e.element);
    let id = el.attr("id");
    let val = e.value;
    // console.log("id =>", id);
    // console.log("value =>", val);
    // Solo preseleccionar padre si es subgrupo y el usuario no ha asignado uno
    if (needsParent.value && !item.value.parentId) {
      item.value.parentId = selectedParentId.value || null;
    }
    // NO preseleccionar typeId - dejar que el usuario lo elija sin sobrescrituras
    // console.log("");

    // If subgroup, ensure parent list is available
    if (needsParent.value) {
      (async () => {
        const groups = await classifierStore.fetchList({
          type: "group",
          activeOnly: true,
        });
        padres.value = toRaw(groups).map((x) => ({ ...x, nombre: x.name }));
      })();
    }
    if (id == "tipoPadreId" && val != null && typeof val !== "undefined") {
      let items = await store.porTipoId(val);
      padres.value = toRaw(items);
    }
  },
  updateRow = (result) => {
    var rows = grid.getVisibleRows();
    rows.every((row) => {
      if (row.data.id == result.id) {
        row["data"] = result;
        grid.repaintRows(row.rowIndex);
        // var tr = $(`tbody[role='presentation'] tr[aria-rowindex='${row.rowIndex + 1}']`);
        // var tds = $(` td`);
        // console.log("tr =>", tr);
        // tr.css({ "background-color": "#faff00" });
        // setTimeout(function () {
        // 	tr.css({ "background-color": "transparent", "transition": "background-color 1s linear" });
        // }, 1000);
        return false;
      }
      return true;
    });
  },
  save = () => {
    let res = valGroup.value.instance.validate();
    // console.clear();
    if (res.isValid) {
      const panel = $("#data");
      panel.lock(
        `${
          item.value.id == 0 ? "Creando" : "Actualizando"
        }, un momento por favor`,
        async function () {
          const dto = toRaw(item.value);
          try {
            // Map to admin request
            const upsert = {
              typeCode: dto.typeCode || (await resolveTypeCode(dto.typeId)),
              name: dto.name,
              code: dto.code || null,
              parentId: dto.parentId || null,
              isActive: dto.isActive,
              sortOrder: dto.sortOrder || 0,
            };
            if (dto.id && dto.id > 0) {
              await api().put(`/api/v1/admin/Classifiers/${dto.id}`, upsert);
            } else {
              const r = await api().post(`/api/v1/admin/Classifiers`, upsert);
              if (r.data?.id) item.value.id = r.data.id;
            }
            if (grid) grid.refresh();
            addCancel(() => panel.unlock());
          } catch (e) {
            console.error(e);
            panel.unlock();
          }
        }
      );
    }
  },
  active = (data, state) => {
    // console.clear();
    msg.confirm({
      // title: "otro",
      textCancel: "CANCELAR",
      textOk: data.isActive ? "DESACTIVAR" : "ACTIVAR",
      text: `¿Realmente desea ${data.isActive ? "desactivar" : "activar"} "${
        data.name
      }"?`,
      onConfirm: () => {
        $("#grid").lock(
          `${
            data.isActive ? "Desactivando" : "Activando"
          }, un momento por favor`,
          async function (params) {
            // toggle using admin endpoints
            if (data.isActive) {
              await api().post(
                `/api/v1/admin/Classifiers/${data.id}/deactivate`
              );
              data.isActive = false;
            } else {
              await api().post(`/api/v1/admin/Classifiers/${data.id}/activate`);
              data.isActive = true;
            }
            addCancel(function () {
              $("#grid").unlock();
              grid.refresh();
            });
          }
        );
      },
      onCancel: () => {},
    });
  },
  addStart = (data) => {
    $("#grid").fadeOut(function () {
      if (typeof data !== "undefined" && data !== null) {
        item.value = data;
      } else {
        // Crear nuevo registro: clonar base y limpiar completamente
        item.value = Clone(base);
        item.value.id = 0;
        item.value.parentId = null;
        item.value.typeId = null;
        item.value.typeCode = "";
        item.value.name = "";
        item.value.code = "";
        item.value.sortOrder = 0;
        item.value.isActive = true;
        item.value.descripcion = null;
      }
      $("#data").fadeIn(function () {});
    });
  },
  addCancel = (cb) => {
    $("#data").fadeOut(function () {
      $("#data").clear();
      $("#grid").fadeIn(function () {
        item.value = Clone(base);
        valGroup.value.instance.reset();
        if (typeof cb === "function") cb();
      });
    });
  },
  setValue = (event) => {
    // console.clear();
    let el = $(event.target);
    let id = el.attr("id");
    user[id] = el.val();
  },
  onInitialized = (o) => {
    grid = o.component;
  };

let dataSourceA = () => {
  return new DataSource({
    store: dxStore,
  });
};
let displayMode = "full",
  pageSizes = [5, 10, 30, 50, "all"],
  showPageSizeSelector = true,
  showInfo = true,
  showNavButtons = true,
  customizeColumns = (columns) => {
    // columns[0].width = 70;
  },
  isCompactMode = () => {
    return this.displayMode === "compact";
  };
const findTypeById = (id) => tipos.value.find((t) => t.id === id);
const selectedTypeCode = computed(
  () => findTypeById(selectedTypeId.value)?.code || null
);
const formTypeCode = computed(() => findTypeById(item.value.typeId)?.code || null);
const needsParent = computed(() => selectedTypeCode.value === "subgroup" || formTypeCode.value === "subgroup");

const reloadStore = () => {
  // Construir endpoint dinámicamente con parámetros de filtro
  let endpoint = "/api/v1/admin/Classifiers/dx";
  const params = [];
  if (selectedTypeId.value) {
    params.push(`typeId=${selectedTypeId.value}`);
  } else if (!auth.esSuperAdmin && tipos.value.length > 0) {
    // "(Todos)" para Admin: filtrar solo por los tipos permitidos
    const allowedIds = tipos.value.map((t) => t.id).join(",");
    params.push(`typeIds=${allowedIds}`);
  }
  if (selectedParentId.value) params.push(`parentId=${selectedParentId.value}`);
  if (searchTerm.value)
    params.push(`search=${encodeURIComponent(searchTerm.value)}`);
  if (params.length > 0) endpoint += "?" + params.join("&");

  dxStore = DxStore({
    endPoint: endpoint,
    userData: {},
    onLoading: function (loadOptions) {
      $("#grid").lock("Cargando");
    },
    onLoaded: function () {
      if ($("#data") != null) $("#data").unlock();
      if ($("#grid") != null) $("#grid").unlock();
    },
  });
  if (grid) {
    grid.option("dataSource", new DataSource({ store: dxStore }));
    grid.refresh();
  }
};

const onFormTypeChanged = async (e) => {
  const typeId = e.value;
  const code = findTypeById(typeId)?.code || null;
  item.value.typeCode = code || "";
  if (code === "subgroup") {
    item.value.parentId = null;
    const groups = await classifierStore.fetchList({ type: "group", activeOnly: true });
    padres.value = toRaw(groups).map((x) => ({ ...x, nombre: x.name }));
  } else {
    item.value.parentId = null;
  }
};

const onTypeFilterChanged = async (e) => {
  selectedTypeId.value = e.value || null;
  selectedParentId.value = null;
  padres.value = [];
  if (needsParent.value) {
    // Load parent options for subgroup => group
    const groups = await classifierStore.fetchList({
      type: "group",
      activeOnly: true,
    });
    padres.value = toRaw(groups).map((x) => ({ ...x, nombre: x.name }));
  }
  reloadStore();
};

const onParentFilterChanged = (e) => {
  selectedParentId.value = e.value || null;
  reloadStore();
};

const onSearchChanged = (e) => {
  searchTerm.value = e.text || "";
  reloadStore();
};

onMounted(async () => {
  // Load types from new classifier store and expose 'nombre' alias for existing lookups
  const fetched = await classifierStore.fetchTypes(true);
  let allTypes = toRaw(fetched).map((t) => ({ ...t, nombre: t.name }));

  // Admin tenant: solo muestra group/subgroup/unit_of_measure
  // SuperAdmin: muestra todos
  if (!auth.esSuperAdmin) {
    allTypes = allTypes.filter((t) => ADMIN_ALLOWED_TYPE_CODES.includes(t.code));
  }
  tipos.value = allTypes;

  $("#grid").lock("Cargando");

  // Cargar grid inicial: Admin usa "(Todos)" que filtra por typeIds permitidos
  // SuperAdmin carga sin filtro (ve todo)
  reloadStore();
});
</script>
<template>
  <div class="container pt-2 pb-2 content">
    <div class="card data hidden" id="data">
      <div class="card-header main d-flex justify-content-between">
        <span>
          <i class="fa-solid fa-gears"></i> Administración &raquo;
          Clasificadores &raquo; <span title="tit-action">Nuevo</span>
        </span>
        <!-- <span>
					<button type="button" class="btn btn-trans" @click.prevent="addStart"><i class="fa-solid fa-square-plus"></i>NUEVO USUARIO</button>
				</span> -->
      </div>
      <DxValidationGroup ref="valGroup">
        <div class="card-body pt-3 pb-4">
          <div class="row">
            <div class="col-md-6 mb-2" v-if="needsParent">
              <label class="tit">Clasificador padre</label>
              <DxSelectBox
                id="parentId"
                :data-source="padres"
                :grouped="false"
                :min-search-length="3"
                :search-enabled="true"
                :show-clear-button="true"
                :show-data-before-search="true"
                v-model:value="item.parentId"
                class="form-control"
                display-expr="nombre"
                placeholder="Clasificador padre"
                value-expr="id"
              >
                <DxValidator>
                  <DxRequiredRule />
                </DxValidator>
              </DxSelectBox>
            </div>
            <div :class="['mb-2', needsParent ? 'col-md-6' : 'col-md-4']">
              <label class="tit">Tipo de clasificador</label>
              <DxSelectBox
                id="typeId"
                :data-source="tipos"
                :grouped="false"
                :min-search-length="3"
                :search-enabled="true"
                :show-clear-button="true"
                :show-data-before-search="true"
                v-model:value="item.typeId"
                @value-changed="onFormTypeChanged"
                class="form-control"
                display-expr="nombre"
                placeholder="Tipo de clasificador"
                value-expr="id"
              >
                <DxValidator>
                  <DxRequiredRule />
                </DxValidator>
              </DxSelectBox>
            </div>
            <div :class="['mb-2', needsParent ? 'col-md-6' : 'col-md-8']">
              <label class="tit">Nombre</label>
              <!-- <input class="form-control" type="text" placeholder="Nombre" id="nombre" name="nombre" v-model:value="item.nombre" /> -->
              <DxTextBox
                id="name"
                value-change-event="keyup"
                :show-clear-button="true"
                v-model:value="item.name"
                @value-changed="valueChanged"
                class="form-control"
                placeholder="Nombre"
              >
                <DxValidator>
                  <DxRequiredRule />
                </DxValidator>
              </DxTextBox>
            </div>
            <div class="col-md-12 pb-2">
              <label class="tit">Descripción</label>
              <!-- <input class="form-control" type="text" placeholder="Descripción" id="descripcion" name="descripcion" v-model="item.descripcion" nonrequired /> -->
              <DxTextArea
                id="descripcion"
                :show-clear-button="true"
                value-change-event="keyup"
                :height="100"
                v-model:value="item.descripcion"
                class="form-control"
                placeholder="Descripción"
              />
            </div>
          </div>
        </div>
      </DxValidationGroup>

      <div class="card-footer">
        <div class="d-flex justify-content-between align-items-center">
          <a class="btn btn-gray" @click.prevent="addCancel"
            ><i class="fa-solid fa-circle-xmark"></i>&nbsp;&nbsp;CANCELAR</a
          >
          <a class="btn btn-main" @click.prevent="save"
            >GUARDAR&nbsp;&nbsp;<i class="fa-solid fa-floppy-disk"></i
          ></a>
        </div>
      </div>
    </div>

    <div class="card content" id="grid">
      <div class="card-header main d-flex justify-content-between">
        <span>
          <i class="fa-solid fa-gears"></i>
          Administración &raquo; Clasificadores
        </span>
        <span>
          <button
            type="button"
            class="btn btn-trans"
            title="Nuevo..."
            @click.prevent="addStart()"
          >
            <i class="fa-solid fa-square-plus"></i>NUEVO
          </button>
        </span>
      </div>
      <div class="card-body pt-3 pb-4">
        <!-- Filtros removidos para simplificar vista -->
        <div class="row">
          <div class="col">
            <!-- <h2 class="font-weight-normal text-7 mb-2 color-main"><strong class="font-weight-semibold">Usuarios</strong> Principal o Interna</h2> -->
            <DxDataGrid
              :allow-column-reordering="true"
              :customize-columns="customizeColumns"
              :column-auto-width="true"
              :data-source="dxStore"
              :hover-state-enabled="true"
              :remote-operations="true"
              :row-alternation-enabled="true"
              :allow-column-resizing="true"
              :show-borders="false"
              :word-wrap-enabled="false"
              @initialized="onInitialized"
              id="gridContainer"
              width="100%"
            >
              <DxColumnChooser
                :enabled="true"
                mode="dragAndDrop"
                title="Columnas"
              />
              <DxExport :enabled="false" />
              <DxGrouping :auto-expand-all="false" />
              <DxGroupPanel :visible="true" :allow-column-dragging="true" />
              <DxLoadPanel :enabled="false" />
              <DxScrolling row-rendering-mode="virtual" />
              <DxSearchPanel
                :visible="true"
                :highlight-case-sensitive="false"
                @searching="onSearchChanged"
              />
              <DxSorting mode="single" /><!-- single, multiple, none" -->
              <DxSummary>
                <DxGroupItem
                  summary-type="count"
                  column="group_type_name"
                  display-format="{0} ítems"
                />
              </DxSummary>
              <DxPaging :page-size="15" />
              <DxPager
                :visible="true"
                :show-info="true"
                :show-page-size-selector="true"
                :show-navigation-buttons="true"
                :allowed-page-sizes="[15, 30, 50, 'Todos']"
                info-text="{2} items (página {0} de {1})"
              />
              <!-- Removed legacy grandparent/parent text fields; simplified to new model fields -->
              <DxColumn
                alignment="center"
                data-field="id"
                caption="ID"
                :allow-grouping="false"
                :allow-filtering="false"
                :allow-sorting="true"
                width="85"
                :visible="true"
              />
              <DxColumn
                name="Tipo"
                sort-order="asc"
                :sort-index="0"
                :width="230"
                :allow-filtering="true"
                :allow-sorting="true"
                :visible="true"
                :allow-editing="true"
                :wrap-item-text="true"
                alignment="left"
                caption="Tipo"
                data-field="typeId"
                data-type="int"
              >
                <!-- :group-index="null" -->
                <DxLookup
                  :data-source="tipos"
                  value-expr="id"
                  display-expr="nombre"
                />
              </DxColumn>
              <DxColumn
                data-field="name"
                caption="Nombre"
                :sort-index="0"
                :allow-grouping="false"
                :allow-filtering="true"
                :allow-sorting="true"
              />
              <DxColumn
                :width="120"
                data-field="isActive"
                caption="Activo"
                alignment="center"
                :visible="true"
              >
                <DxLookup
                  :data-source="$si_no"
                  value-expr="value"
                  display-expr="name"
                />
              </DxColumn>
              <DxColumn
                :width="80"
                alignment="center"
                cell-template="tpl"
                name="cmds"
                :fixed="true"
                fixed-position="right"
              />
              <template #tpl="{ data }">
                <span class="cmds">
                  <a
                    title="Modificar..."
                    class="cmd-item color-main-600 me-2"
                    @click.prevent="addStart(data.data)"
                    href="#"
                  >
                    <i class="fa-solid fa-pen-to-square fa-lg"></i>
                  </a>
                  <a
                    v-if="data.data.isActive"
                    title="Desactivar..."
                    class="cmd-item color-main-600"
                    @click.prevent="active(data.data, false)"
                    href="#"
                  >
                    <i class="fa-solid fa-square-minus fa-lg"></i>
                  </a>
                  <a
                    v-else
                    title="Activar..."
                    class="cmd-item color-main-600"
                    @click.prevent="active(data.data, true)"
                    href="#"
                  >
                    <i class="fa-solid fa-square-check fa-lg"></i>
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
        <span class="font-weight-semibold">item:</span> {{ item }}
      </div>
    </div>
  </div>
</template>
