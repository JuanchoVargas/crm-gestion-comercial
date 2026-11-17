<template>
  <div class="container content">
    <div class="card data" id="data">
      <div class="card-header main d-flex justify-content-between">
        <span>
          <i class="fa-solid fa-tag"></i>
          {{ titulo }}
        </span>
      </div>

      <!-- Pestañas del hub de la lista (solo con la lista ya creada): toda la
           gestión de una lista vive acá — Configuración, Márgenes por marca y
           Precios especiales (la grid antes suelta, ya filtrada a esta lista). -->
      <ul v-if="isEdit" class="nav nav-tabs px-3 pt-2" role="tablist">
        <li class="nav-item">
          <a
            class="nav-link"
            :class="{ active: activeTab === 'config' }"
            href="#"
            @click.prevent="activeTab = 'config'"
            ><i class="fa-solid fa-sliders me-1"></i>Configuración</a
          >
        </li>
        <li class="nav-item">
          <a
            class="nav-link"
            :class="{ active: activeTab === 'margins' }"
            href="#"
            @click.prevent="activeTab = 'margins'"
            ><i class="fa-solid fa-percent me-1"></i>Márgenes por marca</a
          >
        </li>
        <li class="nav-item">
          <a
            class="nav-link"
            :class="{ active: activeTab === 'special' }"
            href="#"
            @click.prevent="activeTab = 'special'"
            ><i class="fa-solid fa-tag me-1"></i>Precios especiales</a
          >
        </li>
      </ul>

      <div class="card-body pt-3 pb-4">
        <!-- ── Pestaña: Configuración ── -->
        <div v-show="!isEdit || activeTab === 'config'">
        <DxValidationGroup ref="valGroup">
          <div class="row">
            <div class="col-md-2 mb-3">
              <label class="tit d-block">Código</label>
              <DxTextBox
                :value="isEdit ? (formData.shortCode || '—') : '(automático)'"
                :read-only="true"
              />
              <small class="text-muted">Se asigna automático al guardar.</small>
            </div>
            <div class="col-md-6 mb-3">
              <label class="tit d-block"
                >Nombre <span class="text-danger">*</span></label
              >
              <DxTextBox
                v-model:value="formData.name"
                placeholder="Nombre de la lista de precios"
              >
                <DxRequiredRule message="El nombre es requerido" />
              </DxTextBox>
            </div>

            <div class="col-md-4 mb-3">
              <label class="tit d-block">Activa</label>
              <div class="form-check mt-2">
                <input
                  type="checkbox"
                  class="form-check-input"
                  id="isActive"
                  v-model="formData.isActive"
                />
                <label class="form-check-label" for="isActive">
                  Lista activa
                </label>
              </div>
            </div>
          </div>

          <div class="row">
            <div class="col-md-4 mb-3">
              <label class="tit d-block"
                >Tipo de lista <span class="text-danger">*</span></label
              >
              <DxSelectBox
                v-model:value="formData.listType"
                :items="listTypes"
                display-expr="name"
                value-expr="id"
              />
            </div>
            <div class="col-md-4 mb-3">
              <label class="tit d-block">{{ pctLabel }}</label>
              <DxNumberBox
                v-model:value="formData.generalPct"
                :min="0"
                :max="formData.listType === 'DISCOUNT' ? 100 : 1000"
                :show-clear-button="true"
                :disabled="formData.listType === 'FIXED'"
                format="#0.##'%'"
                placeholder="Sin parametrizar"
              />
              <small class="text-muted"
                >Vacío = sin parametrizar (no equivale a 0)</small
              >
            </div>
            <div class="col-md-4 mb-3">
              <label class="tit d-block">Redondeo del precio final</label>
              <DxSelectBox
                v-model:value="formData.roundingMultiple"
                :items="roundingOptions"
                display-expr="name"
                value-expr="id"
              />
            </div>
          </div>

          <div class="row">
            <div class="col-md-12 mb-3">
              <label class="tit d-block">Descripción</label>
              <DxTextArea
                v-model:value="formData.description"
                placeholder="Descripción opcional de la lista"
                :height="70"
              />
            </div>
          </div>

          <div class="row">
            <div class="col-md-6 mb-3">
              <label class="tit d-block">Válida desde</label>
              <input
                type="date"
                class="form-control"
                v-model="formData.validFrom"
              />
            </div>

            <div class="col-md-6 mb-3">
              <label class="tit d-block">Válida hasta</label>
              <input
                type="date"
                class="form-control"
                v-model="formData.validTo"
              />
            </div>
          </div>
        </DxValidationGroup>
        </div>
        <!-- ── /Configuración ── -->

        <!-- ── Pestaña: Márgenes por marca ── -->
        <div v-show="isEdit && activeTab === 'margins'">
        <!-- Márgenes por marca (margenMarcas de la spec): pisa el % general
             para esa marca; lo pisa el precio especial del producto -->
        <div v-if="formData.listType !== 'FIXED'">
          <div class="d-flex justify-content-between align-items-center mb-2">
            <span class="tit">
              <i class="fa-solid fa-percent"></i>
              {{ formData.listType === "DISCOUNT" ? "Descuento" : "Margen" }}
              especial de la marca
              <small class="text-muted ms-2"
                >vacío = aplica el margen general de la lista</small
              >
            </span>
            <a
              class="btn btn-trans btn-sm"
              :class="{ disabled: savingMargins }"
              @click.prevent="saveMargins"
              id="btn-save-margins"
            >
              <i class="fa-solid fa-floppy-disk"></i>&nbsp;{{
                savingMargins ? "GUARDANDO..." : "GUARDAR MÁRGENES"
              }}
            </a>
          </div>
          <DxDataGrid
            id="grid-brand-margins"
            :data-source="brandMargins"
            key-expr="brandId"
            :show-borders="false"
            :row-alternation-enabled="true"
            @row-updated="marginsDirty = true"
          >
            <DxEditing mode="cell" :allow-updating="true" />
            <DxPaging :enabled="false" />
            <DxColumn
              data-field="shortCode"
              caption="Código"
              :width="90"
              :allow-editing="false"
            />
            <DxColumn
              data-field="name"
              caption="Marca"
              :allow-editing="false"
            />
            <DxColumn
              data-field="pct"
              :caption="`${formData.listType === 'DISCOUNT' ? 'Descuento' : 'Margen'} especial (%)`"
              data-type="number"
              :width="200"
              format="#0.##'%'"
            />
          </DxDataGrid>
        </div>
        <div v-else class="mt-3 text-muted">
          <i class="fa-solid fa-circle-info"></i>
          Las listas de precio fijo no usan márgenes por marca: cada precio se
          define uno por uno en la pestaña «Precios especiales».
        </div>
        </div>
        <!-- ── /Márgenes por marca ── -->

        <!-- ── Pestaña: Precios especiales (grid embebida, filtrada a esta lista) ── -->
        <div v-if="isEdit && activeTab === 'special'">
          <PriceListItems
            :embedded-list-id="String(route.params.id)"
            :embedded-list-name="formData.name"
          />
        </div>
        <!-- ── /Precios especiales ── -->
      </div>

      <div v-show="!isEdit || activeTab === 'config'" class="card-footer">
        <div class="d-flex justify-content-between align-items-center">
          <a class="btn btn-gray" @click.prevent="cancel"
            ><i class="fa-solid fa-circle-xmark"></i>&nbsp;&nbsp;CANCELAR</a
          >
          <a
            class="btn btn-main"
            @click.prevent="save"
            :class="{ disabled: loading }"
            >{{ loading ? "GUARDANDO..." : "GUARDAR" }}&nbsp;&nbsp;<i
              class="fa-solid fa-floppy-disk"
            ></i
          ></a>
        </div>
      </div>
    </div>
  </div>
