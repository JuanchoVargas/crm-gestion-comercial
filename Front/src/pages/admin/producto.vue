<script setup>
import api from "@/utils/api";
import { buildDxCustomStore, formatCOP } from "@/utils/dx";
// NOTE: Legacy DxStore replaced gradually. New CustomStore will use product store loadProductsDx.
import { useRoute, useRouter } from "vue-router";
import NumberBox from "devextreme/ui/number_box";
import { ref, toRaw, computed, onMounted, getCurrentInstance, nextTick, watch } from "vue";
import { useProductoStore, useClasificadorStore, useAuthStore } from "@/stores";
import { useTenantStore } from "@/stores/modules/_tenant";
import { useBrandStore } from "@/stores/modules/_brand";
import PresentationSection from "@/components/crud/PresentationSection.vue";
import DxValidator, {
  DxRequiredRule,
  DxStringLengthRule,
} from "devextreme-vue/validator";
import {
  DxSelectBox,
  DxTextBox,
  DxTextArea,
  DxValidationGroup,
  DxNumberBox,
} from "devextreme-vue";
import {
  DxColumn,
  DxColumnChooser,
  DxExport,
  DxScrolling,
  DxFilterRow,
  DxDataGrid,
  DxGrouping,
  DxGroupItem,
  DxLookup,
  DxGroupPanel,
  DxLoadPanel,
  DxPager,
  DxPaging,
  DxSearchPanel,
  DxSorting,
  DxSummary,
} from "devextreme-vue/data-grid";
import { confirmAction, showDownloadOk, showError, showSuccess, showWarning } from "@/utils/confirm";
import { downloadBlobResponse } from "@/utils/download";
import { exportGridToExcel, nombreParaArchivo } from "@/utils/exportGrid";
import { escapeHtml, LIMITE_ARCHIVO_BYTES, MENSAJE_ARCHIVO_GRANDE, mensajeDeError, sinRespuesta } from "@/utils/errores";
import { fechaArchivoColombia } from "@/utils/fechas";
const route = useRoute(),
  router = useRouter(),
  storeProducto = useProductoStore(),
  storeClasificador = useClasificadorStore(),
  auth = useAuthStore(),
  tenantStore = useTenantStore(),
  brandStore = useBrandStore();
import { useProductPresentationsStore } from "@/stores";
import { usePriceListsStore } from "@/stores/modules/_priceLists";
import { useBrandPresentationStore } from "@/stores/modules/_brandPresentation";
const presentationsStore = useProductPresentationsStore();
const priceListsStore = usePriceListsStore();
const brandPresStore = useBrandPresentationStore();
const presentationSectionRef = ref(null);
const needsPresentationWarning = ref(false);

// ── Simulador de precio (motor Sprint 2) ──
// "Este galón en Lista Pública quedaría en $X" con desglose del cálculo.
const simLists = ref([]);
const simPres = ref([]);
const simListId = ref(null);
const simPresId = ref(null);
const simResult = ref(null);
const simError = ref(null);
// Estado "cero listas": sin listas activas no hay precio de venta que simular.
const simListsLoaded = ref(false);
const sinListas = computed(() => simListsLoaded.value && simLists.value.length === 0);
const SIN_LISTAS_MSG =
  "Aún no hay listas de precios creadas. Créelas en Precios de venta → Listas de precios.";

const simLevelLabel = (level) =>
  ({
    FIXED_OVERRIDE: "Precio fijo del producto",
    PRODUCT_OVERRIDE: "Precio especial del producto",
    BRAND_MARGIN: "Margen especial de la marca",
    LIST_GENERAL: "Margen general de la lista",
  })[level] || level;

const loadSimCatalogs = async () => {
  try {
    if (!simListsLoaded.value) {
      simLists.value = await priceListsStore.lookup();
      simListsLoaded.value = true;
    }
    if (!simPres.value.length && item.value?.id) {
      simPres.value = await presentationsStore.lookupByProduct(item.value.id);
    }
  } catch (e) {
    console.error("Error cargando catálogos del simulador", e);
  }
};

const runSimulation = async () => {
  simResult.value = null;
  simError.value = null;
  if (!simListId.value || !simPresId.value) return;
  try {
    simResult.value = await priceListsStore.resolve(
      simListId.value,
      simPresId.value,
    );
  } catch (e) {
    simError.value =
      e?.response?.data?.error || "No se pudo calcular un precio para esta lista.";
  }
};

const resetSimulator = () => {
  simPres.value = [];
  simListId.value = null;
  simPresId.value = null;
  simResult.value = null;
  simError.value = null;
};

let allSubgrupos = [];
let allGrupos = [];
let titulo = "Administración &raquo; Productos",
  valGroup = ref(null),
  especificos = ref([]),
  marcas = ref([]),
  // Solo marcas con el asistente completado (grupo + presentación): son las
  // únicas que pueden recibir un producto. `marcas` sigue siendo la lista
  // completa porque resuelve nombres en la grid y políticas de precio.
  marcasParametrizadas = ref([]),
  grupos = ref([]),
  subgrupos = ref([]),
  unidadesMedida = ref([]),
  item = ref({
    id: 0,
    brandId: null,
    productGroupId: null,
    productSubgroupId: null,
    unitOfMeasureId: null,
    manufacturerRef: null,
    nombre: null,
    descripcion: null,
    pricingModeOverride: null,
    customDiscountPct: null,
    customMarginPct: null,
    activo: true,
    creadoEl: null,
    creadoPor: null,
    editadoEl: null,
    editadoPor: null,
  }),
  item_copy = Clone(item.value);

// Desplegable de Marca del formulario: solo parametrizadas, PERO en edición se
// agrega siempre la marca actual del producto — si quedó sin parametrizar por un
// cambio posterior, el producto viejo no puede quedarse sin marca visible.
const marcasSelect = computed(() => {
  const base = marcasParametrizadas.value || [];
  const actualId = item.value.brandId;
  if (!actualId || base.some((b) => b.id === actualId)) return base;
  const actual = (marcas.value || []).find((b) => b.id === actualId);
  return actual ? [...base, actual] : base;
});

// Estado vacío accionable: sin marcas parametrizadas no hay nada que elegir.
const sinMarcasParametrizadas = computed(
  () => (marcasParametrizadas.value || []).length === 0,
);
const SIN_MARCAS_MSG =
  "No hay marcas parametrizadas. Configure primero una marca en Catálogo → Marcas (asistente de 5 pasos).";

const getBrandPolicy = () => {
  if (!item.value.brandId || !marcas.value?.length) return null;
  return marcas.value.find(m =>
    m.id === item.value.brandId ||
    m.id === item.value.brandId?.toString() ||
    m.id?.toString() === item.value.brandId
  );
};

// PVP de captura manual obligatoria cuando la política efectiva no puede derivarlo
// (espeja CostResolutionService.SuggestPvp: solo deriva bajo Costo+Margen con margen > 0)
const pvpRequired = computed(() => {
  const brand = getBrandPolicy();
  const mode = item.value.pricingModeOverride ?? brand?.pricingMode ?? 0;
  const margin = item.value.customMarginPct ?? brand?.defaultMarginPct;
  return !(mode === 0 && margin > 0);
});

// ── Presentaciones en BORRADOR (alta de producto en un solo flujo) ──
// Antes de que el producto exista, sus presentaciones se capturan aquí en local
// y viajan en el POST /Products (items[]). El SKU lo asigna el servidor al guardar.
const draftPresentations = ref([]); // [{brandPresentationId, displayName, pc, pvp, supplierCode}]
const draftAvailableAll = ref([]);  // presentaciones activas de la marca
const draftAdding = ref(false);
const draftNew = ref({ brandPresentationId: null, pc: null, pvp: null, supplierCode: null });

// Disponibles = presentaciones activas de la marca que aún no se agregaron.
const draftAvailable = computed(() => {
  const used = new Set(draftPresentations.value.map((d) => d.brandPresentationId));
  return draftAvailableAll.value.filter((bp) => !used.has(bp.id));
});

