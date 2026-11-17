// DevExtreme DX helpers for remote data loading and CustomStore creation
//
// Uso (para nuevas grids CRUD):
// - From a Pinia store, implement a DX loader with:
//   import { dxLoad } from '@/utils/dx'
//   const loadEntitiesDx = (options = {}, extra = {}) => dxLoad('/api/v1/admin/Entities/dx', options, extra)
// - From a Vue page, build a CustomStore quickly with:
//   import { buildDxCustomStore } from '@/utils/dx'
//   const store = buildDxCustomStore({ endpoint: '/api/v1/admin/Entities/dx', key: 'id', extraParams: { activeOnly: true } })

import CustomStore from "devextreme/data/custom_store";
import api from "@/utils/api";
import { mensajeDeError } from "@/utils/errores";

// ── COP currency formatter (es-CO, 0 decimals) ──
const copFormatter = new Intl.NumberFormat("es-CO", {
  style: "currency",
  currency: "COP",
  maximumFractionDigits: 0,
});

/**
 * Formats a numeric value as COP currency (e.g. "$ 90.000").
 * Can be used standalone: formatCOP(90000) => "$ 90.000"
 * Or as DevExtreme customizeText callback: :customize-text="formatCOP"
 *
 * @param {number|object} valueOrCellInfo - A number, or a DevExtreme cellInfo object with .value
 * @returns {string}
 */
export function formatCOP(valueOrCellInfo) {
  const v = typeof valueOrCellInfo === "object" && valueOrCellInfo !== null
    ? valueOrCellInfo.value
    : valueOrCellInfo;
  if (v === null || v === undefined || v === "") return "";
  return copFormatter.format(Number(v));
}

/**
 * Posts DevExtreme DataSourceLoadOptions to an endpoint and normalizes the response.
 * - Preserves grouping when requested (options.group present)
 * - If grouping was NOT requested but the server returns grouped nodes, it flattens them
 *   to avoid DevExtreme E1037 on the client.
 *
 * @param {string} endpoint - API endpoint (e.g., '/api/v1/admin/Suppliers/dx')
 * @param {object} options - DataSourceLoadOptionsBase (skip, take, sort, group, filter, searchValue, etc.)
 * @param {object} extraParams - Query string params to append (e.g., { activeOnly: true, search: 'abc' })
 * @param {function} apiFactory - Optional api() factory override
 * @returns {Promise<{data: any[], totalCount: number, groupCount?: number, summary?: any}>}
 */
export async function dxLoad(
  endpoint,
  options = {},
  extraParams = {},
  apiFactory = api
) {
  const client = apiFactory();
  // Build query string from all defined extraParams
  const parts = [];
  for (const [k, v] of Object.entries(extraParams || {})) {
    if (v !== undefined && v !== null)
      parts.push(`${encodeURIComponent(k)}=${encodeURIComponent(String(v))}`);
  }
  const qs = parts.length ? `?${parts.join("&")}` : "";
  const r = await client.post(`${endpoint}${qs}`, options);

  let result = r.data;
  const requestedGrouping =
    Array.isArray(options.group) && options.group.length > 0;
  const looksGrouped =
    Array.isArray(result?.data) &&
    result.data.length > 0 &&
    typeof result.data[0] === "object" &&
    result.data[0] !== null &&
    Object.prototype.hasOwnProperty.call(result.data[0], "items");
  if (!requestedGrouping && looksGrouped) {
    // Flatten grouped nodes to a simple array of records
    const flatten = (nodes, acc = []) => {
      for (const n of nodes) {
        if (
          n &&
          typeof n === "object" &&
          Object.prototype.hasOwnProperty.call(n, "items") &&
          Array.isArray(n.items)
        ) {
          flatten(n.items, acc);
        } else {
          acc.push(n);
        }
      }
      return acc;
    };
    const flatData = flatten(result.data, []);
    const totalCount =
      typeof result.totalCount === "number"
        ? result.totalCount
        : flatData.length;
    result = { data: flatData, totalCount };
  }
  return result;
}

/**
 * Builds a DevExtreme CustomStore using dxLoad under the hood.
 *
 * @param {object} cfg
 * @param {string} cfg.endpoint - API endpoint
 * @param {string} [cfg.key='id'] - Key field name
 * @param {object|function} [cfg.extraParams] - Static extra params or function(loadOptions) => object
 * @param {function} [cfg.onLoading] - Hook(loadOptions)
 * @param {function} [cfg.onLoaded] - Hook(result)
 * @param {function} [cfg.mapFromServer] - Transform function for each item from server
 * @param {function} [cfg.apiFactory] - Optional api() factory override
 */