</template>

<script setup>
import { ref, computed, onMounted } from "vue";
import { useRoute, useRouter } from "vue-router";
import { usePriceListsStore } from "@/stores/modules/_priceLists";
import {
  DxTextBox,
  DxTextArea,
  DxNumberBox,
  DxSelectBox,
  DxValidationGroup,
} from "devextreme-vue";
import { DxRequiredRule } from "devextreme-vue/validator";
import {
  DxDataGrid,
  DxColumn,
  DxEditing,
  DxPaging,
} from "devextreme-vue/data-grid";
// La grid de precios especiales se reutiliza embebida como pestaña de la lista.
import PriceListItems from "@/pages/admin/priceListItems.vue";

const route = useRoute();
const router = useRouter();
const priceListsStore = usePriceListsStore();

const valGroup = ref(null);
const loading = ref(false);
const titulo = ref("Nueva Lista de Precios");
// Pestaña activa del hub: config | margins | special.
const activeTab = ref("config");

const listTypes = [
  { id: "MARGIN", name: "Margen sobre venta" },
  { id: "DISCOUNT", name: "Descuento sobre PVP fabricante" },
  { id: "FIXED", name: "Precio fijo (solo precios especiales)" },
];

const roundingOptions = [
  { id: 0, name: "Sin redondeo" },
  { id: 10, name: "A la decena ($ 10)" },
  { id: 50, name: "A $ 50" },
  { id: 100, name: "A la centena ($ 100)" },
  { id: 500, name: "A $ 500" },
  { id: 1000, name: "Al millar ($ 1.000)" },
];