const resetDraftPresentations = () => {
  draftPresentations.value = [];
  draftAvailableAll.value = [];
  draftAdding.value = false;
  draftNew.value = { brandPresentationId: null, pc: null, pvp: null, supplierCode: null };
};

const loadDraftAvailable = async () => {
  if (!item.value.brandId) { draftAvailableAll.value = []; return; }
  try {
    const r = await brandPresStore.fetchByBrand(item.value.brandId);
    draftAvailableAll.value = (r || []).filter((bp) => bp.isActive);
  } catch (e) {
    console.error("No se pudieron cargar las presentaciones de la marca", e);
    draftAvailableAll.value = [];
  }
};

const startDraftAdd = async () => {
  if (!item.value.brandId) {
    showError("Seleccione la marca del producto antes de agregar presentaciones.");
    return;
  }
  draftNew.value = { brandPresentationId: null, pc: null, pvp: null, supplierCode: null };
  await loadDraftAvailable();
  if (!draftAvailableAll.value.length) {
    showError("Esta marca no tiene presentaciones parametrizadas. Configúrelas en el asistente de la marca (Catálogo → Marcas).");
    return;
  }
  if (!draftAvailable.value.length) {
    showError("Ya agregó todas las presentaciones disponibles de la marca.");
    return;
  }
  draftAdding.value = true;
};

const confirmDraftAdd = () => {
  const n = draftNew.value;
  if (!n.brandPresentationId) { showError("Seleccione una presentación"); return; }
  if (n.pc == null || n.pc < 0) { showError("Ingrese el PC (precio de costo, neto sin IVA)"); return; }
  if (pvpRequired.value && n.pvp == null) { showError("Ingrese el PVP fabricante (referencia, captura manual)."); return; }
  const bp = draftAvailableAll.value.find((x) => x.id === n.brandPresentationId);
  draftPresentations.value.push({
    brandPresentationId: n.brandPresentationId,
    displayName: bp?.displayName || "",
    pc: n.pc,
    pvp: n.pvp ?? null,
    supplierCode: n.supplierCode || null,
  });
  draftAdding.value = false;
  needsPresentationWarning.value = false;
};

const removeDraftPresentation = (idx) => {
  draftPresentations.value.splice(idx, 1);
};

// ── Anti-duplicado: aviso en vivo si ya existe un producto con ese nombre en la
// marca (el backend lo valida igual con 409; esto es el atajo antes de guardar). ──
const dupWarning = ref(null);
let dupTimer = null;
const runDuplicateCheck = async () => {
  dupWarning.value = null;
  const name = (item.value.nombre || "").trim();
  if (!name || !item.value.brandId) return;
  try {
    const results = await storeProducto.lookupProducts(name, 25);
    const dup = (results || []).find(
      (p) =>
        p.brandId === item.value.brandId &&
        (p.name || "").trim().toUpperCase() === name.toUpperCase() &&
        String(p.id) !== String(item.value.id),
    );
    if (dup) dupWarning.value = `Ya existe un producto "${dup.name}" en esta marca. Evite crearlo de nuevo.`;
  } catch (e) {
    // silencioso: el backend valida igual (409 al guardar)
  }
};
watch(
  () => [item.value.nombre, item.value.brandId],
  () => {
    if (hydrating.value) return;
    clearTimeout(dupTimer);
    dupTimer = setTimeout(runDuplicateCheck, 400);
  },
);

