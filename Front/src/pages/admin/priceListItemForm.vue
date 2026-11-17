<template>
  <div class="container content">
    <div class="card data" id="data">
      <div class="card-header main d-flex justify-content-between">
        <span>
          <i class="fa-solid fa-dollar-sign"></i>
          {{ titulo }}
        </span>
      </div>
      <div class="card-body pt-3 pb-4">
        <!-- Estado "cero listas": mensaje accionable en vez de dropdowns mudos -->
        <div v-if="sinListas" class="alert alert-info">
          <i class="fa-solid fa-circle-info me-1"></i>{{ SIN_LISTAS_MSG }}
        </div>
        <!-- SETUP: qué precio estamos definiendo (compacto; se precarga cuando
             viene del producto o de la pestaña de la lista) -->
        <DxValidationGroup ref="valGroup">
          <div class="row g-2">
            <div class="col-md-3 mb-2">
              <label class="tit d-block">Lista de precios <span class="text-danger">*</span></label>
              <DxSelectBox
                v-model:value="formData.priceListId"
                :data-source="priceListsDataSource"
                display-expr="name"
                value-expr="id"
                placeholder="Selecciona lista"
                :disabled="mode === 'edit'"
                @value-changed="onListChanged"
              >
                <DxRequiredRule message="La lista de precios es requerida" />
              </DxSelectBox>
            </div>
            <div class="col-md-3 mb-2">
              <label class="tit d-block">Marca</label>
              <DxSelectBox
                v-model:value="selectedBrandId"
                :data-source="brandsDataSource"
                display-expr="name"
                value-expr="id"
                placeholder="Seleccione marca..."
                :search-enabled="true"
                search-expr="name"
                :show-clear-button="true"
                :disabled="isProductReadonly"
                no-data-text="No hay marcas con productos a los que asignarles precio."
                @value-changed="onBrandChanged"
              />
            </div>
            <div class="col-md-3 mb-2">
              <label class="tit d-block">Producto <span class="text-danger">*</span></label>
              <DxSelectBox
                v-model:value="formData.productId"
                :data-source="filteredProducts"
                display-expr="displayName"
                value-expr="id"
                :placeholder="selectedBrandId ? 'Buscar producto...' : 'Elija marca primero...'"
                :search-enabled="true"
                search-expr="displayName"
                :disabled="!selectedBrandId || isProductReadonly"
                @value-changed="onProductChanged"
              >
                <DxRequiredRule message="El producto es requerido" />
              </DxSelectBox>
            </div>
            <div class="col-md-3 mb-2">
              <label class="tit d-block">Presentación <span class="text-danger">*</span></label>
              <DxSelectBox
                v-model:value="formData.productPresentationId"
                :data-source="presentationsDataSource"
                display-expr="name"
                value-expr="id"
                placeholder="Selecciona presentación"
                :disabled="!formData.productId"
                @value-changed="onPresentationChanged"
              >
                <DxRequiredRule message="La presentación es requerida" />
              </DxSelectBox>
            </div>
          </div>

          <!-- Estados vacíos con explicación (bug 21/07: dropdowns mudos) -->
          <div v-if="productsNotice" class="alert alert-warning py-2 mt-2">
            <i class="fa-solid fa-triangle-exclamation me-1"></i>{{ productsNotice }}
          </div>
          <div v-if="presentationsNotice" class="alert alert-warning py-2 mt-2">
            <i class="fa-solid fa-triangle-exclamation me-1"></i>{{ presentationsNotice }}
          </div>
        </DxValidationGroup>

        <!-- ═══ ACTO 1: Contexto — a cuánto se vende hoy ═══ -->
        <div
          v-if="preview"
          class="rounded p-3 my-3"
          style="background-color: #e8f5e9; border: 1px solid #c8e6c9"
        >
          <div style="font-size: 1.05rem">
            <strong>{{ productLabel }}</strong>
            <span v-if="presentationLabel"> — <strong>{{ presentationLabel }}</strong></span>
            en la lista <strong>{{ listLabel }}</strong> hoy se vende a
            <strong class="text-success" style="font-size: 1.5rem">{{
              formatCOPValue(preview.finalPrice)
            }}</strong>
          </div>
          <div class="text-muted small mt-1">
            {{ levelLabel(preview.level) }}<span v-if="preview.formula"> · {{ preview.formula }}</span>
          </div>
        </div>
        <div v-else-if="previewError" class="alert alert-danger my-3 py-2">
          <i class="fa-solid fa-triangle-exclamation me-1"></i>{{ previewError }}
        </div>

        <!-- Costo actual: una línea contextual (el Último Costo de Compra se
             elimina del modal hasta que exista el módulo de compras) -->
        <div
          v-if="formData.productId && formData.productPresentationId"
          class="text-muted small mb-3"
        >
          <i class="fa-solid fa-tag me-1"></i>Costo actual:
          <strong>{{
            costInfo.standardCost != null
              ? formatCOPValue(costInfo.standardCost)
              : "— sin definir —"
          }}</strong>
        </div>

        <!-- ═══ ACTO 2: La decisión ═══ -->
        <div v-if="canDecide">
          <h5 class="fw-bold mb-3">¿Quieres cambiarlo?</h5>
          <div class="row g-3">
            <div class="col-md-6">
              <div
                class="decision-card p-3 h-100"
                :class="{ active: overrideType === 'PCT', disabled: selectedListIsFixed }"
                @click="selectType('PCT')"
              >
                <div class="d-flex align-items-center mb-2">
                  <input
                    class="form-check-input mt-0 me-2"
                    type="radio"
                    :checked="overrideType === 'PCT'"
                    :disabled="selectedListIsFixed"
                    @change="selectType('PCT')"
                  />
                  <span class="fw-bold">Quiero ganarle un % distinto</span>
                </div>
                <div @click.stop>
                  <DxNumberBox
                    v-model:value="formData.marginPct"
                    :min="0"
                    :max="selectedListType === 'DISCOUNT' ? 100 : 1000"
                    :step="0.01"
                    format="#0.##'%'"
                    placeholder="0"
                    :disabled="overrideType !== 'PCT'"
                    @value-changed="() => selectType('PCT')"
                  />
                </div>
                <small class="text-muted d-block mt-1">
                  {{ pctFieldLabel }} — manda sobre el margen de la marca y el general de la lista.
                </small>
              </div>
            </div>
            <div class="col-md-6">
              <div
                class="decision-card p-3 h-100"
                :class="{ active: overrideType === 'FIJO' }"
                @click="selectType('FIJO')"
              >
                <div class="d-flex align-items-center mb-2">
                  <input
                    class="form-check-input mt-0 me-2"
                    type="radio"
                    :checked="overrideType === 'FIJO'"
                    @change="selectType('FIJO')"
                  />
                  <span class="fw-bold">Quiero fijar el precio exacto</span>
                </div>
                <div @click.stop>
                  <DxNumberBox
                    v-model:value="formData.price"
                    :min="0"
                    :step="0.01"
                    format="currency"
                    placeholder="0.00"
                    :disabled="overrideType !== 'FIJO'"
                    @value-changed="() => selectType('FIJO')"
                  />
                </div>
                <small class="text-muted d-block mt-1">
                  Este precio manda: ignora las fórmulas de la lista y no se redondea.
                </small>
              </div>
            </div>
          </div>

          <!-- Vista previa en vivo del precio resultante -->
          <div
            v-if="livePreview"
            class="rounded p-3 mt-3"
            style="background-color: #fff8e1; border: 1px solid #ffecb3"
          >
            <small class="d-block" style="color: #b28704">Con este cambio, el precio quedaría en:</small>
            <strong style="font-size: 1.4rem">{{ livePreview.text }}</strong>
            <div class="text-muted small mt-1">{{ livePreview.formula }}</div>
          </div>
        </div>
      </div>

      <!-- ═══ ACTO 3: Guardar / Volver ═══ -->
      <div class="card-footer">
        <div class="d-flex justify-content-between align-items-center">
          <a class="btn btn-gray" @click.prevent="goBack"
            ><i class="fa-solid fa-arrow-left"></i>&nbsp;&nbsp;VOLVER</a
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
import { ref, computed, onMounted, nextTick } from "vue";
import { useRoute, useRouter } from "vue-router";
import { usePriceListsStore } from "@/stores/modules/_priceLists";
import { usePriceListItemsStore } from "@/stores/modules/_priceListItems";
import { useProductPresentationsStore } from "@/stores/modules/_productPresentations";
import { useProductCostsStore } from "@/stores/modules/_productCosts";
import { formatCOP } from "@/utils/dx";
import { DxSelectBox, DxNumberBox, DxValidationGroup } from "devextreme-vue";
import { DxRequiredRule } from "devextreme-vue/validator";
import api from "@/utils/api";

