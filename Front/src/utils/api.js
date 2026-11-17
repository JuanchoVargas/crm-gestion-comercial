import axios from "axios";
import { useAuthStore } from "../stores";
import { custom } from "devextreme/ui/dialog";
import { escapeHtml, mensajeDeError, parseBlobErrorBody } from "./errores";
// const api_url = `${import.meta.env.VITE_URL_APP_API}`;

export default (args = {}) => {
	// 202103101051: DxDialog: https://js.devexpress.com/Documentation/ApiReference/Common/Utils/ui/dialog
	// 202103101046: Buttons https://js.devexpress.com/Documentation/ApiReference/UI_Components/dxButton/Configuration
	let show = function (msg = "", code = null) {
		if (document.getElementsByClassName("dx-dialog").length <= 0) {
			// if ($(".dx-dialog").length <= 0) {
			let err = code !== null ? `<textarea class='code' disabled>${code}</textarea>` : "";
			let dialog = custom({
				showTitle: false,
				dragEnabled: false,
				messageHtml: `<span class='error'><h2>${msg}</h2>${err}</span>`,
				buttons: [
					{
						template: `<span class="cmd">ENTENDIDO <i class="icon-thumbs-up2"></i></span>`,
						onClick: (e) => {
							return {
								buttonText: e.component.option("text"),
							};
						},
					},
				],
			});
			dialog.show().then((dialogResult) => {
				// window.vm.loaderHide();
			});
		}
	};

	// 202011260213: https://stackoverflow.com/a/6941653
	// Base URL preference: env var first, then explicit arg, then global window._apiUrl
	const envApiBase = import.meta.env.VITE_API_BASE_URL;
	let axiosConfig = {
		baseURL: typeof args.base_url !== "undefined" ? args.base_url : (envApiBase || window._apiUrl),
		withCredentials: false,
		headers: {
			Accept: "application/json",
			"Content-Type": "application/json; charset=utf-8",
		},
	};

	// 202009081539: Sending the bearer token with axios
	// https://stackoverflow.com/a/42879201
	// 202308311633: https://vitejs.dev/guide/env-and-mode.html#env-variables
	let preffix = "Bearer ";
	if (typeof args.token !== "undefined") {
		axiosConfig.headers["Authorization"] = `${preffix}${args.token}`;
	} else {
		let token = useAuthStore().token;
		// console.log("token =>", token);
		if (typeof token !== "undefined" && token !== null) {
			axiosConfig.headers["Authorization"] = `${preffix}${token}`;
		}
	}
	const axiosInstance = axios.create(axiosConfig);

	// Correlation Id generator (RFC4122 v4)
	const genCorrelationId = () => {
		if (typeof crypto !== "undefined" && typeof crypto.randomUUID === "function") {
			return crypto.randomUUID();
		}
		// Fallback simple UUID v4 generator
		return "xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx".replace(/[xy]/g, function (c) {
			const r = (Math.random() * 16) | 0,
				v = c === "x" ? r : (r & 0x3) | 0x8;
			return v.toString(16);
		});
	};

	// 202009090053: Request interceptor -> https://github.com/axios/axios#interceptors
	axiosInstance.interceptors.request.use(
		function (config) {
			// Ensure an x-correlation-id header per requestE
			if (!config.headers) config.headers = {};
			if (!config.headers["x-correlation-id"]) {
				config.headers["x-correlation-id"] = genCorrelationId();
			}
			// Dynamically attach X-Tenant-Id when available and not an auth bootstrap call
			const url = (config.url || "").toLowerCase();
			const isAuthCall = url.includes("/api/v1/auth/login") || url.includes("/api/v1/auth/register") || url.includes("/api/v1/auth/validate-email");
			if (!isAuthCall && !config.headers["X-Tenant-Id"]) {
				// Priority: explicit args.tenantId -> auth store -> env var
				const fromArgs = args.tenantId;
				const authStore = typeof useAuthStore === "function" ? useAuthStore() : null;
				const fromStore = authStore?.user?.tenant_id || authStore?.user?.tenantId || authStore?.user?.TenantId;
				const fromEnv = import.meta.env.VITE_TENANT_ID || window._tenantId;
				const tenantId = fromArgs || fromStore || fromEnv;
				if (tenantId) {
					config.headers["X-Tenant-Id"] = tenantId;
				}
			}
			return config;
		},
		function (error) {
			// 202009090114: TODO: Add prompt on error?
			console.error(window._sep + "REQUEST ERROR", error);
			if (typeof args.hideErrors !== "undefined" && args.hideErrors === false) {
				show(error, JSON.stringify(error.request.config, null, "\t"));
			}
			return Promise.reject(error);
		}
	);

	// Response interceptor
	axiosInstance.interceptors.response.use(
		function (response) {
			// Any 2xx response
			return response;
		},
		async function (error) {
			const config = error.config || {};
			const status = error?.response?.status;
			const isNetworkOr5xx = !error.response || (status >= 500 && status <= 599);
			const method = (config.method || "get").toLowerCase();

			// Auto-logout on 401 (token expired or invalid)
			if (status === 401) {
				const url = (config.url || "").toLowerCase();
				const isAuthCall = url.includes("/auth/login") || url.includes("/auth/register");
				if (!isAuthCall) {
					try {
						const authStore = useAuthStore();
						if (authStore.user) {
							// Se informa el motivo para que /ingreso diga "sesión expirada" y no
							// "credenciales incorrectas" (un token vencido no es un error de contraseña)
							console.warn("API returned 401 — session expired, logging out");
							authStore.logout({ motivo: "sesion" });
						}
					} catch (e) { /* ignore */ }
					return Promise.reject(error);
				}
			}

			// Light retry: only for GET, up to 2 retries, exponential backoff
			if (isNetworkOr5xx && method === "get") {
				config._retryCount = (config._retryCount || 0) + 1;
				if (config._retryCount <= 2) {
					const delay = 200 * Math.pow(2, config._retryCount - 1);
					return new Promise((resolve) => setTimeout(resolve, delay)).then(() => axiosInstance(config));
				}
			}

			// Descargas (responseType "blob"): el cuerpo de error llega como Blob. Se
			// convierte al JSON que mandó el servidor para que este aviso y la pantalla
			// lean el motivo real (oct 2026).
			await parseBlobErrorBody(error);

			if (typeof args.hideErrors === "undefined" || args.hideErrors === false) {
				const d = error.response?.data || {};
				const ex = d.exceptionDetails ? d.exceptionDetails[0] : null;
				const corrHeader = error.response?.headers?.["x-correlation-id"] || d.correlationId || config.headers?.["x-correlation-id"];
				let corrNote = corrHeader ? `<div class="small text-muted mt-2">Código de seguimiento: <code>${escapeHtml(corrHeader)}</code></div>` : "";
				// El detalle técnico solo en 4xx: en los 5xx puede ser la excepción cruda (inglés/SQL)
				const es5xx = (error.response?.status ?? 0) >= 500;
				let ms = es5xx ? "" : ex ? `<textarea rows="5" class="d-block form-control mt-2" readonly>${escapeHtml(ex.raw)}</textarea>` : (typeof d.detail === "string" && d.detail ? `<div class="mt-2">${escapeHtml(d.detail)}</div>` : "");
				ms += corrNote;
				$().unlockAll();
				// Título = motivo en español (el del servidor o uno por código HTTP); nunca el
				// texto técnico de axios en inglés. error.message queda intacto para la consola.
				window.msg.error(escapeHtml(mensajeDeError(error, undefined, { conCodigo: false })), ms, function () { });
			}
			return Promise.reject(error); // 202403082144 => Devuelve el error sincrónicamente
		}
	);

	return axiosInstance;
};