let panelData = null,
  panelGrid = null,
  searchDebounce = null,
  lastSearch = undefined,
  dxStore = ref(null),
  // Exportar el catálogo (oct 2026): sale lo que la grid tiene filtrado (buscador +
  // filtros por columna), con las presentaciones de cada producto en una columna,
  // separadas por "; " (los nombres ya llevan coma decimal: "GALÓN 3,785 lt").
  // Si todas las filas son de una sola marca, el archivo lleva su nombre:
  // catalogo_TONNER_20261006.xlsx; si no, catalogo_productos_20261006.xlsx.
  onExporting = (e) => {
    const marcasExportadas = new Set();
    exportGridToExcel(e, {
      sheetName: "Catálogo",
      // Oculta en la grid (ya está el contador "N pres."), pero siempre sale en el Excel
      extraColumns: [{ dataField: "presentaciones", header: "Presentaciones", width: 45, value: (fila) => fila.presentaciones }],
      // La marca se toma de los datos de la fila (no de la celda), así vale aunque la columna no se vea
      customizeCell: ({ gridCell }) => {
        if (gridCell?.rowType === "data" && gridCell.data?.marca) marcasExportadas.add(gridCell.data.marca);
      },
      fileName: () => {
        const fecha = fechaArchivoColombia();
        return marcasExportadas.size === 1
          ? `catalogo_${nombreParaArchivo([...marcasExportadas][0])}_${fecha}.xlsx`
          : `catalogo_productos_${fecha}.xlsx`;
      },
    });
  },
  customizeColumns = () => {
    // console.log("customizeColumns!");
    // columns[0].width = 70;
  },
  grid = null,
  onInitialized = (o) => {
    grid = o.component;
  },
  // Buscador general (sep 2026): mismo patrón que Existencias — un campo arriba de
  // la grid, ?search= filtrado en el servidor (código, nombre, ref., marca, grupo,
  // subgrupo, presentación; sin tildes) con debounce de 300 ms. Desde 2 caracteres;
  // se combina con los filtros por columna.
  productSearch = ref(""),
  effectiveSearch = () => {
    const s = productSearch.value?.trim() || "";
    return s.length >= 2 ? s : undefined;
  },
  refreshIfSearchChanged = () => {
    const s = effectiveSearch();
    if (s === lastSearch) return;
    lastSearch = s;
    if (grid) grid.refresh();
  },
  onSearchInput = () => {
    if (searchDebounce) clearTimeout(searchDebounce);
    searchDebounce = setTimeout(refreshIfSearchChanged, 300);
  },
  clearSearch = () => {
    productSearch.value = "";
    if (searchDebounce) clearTimeout(searchDebounce);
    refreshIfSearchChanged();
  },
  getData = () => {
    dxStore.value = buildDxCustomStore({
      // Con prefijo /api: en prod la API es una app IIS montada en /api y las
      // URLs sin ese prefijo caen en el fallback SPA (POST a index.html = 405).
      endpoint: "/api/producto/dx",
      key: "id",
      // La búsqueda APLICADA (la que ya filtró la grid tras el debounce), no lo que va
      // escrito: así la exportación siempre coincide con lo que se ve.
      extraParams: () => ({
        search: lastSearch,
      }),
      onLoading: function (loadOptions) {
        $("#grid").lock("Cargando");
      },
      onLoaded: function () {
        if ($("#data") != null) $("#data").unlock();
        if ($("#grid") != null) $("#grid").unlock();
      },
    });
  },
  active = async (data) => {
    try {
      const ok = await confirmAction(
        `¿Realmente desea ${
          data.activo ? "desactivar" : "activar"
        } el producto "${data.nombre}"?`,
      );
      if (!ok) return;
      panelGrid = $("#grid");
      panelGrid.lock(
        `${data.activo ? "Desactivando" : "Activando"}, un momento por favor`,
        async function () {
          await storeProducto.toggleActivo(data);
          cancel(function () {
            grid.refresh();
          });
        },
      );
    } catch (e) {
      console.error("Error activando/desactivando producto", e);
    }
  },
  deleteProduct = async (data) => {
    try {
      const ok = await confirmAction(
        `¿Está seguro de que desea eliminar el producto "${data.nombre}"? Esta acción no se puede deshacer.`,
      );
      if (!ok) return;
      panelGrid = $("#grid");
      panelGrid.lock(
        `Eliminando producto, un momento por favor`,
        async function () {
          await storeProducto.delete(data.id);
          cancel(function () {
            grid.refresh();
          });
        },
      );
    } catch (e) {
      console.error("Error eliminando producto", e);
      console.error("Error al eliminar el producto:", e.message || e);
    }
  },
  goToPrices = (data) => {
    router.push({
      name: "price-list-item-form",
      params: { id: "new" },
      query: { productId: data.id },
    });
  },
  start = async (data) => {
    // console.clear();
    panelData = $("#data");
    panelGrid = $("#grid");
    resetSimulator(); // el simulador es por-producto

    // Editando
    if (typeof data !== "undefined") {
      $("#tit-action").text("Editar producto");
      hydrating.value = true;
      // Assign properties directly to maintain reactivity
      item.value.id = data.id || 0;
      item.value.nombre = data.nombre || data.name || null;
      item.value.descripcion = data.descripcion || data.description || null;
      item.value.activo = data.activo !== undefined ? data.activo : true;
      item.value.brandId = data.brandId || null;
      item.value.productGroupId = data.productGroupId || null;
      item.value.productSubgroupId = data.productSubgroupId || null;
      item.value.unitOfMeasureId = data.unitOfMeasureId || null;
      item.value.manufacturerRef = data.manufacturerRef || null;
      item.value.pricingModeOverride = data.pricingModeOverride ?? null;
      item.value.customDiscountPct = data.customDiscountPct ?? null;
      item.value.customMarginPct = data.customMarginPct ?? null;
      item.value.creadoEl = data.creadoEl || null;
      item.value.creadoPor = data.creadoPor || null;
      item.value.editadoEl = data.editadoEl || null;
      item.value.editadoPor = data.editadoPor || null;

      // Con la marca ya cargada, las listas quedan pobladas y la clasificación
      // del producto se puede validar contra ellas sin pisarla.
      await loadBrandParams(item.value.brandId);
      pruneInvalidClassification();
      // Precarga las listas para que el simulador muestre el estado "cero listas"
      // sin que el usuario tenga que abrir el desplegable.
      loadSimCatalogs();
      hydrating.value = false;
    } else {
      $("#tit-action").text("Nuevo producto");
      hydrating.value = false;
      item.value = Clone(item_copy);
      resetDraftPresentations();
    }
    panelGrid.fadeOut("normal", async function () {
      await nextTick();
      panelData.fadeIn("normal", function () {
        // panelGrid.unlock();
      });
    });
  },
  cancel = (cb) => {
    // console.clear();
    panelData = $("#data");
    panelGrid = $("#grid");
    panelData.fadeOut("normal", function () {
      panelData.clear();
      panelGrid.fadeIn("normal", function () {
        item.value = Clone(item_copy);
        resetDraftPresentations();
        valGroup.value.instance.reset();
        $(".nb.dx-numberbox").each(function () {
          var el = $(this);
          let instance = NumberBox.getInstance(el);
          instance.reset();
        });
        if (typeof cb === "function") cb();
      });
    });
  },
  save = async () => {
    let result = valGroup.value.instance.validate();
    if (!result.isValid) {
      $.scrollTo($(".dx-invalid:first"), {
        duration: 600,
        offset: -110,
      });
      return;
    }
    // Anti-duplicado: si ya se detectó un producto con ese nombre en la marca,
    // no dejar crear/guardar (el backend lo rechaza igual con 409).
    if (dupWarning.value) {
      showError(dupWarning.value);
      return;
    }
    const isNew = !item.value.id || item.value.id === 0;
    if (isNew) {
      // Alta en un solo flujo: exigir >=1 presentación en borrador y validarlas.
      if (draftAdding.value) {
        showError("Termine de agregar la presentación en curso (✓) o cancélela (✕) antes de guardar.");
        return;
      }
      if (!draftPresentations.value.length) {
        needsPresentationWarning.value = true;
        showError("Agregue al menos una presentación (con código de proveedor, PC y PVP fabricante) antes de guardar el producto.");
        return;
      }
      if (!item.value.productGroupId) {
        showError("Seleccione el grupo del producto: es necesario para generar el SKU de las presentaciones.");
        return;
      }
      for (const d of draftPresentations.value) {
        if (d.pc == null || d.pc < 0) { showError(`Falta el PC de "${d.displayName}".`); return; }
        if (pvpRequired.value && d.pvp == null) { showError(`Falta el PVP fabricante de "${d.displayName}".`); return; }
      }
      needsPresentationWarning.value = false;
    } else {
      // Editar: verificar que el producto ya tenga presentaciones.
      try {
        const presResp = await api().get(`/api/v1/admin/Products/${item.value.id}/presentations`);
        const presentations = presResp.data?.items || [];
        if (presentations.length === 0) {
          needsPresentationWarning.value = true;
          const { confirmAction: confirm2 } = await import("@/utils/confirm");
          await confirm2("Debe agregar al menos una presentación antes de guardar el producto.");
          return;
        }
      } catch (e) {
        console.warn("No se pudieron verificar presentaciones", e);
      }
      needsPresentationWarning.value = false;
    }
    {
      panelData.lock(
        `${isNew ? "Creando" : "Actualizando"} producto`,
        async function () {
          let dto = item.value;
          // Alta en un solo flujo: las presentaciones en borrador viajan en el POST.
          dto.items = isNew
            ? draftPresentations.value.map((d) => ({
                brandPresentationId: d.brandPresentationId,
                pc: d.pc,
                pvp: d.pvp,
                supplierCode: d.supplierCode,
              }))
            : undefined;
          let r;
          try {
            r = await storeProducto.procesar(dto);
          } catch (e) {
            // 409 = producto duplicado (mismo nombre en la marca) u otro error de
            // guardado: desbloquear el form y mostrar el mensaje del servidor.
            panelData.unlock();
            showError(escapeHtml(e?.response?.data?.error || "No se pudo guardar el producto."));
            return;
          }
          // El cliente quiere VER los SKUs que nacieron — al guardar, confirmación
          // con los SKUs de todas las presentaciones.
          try {
            let skus = [];
            if (isNew) {
              // El create devuelve items[] con el sku ya asignado por el servidor.
              skus = (r?.items || [])
                .filter((p) => p.sku)
                .map((p) => ({ sku: p.sku, name: p.displayName }));
            } else {
              const lk = await api().get(`/api/v1/admin/Products/${item.value.id}/presentations/lookup`);
              skus = (lk.data || []).filter((p) => p.sku).map((p) => ({ sku: p.sku, name: p.name }));
            }
            if (skus.length > 0) {
              showSuccess(
                `Producto guardado con ${skus.length} presentación(es):<br>` +
                  skus.map((p) => `<b>${p.sku}</b> — ${p.name}`).join("<br>"),
                "SKUs del producto",
              );
            }
          } catch (e) {
            console.warn("No se pudieron listar los SKUs del producto", e);
          }
          cancel(function () {
            // panelData.unlock();
            grid.refresh();
          });
        },
      );
    }
  };

// ── Excel Import / Template ──
const fileInput = ref(null);
const importing = ref(false);
const importResults = ref(null);
const previewMode = ref(false);
const previewResults = ref(null);
const pendingFile = ref(null);
// Oct 2026: igual que en Existencias, la vista previa sale debajo de la lista de productos y no se
// veía. Al llegar, la página baja sola hasta ella. La tarjeta lleva scroll-margin-top (ver <style>)
// para no quedar tapada por el menú superior, que en escritorio se queda fijo al bajar.
const previewCard = ref(null);
const scrollToPreview = async () => {
	await nextTick(); // espera a que la tarjeta (v-if) exista en la página
	previewCard.value?.scrollIntoView({ behavior: "smooth", block: "start" });
};

// C1 (cliente 16/07): la plantilla es POR MARCA — el botón abre un modal que
// pide la marca y el servidor genera el Excel con los desplegables limitados
// a la parametrización de esa marca (subgrupos dependientes del grupo).
const templateModalVisible = ref(false);
const templateBrandId = ref(null);
const templateDownloading = ref(false);

const downloadTemplate = async () => {
	// La plantilla solo tiene sentido para marcas parametrizadas: sus desplegables
	// SON la parametrización de la marca (grupo → subgrupo → presentación).
	if (!marcasParametrizadas.value?.length) {
		try {
			marcasParametrizadas.value = await brandStore.lookupBrands(
				{ activeOnly: true, configuredOnly: true },
				{ hideErrors: true }, // un solo aviso: el de esta pantalla, con el motivo
			);
		} catch (e) {
			showError(escapeHtml(mensajeDeError(e, "No se pudieron cargar las marcas.")));
			return;
		}
	}
	templateBrandId.value = null;
	templateModalVisible.value = true;
};