const route = useRoute();
const router = useRouter();
const priceListsStore = usePriceListsStore();
const itemsStore = usePriceListItemsStore();
const presentacionesStore = useProductPresentationsStore();
const costsStore = useProductCostsStore();

const valGroup = ref(null);
const loading = ref(false);
const titulo = ref("Nuevo Precio");
const mode = ref("create");

const priceListsDataSource = ref([]);
const allProducts = ref([]);
const brandsDataSource = ref([]);
const presentationsDataSource = ref([]);

const NO_BRAND_ID = "__NO_BRAND__";

const selectedBrandId = ref(null);
const isProductReadonly = ref(false);

const costInfo = ref({ standardCost: null, lastPurchaseCost: null });

// Avisos de estado vacío: un dropdown sin opciones y sin explicación fue el
// bug reportado el 21/07 ("Agregar precio no carga producto ni presentación").
const productsNotice = ref(null);
const presentationsNotice = ref(null);

// Estado "cero listas": sin listas activas no hay dónde fijar un precio especial.
const listsLoaded = ref(false);
const sinListas = computed(
  () => listsLoaded.value && priceListsDataSource.value.length === 0,
);
const SIN_LISTAS_MSG =
  "Aún no hay listas de precios creadas. Créelas en Precios de venta → Listas de precios.";

