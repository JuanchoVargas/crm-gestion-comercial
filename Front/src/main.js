// DX
import "devextreme/dist/css/dx.common.css";
import "devextreme/dist/css/dx.light.css";
import { loadMessages, locale } from "devextreme/localization";
import esMessages from "devextreme/localization/messages/es.json";
import config from "devextreme/core/config";
import DataGrid from "devextreme/ui/data_grid";
loadMessages(esMessages);
locale("es-CO");
config({ defaultCurrency: "COP" });

// Ancho de las grids, para TODAS de una vez.
// Sin esto, DevExtreme dimensiona la grid al ancho natural de sus columnas y
// fija un `max-width` en línea con ese valor: como casi todas nuestras columnas
// declaran un width fijo en px, la tabla queda más angosta que el card y deja
// un hueco a la derecha. Con width 100% el widget ocupa el contenedor y el
// espacio sobrante se reparte entre las columnas elásticas (las que no llevan
// width). Ojo: cada grid necesita al menos una columna sin width para absorber
// el sobrante — si todas son fijas, DevExtreme añade una columna vacía al final.
DataGrid.defaultOptions({
	options: {
		width: "100%",
		columnAutoWidth: false,
		// B2 (pedido del cliente 16/07): filtros de columna como DROPDOWN con los
		// valores existentes + búsqueda, en TODAS las grids, en vez de la fila de
		// filtros de texto. Server-side donde la grid usa DataSourceLoader (el
		// headerFilter pide los valores distintos vía group al mismo endpoint).
		// Excepción puntual: columnas de montos usan :allow-header-filtering="false".
		headerFilter: {
			visible: true,
			search: { enabled: true },
		},
		filterRow: { visible: false },
	},
});

// Sequential entrance
// https://snyk.io/advisor/npm-package/vue3-sequential-entrance
import sequentialEntrance from "vue3-sequential-entrance";

import "vue3-sequential-entrance/vue-sequential-entrance.css";

// Otros
import VueGtag from "vue-gtag";
import { router } from "./utils";
import "./assets/scss/global.scss";
import { useAuthStore } from "@/stores";
import { useDateFormat } from "@vueuse/core";

// Variables
window._env = import.meta.env.MODE;
console.log("window._env =>", window._env);
window.is_prod = window._env !== "development" && window.address.host.toLowerCase().includes("example.com");
window.$ = window.jQuery;
window._basePath = window.address.origin;
window._baseUrl = import.meta.env.BASE_URL;

// 201911251050: Desabilita salidas en producción para el host 'example.com'
if (window.is_prod) {
	window.console.log = function () { };
	window.console.info = function () { };
	window.console.warn = function () { };
	window.console.clear = function () { };
	// 202402270149: Desabilita
	new Proxy(console, {
		get(target, prop, receiver) {
			let met = ["log", "info", "warn"];
			if (met.includes(prop)) return function () { };
			return Reflect.get(...arguments);
		},
	});
}

// console.log("window.address =>", window.address);

// 202211230055: https://vitejs.dev/guide/env-and-mode.html
// console.log("window._env =>", window._env);
// Build API URL safely to avoid duplicated segments like '/api/api'
// - window.address.origin -> e.g. 'https://crm.example.com'
// - import.meta.env.BASE_URL may be '/' or '/api/' when app is served under a subpath
// If BASE_URL already includes 'api' we don't append another 'api'.
try {
	const origin = (window.address && window.address.origin) ? String(window.address.origin).replace(/\/+$|\\s+/g, '') : '';
	let baseUrl = String(import.meta.env.BASE_URL || window._baseUrl || '/');
	// normalize baseUrl: ensure starts with single '/' and no trailing '/'
	if (!baseUrl.startsWith('/')) baseUrl = '/' + baseUrl;
	baseUrl = baseUrl.replace(/\/+$/, '');
	// If baseUrl already contains '/api' as a segment, use it as-is; otherwise append '/api'
	const hasApi = baseUrl === '/api' || baseUrl.endsWith('/api') || baseUrl.indexOf('/api/') !== -1;
	window._apiUrl = origin + (hasApi ? baseUrl : (baseUrl === '/' ? '/api' : baseUrl + '/api'));
} catch (e) {
	// fallback to previous simple concatenation
	window._apiUrl = window._basePath + window._baseUrl + "api";
}
if (import.meta.env.DEV) window._apiUrl = "http://localhost:5000";
// console.log("window._apiUrl =>", window._apiUrl);