const confirmTemplateDownload = async () => {
	if (!templateBrandId.value) {
		showWarning("Seleccione la marca de la lista.");
		return;
	}
	templateDownloading.value = true;
	try {
		// hideErrors: el aviso lo da esta pantalla (uno solo, con el motivo del servidor)
		const response = await api({ hideErrors: true }).get(
			`/api/v1/admin/Products/template/brand/${templateBrandId.value}`,
			{ responseType: "blob" },
		);
		const brand =
			marcasParametrizadas.value.find((b) => b.id === templateBrandId.value) ||
			marcas.value.find((b) => b.id === templateBrandId.value);
		// El nombre lo manda el servidor (Content-Disposition); el de acá es el
		// respaldo si el header no llega (p.ej. sin CORS expuesto).
		const fileName = downloadBlobResponse(
			response,
			`plantilla_productos_${brand?.code || "marca"}.xlsx`,
		);
		templateModalVisible.value = false;
		showDownloadOk(fileName);
	} catch (e) {
		// api.js ya convirtió el cuerpo blob al JSON del servidor (p.ej. marca sin parametrizar)
		showError(escapeHtml(mensajeDeError(e, "Error al descargar la plantilla.")));
	} finally {
		templateDownloading.value = false;
	}
};

const triggerFileInput = () => {
	fileInput.value?.click();
};

const onFileSelected = async (event) => {
	const file = event.target.files?.[0];
	if (!file) return;
	// Oct 2026: el API acepta hasta 10 MB; por encima, IIS puede responder un 404 que confunde
	if (file.size > LIMITE_ARCHIVO_BYTES) {
		showWarning(MENSAJE_ARCHIVO_GRANDE);
		fileInput.value.value = "";
		return;
	}

	// Step 1: Preview mode
	importing.value = true;
	importResults.value = null;
	previewResults.value = null;
	previewMode.value = false;
	try {
		const formData = new FormData();
		formData.append("file", file);
		const response = await api({ hideErrors: true }).post("/api/v1/admin/Products/import?preview=true", formData, {
			headers: { "Content-Type": "multipart/form-data" },
		});
		previewResults.value = response.data;
		pendingFile.value = file;
		previewMode.value = true;
		scrollToPreview(); // sin await: el finally libera el botón IMPORTAR de una vez
	} catch (e) {
		showError(escapeHtml(mensajeDeError(e, "Error al procesar el archivo.")));
	} finally {
		importing.value = false;
		fileInput.value.value = "";
	}
};

const hasMissingReferences = () => {
	if (!previewResults.value?.missingReferences) return false;
	const mr = previewResults.value.missingReferences;
	return mr.brands?.length > 0 || mr.groups?.length > 0 || mr.subgroups?.length > 0 || mr.units?.length > 0;
};

const confirmImport = async () => {
	if (!pendingFile.value) return;

	const ok = await confirmAction(`¿Confirmar la importación de <b>${previewResults.value.validRows}</b> producto(s)?<br><br>Se crearán los productos con su presentación base y registro de costos.`);
	if (!ok) return;

	importing.value = true;
	try {
		const formData = new FormData();
		formData.append("file", pendingFile.value);
		const response = await api({ hideErrors: true }).post("/api/v1/admin/Products/import", formData, {
			headers: { "Content-Type": "multipart/form-data" },
		});
		importResults.value = response.data;
		previewMode.value = false;
		previewResults.value = null;
		pendingFile.value = null;
		if (response.data.created > 0) {
			showSuccess(`Se importaron <b>${response.data.created}</b> producto(s) exitosamente.${response.data.failed > 0 ? ` <b>${response.data.failed}</b> fila(s) con errores.` : ""}`, "Importación completa");
			if (grid) grid.refresh();
		} else if (response.data.failed > 0) {
			showWarning(`No se importó ningún producto. <b>${response.data.failed}</b> fila(s) con errores.<br><br>Revise los detalles abajo.`, "Importación con errores");
		} else {
			showWarning("El archivo no contiene filas de datos para importar.", "Archivo vacío");
		}
	} catch (e) {
		showError(escapeHtml(sinRespuesta(e) ? "Se perdió la conexión al confirmar la carga. Antes de repetirla, revise si quedó aplicada." : mensajeDeError(e, "Error al importar el archivo.")));
	} finally {
		importing.value = false;
	}
};

const cancelImport = () => {
	previewMode.value = false;
	previewResults.value = null;
	pendingFile.value = null;
};

const downloadErrorReport = async () => {
	if (!pendingFile.value) return;
	try {
		const formData = new FormData();
		formData.append("file", pendingFile.value);
		const response = await api({ hideErrors: true }).post("/api/v1/admin/Products/import?preview=true&format=excel", formData, {
			headers: { "Content-Type": "multipart/form-data" },
			responseType: "blob",
		});
		const now = new Date();
		const ts = `${now.getFullYear()}${String(now.getMonth()+1).padStart(2,'0')}${String(now.getDate()).padStart(2,'0')}_${String(now.getHours()).padStart(2,'0')}${String(now.getMinutes()).padStart(2,'0')}${String(now.getSeconds()).padStart(2,'0')}`;
		// Acá manda el nombre local: lleva marca de tiempo para no pisar descargas
		// anteriores (el servidor los llama a todos "errores_importacion.xlsx").
		downloadBlobResponse(
			response,
			`errores_importacion_productos_${ts}.xlsx`,
			{ preferServerName: false },
		);
	} catch (e) {
		showError(escapeHtml(mensajeDeError(e, "Error al descargar el reporte de errores.")));
	}
};

// Parametrización de marca: los dropdowns solo ofrecen lo habilitado en el wizard
const brandParams = ref({ groups: [], subgroups: [] });

// Al abrir un producto existente los tres ids (marca/grupo/subgrupo) se asignan
// de una vez, pero la parametrización de la marca se trae por API. Sin esta
// guarda el watcher de grupo corre antes de que llegue, no encuentra el
// subgrupo en una lista todavía vacía y lo pisa con null → al guardar se perdía
// la clasificación. Durante la hidratación los watchers solo pueblan las listas;
// la validación la hace start() cuando ya tiene los datos de la marca.
const hydrating = ref(false);

const applyBrandFilter = () => {
  const gIds = brandParams.value.groups.map((x) => x.productGroupId);
  grupos.value = allGrupos.filter((g) => gIds.includes(g.id));
  applyGroupFilter();
};

const applyGroupFilter = () => {
  const sgIds = brandParams.value.subgroups.map((x) => x.productSubgroupId);
  subgrupos.value = allSubgrupos.filter(
    (s) => s.productGroupId === item.value.productGroupId && sgIds.includes(s.id)
  );
};

// Carga la parametrización de la marca y refresca las listas de grupo/subgrupo.
const loadBrandParams = async (brandId) => {
  if (!brandId) {
    brandParams.value = { groups: [], subgroups: [] };
    grupos.value = [];
    subgrupos.value = [];
    return;
  }
  try {
    const [g, s] = await Promise.all([
      api().get("/api/v1/admin/Brands/" + brandId + "/groups"),
      api().get("/api/v1/admin/Brands/" + brandId + "/subgroups"),
    ]);
    brandParams.value = { groups: g.data || [], subgroups: s.data || [] };
  } catch (e) {
    brandParams.value = { groups: [], subgroups: [] };
  }
  applyBrandFilter();
};

// Descarta grupo/subgrupo que no pertenezcan a la parametrización vigente.
// Solo debe llamarse con brandParams ya cargado.
const pruneInvalidClassification = () => {
  if (item.value.productGroupId && !grupos.value.find((x) => x.id === item.value.productGroupId)) {
    item.value.productGroupId = null;
  }
  if (item.value.productSubgroupId && !subgrupos.value.find((s) => s.id === item.value.productSubgroupId)) {
    item.value.productSubgroupId = null;
  }
};