// Guarda de hidratación (mismo patrón del race de subgrupos del Sprint 1):
// al precargar marca+producto (edición o botón $ de la grid de Productos),
// el value-changed del SelectBox de marca disparaba onBrandChanged y BORRABA
// el producto recién precargado. Mientras hydrating=true, los handlers de
// cascada no limpian nada.
const hydrating = ref(false);

const overrideType = ref("FIJO");

const preview = ref(null);
const previewError = ref(null);

const formData = ref({
  priceListId: null,
  productId: null,
  productPresentationId: null,
  price: null,
  marginPct: null,
});

const selectedListType = computed(
  () =>
    priceListsDataSource.value.find((l) => l.id === formData.value.priceListId)
      ?.listType || "MARGIN",
);
const selectedListIsFixed = computed(() => selectedListType.value === "FIXED");
const pctFieldLabel = computed(() =>
  selectedListType.value === "DISCOUNT"
    ? "Descuento del producto (%)"
    : "Margen del producto sobre venta (%)",
);

const levelLabel = (level) =>
  ({
    FIXED_OVERRIDE: "Precio fijo",
    PRODUCT_OVERRIDE: "Precio especial del producto",
    BRAND_MARGIN: "Margen especial de la marca",
    LIST_GENERAL: "Margen general de la lista",
  })[level] || level;

// ── Etiquetas de contexto (Acto 1) ──
const listLabel = computed(
  () =>
    priceListsDataSource.value.find((l) => l.id === formData.value.priceListId)
      ?.name || "",
);
const productLabel = computed(
  () =>
    allProducts.value.find((p) => p.id === formData.value.productId)?.name || "",
);
const presentationLabel = computed(
  () =>
    presentationsDataSource.value.find(
      (p) => p.id === formData.value.productPresentationId,
    )?.name || "",
);

// Se puede decidir el precio especial cuando ya hay lista + presentación.
const canDecide = computed(
  () => !!formData.value.priceListId && !!formData.value.productPresentationId,
);

// Selección de la "tarjeta" de decisión (Acto 2).
const selectType = (type) => {
  if (selectedListIsFixed.value && type !== "FIJO") return;
  if (overrideType.value === type) return;
  overrideType.value = type;
  if (type === "FIJO") formData.value.marginPct = null;
  else formData.value.price = null;
};

