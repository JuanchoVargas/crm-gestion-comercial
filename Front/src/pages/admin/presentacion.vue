<script setup>
import { ref, onMounted, toRaw } from "vue";
import { usePresentationStore } from "@/stores/modules/_presentation";
import { buildDxCustomStore } from "@/utils/dx";
import api from "@/utils/api";
import DxValidator, { DxRequiredRule } from "devextreme-vue/validator";
import { DxTextBox, DxNumberBox, DxValidationGroup } from "devextreme-vue";
import { DxSelectBox } from "devextreme-vue/select-box";
import {
  DxColumn,
  DxScrolling,
  DxDataGrid,
  DxLoadPanel,
  DxPager,
  DxPaging,
  DxFilterRow,
  DxLookup,
} from "devextreme-vue/data-grid";

const store = usePresentationStore();
const valGroup = ref(null);
const grid = ref(null);
const productos = ref([]);
const searchTerm = ref("");

const base = {
  id: undefined,
  productId: null,
  productName: "",
  name: "",
  quantity: 1,
  unitOfMeasure: "UN",
  price: 0,
  isActive: true,
};

const item = ref(Clone(base));
let dxStore = null;

const loadProductos = async () => {
  try {
    const response = await api().get("/api/v1/admin/Products");
    productos.value = (response.data?.items || []).map((p) => ({
      id: p.id,
      name: p.name,
      code: p.code,
    }));
  } catch (e) {
    console.error("Error loading productos:", e);
  }
};

const loadPresentations = () => {
  let endpoint = "/api/v1/admin/Presentations/dx";
  const params = [];
  if (searchTerm.value)
    params.push(`search=${encodeURIComponent(searchTerm.value)}`);
  if (params.length > 0) endpoint += "?" + params.join("&");

  dxStore = buildDxCustomStore({
    endpoint: endpoint,
    key: "id",
    onLoading: () => {
      $("#grid").lock("Cargando");
    },
    onLoaded: () => {
      $("#grid").unlock();
    },
  });

  if (grid.value) {
    grid.value.option("dataSource", dxStore);
    grid.value.refresh();
  }
};

const onInitialized = (o) => {
  grid.value = o.component;
};

const addStart = (data) => {
  $("#grid").fadeOut(function () {
    if (typeof data !== "undefined" && data !== null) {
      item.value = data;
    } else {
      item.value = Clone(base);
      item.value.id = undefined;
      item.value.productId = null;
      item.value.name = "";
      item.value.quantity = 1;
      item.value.unitOfMeasure = "UN";
      item.value.price = 0;
      item.value.isActive = true;
    }
    $("#data").fadeIn(function () {});
  });
};

const addCancel = (cb) => {
  $("#data").fadeOut(function () {
    $("#grid").fadeIn(function () {
      item.value = Clone(base);
      valGroup.value.instance.reset();
      if (typeof cb === "function") cb();
    });
  });
};

const save = async () => {
  const res = valGroup.value.instance.validate();
  if (!res.isValid) return;

  const dto = toRaw(item.value);
  const panel = $("#data");
  panel.lock(
    `${!dto.id ? "Creando" : "Actualizando"}, un momento por favor`,
    async function () {
      try {
        const upsert = {
          productId: dto.productId,
          name: dto.name,
          quantity: dto.quantity,
          unitOfMeasure: dto.unitOfMeasure,
          price: dto.price,
          isActive: dto.isActive,
        };

        if (dto.id) {
          await api().put(`/api/v1/admin/Presentations/${dto.id}`, upsert);
        } else {
          const r = await api().post(`/api/v1/admin/Presentations`, upsert);
          if (r.data?.id) item.value.id = r.data.id;
        }

        if (grid.value) grid.value.refresh();
        addCancel(() => panel.unlock());
      } catch (e) {
        console.error(e);
        panel.unlock();
      }
    }
  );
};

const toggleActive = (data) => {
  const isActive = !!data.isActive;
  msg.confirm({
    textCancel: "CANCELAR",
    textOk: isActive ? "DESACTIVAR" : "ACTIVAR",
    text: `¿Realmente desea ${isActive ? "desactivar" : "activar"} "${
      data.name
    }"?`,
    onConfirm: async () => {
      const panel = $("#grid");
      panel.lock(
        `${isActive ? "Desactivando" : "Activando"}, un momento por favor`,
        async function () {
          try {
            const url = `/api/v1/admin/Presentations/${data.id}/${
              isActive ? "deactivate" : "activate"
            }`;
            await api().post(url);
            if (grid.value) grid.value.refresh();
          } finally {
            panel.unlock();
          }
        }
      );
    },
    onCancel: () => {},
  });
};

const onSearchChanged = (e) => {
  searchTerm.value = e.text || "";
  loadPresentations();
};

onMounted(async () => {
  await loadProductos();
  loadPresentations();
  $("#grid").lock("Cargando");
});
</script>