watch(() => item.value.brandId, async (brandId) => {
  if (hydrating.value) return; // start() carga y valida explícitamente
  await loadBrandParams(brandId);
  pruneInvalidClassification();
  // Producto nuevo: los borradores de presentación pertenecen a la marca anterior.
  if (!item.value.id) {
    resetDraftPresentations();
    if (brandId) await loadDraftAvailable();
  }
});

watch(() => item.value.productGroupId, () => {
  applyGroupFilter();
  if (hydrating.value) return; // el subgrupo del producto aún no se ha validado
  // Limpiar subgrupo si no pertenece al grupo seleccionado
  if (item.value.productSubgroupId) {
    const exists = subgrupos.value.find(s => s.id === item.value.productSubgroupId);
    if (!exists) item.value.productSubgroupId = null;
  }
});

onMounted(async () => {
  // console.clear();
  $("#grid").lock("Cargando");

  // Cargar marcas: la lista completa (nombres en la grid, políticas) y la de
  // marcas parametrizadas del servidor (las únicas que admiten producto nuevo).
  try {
    await brandStore.fetchBrands();
    marcas.value = brandStore.brands;
  } catch (e) {
    console.warn("No se pudieron cargar marcas", e);
  }
  try {
    marcasParametrizadas.value = await brandStore.lookupBrands({
      activeOnly: true,
      configuredOnly: true,
    });
  } catch (e) {
    console.warn("No se pudieron cargar las marcas parametrizadas", e);
    marcasParametrizadas.value = [];
  }

  // Cargar catálogo nuevo (grupos/subgrupos/unidades del modelo F1)
  try {
    const [g, s, u] = await Promise.all([
      api().get("/api/v1/admin/product-groups", { params: { activeOnly: true } }),
      api().get("/api/v1/admin/product-subgroups", { params: { activeOnly: true } }),
      api().get("/api/v1/admin/units-of-measure", { params: { activeOnly: true } }),
    ]);
    allGrupos = g.data?.items || g.data || [];
    allSubgrupos = s.data?.items || s.data || [];
    unidadesMedida.value = u.data?.items || u.data || [];
    grupos.value = [];
    subgrupos.value = [];
  } catch (e) {
    console.warn("Error al cargar catálogo", e);
  }

  if (auth.esSuperAdmin) {
    try {
      await tenantStore.fetchTenants();
    } catch (e) {
      console.warn("No se pudieron cargar tenants", e);
    }
  }
  getData();
});
</script>
<template>
  <div class="container content">
    <div class="card data hidden" id="data">
      <div class="card-header main d-flex justify-content-between">
        <span>
          <i class="fa-solid fa-gears"></i>
          <span v-html="titulo" /> &raquo;
          <span id="tit-action">Nuevo producto</span>
        </span>
      </div>

      <DxValidationGroup ref="valGroup">
        <div class="card-body pt-3 pb-4">
          <div class="row">
            <div class="col-md-4 mb-1">
              <label class="tit">Marca</label>
              <DxSelectBox
                id="brandId"
                :data-source="marcasSelect"
                :grouped="false"
                :min-search-length="1"
                :search-enabled="true"
                v-model="item.brandId"
                :show-clear-button="true"
                :show-data-before-search="true"
                class="form-control"
                placeholder="Marca"
                value-expr="id"
                display-expr="name"
                item-template="brand"
                :no-data-text="SIN_MARCAS_MSG"
              >
                <template #brand="{ data }">
                  {{ data.name }}
                </template>
              </DxSelectBox>
              <div
                v-if="sinMarcasParametrizadas && !item.brandId"
                class="alert alert-warning py-2 mt-1 mb-0 small"
                id="aviso-sin-marcas"
              >
                <i class="fa-solid fa-triangle-exclamation me-1"></i>{{ SIN_MARCAS_MSG }}
              </div>
              <small v-else-if="!item.id" class="text-muted">
                Solo se listan marcas parametrizadas (con grupos y presentaciones).
              </small>
            </div>
            <div class="col-md-4 mb-1">
              <label class="tit">Grupo</label>
              <DxSelectBox
                id="productGroupId"
                :data-source="grupos"
                :search-enabled="true"
                v-model="item.productGroupId"
                :show-clear-button="true"
                class="form-control"
                :placeholder="item.brandId ? 'Seleccione grupo (parametrizado en la marca)' : 'Seleccione una marca primero'"
                value-expr="id"
                display-expr="name"
              />
            </div>
            <div class="col-md-4 mb-1">
              <label class="tit">Subgrupo</label>
              <DxSelectBox
                id="productSubgroupId"
                :data-source="subgrupos"
                :search-enabled="true"
                v-model="item.productSubgroupId"
                :show-clear-button="true"
                class="form-control"
                placeholder="Seleccione subgrupo"
                value-expr="id"
                display-expr="name"
              />
            </div>
            <div class="col-md-4 mb-1">
              <label class="tit">Unidad base</label>
              <DxSelectBox
                id="unitOfMeasureId"
                :data-source="unidadesMedida"
                :search-enabled="true"
                v-model="item.unitOfMeasureId"
                :show-clear-button="true"
                class="form-control"
                placeholder="Seleccione unidad"
                value-expr="id"
                display-expr="name"
              />
            </div>
            <div class="col-md-4 mb-1">
              <label class="tit">Casa matriz (ref. fabricante)</label>
              <DxTextBox
                id="manufacturerRef"
                v-model="item.manufacturerRef"
                :show-clear-button="true"
                class="form-control"
                placeholder="Referencia del fabricante"
              />
            </div>
            <div class="col-md-12 mb-2">
              <label class="tit">Nombre</label>
              <DxTextBox
                id="nombre"
                value-change-event="keyup"
                :show-clear-button="true"
                v-model="item.nombre"
                class="form-control"
                placeholder="Nombre"
              >
                <DxValidator>
                  <DxRequiredRule />
                  <DxStringLengthRule :min="3" />
                </DxValidator>
              </DxTextBox>
              <div v-if="dupWarning" class="alert alert-warning py-2 mt-1 mb-0 small" id="aviso-duplicado">
                <i class="fa-solid fa-triangle-exclamation me-1"></i>{{ dupWarning }}
              </div>
            </div>
            <div class="col-md-12 mb-2">
              <label class="tit">Descripción</label>
              <DxTextArea
                :height="110"
                :max-length="400"
                value-change-event="keyup"
                :show-clear-button="true"
                id="descripcion"
                v-model="item.descripcion"
                class="form-control"
                placeholder="Descripción"
              >
                <DxValidator>
                  <DxRequiredRule />
                </DxValidator>
              </DxTextArea>
            </div>
          </div>

          <!-- La Política de Precios (excepción por producto) se retiró de la UI
               (2026-07-29). El precio de venta se define en las Listas de precios;
               el PVP fabricante de cada presentación es siempre de captura manual. -->

        </div>
      </DxValidationGroup>

      <!-- Sección de Presentaciones (solo si el producto ya está guardado) -->
      <div v-if="item.id" class="card-body pt-3 pb-4 border-top">
        <PresentationSection ref="presentationSectionRef" :product-id="item.id" :readonly="false" :pvp-required="pvpRequired" />
        <div v-if="needsPresentationWarning" class="alert alert-warning mt-2">
          <i class="fa-solid fa-triangle-exclamation me-1"></i>
          Debe crear al menos una presentación antes de guardar el producto.
        </div>
      </div>
      <!-- Alta en un solo flujo: presentaciones en BORRADOR antes de guardar.
           Viajan en el POST del producto; el SKU lo asigna el servidor al guardar. -->
      <div v-else class="card-body pt-3 pb-4 border-top">
        <div class="d-flex justify-content-between align-items-center mb-2">
          <h5 class="mb-0">
            <i class="fa-solid fa-boxes-stacked me-1"></i>
            Presentaciones y precios (netos sin IVA)
          </h5>
          <button
            type="button"
            class="btn btn-sm btn-primary"
            :disabled="!item.brandId || draftAdding"
            @click="startDraftAdd"
          >
            <i class="fa-solid fa-plus"></i> Agregar
          </button>
        </div>

        <div v-if="!item.brandId" class="alert alert-info py-2 mb-0">
          <i class="fa-solid fa-info-circle me-1"></i>
          Seleccione la marca del producto (arriba) para agregar sus presentaciones.
        </div>

        <template v-else>
          <!-- Captura de una presentación en borrador -->
          <div v-if="draftAdding" class="row g-2 align-items-end mb-3 p-2 border rounded bg-white">
            <div class="col-md-4">
              <label class="form-label mb-1">Presentación (de la marca)</label>
              <DxSelectBox
                v-model:value="draftNew.brandPresentationId"
                :data-source="draftAvailable"
                display-expr="displayName"
                value-expr="id"
                placeholder="Seleccione..."
                no-data-text="No hay más presentaciones de la marca por agregar."
              />
            </div>
            <div class="col-md-3">
              <label class="form-label mb-1">PC — Precio de costo</label>
              <DxNumberBox v-model:value="draftNew.pc" :min="0" format="$ #,##0.##" />
            </div>
            <div class="col-md-3">
              <label class="form-label mb-1">
                PVP fabricante (referencia)
                <span v-if="pvpRequired" class="text-danger">*</span>
                <small class="text-muted">(captura manual)</small>
              </label>
              <DxNumberBox v-model:value="draftNew.pvp" :min="0" format="$ #,##0.##" />
            </div>
            <div class="col-md-3">
              <label class="form-label mb-1">
                Código proveedor <small class="text-muted">(opcional)</small>
              </label>
              <DxTextBox v-model:value="draftNew.supplierCode" placeholder="Ej. ABC-123" />
            </div>
            <div class="col-md-2 d-flex gap-1">
              <button type="button" class="btn btn-sm btn-main" title="Agregar" @click="confirmDraftAdd">
                <i class="fa-solid fa-check"></i>
              </button>
              <button type="button" class="btn btn-sm btn-gray" title="Cancelar" @click="draftAdding = false">
                <i class="fa-solid fa-times"></i>
              </button>
            </div>
          </div>

          <!-- Presentaciones agregadas (en borrador) -->
          <table v-if="draftPresentations.length" class="table table-sm align-middle">
            <thead>
              <tr>
                <th>SKU</th>
                <th>Presentación</th>
                <th>Cód. proveedor</th>
                <th class="text-end">PC (costo)</th>
                <th class="text-end">PVP fabricante</th>
                <th></th>
              </tr>
            </thead>
            <tbody>
              <tr v-for="(d, i) in draftPresentations" :key="d.brandPresentationId">
                <td><span class="badge bg-secondary">se asigna al guardar</span></td>
                <td>{{ d.displayName }}</td>
                <td>{{ d.supplierCode || "—" }}</td>
                <td class="text-end">{{ formatCOP(d.pc) }}</td>
                <td class="text-end">{{ d.pvp != null ? formatCOP(d.pvp) : "—" }}</td>
                <td class="text-end">
                  <button type="button" class="btn btn-sm btn-outline-danger" title="Quitar" @click="removeDraftPresentation(i)">
                    <i class="fa-solid fa-trash"></i>
                  </button>
                </td>
              </tr>
            </tbody>
          </table>

          <div v-else-if="!draftAdding" class="alert alert-warning mb-0 py-2">
            <i class="fa-solid fa-triangle-exclamation me-1"></i>
            Agregue al menos una presentación (con código de proveedor, PC y PVP fabricante) antes de guardar.
          </div>
        </template>
      </div>

      <!-- Simulador de precio (motor Sprint 2): "este galón en Lista Pública
           quedaría en $X" con el desglose del cálculo -->
      <div v-if="item.id" class="card-body pt-3 pb-4 border-top" id="simulador-precio">
        <h6 class="fw-bold mb-2">
          <i class="fa-solid fa-calculator me-1"></i> ¿A cuánto se vende este producto?
          <small class="text-muted ms-2 fw-normal"
            >precio de venta según lista (manda el precio especial del producto;
            si no hay, el margen de la marca; y si no, el margen general de la
            lista)</small
          >
        </h6>
        <div v-if="sinListas" class="alert alert-info mb-0">
          <i class="fa-solid fa-circle-info me-1"></i>{{ SIN_LISTAS_MSG }}
        </div>
        <div v-else class="row g-2">
          <div class="col-md-5">
            <label class="form-label">Lista de precios</label>
            <DxSelectBox
              v-model:value="simListId"
              :data-source="simLists"
              display-expr="name"
              value-expr="id"
              placeholder="Seleccione lista..."
              :search-enabled="true"
              search-expr="name"
              :element-attr="{ id: 'sim-lista' }"
              @opened="loadSimCatalogs"
              @value-changed="runSimulation"
            />
          </div>
          <div class="col-md-5">
            <label class="form-label">Presentación</label>
            <DxSelectBox
              v-model:value="simPresId"
              :data-source="simPres"
              display-expr="name"
              value-expr="id"
              placeholder="Seleccione presentación..."
              :search-enabled="true"
              search-expr="name"
              :element-attr="{ id: 'sim-presentacion' }"
              @opened="loadSimCatalogs"
              @value-changed="runSimulation"
            />
          </div>
        </div>
        <div
          v-if="simResult"
          id="sim-resultado"
          class="rounded p-3 mt-3"
          style="background-color: #e8f5e9; border: 1px solid #c8e6c9"
        >
          <small class="d-block mb-1" style="color: #2e7d32">
            Precio en {{ simResult.priceListName }}
          </small>
          <strong style="font-size: 1.4rem">{{
            formatCOP(simResult.finalPrice)
          }}</strong>
          <span class="ms-2 badge bg-secondary">{{
            simLevelLabel(simResult.level)
          }}</span>
          <div class="text-muted small mt-1">
            {{ simResult.formula }}
          </div>
        </div>
        <div
          v-else-if="simError"
          id="sim-error"
          class="rounded p-3 mt-3"
          style="background-color: #fdecea; border: 1px solid #f5c6cb"
        >
          <small style="color: #b71c1c">
            <i class="fa-solid fa-triangle-exclamation me-1"></i>{{ simError }}
          </small>
        </div>
      </div>

      <!-- El acordeón "Opciones avanzadas" (excepción de política de precios por
           producto) se retiró de la UI (decisión cliente 2026-07-29): el precio de
           venta se maneja 100% desde las Listas de precios. El PVP fabricante de
           cada presentación es SIEMPRE manual. Los campos del modelo se conservan. -->

      <div class="card-footer">
        <div class="d-flex justify-content-between align-items-center">
          <a class="btn btn-gray" @click.prevent="cancel"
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
          <span v-html="titulo" />
        </span>
        <span class="d-flex gap-2 align-items-center">
          <button type="button" class="btn btn-trans" @click.prevent="downloadTemplate" title="Descargar plantilla Excel">
            <i class="fa-solid fa-file-excel"></i>&nbsp;PLANTILLA
          </button>
          <button type="button" class="btn btn-trans" @click.prevent="triggerFileInput" :disabled="importing" title="Importar productos desde Excel">
            <i class="fa-solid fa-file-import"></i>&nbsp;{{ importing ? 'IMPORTANDO...' : 'IMPORTAR' }}
          </button>
          <input type="file" ref="fileInput" accept=".xlsx" style="display:none" @change="onFileSelected" />
          <button
            type="button"
            class="btn btn-trans"
            @click.prevent="start()"
            title="Nuevo"
          >
            <i class="fa-solid fa-square-plus"></i>NUEVO
          </button>
        </span>
      </div>

      <div class="card-body pt-3 pb-4">
        <div class="input-group mb-3" id="product-search">
          <span class="input-group-text"><i class="fa-solid fa-magnifying-glass"></i></span>
          <input
            type="search"
            class="form-control"
            v-model="productSearch"
            placeholder="Buscar por código, referencia, nombre, marca, grupo o presentación..."
            autocomplete="off"
            @input="onSearchInput"
            @keyup.enter="onSearchInput"
          />
          <button v-if="productSearch" type="button" class="btn btn-outline-secondary" @click="clearSearch" title="Limpiar">
            <i class="fa-solid fa-xmark"></i>
          </button>
        </div>
        <div class="row">
          <div class="col">
            <!-- <h2 class="font-weight-normal text-7 mb-1 color-main"><strong class="font-weight-semibold">Indicadores</strong> Principal o Interna</h2> -->
            <!-- <DxDataGrid id="gridContainer" :customize-columns="customizeColumns" :data-source="dxStore" key-expr="id" :show-borders="true"></DxDataGrid> -->
            <DxDataGrid
              :customize-columns="customizeColumns"
              :data-source="dxStore"
              :hover-state-enabled="true"
              :remote-operations="true"
              :word-wrap-enabled="true"
              :row-alternation-enabled="true"
              :show-borders="false"
              id="gridContainer"
              @initialized="onInitialized"
              @exporting="onExporting"
            >
              <DxLoadPanel :enabled="false" />
              <DxExport :enabled="true" />
              <!-- <DxColumnChooser :enabled="true" mode="dragAndDrop" />
							<DxGrouping :auto-expand-all="true" />
							<DxGroupPanel :visible="true" :allow-column-dragging="true" />
							<DxScrolling row-rendering-mode="virtual" />
							<DxSearchPanel :visible="false" :highlight-case-sensitive="false" /> -->
              <DxColumnChooser :enabled="true" />
              <DxSorting mode="single" /><!-- single, multiple, none" -->
              <DxSummary>
                <DxGroupItem
                  summary-type="count"
                  column="group_type_name"
                  display-format="{0}"
                />
              </DxSummary>
              <DxPaging :page-size="15" />
              <DxPager
                :visible="true"
                :show-info="true"
                :show-page-size-selector="false"
                :show-navigation-buttons="true"
                :allowed-page-sizes="[15, 50, 'Todos']"
                info-text="{2} productos (página {0} de {1})"
              />
              <DxColumn
                data-field="id"
                caption="Id"
                :visible="false"
                :width="80"
                :allow-filtering="false"
                :allow-sorting="true"
                alignment="center"
                :show-in-column-chooser="false"
              />
              <DxColumn
                data-field="codigo"
                caption="Código"
                :width="120"
                :visible="true"
                :allow-hiding="false"
              />
              <DxColumn
                data-field="nombre"
                caption="Producto"
                :min-width="130"
                :visible="true"
                cell-template="productoTpl"
              />
              <!-- Ref. fabricante: oculta por defecto para no recargar la grid; se activa desde el selector de columnas -->
              <DxColumn
                data-field="referencia"
                caption="Ref. fabricante"
                :width="120"
                :visible="false"
              />
              <template #productoTpl="{ data }">
                {{ data.data.nombre }}
                <span v-if="data.data.presentationCount > 0" class="badge bg-secondary ms-1" style="font-size: 0.75em;">
                  {{ data.data.presentationCount }} pres.
                </span>
                <span v-else class="badge bg-warning text-dark ms-1" style="font-size: 0.75em;">
                  Sin pres.
                </span>
              </template>
              <!-- Marca como texto del servidor (oct 2026): se filtra desde el encabezado
                   igual que Grupo/Subgrupo y sale con nombre en la exportación. -->
              <DxColumn
                data-field="marca"
                caption="Marca"
                :width="120"
                :allow-hiding="false"
              />
              <!-- Presentaciones: oculta en la grid (ya está el contador "N pres."), activable
                   desde el selector de columnas; SIEMPRE sale en la exportación del catálogo. -->
              <DxColumn
                data-field="presentaciones"
                caption="Presentaciones"
                :min-width="160"
                :visible="false"
                :allow-filtering="false"
                :allow-header-filtering="false"
                :allow-sorting="false"
              />
              <DxColumn
                data-field="groupName"
                caption="Grupo"
                :width="120"
                :visible="true"
              />
              <DxColumn
                data-field="subgroupName"
                caption="Subgrupo"
                :width="120"
                :visible="true"
              />
              <DxColumn
                data-field="unitName"
                caption="Unidad"
                :width="90"
                :visible="true"
              />
              <DxColumn
                data-field="descripcion"
                caption="Descripción"
                :min-width="115"
                :visible="true"
              />
              <!-- Columna Tenant visible solo a SuperAdmin -->
              <DxColumn
                v-if="auth.esSuperAdmin"
                data-field="tenantId"
                caption="Tenant"
                :width="160"
                :allow-filtering="true"
              >
                <DxLookup
                  :data-source="tenantStore.tenants"
                  value-expr="id"
                  display-expr="code"
                />
              </DxColumn>
              <DxColumn
                :width="100"
                data-field="activo"
                caption="Activo"
                alignment="center"
                :visible="true"
                cell-template="tpl1"
              >
                <DxLookup
                  :data-source="$si_no"
                  value-expr="value"
                  display-expr="name"
                />
              </DxColumn>
              <template #tpl1="{ data }">
                <span v-if="data.data.activo">SI</span>
                <span v-else>NO</span>
              </template>
              <DxColumn
                :width="150"
                alignment="center"
                :show-in-column-chooser="false"
                :allow-exporting="false"
                cell-template="tpl"
                caption=""
                name="cmds"
                :fixed="true"
                fixed-position="right"
              />
              <template #tpl="{ data }">
                <span class="cmds">
                  <!-- Precios: habilitado en el piloto desde Sprint 2 (motor de listas) -->
                  <a
                    title="Precios"
                    class="cmd-item color-main-600"
                    @click.prevent="goToPrices(data.data)"
                    href="#"
                  >
                    <i class="fa-solid fa-dollar-sign"></i>
                  </a>
                  <a
                    title="Editar"
                    class="cmd-item color-main-600"
                    @click.prevent="start(data.data)"
                    href="#"
                  >
                    <i class="fa-solid fa-pen-to-square"></i>
                  </a>
                  <a
                    v-if="data.data.activo"
                    title="Desactivar"
                    class="cmd-item color-main-600"
                    @click.prevent="active(data.data, false)"
                    href="#"
                  >
                    <i class="fa-regular fa-square-check"></i>
                  </a>
                  <a
                    v-else
                    title="Activar"
                    class="cmd-item color-main-600"
                    @click.prevent="active(data.data, true)"
                    href="#"
                  >
                    <i class="fa-regular fa-square-minus"></i>
                  </a>
                  <a
                    title="Eliminar"
                    class="cmd-item color-danger"
                    @click.prevent="deleteProduct(data.data)"
                    href="#"
                  >
                    <i class="fa-solid fa-trash"></i>
                  </a>
                </span>
              </template>
            </DxDataGrid>
          </div>
        </div>
      </div>
    </div>

    <!-- Import Preview -->
    <!-- Modal: elegir marca para la plantilla Excel (C1) -->
    <div v-if="templateModalVisible" class="modal show d-block" style="background-color: rgba(0, 0, 0, 0.5); z-index: 1060">
      <div class="modal-dialog">
        <div class="modal-content">
          <div class="modal-header">
            <h5 class="modal-title"><i class="fa-solid fa-file-excel me-2"></i>Plantilla de productos por marca</h5>
            <button type="button" class="btn-close" @click="templateModalVisible = false"></button>
          </div>
          <div class="modal-body">
            <!-- Oct 2026: el cliente pidió esta plantilla esperando su catálogo y le salió
                 vacía. Es para cargar productos NUEVOS; el catálogo sale de Exportar. -->
            <div class="alert alert-info py-2 small" id="template-help">
              <i class="fa-solid fa-circle-info me-1"></i>
              Esta plantilla es para <b>cargar productos nuevos</b> y sale <b>vacía a propósito</b>:
              trae solo los encabezados y las listas de Grupo, Subgrupo (según el grupo) y
              Presentación de la marca elegida.
              <div class="mt-1">
                Para sacar los productos que <b>ya existen</b> (su catálogo), cierre esta ventana,
                busque o filtre la marca en la lista de productos y use el botón
                <b>Exportar todo a Excel</b> de la lista (el ícono de Excel junto al selector de
                columnas, no este botón PLANTILLA).
              </div>
            </div>
            <label class="form-label">Marca <span class="text-danger">*</span></label>
            <DxSelectBox
              v-model:value="templateBrandId"
              :data-source="marcasParametrizadas"
              :display-expr="(b) => (b ? `${b.shortCode ?? '--'} - ${b.name}` : '')"
              value-expr="id"
              placeholder="Seleccione la marca"
              :search-enabled="true"
              search-expr="name"
              :no-data-text="SIN_MARCAS_MSG"
            />
            <div
              v-if="sinMarcasParametrizadas"
              class="alert alert-warning py-2 mt-2 mb-0 small"
            >
              <i class="fa-solid fa-triangle-exclamation me-1"></i>{{ SIN_MARCAS_MSG }}
            </div>
          </div>
          <div class="modal-footer">
            <button class="btn btn-gray" @click="templateModalVisible = false">
              <i class="fa-solid fa-circle-xmark me-1"></i>Cancelar
            </button>
            <button class="btn btn-main" @click="confirmTemplateDownload" :disabled="templateDownloading">
              <i class="fa-solid fa-download me-1"></i>{{ templateDownloading ? "GENERANDO..." : "DESCARGAR" }}
            </button>
          </div>
        </div>
      </div>
    </div>

    <div class="card mt-3 import-preview-card" ref="previewCard" v-if="previewMode && previewResults">
      <div class="card-header main d-flex justify-content-between align-items-center">
        <span><i class="fa-solid fa-magnifying-glass me-1"></i> Vista Previa de Importación</span>
        <button class="btn btn-sm btn-outline-secondary" @click="cancelImport"><i class="fa-solid fa-xmark"></i></button>
      </div>
      <div class="card-body">
        <div class="mb-3">
          <span class="badge bg-success me-2" style="font-size: 0.9em;">Listos: {{ previewResults.validRows }}</span>
          <span class="badge bg-danger me-2" style="font-size: 0.9em;">Errores: {{ previewResults.errorRows }}</span>
          <span class="badge bg-secondary" style="font-size: 0.9em;">Total procesados: {{ previewResults.totalProcessed }}</span>
        </div>

        <!-- Missing references warning -->
        <div v-if="hasMissingReferences()" class="alert alert-warning py-2 mb-3">
          <strong><i class="fa-solid fa-triangle-exclamation me-1"></i> Referencias no encontradas en el sistema:</strong>
          <ul class="mb-0 mt-1">
            <li v-if="previewResults.missingReferences.brands?.length">
              <strong>Marcas:</strong> {{ previewResults.missingReferences.brands.join(', ') }}
            </li>
            <li v-if="previewResults.missingReferences.groups?.length">
              <strong>Grupos:</strong> {{ previewResults.missingReferences.groups.join(', ') }}
            </li>
            <li v-if="previewResults.missingReferences.subgroups?.length">
              <strong>Subgrupos:</strong> {{ previewResults.missingReferences.subgroups.join(', ') }}
            </li>
            <li v-if="previewResults.missingReferences.units?.length">
              <strong>Unidades:</strong> {{ previewResults.missingReferences.units.join(', ') }}
            </li>
          </ul>
        </div>

        <!-- Valid products preview -->
        <div v-if="previewResults.preview?.length" class="mb-3">
          <h6 class="fw-bold">Productos a importar:</h6>
          <table class="table table-sm table-bordered">
            <thead class="table-light">
              <tr><th>Fila</th><th>Código</th><th>Nombre</th><th>Marca</th><th>Grupo</th><th>Subgrupo</th><th>Unidad</th><th>Presentaciones</th></tr>
            </thead>
            <tbody>
              <tr v-for="r in previewResults.preview" :key="r.row">
                <td>{{ r.row }}</td>
                <td>{{ r.code }}</td>
                <td>{{ r.name }}</td>
                <td>{{ r.brand }}</td>
                <td>{{ r.group }}</td>
                <td>{{ r.subgroup }}</td>
                <td>{{ r.unit }}</td>
                <td>
                  <template v-if="r.presentations?.length">
                    <span v-for="(p, i) in r.presentations" :key="i" class="badge bg-info me-1" style="font-size: 0.8em;">
                      {{ p.name }} ({{ p.quantity }})
                    </span>
                  </template>
                  <span v-else class="text-muted">Solo base</span>
                </td>
              </tr>
            </tbody>
          </table>
        </div>

        <!-- Error rows -->
        <div v-if="previewResults.errorRows > 0" class="mb-3">
          <div class="d-flex justify-content-between align-items-center mb-2">
            <h6 class="fw-bold text-danger mb-0">Filas con errores:</h6>
            <button type="button" class="btn btn-sm btn-outline-danger" @click="downloadErrorReport">
              <i class="fa-solid fa-file-excel me-1"></i>Descargar Errores ({{ previewResults.errorRows }})
            </button>
          </div>
          <table class="table table-sm table-bordered">
            <thead class="table-light">
              <tr><th>Fila</th><th>Código</th><th>Nombre</th><th>Error</th></tr>
            </thead>
            <tbody>
              <tr v-for="r in previewResults.rows.filter(r => !r.success)" :key="r.row" class="table-danger">
                <td>{{ r.row }}</td>
                <td>{{ r.code }}</td>
                <td>{{ r.name }}</td>
                <td>{{ r.error }}</td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>
      <div class="card-footer d-flex justify-content-between">
        <button class="btn btn-gray" @click="cancelImport">
          <i class="fa-solid fa-circle-xmark me-1"></i>Cancelar
        </button>
        <button class="btn btn-main" @click="confirmImport" :disabled="previewResults.validRows === 0 || importing">
          {{ importing ? 'IMPORTANDO...' : `Confirmar Importación (${previewResults.validRows} productos)` }}
          <i class="fa-solid fa-check ms-1" v-if="!importing"></i>
        </button>
      </div>
    </div>

    <!-- Import Results (after confirmed import) -->
    <div class="card mt-3" v-if="importResults">
      <div class="card-header d-flex justify-content-between align-items-center">
        <span><i class="fa-solid fa-file-import me-1"></i> Resultados de importación</span>
        <button class="btn btn-sm btn-outline-secondary" @click="importResults = null"><i class="fa-solid fa-xmark"></i></button>
      </div>
      <div class="card-body">
        <div class="mb-2">
          <span class="badge bg-success me-2">Creados: {{ importResults.created }}</span>
          <span class="badge bg-danger me-2">Errores: {{ importResults.failed }}</span>
          <span class="badge bg-secondary">Total procesados: {{ importResults.totalProcessed }}</span>
        </div>
        <table v-if="importResults.rows?.length" class="table table-sm table-bordered">
          <thead>
            <tr><th>Fila</th><th>Código</th><th>Nombre</th><th>Estado</th><th>Error</th></tr>
          </thead>
          <tbody>
            <tr v-for="r in importResults.rows" :key="r.row" :class="r.success ? '' : 'table-danger'">
              <td>{{ r.row }}</td>
              <td>{{ r.code }}</td>
              <td>{{ r.name }}</td>
              <td><span :class="r.success ? 'text-success' : 'text-danger'">{{ r.success ? 'OK' : 'Error' }}</span></td>
              <td>{{ r.error || '' }}</td>
            </tr>
          </tbody>
        </table>
      </div>
    </div>

    <div class="card mt-4" v-if="$conf.debug">
      <div class="card-body">
        <span class="font-weight-semibold">item:</span> {{ item }}<br /><span
          class="font-weight-semibold"
          >item_copy:</span
        >
        {{ item_copy }}
      </div>
    </div>
  </div>
</template>

<style scoped>
/* Oct 2026: mismo margen que la vista previa de Existencias (inventoryStock.vue): al bajar sola, la
   deja debajo del menú superior. En escritorio (>= 992 px) el menú queda fijo al bajar: ~153 px
   (stickyHeaderContainerHeight 150 en header.vue + bordes) y hasta ~170 px entre 992 y 1024 px;
   180 px deja aire. Por debajo de 992 px el menú no queda fijo. */
.import-preview-card {
	scroll-margin-top: 180px;
}
@media (max-width: 991.98px) {
	.import-preview-card {
		scroll-margin-top: 12px;
	}
}
</style>