// Vista previa EN VIVO del precio resultante. Es un cálculo de VISTA (no toca el
// motor ni ningún endpoint): fijo = exacto; margen sobre venta = costo ÷ (1−m).
const livePreview = computed(() => {
  const cost = costInfo.value.standardCost;
  if (overrideType.value === "FIJO") {
    const p = formData.value.price;
    if (p == null || p <= 0) return null;
    return {
      text: formatCOPValue(p),
      formula: "Precio fijo: este precio manda (no se recalcula ni se redondea).",
    };
  }
  const m = formData.value.marginPct;
  if (m == null) return null;
  if (selectedListType.value === "MARGIN") {
    if (m >= 100)
      return { text: "—", formula: "El margen sobre venta debe ser menor a 100%." };
    if (cost == null)
      return { text: "—", formula: "Falta el costo estándar para estimar el precio." };
    const price = cost / (1 - m / 100);
    return {
      text: "≈ " + formatCOPValue(price),
      formula: `costo ÷ (1 − ${m}%) = ${formatCOPValue(price)} (aprox.; se redondea al guardar según la lista).`,
    };
  }
  if (selectedListType.value === "DISCOUNT") {
    return {
      text: "se calcula al guardar",
      formula: `PVP fabricante × (1 − ${m}%) — el PVP fabricante lo tiene cada presentación.`,
    };
  }
  return null;
});

/** Filter products by selected brand (same pattern as ventas/purchaseOrders) */
const filteredProducts = computed(() => {
  if (!selectedBrandId.value) return [];
  if (selectedBrandId.value === NO_BRAND_ID) {
    return allProducts.value.filter((p) => !p.brandId);
  }
  return allProducts.value.filter((p) => p.brandId === selectedBrandId.value);
});

/** Format a raw COP value (not a cellInfo object) */
const formatCOPValue = (v) => formatCOP(v);

/** Load all products and extract brands (same pattern as ventas/purchaseOrders) */
const loadProducts = async () => {
  try {
    productsNotice.value = null;
    const r = await api().get("/api/v1/admin/Products", { params: { activeOnly: true } });
    const items = r.data?.items || r.data || [];
    // Nombres repetidos (p.ej. producto duplicado): agregar el código para
    // poder distinguirlos en el dropdown
    const nameCount = new Map();
    items.forEach((p) => nameCount.set(p.name, (nameCount.get(p.name) || 0) + 1));
    allProducts.value = items.map((p) => {
      const base = p.brandName ? `${p.name} [${p.brandName}]` : p.name;
      return {
        ...p,
        displayName: nameCount.get(p.name) > 1 ? `${base} — ${p.code}` : base,
      };
    });
    if (items.length === 0) {
      productsNotice.value =
        "No hay productos activos en el catálogo. Cree el producto (con sus presentaciones) en Catálogo → Productos antes de asignarle precio.";
    }
    // Extract unique brands
    const brandMap = new Map();
    items.forEach((p) => {
      if (p.brandId && p.brandName && !brandMap.has(p.brandId)) {
        brandMap.set(p.brandId, { id: p.brandId, name: p.brandName });
      }
    });
    const hasSinMarca = items.some((p) => !p.brandId);
    brandsDataSource.value = [
      ...(hasSinMarca ? [{ id: NO_BRAND_ID, name: "(Sin marca)" }] : []),
      ...[...brandMap.values()].sort((a, b) => a.name.localeCompare(b.name)),
    ];
  } catch (err) {
    console.error("Error loading products:", err);
    productsNotice.value =
      "No se pudieron cargar los productos (error del servidor). Recargue la página; si persiste, contacte soporte.";
  }
};

/** Load cost for current product+presentation */
const loadCost = async () => {
  if (formData.value.productId && formData.value.productPresentationId) {
    costInfo.value = await costsStore.lookup(
      formData.value.productId,
      formData.value.productPresentationId,
    );
  } else {
    costInfo.value = { standardCost: null, lastPurchaseCost: null };
  }
};

/** Vista previa: qué precio da HOY el motor para (lista, presentación) */
const loadPreview = async () => {
  preview.value = null;
  previewError.value = null;
  const { priceListId, productPresentationId } = formData.value;
  if (!priceListId || !productPresentationId) return;
  try {
    preview.value = await priceListsStore.resolve(
      priceListId,
      productPresentationId,
    );
  } catch (err) {
    previewError.value =
      err?.response?.data?.error || "No se pudo calcular un precio para esta lista.";
  }
};

/** When list changes: fixed lists only accept fixed overrides */
const onListChanged = async () => {
  if (selectedListIsFixed.value) overrideType.value = "FIJO";
  await loadPreview();
};

