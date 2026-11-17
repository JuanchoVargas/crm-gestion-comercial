<!--
  Frente 3 — buscador rápido de Producto + Presentación (autocompletado con
  búsqueda remota). A diferencia de ProductPicker (cascada Marca→Grupo→
  Subgrupo→Producto→Presentación), este componente resuelve producto y
  presentación en UNA sola selección, buscando por código, nombre, marca,
  referencia de fabricante, código de proveedor o presentación.
  Pensado para "agregar línea rápido": al seleccionar, emite el ítem y se
  limpia para la siguiente búsqueda (no mantiene un valor fijo).

  Uso:
    <ProductPresentationSearch @select="onQuickAdd" />

  Fix 2026-09-01 (Bloque 1 — "solo deja agregar una línea"): antes el
  componente se auto-destruía cambiando su :key DENTRO del handler
  selection-changed del propio widget (se desmontaba mientras DevExtreme aún
  terminaba de procesar la selección). Ahora el widget se conserva y se limpia
  con `reset()` fuera de la pila del evento; además el foco queda en el
  buscador, listo para el siguiente producto.
-->
<template>
	<DxSelectBox
		class="product-presentation-search"
		:data-source="dataSource"
		:search-enabled="true"
		:min-search-length="2"
		:search-timeout="300"
		display-expr="displayText"
		value-expr="productPresentationId"
		:disabled="disabled"
		placeholder="Buscar por código, nombre, marca o presentación..."
		no-data-text="Sin resultados"
		@selection-changed="onSelectionChanged"
	/>
</template>

<script setup>
import { DxSelectBox } from "devextreme-vue/select-box";
import CustomStore from "devextreme/data/custom_store";
import api from "@/utils/api";

const props = defineProps({
	disabled: { type: Boolean, default: false },
	// Compras/OC: pide al backend la existencia actual (stock + stockDetail por
	// bodega) para mostrarla al seleccionar el producto.
	includeStock: { type: Boolean, default: false },
	// Compras/OC: pide el costo conocido (último costo de compra y costo
	// estándar vigentes) para pre-llenar el costo unitario de la línea.
	includeCost: { type: Boolean, default: false },
});
const emit = defineEmits(["select"]);

const dataSource = new CustomStore({
	key: "productPresentationId",
	load: async (loadOptions) => {
		const term = (loadOptions.searchValue || "").trim();
		if (term.length < 2) return [];
		try {
			const r = await api().get("/api/v1/admin/products/search-presentations", {
				params: {
					q: term,
					limit: 20,
					includeStock: props.includeStock || undefined,
					includeCost: props.includeCost || undefined,
				},
			});
			return r.data || [];
		} catch (e) {
			console.error("ProductPresentationSearch: error buscando", e);
			return [];
		}
	},
});

// Guarda de reentrada: reset() dispara selection-changed con selectedItem=null
// (ignorado por el `!item`), pero además evita emitir dos veces si DevExtreme
// re-disparara el evento durante la limpieza.
let clearing = false;

const onSelectionChanged = (e) => {
	const item = e.selectedItem;
	if (!item || clearing) return;
	emit("select", { ...item });
	clearing = true;
	// Limpiar FUERA de la pila del evento del widget (no desmontarlo).
	setTimeout(() => {
		try {
			e.component.reset();
			e.component.focus();
		} catch { /* widget ya destruido (p.ej. se cerró el formulario) */ }
		clearing = false;
	}, 0);
};
</script>
