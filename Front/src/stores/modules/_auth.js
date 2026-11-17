import { toRaw } from "vue";
import api from "@/utils/api";
import { router } from "@/utils";
import { defineStore } from "pinia";
import { useLocalStorage, StorageSerializers } from "@vueuse/core";
import { PublicClientApplication } from "@azure/msal-browser";
import { useTenantStore } from "./_tenant";

const decryptToken = (token) => {
	var base64Url = token.split(".")[1];
	var base64 = base64Url.replace(/-/g, "+").replace(/_/g, "/");
	var jsonPayload = decodeURIComponent(
		atob(base64)
			.split("")
			.map(function (c) {
				return "%" + ("00" + c.charCodeAt(0).toString(16)).slice(-2);
			})
			.join("")
	);
	let user = JSON.parse(jsonPayload);
	user["token_value"] = token;
	return user;
};

const getRole = (roleId) => {
	let fRol = null;
	if (typeof window._config != "undefined")
		for (let x = 0; x < window._config.roles.length; x++) {
			const rol = window._config.roles[x];
			if (roleId == rol.id) {
				fRol = rol;
				break;
			}
		}
	// console.log("Rol =>", fRol);
	return fRol;
};

export const useAuthStore = defineStore("auth", {
	id: "auth",
	state: () => ({
		returnUrl: null,
		roles: useLocalStorage("authRoles", []),
		token: useLocalStorage("userToken", null),
		msal: null,
		// 202402221848: https://github.com/vueuse/vueuse/pull/614 -> Resuelve ERROR: [object Object] after storing object
		user: useLocalStorage("userInfo", null, { serializer: StorageSerializers.object }),
		tokenDecrypted: useLocalStorage("userTokenDecrypted", null, { serializer: StorageSerializers.object }),
	}),
	// 202206171442: https://pinia.vuejs.org/core-concepts/getters.html
	getters: {
		esSuperAdmin(state) {
			const roles = state.user ? (state.user.roles || state.user.Roles || []) : [];
			return roles.includes('SuperAdmin');
		},
		esAdmin(state) {
			const roles = state.user ? (state.user.roles || state.user.Roles || []) : [];
			return roles.includes('Admin') || roles.includes('SuperAdmin');
		},
		esUsuario(state) {
			const roles = state.user ? (state.user.roles || state.user.Roles || []) : [];
			return roles.includes('Usuario');
		},
		esGestorUsuarios(state) {
			const roles = state.user ? (state.user.roles || state.user.Roles || []) : [];
			const roleId = state.user?.roleId;
			// If roleId is a GUID string, compare against known roles in window._config.roles
			try {
				if (typeof roleId === 'string' && window._config && Array.isArray(window._config.roles)) {
					const found = window._config.roles.find(r => r.id === roleId || String(r.id) === roleId);
					if (found && (found.name === 'GestorUsuarios' || found.name === 'Gestor de usuarios')) return true;
				}
			} catch (e) { /* ignore */ }
			// legacy numeric check
			if (roleId === 10) return true;
			return roles.includes('GestorUsuarios');
		},
		isTokenExpired(state) {
			if (!state.user) return true;
			// tokenDecrypted holds the parsed JWT payload (with exp field)
			const td = state.user.tokenDecrypted || state.tokenDecrypted;
			if (!td || !td.exp) return true;
			return td.exp < Date.now() / 1000;
		},
	},
	watch: {
		token: () => {
			// console.log("TOKEN");
		},
	},
	actions: {
		setUser(data, origin) {
			// 🔴 BREAKPOINT: Inicio procesamiento de respuesta de login
			let t = data.token;
			let td = decryptToken(t);

			// Manejar diferentes formatos de respuesta, contemplando minúsculas
			let user = data.User || data.user || data.usuario || data;

			// Normalizar propiedades comunes (camelCase)
			user.firstName = user.firstName || user.FirstName;
			user.lastName = user.lastName || user.LastName;
			user.email = user.email || user.Email;
			// tenantId desde backend o token (claims tenant_id)
			user.tenantId = user.tenantId || user.TenantId || td.tenant_id || td["tenant_id"]; // token claim

			// Asegurar roles en el objeto usuario (desde payload JWT si no vienen)
			// ASP.NET suele emitir 'role' como string o arreglo
			const rolesFromToken = Array.isArray(td.role) ? td.role : (td.role ? [td.role] : []);
			user.roles = user.roles || user.Roles || rolesFromToken;

			user["token"] = t;
			user["origin"] = origin;
			user["tokenDecrypted"] = td;

			// Para compatibilidad con respuestas antiguas
			if (data.participante) {
				user["participante"] = data.participante;
			}

			// 🔴 BREAKPOINT: Antes de determinar tenant
			if (user.email) {
				user["tenant"] = this.determinarTenantPorEmail(user.email);
			}

			// 🔴 BREAKPOINT: Antes de determinar redirección
			user["redirectUrl"] = this.determinarRedireccionPorRol(user);

			this.token = t;
			this.tokenDecrypted = td;
			// console.log("user =>", user);
			this.user = user;
			return user;
		},
		async init() {
			// 202206080106: MSAL, en propiedad global -> http://t.ly/bu6L
			// Defensive initialization: check that window._config and msalConfig exist and are objects
			try {
				if (typeof window._config === "undefined" || !window._config.msalConfig) {
					console.warn("MSAL config not found in window._config.msalConfig — skipping MSAL initialization.");
					this.msal = null;
					return;
				}
				const cfg = window._config.msalConfig;
				// Basic shape validation
				if (typeof cfg !== "object" || !cfg.auth || !cfg.auth.clientId) {
					console.warn("MSAL config is malformed. Expected object with auth.clientId — skipping MSAL initialization.", cfg);
					this.msal = null;
					return;
				}
				const msalInstance = new PublicClientApplication(cfg);
				// initialize() may throw if internals are not ready; protect with try/catch
				try {
					if (typeof msalInstance.initialize === "function") await msalInstance.initialize();
					if (typeof msalInstance.handleRedirectPromise === "function") await msalInstance.handleRedirectPromise();
					// acquireTokenSilent may reject — call without awaiting to avoid blocking
					if (typeof msalInstance.acquireTokenSilent === "function") {
						msalInstance.acquireTokenSilent().catch((e) => {
							// Non-fatal — token might not be available yet
							console.debug("msal.acquireTokenSilent() failed (non-fatal):", e && e.message ? e.message : e);
						});
					}
					this.msal = msalInstance;
				} catch (innerErr) {
					console.error("MSAL initialization failed:", innerErr);
					this.msal = null;
				}
			} catch (err) {
				console.error("Error during MSAL init guard:", err);
				this.msal = null;
			}
		},
		async registrarParticipante(ur) {
			// console.log("registrarParticipante =>", ur);
			return await api()
				.post(`/api/v1/usuario/registrar`, ur)
				// .post(`usuario/registrar`, JSON.stringify(u))
				.then(async (r) => {
					return r.data;
				});
		},
		async eliminarUsuario(email) {
			// console.log("eliminarUsuario =>", email);
			return await api()
				.post(`/api/v1/usuario/eliminar`, email)
				.then(async (r) => {
					return r.data;
				});
		},
		async porRol(rol) {
			return await api()
				.post(`/api/v1/usuario/porRol`, rol)
				.then(async (r) => {
					return r.data;
				});
		},
		async porEmail(email) {
			return await api()
				.post(`/api/v1/usuario/porEmail`, email)
				.then(async (r) => {
					return r.data;
				});
		},
		async porDocumento(documentNumber) {
			return await api()
				.post(`/api/v1/usuario/porDocumento`, documentNumber)
				.then(async (r) => {
					return r.data;
				});
		},
		async fetchRoles() {
			// Return cached if available (handle both raw arrays and vueuse refs)
			const getCurrentRoles = () => {
				try {
					if (Array.isArray(this.roles)) return this.roles;
					if (this.roles && typeof this.roles === "object" && Object.prototype.hasOwnProperty.call(this.roles, "value") && Array.isArray(this.roles.value)) return this.roles.value;
					return [];
				} catch (e) {
					return [];
				}
			};
			const setRoles = (list) => {
				try {
					if (this.roles && typeof this.roles === "object" && Object.prototype.hasOwnProperty.call(this.roles, "value")) {
						this.roles.value = list;
					} else {
						this.roles = list;
					}
				} catch (e) {
					// Last resort
					this.roles = list;
				}
			};
			try {
				const cached = getCurrentRoles();
				if (cached && cached.length > 0) {
					console.debug("fetchRoles: using cached roles", cached);
					return cached;
				}
				const r = await api().get(`/api/v1/usuario/roles`);
				// Normalize response shapes: r.data may be an array, or an object { roles: [...] }, or { data: [...] }
				let rolesList = [];
				if (Array.isArray(r.data)) rolesList = r.data;
				else if (Array.isArray(r.data.roles)) rolesList = r.data.roles;
				else if (Array.isArray(r.data.data)) rolesList = r.data.data;
				// Fallback to global config roles if API returned unexpected shape or empty
				if ((!rolesList || rolesList.length === 0) && typeof window._config !== "undefined" && Array.isArray(window._config.roles)) {
					console.warn("fetchRoles: API returned empty, falling back to window._config.roles");
					rolesList = window._config.roles;
				}
				rolesList = rolesList || [];
				setRoles(rolesList);
				console.debug("fetchRoles: loaded roles", rolesList);
				return rolesList;
			} catch (error) {
				console.error("fetchRoles failed:", error?.response?.status || error?.message || error);
				// Final fallback to global config roles
				if (typeof window._config !== "undefined" && Array.isArray(window._config.roles)) {
					setRoles(window._config.roles);
					return window._config.roles;
				}
				// Return empty array to keep callers safe
				setRoles([]);
				return [];
			}
		},
		getRole(rolNombre) {
			let fRol = null;
			if (typeof window._config != "undefined")
				for (let x = 0; x < window._config.roles.length; x++) {
					const rol = window._config.roles[x];
					if (rolNombre == rol.code) {
						fRol = rol;
						break;
					}
				}
			return fRol;
		},
		async procesarAdmin(usuario) {
			// console.log("usuario =>", usuario);
			return await api()
				.post(`/api/v1/usuario/ed`, usuario)
				.then(async (r) => {
					// console.log("r =>", r);
					return r.data;
				});
		},
		// 202208182242: Login integrado Local, Azure
		async do(args) {
			// 🔴 BREAKPOINT: Inicio del proceso de login
			// console.clear();
			// console.log(_sep);
			// console.log("login", args);
			let ep = args[0];
			let email = args[1];
			let password = args[2];

			// 🔴 BREAKPOINT: Evaluando endpoint de login
			// Nuevo endpoint sin versión para login
			if (ep == "autenticar") {
				let data = { email, password };
				// 🔴 BREAKPOINT: Antes de hacer petición a API de login
				return await api({ hideErrors: import.meta.env.PROD })
					.post("/api/v1/auth/login", data)
					.then((r) => {
						// 🔴 BREAKPOINT: Respuesta recibida de API, procesando usuario
						// console.log("login response =>", r.data);
						let u = this.setUser(r.data, "local");
						return u;
					});
			} else {
				// 🔴 BREAKPOINT: Endpoint diferente a autenticar
				// Para otros endpoints, mantener la lógica anterior
				let endPoint = `/api/v1/usuario/${ep}`;
				let data = args[1];
				if (ep == "email") data = email;

				return await api({ hideErrors: import.meta.env.PROD })
					.post(endPoint, data)
					.then((r) => {
						return r.data;
					});
			}
		},
		// 202402080138: Activar cuenta
		async activar(data) {
			// console.log(_sep);
			// console.log("activar data =>", data);
			return await api({ hideErrors: import.meta.env.PROD })
				.post(`/api/v1/usuario/activar`, data)
				.then((r) => {
					return r.data;
				});
		},
		// 202403082102: Integra activar y resetear cuenta
		async procesar(endPoint, data) {
			// console.log(_sep);
			// console.log(`${endPoint} data =>`, data);
			return await api({ hideErrors: import.meta.env.PROD })
				.post(`/api/v1/usuario/${endPoint}`, data)
				.then((r) => {
					return r.data;
				});
		},
		async login(name, email) {
			// console.log(_sep);
			// console.log("loginAzureAd");
			// console.log("window._apiUrl =>", window._apiUrl);
			// console.log("email =>", email);
			return await api({ hideErrors: import.meta.env.PROD })
				.post(`/api/v1/usuario/email`, { name: name, email: email })
				.then((r) => {
					// console.log("autenticar =>", r.data);
					// Verifica que esté activo y que haya confirmado el correo
					if (r.data.usuario.isActive && r.data.usuario.emailConfirmed) {
						let user = this.setUser(r.data, "azure");
						// Determinar tenant basado en el email
						user.tenant = this.determinarTenantPorEmail(email);
						// Determinar redirección basada en el rol
						user.redirectUrl = this.determinarRedireccionPorRol(user);
						return user;
					}
					return r.data;
				});
		},
		// motivo: "sesion" cuando el cierre lo provocó un 401 del API (token vencido/inválido);
		// /ingreso lo muestra como aviso en vez de "credenciales incorrectas".
		async logout({ motivo = null } = {}) {
			// Llamar al logout en el backend antes de limpiar datos locales (best-effort)
			try {
				if (this.token) {
					await api({ hideErrors: true })
						.post("/api/v1/auth/logout", { token: this.token });
				}
			} catch (error) {
				// Si el token expiró o hay 401/5xx, igual limpiamos sesión local
				console.warn("Logout backend devolvió error (continuando):", error?.response?.status || error?.message);
			}
			const destino = motivo ? { name: "ingreso", query: { motivo } } : "/inicio";
			const destinoUrl = motivo ? `/ingreso?motivo=${encodeURIComponent(motivo)}` : "/inicio";
			this.clearData(() => {
				try {
					// Si el router está disponible, usarlo; si no, forzar navegación por URL
					if (typeof router !== "undefined" && router && typeof router.push === "function") {
						router.push(destino).catch(() => {
							// Ignorar errores de navegación (por ejemplo, NavigationDuplicated)
						});
					} else if (typeof window !== "undefined") {
						window.location.href = destinoUrl;
					}
				} catch (e) {
					console.error("Error al redirigir tras logout:", e);
					if (typeof window !== "undefined") window.location.href = destinoUrl;
				}
			});
		},
		clearData(cb) {
			if (this.msal != null) this.msal.getTokenCache().storage.clear();
			// this.msal = null;
			this.userState = null;
			this.returnUrl = null;
			this.user = null;
			this.token = null;
			this.tokenDecrypted = null;
			if (typeof (cb) != "undefined") cb();
		},
		async checkEmail(params) {
			if (auth.user) return true;
			// console.log(_sep);
			let e = params.value;
			// console.log("e =>", e);
			// console.log("item.value.correo =>", item.value.correo);
			// Solo valida si el email cambia con base en 'emailTmp'
			if (e !== emailTmp) {
				let usr = await auth.porEmail(e);
				// console.log("usr =>", usr);
				let notExists = typeof usr.firstName === "undefined";
				if (notExists) emailTmp = e;
				return notExists;
			}
			return true;
		},
		// checkExpired() {
		// 	if (this.user) {
		// 		window._int = setInterval(function () {
		// 			// console.log(this);
		// 			// console.log("this.user =>", this.user);
		// 			// console.log("isTokenExpired =>", this.isTokenExpired);
		// 			if (this.isTokenExpired) {
		// 				window.clearInterval(_int);
		// 				this.logout();
		// 			}
		// 		}, 2000);
		// 	} else window.clearInterval(window._int);
		// },
		determinarTenantPorEmail(email) {
			// 🔴 BREAKPOINT: Inicio determinación de tenant por email
			// Extraer dominio del email
			const dominio = email.split('@')[1]?.toLowerCase();
			if (!dominio) return null;

			// 🔴 BREAKPOINT: Antes de buscar en mapeo de dominios
			// Mapeo de dominios a tenants (esto podría venir de una configuración o API)
			const dominioTenantMap = {
				'example.com': 'NEMEDI',
				'demo.example.com': 'DEMO',
				// Agregar más mappings según sea necesario
			};

			const tenantCode = dominioTenantMap[dominio];
			if (tenantCode) {
				// 🔴 BREAKPOINT: Tenant encontrado en mapeo directo
				// Buscar el tenant en el store de tenants
				const tenantStore = useTenantStore();
				return tenantStore.tenants.find(t => t.code === tenantCode) || { code: tenantCode, name: tenantCode };
			}

			// 🔴 BREAKPOINT: Buscando tenant por dominio en store
			// Si no se encuentra un mapping específico, intentar buscar por dominio
			const tenantStore = useTenantStore();
			return tenantStore.tenants.find(t => t.contactEmail?.includes(dominio)) || null;
		},
		determinarRedireccionPorRol(user) {
			// 🔴 BREAKPOINT: Inicio determinación de redirección por rol
			// Determinar redirección basada en los roles del usuario
			const roles = user.roles || user.Roles || [];

			// 🔴 BREAKPOINT: Evaluando roles del usuario
			if (roles.includes('SuperAdmin')) {
				// 🔴 BREAKPOINT: Usuario es SuperAdmin
				return '/admin/tenants';
			} else if (roles.includes('Admin')) {
				// 2026-09-17 (auditoría, Bloque 2A): el Dashboard es el Inicio del admin
				// (entró al piloto); antes aterrizaba en el catálogo.
				return '/admin/dashboard';
			} else {
				// 🔴 BREAKPOINT: Usuario tiene rol no específico, redirigiendo a inicio
				// Para otros roles, redirigir a inicio
				return '/inicio';
			}
		},
		async validarEmailUnico(email) {
			try {
				const response = await api({ hideErrors: import.meta.env.PROD })
					.post("/api/v1/auth/validate-email", { email });
				return response.data.isAvailable;
			} catch (error) {
				console.error('Error al validar email único:', error);
				return false;
			}
		},
	},
});