/** When brand changes: clear product, presentation, cost */
const onBrandChanged = (e) => {
  if (hydrating.value) return;
  if (e.value === e.previousValue) return;
  formData.value.productId = null;
  formData.value.productPresentationId = null;
  presentationsDataSource.value = [];
  costInfo.value = { standardCost: null, lastPurchaseCost: null };
  preview.value = null;
  previewError.value = null;
};

/** When product changes: load presentations, clear presentation and cost */
const onProductChanged = async (e) => {
  if (hydrating.value) return;
  formData.value.productPresentationId = null;
  costInfo.value = { standardCost: null, lastPurchaseCost: null };
  preview.value = null;
  previewError.value = null;
  presentationsNotice.value = null;
  if (e.value) {
    try {
      // Llamada directa (no el store, que traga errores): distinguir
      // "producto sin presentaciones" de "el endpoint falló"
      const r = await api().get(`/api/v1/admin/products/${e.value}/presentations/lookup`);
      presentationsDataSource.value = r.data || [];
      if (presentationsDataSource.value.length === 0) {
        presentationsNotice.value =
          "Este producto no tiene presentaciones (SKU): no se le puede asignar precio. Agregue la presentación en Catálogo → Productos → editar el producto.";
      }
    } catch (err) {
      console.error("Error loading presentations:", err);
      presentationsDataSource.value = [];
      presentationsNotice.value =
        "No se pudieron cargar las presentaciones del producto (error del servidor). Reintente; si persiste, contacte soporte.";
    }
  } else {
    presentationsDataSource.value = [];
  }
};

/** When presentation changes: load cost + preview */
const onPresentationChanged = async (e) => {
  if (hydrating.value) return;
  if (e.value) {
    await Promise.all([loadCost(), loadPreview()]);
  } else {
    costInfo.value = { standardCost: null, lastPurchaseCost: null };
    preview.value = null;
    previewError.value = null;
  }
};

onMounted(async () => {
  // Cargar listas (lookup liviano con listType) y productos en paralelo
  const [lists] = await Promise.all([
    priceListsStore.lookup().catch((err) => {
      console.error("Error loading price lists:", err);
      return [];
    }),
    loadProducts(),
  ]);
  priceListsDataSource.value = lists;
  listsLoaded.value = true;

  // Si es edición, cargar datos (bajo la guarda hydrating: el value-changed
  // de marca borraba el producto recién precargado)
  const id = route.params.id;
  if (id && id !== "new") {
    titulo.value = "Editar Precio";
    mode.value = "edit";
    loading.value = true;
    hydrating.value = true;
    try {
      const data = await itemsStore.getById(id);
      // Marca primero (dispara value-changed, ignorado por la guarda)
      const prod = allProducts.value.find((p) => p.id === data.productId);
      if (prod) {
        selectedBrandId.value = prod.brandId || NO_BRAND_ID;
      }
      formData.value = {
        priceListId: data.priceListId,
        productId: data.productId,
        productPresentationId: data.productPresentationId,
        price: data.price ?? null,
        marginPct: data.marginPct ?? null,
      };
      overrideType.value = data.price != null ? "FIJO" : "PCT";

      // Cargar presentaciones del producto
      if (data.productId) {
        const presentations = await presentacionesStore.lookupByProduct(data.productId);
        presentationsDataSource.value = presentations;
      }

      // Cargar costo + vista previa del motor
      await Promise.all([loadCost(), loadPreview()]);
    } catch (err) {
      console.error("Error loading price item:", err);
      if (window.msg) window.msg.error("Error", "Error al cargar el precio");
      else console.error("Error al cargar el precio");
      goBack();
    } finally {
      loading.value = false;
      await nextTick();
      hydrating.value = false;
    }
  } else {
    // NUEVO. Contexto de lista desde el hub (pestaña "Precios especiales"):
    // preselecciona la lista y calcula la vista previa.
    if (route.query.priceListId) {
      formData.value.priceListId = String(route.query.priceListId);
      if (selectedListIsFixed.value) overrideType.value = "FIJO";
      await loadPreview();
    }
    if (route.query.productId) {
    // Botón $ de la grid de Productos: precargar marca + producto (bloqueados)
    // y las presentaciones de ESE producto; con una sola, preseleccionarla.
    const prodId = route.query.productId;
    hydrating.value = true;
    try {
      const prod = allProducts.value.find((p) => p.id === prodId);
      if (prod) {
        selectedBrandId.value = prod.brandId || NO_BRAND_ID;
      }
      formData.value.productId = prodId;
      isProductReadonly.value = true;

      // Llamada directa (no el store, que traga errores) — mismo criterio que
      // onProductChanged: distinguir "sin presentaciones" de "endpoint falló"
      try {
        const r = await api().get(`/api/v1/admin/products/${prodId}/presentations/lookup`);
        presentationsDataSource.value = r.data || [];
        if (presentationsDataSource.value.length === 0) {
          presentationsNotice.value =
            "Este producto no tiene presentaciones (SKU): no se le puede asignar precio. Agregue la presentación en Catálogo → Productos → editar el producto.";
        } else if (presentationsDataSource.value.length === 1) {
          formData.value.productPresentationId = presentationsDataSource.value[0].id;
          await loadCost();
        }
      } catch (err) {
        console.error("Error loading presentations:", err);
        presentationsNotice.value =
          "No se pudieron cargar las presentaciones del producto (error del servidor). Reintente; si persiste, contacte soporte.";
      }
    } finally {
      await nextTick();
      hydrating.value = false;
    }
    }
  }
});

