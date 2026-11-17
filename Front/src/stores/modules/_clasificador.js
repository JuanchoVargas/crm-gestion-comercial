import api from "@/utils/api";
import { defineStore } from "pinia";
import { dxLoad } from "@/utils/dx";
import { useLocalStorage } from "@vueuse/core";
export const useClasificadorStore = defineStore({
  id: "clasificador",
  state: () => ({
    // Transitional cache (legacy naming). Items ahora se llenan desde endpoints versionados /api/v1
    items: useLocalStorage("clasificadores", []),
    itemsTipos: useLocalStorage("clasificadoresTipos", []),
    // items: [],
    // itemsTipos: [],
  }),
  getters: {
    count(state) {
      return state.items.length;
    },
    areas(state) {
      console.log("ITEMS =>", state.items);
      return state.items.filter((o) => o.tipoId == 6 && o.activo);
    },
    generales(state) {
      return state.items.filter((o) => o.tipoId == 7 && o.activo);
    },
    especificos(state) {
      return state.items.filter((o) => o.tipoId == 8 && o.activo);
    },
  },
  actions: {
    limpiar() {
      this.items = [];
      this.itemsTipos = [];
    },
    // ----- NUEVOS MÉTODOS SOBRE ENDPOINTS VERSIONADOS -----
    legacyMap(list) {
      return (list || []).map((x) => ({
        id: x.id,
        nombre: x.name,
        codigo: x.code,
        descripcion: x.description,
        padreId: x.parentId,
        tipoId: x.typeId,
        activo: x.isActive,
      }));
    },
    async tipos() {
      if (this.itemsTipos.length) return this.itemsTipos;
      const r = await api().get("/api/v1/ClassifierTypes");
      // r.data.items => { id, code, name, isActive, isHierarchical, scope }
      this.itemsTipos =
        r.data?.items?.map((t) => ({
          id: t.id,
          codigo: t.code,
          nombre: t.name,
          activo: t.isActive,
          jerarquico: t.isHierarchical,
          scope: t.scope,
        })) || [];
      return this.itemsTipos;
    },
    async cargar(ids = []) {
      if (this.items.length) return this.items;
      if (ids && ids.length) {
        // batch query by typeIds
        const qr = await api().post("/api/v1/Classifiers/query", {
          typeIds: ids,
        });
        this.items = this.legacyMap(qr.data.items || []);
        return this.items;
      }
      // fallback: get all active (no type filter) -> discourage large loads
      const r = await api().get("/api/v1/Classifiers", {
        params: { activeOnly: true },
      });
      this.items = this.legacyMap(r.data.items || []);
      return this.items;
    },
    async cargarPor(ids = []) {
      // for explicit typeIds each call (no cache)
      const qr = await api().post("/api/v1/Classifiers/query", {
        typeIds: ids,
      });
      return this.legacyMap(qr.data.items || []);
    },
    async porId(id) {
      const r = await api().get(`/api/v1/Classifiers/${id}`);
      const x = r.data;
      return {
        id: x.id,
        nombre: x.name,
        codigo: x.code,
        descripcion: x.description,
        padreId: x.parentId,
        tipoId: x.typeId,
        activo: true,
      };
    },
    async cargarExcepto(ids = []) {
      // Exclude types: load all (inefficient) then filter in memory for legacy parity
      const r = await api().get("/api/v1/Classifiers", {
        params: { activeOnly: true },
      });
      let list = this.legacyMap(r.data.items || []);
      if (ids && ids.length) list = list.filter((x) => !ids.includes(x.tipoId));
      this.items = list;
      return list;
    },
    async cargarDonde(ids = [], nombre = null) {
      // Using query endpoint with search
      const body = {
        typeIds: ids && ids.length ? ids : null,
        q: nombre,
        activeOnly: true,
      };
      const qr = await api().post("/api/v1/Classifiers/query", body);
      return this.legacyMap(qr.data.items || []);
    },
    // Nuevo helper por código de tipo (ej: "product_group")
    async loadByTypeCode(typeCode) {
      if (!typeCode) return [];
      await this.tipos();
      const tipo = this.itemsTipos.find(
        (t) => (t.codigo || "").toLowerCase() === typeCode.toLowerCase()
      );
      if (!tipo) return [];
      const qr = await api().post("/api/v1/Classifiers/query", {
        typeIds: [tipo.id],
        activeOnly: true,
      });
      return this.legacyMap(qr.data.items || []);
    },
    // DX loader (legacy): utiliza el endpoint moderno admin/Classifiers/dx para coherencia
    async cargarDondeDx(ids = [], loadOptions) {
      const extra = {
        // cuando hay ids, el DX endpoint puede aceptar typeIds o typeId; aquí pasamos un indicio mediante q y activeOnly
        activeOnly: true,
        // búsqueda libre desde searchValue de DevExtreme
        search: loadOptions?.searchValue || null,
      };
      // Nota: si se requiere filtrar por múltiples typeIds en DX, extender servidor para aceptar array.
      const res = await dxLoad(
        "/api/v1/admin/Classifiers/dx",
        loadOptions,
        extra
      );
      // res.data es {id, code, name, ...}; mapear al legado
      return this.legacyMap(res.data);
    },
    // async porId(id = null) {
    // 	let items = await this.cargar();
    // 	return items.find((o) => o.id == id);
    // },
    async porTipoId(tipoId = null, active = true, sortByName = true) {
      await this.cargar();
      let list = this.items;
      if (tipoId != null) list = list.filter((x) => x.tipoId == tipoId);
      if (active) list = list.filter((x) => x.activo);
      if (sortByName)
        list = [...list].sort((a, b) => a.nombre.localeCompare(b.nombre));
      return list;
    },
    async porTipoNombre(tipoNombre = null, active = true, sortByName = true) {
      await this.tipos();
      let tipo = this.itemsTipos.find(
        (t) => t.nombre === tipoNombre || t.codigo === tipoNombre
      );
      if (!tipo) return [];
      return this.porTipoId(tipo.id, active, sortByName);
    },
    async porPadre(padreId = null, active = true, sortByName = true) {
      await this.cargar();
      let list = this.items;
      if (padreId != null) list = list.filter((x) => x.padreId == padreId);
      if (active) list = list.filter((x) => x.activo);
      if (sortByName)
        list = [...list].sort((a, b) => a.nombre.localeCompare(b.nombre));
      return list;
    },
  },
});
