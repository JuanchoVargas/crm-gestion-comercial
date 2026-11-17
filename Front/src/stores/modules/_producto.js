import api from "@/utils/api";
import { defineStore } from "pinia";
import { useLocalStorage } from "@vueuse/core";
import { dxLoad } from "@/utils/dx";
import { useAuthStore } from "@/stores";

export const useProductoStore = defineStore({
  id: "Producto",
  state: () => ({
    items: useLocalStorage("productos", []),
  }),
  actions: {
    limpiar() {
      this.items = [];
    },
    // DevExtreme loader for products grid (prefiere endpoint moderno si está disponible)
    async loadProductsDx(loadOptions, extra = {}) {
      try {
        return await dxLoad("/api/v1/admin/Products/dx", loadOptions, extra);
      } catch (e) {
        // fallback a legado si aún se usa el endpoint viejo (con prefijo /api:
        // en prod la API está montada en /api y sin prefijo el SPA fallback da 405)
        const r = await api().post("/api/producto/dx", loadOptions);
        return r.data;
      }
    },
    // Simple lookup for dropdowns (no DevExtreme overhead)
    async lookupProducts(search = "", take = 50) {
      try {
        const response = await api().get("/api/v1/admin/products/lookup", {
          params: { search, take },
        });
        return response.data || [];
      } catch (e) {
        console.error("Error looking up products:", e);
        return [];
      }
    },
    async all() {
      if (this.items.length > 0) return this.items;
      return await api()
        .get(`/api/producto/all`)
        .then(async (r) => {
          this.items = r.data;
          return this.items;
        });
    },
    async procesar(dto) {
      // Usar el endpoint moderno
      const auth = useAuthStore();
      const isEdit =
        dto.id &&
        dto.id !== 0 &&
        dto.id !== "00000000-0000-0000-0000-000000000000";
      const endpoint = isEdit ? `/api/v1/admin/Products/${dto.id}` : "/api/v1/admin/Products";
      const method = isEdit ? "put" : "post";

      // Generar código automático si no existe
      const code = dto.codigo || `PROD-${Date.now()}`;

      // Mapear campos del frontend al backend
      const payload = {
        id: dto.id || "00000000-0000-0000-0000-000000000000",
        tenantId: auth.user?.tenantId || "",
        code: code,
        name: dto.nombre || "",
        description: dto.descripcion || "",
        category: dto.categoria || "",
        unitPrice: dto.precioUnitario || 0,
        unitOfMeasure: dto.unidadMedida || "UN",
        brandId: dto.brandId || null,
        // Catálogo nuevo (F1)
        productGroupId: dto.productGroupId || null,
        productSubgroupId: dto.productSubgroupId || null,
        unitOfMeasureId: dto.unitOfMeasureId || null,
        manufacturerRef: dto.manufacturerRef || null,
        // Alta en un solo flujo: presentaciones capturadas junto con el producto.
        // Solo se envían en creación; en edición van por su propio endpoint (items
        // undefined → el backend no toca las presentaciones existentes).
        items:
          Array.isArray(dto.items) && dto.items.length
            ? dto.items.map((it) => ({
                presentationId: it.brandPresentationId ?? it.presentationId,
                pc: it.pc,
                pvp: it.pvp ?? null,
                supplierCode: it.supplierCode || null,
              }))
            : undefined,
        // Pricing policy override (Phase 2)
        pricingModeOverride: dto.pricingModeOverride ?? null,
        customDiscountPct: dto.customDiscountPct ?? null,
        customMarginPct: dto.customMarginPct ?? null,
        isActive: dto.activo !== undefined ? dto.activo : true,
        isDeleted: false,
        createdAt: dto.creadoEl || new Date().toISOString(),
        updatedAt: isEdit ? new Date().toISOString() : null,
        createdBy: dto.creadoPor || auth.user?.username || "",
        updatedBy: isEdit ? auth.user?.username || "" : null,
      };

      return await api()
        [method](endpoint, payload)
        .then((r) => {
          this.limpiar();
          return r.data;
        });
    },
    async toggleActivo(prod) {
      const action = prod.activo ? "deactivate" : "activate";
      return await api().post(`/api/v1/admin/Products/${prod.id}/${action}`);
    },
    async delete(id) {
      try {
        await api().delete(`/api/v1/admin/Products/${id}`);
        this.limpiar();
        return true;
      } catch (e) {
        console.error("Error deleting product:", e);
        throw e;
      }
    },
    async porId(id) {
      if (this.items.length <= 0) await this.all();
      return this.items.find((o) => o.id == id);
    },
    async productosPorDependenciaId(dependenciaId) {
      let items = await this.all();
      // console.log("departamentos =>", items);
      return items.filter((o) => o.dependenciaId == dependenciaId);
    },
  },
});