export function buildDxCustomStore({
  endpoint,
  key = "id",
  extraParams,
  onLoading,
  onLoaded,
  mapFromServer,
  update,
  apiFactory = api,
} = {}) {
  const cfg = {
    key,
    load: (loadOptions) => {
      try {
        onLoading && onLoading(loadOptions);
      } catch {
        /* noop */
      }
      const extra =
        typeof extraParams === "function"
          ? extraParams(loadOptions)
          : extraParams || {};
      return dxLoad(endpoint, loadOptions, extra, apiFactory).then((res) => {
        try {
          onLoaded && onLoaded(res);
        } catch {
          /* noop */
        }
        // Map items if transformer provided
        const data = mapFromServer ? res.data.map(mapFromServer) : res.data;
        // Ensure DevExtreme gets supported fields
        return {
          data: data,
          totalCount: res.totalCount,
          groupCount: res.groupCount,
          summary: res.summary,
        };
      }).catch((err) => {
        // La grid pinta error.message en su fila de error: que sea el motivo en español
        // y no "Request failed with status code …" de axios (oct 2026).
        throw Object.assign(new Error(mensajeDeError(err, "No se pudo cargar la lista.")), { causa: err });
      });
    },
  };
  // Edición opcional (p.ej. columna editable en línea): el caller aporta un
  // update(key, values) que persiste el cambio y devuelve una promesa.
  if (typeof update === "function") cfg.update = update;
  return new CustomStore(cfg);
}

// Default export for convenience (so `import DxStore from '@/utils/dx'` still works)
/* eslint-disable no-unused-vars */
// Legacy DxStore factory kept for backward compatibility (default export)
// https://js.devexpress.com/Documentation/ApiReference/Data_Layer/CustomStore
const isNotEmpty = (value) =>
  value !== undefined && value !== null && value !== "";
let args = [
  "filter",
  "group",
  "groupSummary",
  "parentIds",
  "requireGroupCount",
  "requireTotalCount",
  "searchExpr",
  "searchOperation",
  "searchValue",
  "select",
  "skip",
  "sort",
  "take",
  "totalSummary",
  "userData",
];
const DxStore = (
  o = {
    id: null,
    key: ["id"],
    endPoint: null,
    onLoading: null,
    onApiLoaded: null,
    onLoaded: null,
    baseUrl: null,
    loadBaseEntity: false,
    userData: null,
  }
) => {
  // console.clear();
  // let url = "http://localhost:4500/data/_tst5.json"
  return new CustomStore({
    key:
      typeof o.key !== "undefined" && o.key !== null && o.key.length > 0
        ? o.key
        : ["id"],
    loadMode: "processed", // "raw",
    load: async (loadOptions) => {
      let params = "";
      if (typeof o.Id !== "undefined" && o.Id !== null && o.Id.length > 0)
        params += `Id=${o.Id}&`;
      if (typeof o.ids !== "undefined" && o.ids !== null && o.ids.length > 0)
        params += `ids=${o.ids.join(",")}&`;
      if (typeof o.stringParam !== "undefined" && o.stringParam !== null)
        params += o.stringParam + "&";
      args.forEach(function (i) {
        if (i in loadOptions && isNotEmpty(loadOptions[i])) {
          params += `${i}=${JSON.stringify(loadOptions[i])}&`;
        }
      });
      params = params.slice(0, -1);
      console.log("params =>", params);
      if (typeof o.userData !== "undefined" && o.userData !== null)
        loadOptions["userData"] = o.userData;
      if (typeof o.id !== "undefined" && o.id !== null && o.id.length > 0)
        loadOptions["id"] = o.id;
      // 202309111213: Local
      let apiArgs = {};
      if (
        typeof o.baseUrl !== "undefined" &&
        o.baseUrl !== null &&
        o.baseUrl.length > 0
      )
        apiArgs["base_url"] = o.baseUrl;
      // TODO: 202409171303: Almacenar en local storage
      return await api(apiArgs)
        .post(o.endPoint, loadOptions)
        .then((r) => {
          return r.data;
        });
    },
    onModified: function () {
      console.log("onModified");
    },
    onPush: (changes) => {
      console.log("changes", changes);
    },
    onModifying: function () {
      console.log("onModifying");
    },
    onLoading: function (loadOptions) {
      console.log("onLoading", loadOptions);
      if (typeof o.onLoading === "function") o.onLoading(loadOptions);
      // o.onLoading(loadOptions);
    },
    totalCount: function (loadOptions) {
      console.log("totalCount", loadOptions);
    },
    onLoaded: function (result) {
      console.log("onLoaded", result);
      if (typeof o.onLoaded === "function") o.onLoaded(result);
      // if (window.vm.$isFunction(o.onLoaded)) o.onLoaded(result, baseEntity);
    },
    byKey: (key) => {
      console.log("byKey", key);
      // Needed to process selected value(s) in the SelectBox, Lookup, Autocomplete, and DropDownBox
      return fetch(`https://mydomain.com/MyDataService?id=${key}`);
    },
  });
};

export default DxStore;