const capitalize = (str, lower = true) => (lower ? str.toLowerCase() : str).replace(/(?:^|\s|["'([{])+\S/g, (match) => match.toUpperCase());

$().ready(function () {
	// 202402081705: Limpia el almacenamiento local al cerrar el navegador
	// window.onbeforeunload = function () {
	// 	window.localStorage.clear();
	// 	alert("window.localStorage.clear()!");
	// };
});

// Global
import axios from "axios";
import { createApp } from "vue";
import { createPinia } from "pinia";
import app from "./app.vue";
const appObj = createApp(app);

axios
	.get(window._baseUrl + "data/config.json")
	.then(({ data }) => {
		// 202402270153: Limpia el almacenamiento local en el intervalo
		// https://stackoverflow.com/a/66758292/2150329
		var keyName = "setupTime";
		var minutes = data.clearStorageMinuteInterval; // 202403041356: Se pasa a minutos
		var now = new Date().getTime();
		var setupTime = localStorage.getItem(keyName);
		if (setupTime == null) {
			localStorage.setItem(keyName, now);
		} else {
			if (now - setupTime > minutes * 60 * 1000) {
				localStorage.clear();
				localStorage.setItem(keyName, now);
				// console.log("CACHE BORRADO!");
			}
		}

		// Propiedades globales
		window._config = data;
		let props = appObj.config.globalProperties;
		props.$b_url = window._baseUrl;
		props.$componentKey = 0;
		props.$conf = window._config;
		props.$allowRegistration = window._config.allowRegistration;
		props.$msal = {};
		props.$si_no = [
			{ name: "SI", value: true },
			{ name: "NO", value: false },
		];
		props.$si_no_int = [
			{ name: "SI", value: 1 },
			{ name: "NO", value: 0 },
		];
		props.$meses = [
			{ value: 1, name: "enero" },
			{ value: 2, name: "febrero" },
			{ value: 3, name: "marzo" },
			{ value: 4, name: "abril" },
			{ value: 5, name: "mayo" },
			{ value: 6, name: "junio" },
			{ value: 7, name: "julio" },
			{ value: 8, name: "agosto" },
			{ value: 9, name: "septiembre" },
			{ value: 10, name: "octubre" },
			{ value: 11, name: "noviembre" },
			{ value: 12, name: "diciembre" },
		];
		props.$clean = (e) => {
			let v = e.component.option("value");
			e.component.option("value", v.clean());
		};
		props.$capitalize = (e) => {
			let v = e.component.option("value");
			e.component.option("value", v.capitalize());
		};
		props.$capitalizeAll = (e) => {
			let v = e.component.option("value");
			if (v != null) e.component.option("value", v.capitalizeAll());
		};
		props.$lowerCase = (e) => {
			let v = e.component.option("value");
			if (v != null) e.component.option("value", v.toLowerCase().clean());
		};
		props.$addDays = (date, days) => {
			return window.addDays(date, days);
		};
		props.$formatNum = (data) => {
			// console.log("data =>", data);
			return data.toString().replace(/(\d)(?=(\d\d\d)+(?!\d))/g, "$1.");
		};
		props.$formatDoc = (data) => {
			// console.log("data =>", data);
			return data.toString().replace(/(\d)(?=(\d\d\d)+(?!\d))/g, "$1.");
		};
		props.$formatSize = (data) => {
			// console.log("data =>", data);
			return data.sizeFormat();
		};
		// 202402060911: https://vueuse.org/shared/useDateFormat/
		props.$formatDate = (data, format = "DD/MM/YYYY") => {
			return useDateFormat(data, format).value;
		};
		// 202405030254
		props.$formatPercent = (data) => {
			// console.log("$formatPercent =>", data);
			let v = data.format(1) + "%";
			return data > 0 ? v : "--";
		};
		// 202405030254
		props.$isNull = (data) => {
			console.log("$isNull data =>", data);
			return data != null ? data : "--";
		};
		// 202402060911: https://vueuse.org/shared/useDateFormat/
		props.$denyPaste = (e) => {
			// console.log("onPaste =>", e);
			e.event.preventDefault();
		};
		// 202402201304: Ambiente
		props.$env = window._env;

		function getDptos(cell) {
			// console.log("cellInfo =>", cell);
			let items = dptosAll.value.filter((o) => o.territorialId == cell.value);
			// console.log("items =>", items);
			let n = items.length > 0 ? items.length : 0;
			// console.log("n =>", n);
			return n.toString();
		}

		// Clasificadores
		window.clasificador = {};
		// console.log("data.tipo_clasificador =>", data.tipo_clasificador);
		data.tipo_clasificador.forEach((tipo) => {
			Object.defineProperty(window.clasificador, tipo.name, { value: tipo.id });
		});
		// console.log("window.clasificador =>", window.clasificador);

		// Construct
		appObj.use(createPinia()).use(router).use(sequentialEntrance);
		// 202403041357: Se integra Google Analytics
		// https://matteo-gabriele.gitbook.io/vue-gtag/
		// Prefer Vite build-time variable VITE_GOOGLE_ANALYTICS_ID. Fall back to runtime config.json value
		// Only initialize in production (window.is_prod) and when an id exists.
		const gaId = import.meta.env.VITE_GOOGLE_ANALYTICS_ID || data.googleAnalyticsId;
		if (window.is_prod && gaId) {
			appObj.use(VueGtag, { config: { id: gaId } });
		}
		appObj.mount("#app");

		// Init
		if (typeof window.themeInit === "function") window.themeInit(); // tema comercial: no se incluye en el repositorio
		// console.log("jQuery", $().jquery);
	})
	.catch((err) => {
		// console.log("ERROR", err);
	});