const save = async () => {
  const result = valGroup.value.instance.validate();
  if (!result.isValid) return;

  // El precio/margen ya no están dentro del DxValidationGroup (viven en las
  // tarjetas del Acto 2): se validan a mano.
  if (
    overrideType.value === "FIJO" &&
    (formData.value.price == null || formData.value.price <= 0)
  ) {
    if (window.msg)
      window.msg.error("Falta un dato", "Ingrese el precio fijo (mayor a 0).");
    return;
  }
  if (overrideType.value === "PCT" && formData.value.marginPct == null) {
    if (window.msg) window.msg.error("Falta un dato", "Ingrese el margen (%).");
    return;
  }

  // Exactamente uno según el tipo de override elegido
  const payload = {
    priceListId: formData.value.priceListId,
    productId: formData.value.productId,
    productPresentationId: formData.value.productPresentationId,
    price: overrideType.value === "FIJO" ? formData.value.price : null,
    marginPct: overrideType.value === "PCT" ? formData.value.marginPct : null,
  };

  loading.value = true;
  try {
    const id = route.params.id;
    if (mode.value === "edit" && id && id !== "new") {
      await itemsStore.update(id, payload);
    } else {
      await itemsStore.create(payload);
    }
    goBack();
  } catch (err) {
    console.error("Error saving price item:", err);
    if (err.response?.status === 409) {
      const msg409 =
        "Esta presentación ya tiene un precio especial en la lista. Edítelo en su lugar.";
      if (window.msg) window.msg.error("Error", msg409);
      else console.error(msg409);
    } else {
      const msgErr =
        "Error al guardar el precio: " +
        (err.response?.data?.error || err.message);
      if (window.msg) window.msg.error("Error", msgErr);
      else console.error(msgErr);
    }
  } finally {
    loading.value = false;
  }
};

// Vuelve al origen: si vino de la pestaña "Precios especiales" del hub
// (trae priceListId en el query), regresa a esa lista con la pestaña abierta;
// si no, a la grid suelta de precios.
const goBack = () => {
  const listId = route.query.priceListId;
  if (listId) {
    // Vino de la pestaña "Precios especiales" del hub → vuelve a esa lista.
    router.push({
      name: "price-list-form",
      params: { id: String(listId) },
      query: { tab: "special" },
    });
  } else if (route.query.productId) {
    // Vino del botón $ de la grid de Productos → vuelve a Productos.
    router.push({ name: "producto" });
  } else {
    // Origen por defecto: la Consulta de precios.
    router.push({ name: "price-list-items" });
  }
};
</script>

<style scoped>
.decision-card {
  border: 2px solid #dee2e6;
  border-radius: 8px;
  cursor: pointer;
  transition: border-color 0.15s, background-color 0.15s;
}
.decision-card:hover {
  border-color: var(--bs-primary, #0d6efd);
}
.decision-card.active {
  border-color: var(--bs-primary, #0d6efd);
  background-color: rgba(13, 110, 253, 0.06);
}
.decision-card.disabled {
  opacity: 0.55;
  cursor: not-allowed;
}
</style>