<template>
  <div class="container pt-2 pb-2 content">
    <!-- Formulario -->
    <div class="card data hidden" id="data">
      <div class="card-header main d-flex justify-content-between">
        <span>
          <i class="fa-solid fa-gears"></i>
          Administración &raquo; Presentaciones &raquo;
          <span title="tit-action">{{ item.id ? "Editar" : "Nueva" }}</span>
        </span>
      </div>

      <DxValidationGroup ref="valGroup">
        <div class="card-body pt-3 pb-4">
          <div class="row">
            <div class="col-md-6 mb-2">
              <label class="tit">Producto *</label>
              <DxSelectBox
                id="productId"
                :data-source="productos"
                :search-enabled="true"
                :show-clear-button="true"
                v-model:value="item.productId"
                class="form-control"
                display-expr="name"
                placeholder="Seleccionar producto"
                value-expr="id"
              >
                <DxValidator>
                  <DxRequiredRule />
                </DxValidator>
              </DxSelectBox>
            </div>
            <div class="col-md-6 mb-2">
              <label class="tit">Nombre *</label>
              <DxTextBox
                id="name"
                :show-clear-button="true"
                v-model:value="item.name"
                class="form-control"
                placeholder="Ej: Caja de 12 unidades"
              >
                <DxValidator>
                  <DxRequiredRule />
                </DxValidator>
              </DxTextBox>
            </div>
            <div class="col-md-3 mb-2">
              <label class="tit">Cantidad *</label>
              <DxNumberBox
                id="quantity"
                :show-spin-buttons="true"
                :step="1"
                :min="1"
                v-model:value="item.quantity"
                class="form-control"
                placeholder="Cantidad"
              >
                <DxValidator>
                  <DxRequiredRule />
                </DxValidator>
              </DxNumberBox>
            </div>
            <div class="col-md-3 mb-2">
              <label class="tit">Unidad Medida *</label>
              <DxTextBox
                id="unitOfMeasure"
                :show-clear-button="true"
                v-model:value="item.unitOfMeasure"
                class="form-control"
                placeholder="UN, KG, LT, etc"
              >
                <DxValidator>
                  <DxRequiredRule />
                </DxValidator>
              </DxTextBox>
            </div>
            <div class="col-md-3 mb-2">
              <label class="tit">Precio *</label>
              <DxNumberBox
                id="price"
                :show-spin-buttons="false"
                :step="0.01"
                :min="0"
                v-model:value="item.price"
                class="form-control"
                placeholder="Precio"
                format="#0.00"
              >
                <DxValidator>
                  <DxRequiredRule />
                </DxValidator>
              </DxNumberBox>
            </div>
            <div class="col-md-3 mb-2">
              <label class="tit">Activo</label>
              <div class="form-check">
                <input
                  type="checkbox"
                  class="form-check-input"
                  id="isActive"
                  v-model="item.isActive"
                />
                <label class="form-check-label" for="isActive"> Sí </label>
              </div>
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

    <!-- Grilla -->
    <div class="card content" id="grid">
      <div class="card-header main d-flex justify-content-between">
        <span>
          <i class="fa-solid fa-gears"></i>
          Administración &raquo; Presentaciones
        </span>
        <span>
          <button
            type="button"
            class="btn btn-trans"
            title="Nueva..."
            @click.prevent="addStart()"
          >
            <i class="fa-solid fa-square-plus"></i>NUEVA
          </button>
        </span>
      </div>
      <div class="card-body pt-3 pb-4">
        <div class="row">
          <div class="col">
            <DxDataGrid
              :allow-column-reordering="true"
              :column-auto-width="false"
              :data-source="dxStore"
              :hover-state-enabled="true"
              :remote-operations="true"
              :row-alternation-enabled="true"
              :allow-column-resizing="true"
              :show-borders="false"
              @initialized="onInitialized"
              id="gridContainer"
              width="100%"
            >
              <DxLoadPanel :enabled="false" />
              <DxScrolling row-rendering-mode="virtual" />
              <DxPaging :page-size="15" />
              <DxPager
                :visible="true"
                :show-info="true"
                :show-page-size-selector="true"
                :show-navigation-buttons="true"
                :allowed-page-sizes="[15, 30, 50, 'Todos']"
                info-text="{2} items (página {0} de {1})"
              />

              <DxColumn
                alignment="center"
                data-field="id"
                caption="ID"
                :allow-grouping="false"
                :allow-filtering="false"
                :allow-sorting="true"
                width="100"
                :visible="false"
              />
              <DxColumn
                data-field="productName"
                caption="Producto"
                :allow-grouping="false"
                :allow-filtering="true"
                :allow-sorting="true"
                width="300"
              />
              <DxColumn
                data-field="name"
                caption="Nombre"
                :allow-grouping="false"
                :allow-filtering="true"
                :allow-sorting="true"
                width="250"
              />
              <DxColumn
                data-field="quantity"
                caption="Cantidad"
                alignment="center"
                :allow-grouping="false"
                :allow-filtering="false"
                :allow-sorting="true"
                width="100"
              />
              <DxColumn
                data-field="unitOfMeasure"
                caption="U.M."
                alignment="center"
                :allow-grouping="false"
                :allow-filtering="false"
                :allow-sorting="true"
                width="80"
              />
              <DxColumn
                data-field="price"
                caption="Precio"
                alignment="right"
                format="currency"
                :allow-grouping="false"
                :allow-filtering="false"
                :allow-sorting="true"
                width="120"
              />
              <DxColumn
                data-field="isActive"
                caption="Activo"
                alignment="center"
                :allow-grouping="false"
                :allow-filtering="false"
                :allow-sorting="true"
                width="80"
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
                    @click.prevent="toggleActive(data.data)"
                    href="#"
                  >
                    <i class="fa-solid fa-square-minus fa-lg"></i>
                  </a>
                  <a
                    v-else
                    title="Activar..."
                    class="cmd-item color-main-600"
                    @click.prevent="toggleActive(data.data)"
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
  </div>
</template>

<style scoped>
.hidden {
  display: none;
}

.cmds {
  display: flex;
  gap: 8px;
  align-items: center;
}

.cmd-item {
  cursor: pointer;
  text-decoration: none;
  transition: opacity 0.2s;
}

.cmd-item:hover {
  opacity: 0.7;
}
</style>