const formData = ref({
  shortCode: null,
  name: "",
  description: "",
  listType: "MARGIN",
  generalPct: null,
  roundingMultiple: 100,
  isActive: true,
  validFrom: new Date().toISOString().split("T")[0],
  validTo: null,
});

const isEdit = computed(() => route.params.id && route.params.id !== "new");
const pctLabel = computed(() =>
  formData.value.listType === "DISCOUNT"
    ? "Descuento general (%)"
    : "Margen general sobre venta (%)",
);

const brandMargins = ref([]);
const marginsDirty = ref(false);
const savingMargins = ref(false);

onMounted(async () => {
  // Al volver del formulario de un precio especial se pide abrir esa pestaña.
  if (route.query.tab) activeTab.value = String(route.query.tab);
  if (isEdit.value) {
    titulo.value = "Editar Lista de Precios";
    loading.value = true;
    try {
      const data = await priceListsStore.getById(route.params.id);
      formData.value = {
        shortCode: data.shortCode || null,
        name: data.name,
        description: data.description || "",
        listType: data.listType || "MARGIN",
        generalPct: data.generalPct ?? null,
        roundingMultiple: data.roundingMultiple ?? 100,
        isActive: data.isActive,
        validFrom: data.validFrom
          ? data.validFrom.split("T")[0]
          : new Date().toISOString().split("T")[0],
        validTo: data.validTo ? data.validTo.split("T")[0] : null,
      };
      brandMargins.value = await priceListsStore.getBrandMargins(
        route.params.id,
      );
    } catch (err) {
      console.error("Error loading price list:", err);
      if (window.msg)
        window.msg.error("Error", "Error al cargar la lista de precios");
      router.push({ name: "price-lists" });
    } finally {
      loading.value = false;
    }
  }
});

const save = async () => {
  const result = valGroup.value.instance.validate();
  if (!result.isValid) return;

  loading.value = true;
  try {
    if (isEdit.value) {
      await priceListsStore.update(route.params.id, formData.value);
      if (marginsDirty.value) await saveMargins();
      router.push({ name: "price-lists" });
    } else {
      const created = await priceListsStore.create(formData.value);
      // Recién creada: quedarse en el form para parametrizar márgenes por marca
      if (created?.id) {
        // El código lo asigna el servidor (automático); reflejarlo en el form.
        if (created.shortCode) formData.value.shortCode = created.shortCode;
        router.replace({ name: "price-list-form", params: { id: created.id } });
        titulo.value = "Editar Lista de Precios";
        brandMargins.value = await priceListsStore.getBrandMargins(created.id);
      } else {
        router.push({ name: "price-lists" });
      }
    }
  } catch (err) {
    console.error("Error saving price list:", err);
    const apiError = err?.response?.data?.error;
    if (window.msg)
      window.msg.error(
        "Error",
        apiError || "Error al guardar la lista de precios",
      );
  } finally {
    loading.value = false;
  }
};

const saveMargins = async () => {
  if (savingMargins.value) return;
  savingMargins.value = true;
  try {
    const rows = brandMargins.value.map((r) => ({
      brandId: r.brandId,
      pct: r.pct ?? null,
    }));
    await priceListsStore.saveBrandMargins(route.params.id, rows);
    marginsDirty.value = false;
    if (window.msg) window.msg.success("Listo", "Márgenes por marca guardados");
  } catch (err) {
    console.error("Error saving brand margins:", err);
    const apiError = err?.response?.data?.error;
    if (window.msg)
      window.msg.error("Error", apiError || "Error al guardar los márgenes");
  } finally {
    savingMargins.value = false;
  }
};

const cancel = () => {
  router.push({ name: "price-lists" });
};
</script>
