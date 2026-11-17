<script setup>
import axios from "axios";
import { useRoute, useRouter } from "vue-router";
import { useAuthStore } from "@/stores";
import { ref, watch, onMounted, nextTick, getCurrentInstance } from "vue";
const route = useRoute(),
	router = useRouter();
const app = getCurrentInstance();
const baseUrl = import.meta.env.BASE_URL;
const routeName = router.currentRoute.value.name;
// 2026-09-18 (bug prod /ingreso): antes las tres tarjetas (login, recuperar, activar) estaban
// montadas a la vez y ocultas con CSS, con ids repetidos (txt-email / txt-password) y Chrome
// autocompletaba el par equivocado → "credenciales incorrectas" con la clave correcta (en
// incógnito funcionaba). Ahora solo se monta la zona activa (v-if) y cada input tiene id único.
const zone = ref(
	route.query.c && (routeName == "activar" || routeName == "recuperar") ? "activate" : "login"
);
const showPwd = ref(false);
// Motivo con el que se llegó a /ingreso (?motivo=sesion cuando el API devolvió 401 con sesión abierta)
const motivo = ref(route.query.motivo || null);
// Zonas jQuery resueltas al vuelo: con v-if el nodo se crea y destruye, no se puede cachear
const $main = () => $("#main-zone"),
	$login = () => $("#login-zone"),
	$recover = () => $("#recover-zone"),
	$activate = () => $("#activate-zone");
const focusLogin = () => $("#login-email").focus();
let props = app.appContext.config.globalProperties,
	action = ref("login"),
	pwdMinLength = ref(8),
	firstName = ref(null),
	lastName = ref(null),
	account = ref(null),
	accounts = ref(null),
	esSso = ref(false),
	pwdBtnClass = ref("btn btn-main"),
	code = ref(null),
	// password1 = ref("Acceso*2024"),
	// password = ref(password.value),
	password = ref(null),
	password1 = ref(null),
	email = ref(null),
	// email = ref("admin@example.com"),
	email_recover = ref(null),
	authStore = useAuthStore();
// 202206101530: Inicializa el store
authStore.init();
watch(lastName, (n, o) => {
	lastName.value = lastName.value.replace(/\s\s+/g, " ").capitalizeAll();
});
watch(firstName, (n, o) => {
	firstName.value = firstName.value.replace(/\s\s+/g, " ").capitalizeAll();
});
let recoverDo = async (what) => {
	email.value = null;
	password.value = null;
	action.value = what;
	zone.value = "recover";
	await nextTick();
	window.FormatInit();
	$("#recover-email").focus();
};
let returnUrl = null,
	recoverBack = () => {
		email.value = null;
		password.value = null;
		firstName.value = null;
		lastName.value = null;
		password.value = null;
		password1.value = null;
		zone.value = "login";
		nextTick(focusLogin);
	};
// 2026-09-18: un solo mensaje para todo ("Verifique credenciales") hizo sospechar de un cambio
// de contraseña cuando el problema era otro. Se separan: credenciales (401 del login),
// servidor (5xx) y sin conexión. La sesión expirada NO pasa por aquí: llega como ?motivo=sesion.
let showError = (error) => {
	authStore.clearData();
	console.error("error =>", error);
	const status = error?.response?.status;
	let title = "Credenciales incorrectas";
	let text = "El correo o la contraseña no coinciden. Revise que el navegador no haya autocompletado otro usuario e inténtelo de nuevo.";
	if (!error?.response) {
		title = "Sin conexión con el servidor";
		text = "No fue posible contactar al servidor. Revise su conexión e inténtelo nuevamente.";
	} else if (status >= 500) {
		title = "Error del servidor";
		text = "No fue posible validar las credenciales por un error del servidor. Inténtelo en unos minutos." + (error.response.data?.message ? `<div class="small text-muted mt-2">${error.response.data.message}</div>` : "");
	} else if (status == 401 && error.response.data?.error && !/credenciales/i.test(error.response.data.error)) {
		// p. ej. "Tenant inválido": el API da un motivo distinto a credenciales, se muestra tal cual
		title = "No fue posible ingresar";
		text = error.response.data.error;
	}
	msg.error(title, text, function (params) {
		focusLogin();
	});
	$login().find(".card").unlock();
};
let login = async () => {
	if ($login().isValid()) {
		if (email.value.toLowerCase().contains("@empresa.example.com")) {
			signin();
			return false;
		}
		console.clear();
		motivo.value = null;
		$login().find(".card").lock("Verificando credenciales,<br/>un momento por favor");
		let res = await authStore.do(["autenticar", email.value, password.value]).catch((error) => {
			showError(error);
		});
		if (typeof res != "undefined") {
			console.log("res =>", res);
			$login().find(".card").lock(`Hola ${res.firstName}, ingresando!<br/>Un momento por favor`);
			// 202406070723: Genera el reporte si es admin, el back verifica el retraso en la generación
			// console.log("Genera el reporte si es admin, el back verifica el retraso en la generación");
			// console.log("authStore.esAdmin =>", authStore.esAdmin);
			// if (authStore.esAdmin) {
			// 	console.log("Verificando y generando reporte...");
			// 	let url = `${window._apiUrl}/reporte/general/participantes/xls`;
			// 	axios({ responseType: "blob", url: url, method: 'POST', data: { id: 0 } }).catch(function (error) {
			// 		console.error(error);
			// 	});
			// }
			setTimeout(function () {
				// Usar la URL de redirección basada en el rol del usuario
				const redirectUrl = res.redirectUrl || returnUrl || "/inicio";
				router.push(redirectUrl);
			}, 500);
		}
	}
};
let signin = async () => {
	$login().find(".card").lock("Ingresando con la cuenta corporativa,<br/>esperando respuesta");
	$main().clear();
	// https://docs.microsoft.com/en-us/aspnet/web-api/overview/security/individual-accounts-in-web-api
	// https://docs.microsoft.com/es-es/azure/active-directory/develop/scenario-spa-sign-in?tabs=javascript2#sign-in-with-redirect
	// https://docs.microsoft.com/en-us/azure/active-directory-b2c/openid-connect
	await authStore.msal
		.loginPopup({})
		.then(async (loginResponse) => {
			console.clear();
			console.log("loginResponse =>", loginResponse);
			accounts = authStore.msal.getAllAccounts();
			console.log("accounts =>", accounts);
			if (accounts.length > 0) {
				account = accounts[0];
				console.log("account =>", account);
				// authStore.user = account;
				authStore.token = loginResponse.idToken;
				// let firstName = account.idTokenClaims.name.split(" ")[0];
				// 202208181954 Login
				let name = account.name;
				let email = account.username;
				let res = await authStore.login(name, email).catch((error) => {
					console.error("error =>", error);
					$login().find(".card").unlock();
					msg.error("Credenciales incorrectas", "No fue posible validar la cuenta externa. Inténtelo nuevamente.", function (params) {
						focusLogin();
					});
				});
				if (typeof res != "undefined") {
					console.clear();
					console.log("res =>", res);
					if (!res.isActive && !res.emailConfirmed) {
						showError(res);
						return;
					} else {
						$login().find(".card").lock(`Hola ${res.firstName}, ingresando!<br/>Un momento por favor`);
						setTimeout(function () {
							// Usar la URL de redirección basada en el rol del usuario
							const redirectUrl = res.redirectUrl || returnUrl || "/inicio";
							router.push(redirectUrl);
						}, 1000);
					}
				}
			} else {
				const error = new Error("No hay cuentas!");
				error.code = "THIS_IS_A_CUSTOM_ERROR_CODE";
				return error;
			}
		})
		.catch((error) => {
			// console.clear();
			$login().find(".card").unlock();
			console.log("error =>", error);
			console.error(`error during authentication: ${error}`);
		});
};
let signout = async () => {
	await props.$msal
		.logout({})
		.then(() => {
			// this.$emitter.emit("logout", "logging out");
		})
		.catch((error) => {
			console.error(error);
		});
};
let recover = async () => {
	if ($recover().isValid()) {
		$recover().find(".card").lock("Recuperando contraseña,<br/>un momento por favor");
		let res = await authStore.do(["recuperar", { Email: email.value }]);
		if (typeof res != "undefined") {
			console.log("res =>", res);
			msg.success(
				"¡Revise su correo!",
				`Si la dirección <strong>${email.value}</strong> se encuentra registrada en el sistema deberá recibir un correo electrónico de recuperación en los próximos minutos.`,
				function () {
					$recover().find(".card").unlock();
					recoverBack();
				}
			);
		}
	}
};

let resend = async () => {
	if ($recover().isValid()) {
		$recover().find(".card").lock("Reenviando correo,<br/>un momento por favor");
		let res = await authStore.do(["reenviar", { Email: email.value }]);
		if (typeof res != "undefined") {
			console.log("res =>", res);
			msg.success(
				"¡Revise su correo!",
				`Si la dirección <strong>${email.value}</strong> se encuentra registrada en el sistema deberá recibir un correo electrónico de activación en los próximos minutos.`,
				function () {
					$recover().find(".card").unlock();
					recoverBack();
				}
			);
		}
	}
};

let register = async () => {
	if ($recover().isValid()) {
		// Validar que el email no esté duplicado
		const emailUnico = await authStore.validarEmailUnico(email.value);
		if (!emailUnico) {
			msg.error("Error de registro", `Ya existe una cuenta registrada con el correo electrónico <strong>${email.value}</strong>.`, function () {
				$recover().find(".card").unlock();
			});
			return;
		}

		$recover().find(".card").lock("Registrando cuenta,<br/>un momento por favor");
		let res = await authStore
			.do([
				"registrar",
				{
					RoleId: 1,
					LastName: lastName.value,
					FirstName: firstName.value,
					Email: email.value,
				},
			])
			.catch((error) => {
				console.error("error =>", error);
				$recover().find(".card").unlock();
				let err = error.response?.data?.result?.errors?.[0];
				let text =
					err?.code == "DuplicateUserName"
						? `Ya existe una cuenta registrada con el correo electrónico <strong>${email.value}</strong>.`
						: err?.description || "Error desconocido";
				msg.error(`Error de registro`, text, function (params) {
					recoverBack();
				});
			});
		if (typeof res != "undefined") {
			console.log("res =>", res);
			msg.success(
				null,
				`<strong>${firstName.value}</strong>, el sistema acaba de enviar un correo electrónico a la dirección <strong>${email.value}</strong> para que active su nueva cuenta por favor.`,
				function () {
					$recover().find(".card").unlock();
					recoverBack();
				}
			);
		}
	}
};
let confirm = async () => {
	if ($recover().isValid()) {
		$recover().find(".card").lock("Confirmando cuenta,<br/>un momento por favor");
		let res = await authStore
			.do([
				"registrar",
				{
					RoleId: 1,
					LastName: lastName.value,
					FirstName: firstName.value,
					Email: email.value,
				},
			])
			.catch((error) => {
				console.error("error =>", error);
				$recover().find(".card").unlock();
				msg.error("Error al confirmar la cuenta", "No fue posible confirmar la cuenta. Inténtelo nuevamente.", function (params) {
					focusLogin();
				});
			});
		if (typeof res != "undefined") {
			console.log("res =>", res);
			msg.success(
				null,
				`El sistema acaba de enviar un correo electrónico a la dirección <strong>${email.value}</strong> para que active su nueva cuenta.`,
				function () {
					$recover().find(".card").unlock();
					recoverBack();
				}
			);
		}
	}
};
let reset = async (endPoint) => {
	if ($activate().isValid()) {
		let txt = endPoint == "activar" ? "Activando cuenta" : "Restaurando contraseña";
		$activate().find(".card").lock(`${txt},<br/>un momento por favor`);
		var dto = {
			email: email.value,
			password: password.value,
			code: code.value,
			firstName: null,
			lastName: null,
		};
		console.log("dto =>", dto);
		let res = await authStore.procesar(endPoint, dto).catch((error) => {
			console.clear();
			console.error("error =>", error);
			$activate().find(".card").unlock();
			let err = error.response.data.message;
			let text = err;
			msg.error(`Error al ${endPoint == "activar" ? `activar la cuenta` : `restaurar la contraseña`}`, text, function (params) {
				router.push("ingreso");
			});
		});
		if (typeof res != "undefined") {
			console.log("res =>", res);
			let txt = endPoint == "activar" ? "¡Cuenta activada exitosamente!" : "¡Contraseña restaurada exitosamente!";
			let txtMsg = endPoint == "activar" ? "activar su cuenta de manera exitosa" : "restaurar su contraseña de manera exitosa";
			txtMsg = `<strong>${res.user.firstName}</strong>, acabamos de ${txtMsg}, ya puede ingresar al sistema!`;
			msg.success(txt, txtMsg, function () {
				// recoverBack();
				// 202411061356: Redirecciona a login
				$activate().find(".card").lock(`Redireccionando,<br>un momento por favor`);
				setTimeout(function () {
					window.location.href = baseUrl + "ingreso";
				}, 1000);
			});
		}
	}
};

onMounted(() => {
	// console.clear();
	console.log(_sep);
	console.log("login.vue mounted!!");
	console.log("route.query =>", route.query);
	console.log("router =>", router);
	console.log("router.options.history.state =>", router.options.history.state);
	// console.log("route.options.history.state =>", route.options.history.state);
	console.log("config =>", window._config);
	console.log("getCurrentInstance =>", app);
	console.log("globalProperties =>", props);
	console.log("window.address =>", window.address);
	console.log("route =>", router.currentRoute.value);

	// 202206080058: https://devblogs.microsoft.com/azure-sdk/vue-js-user-authentication/
	// accounts = props.$msal.getAllAccounts();
	// console.log("accounts =>", accounts);
	// if (accounts.length > 0) account = accounts[0];

	// 202402081717: Check if history
	if (window.history.state.back === null) {
		returnUrl = baseUrl;
	} else {
		returnUrl = router.options.history.state.back;
	}

	console.log("props.$msal =>", props.msal);
	// 202306020122: Si esta recuperando la contraseña (la zona ya se decidió al crear el componente)
	if (zone.value == "activate") {
		console.log("c =>", route.query.c);
		console.log("routeName =>", routeName);
		// email.value = route.query.e;
		email.value = route.query.e.d64();
		code.value = route.query.c;
		// code.value = route.query.c.d64();
		console.log("email =>", email.value);
		console.log("code =>", code.value);
		if (email.value.contains("@empresa.example.com")) {
			esSso.value = true;
			password.value = "Acceso*2024";
			password1.value = "Acceso*2024";
		}
		action.value = "activate";
		nextTick(() => $("#activate-password").focus());
	} else {
		nextTick(focusLogin);
	}
	// El toggle de contraseña es Vue (showPwd): no depende de un handler jQuery que se pierde al remontar la zona
});

$().ready(function () {});
</script>
<template>
	<div class="container py-4" id="main-zone">
		<div class="row" id="login-zone" v-if="zone == 'login'">
			<div class="col-md-12 d-flex align-items-center justify-content-center">
				<div class="card col-12 col-md-5">
					<div class="card-header main"><i class="fa-solid fa-user-lock"></i> Ingresar al sistema</div>
					<div class="card-body pt-3 pb-4" @keyup.enter="login">
						<div class="row" v-if="motivo == 'sesion'">
							<div class="col">
								<div class="alert alert-info py-2 mb-3" id="login-motivo-sesion" role="status">
									<i class="fa-solid fa-circle-info me-1"></i>
									<strong>Su sesión expiró o dejó de ser válida</strong> (por ejemplo, tras una actualización del sistema). Vuelva a ingresar; su contraseña no ha cambiado.
								</div>
							</div>
						</div>
						<div class="row">
							<div class="form-group">
								<label class="form-label color-main font-weight-semibold">Correo electrónico: <span class="text-color-danger">*</span></label>
								<div class="form-icon position-relative">
									<i class="fa-solid fa-envelope text-4 color-main position-absolute left-15 top-50pct transform3dy-n50"></i>
									<input
										required
										email
										type="text"
										inputmode="email"
										autocomplete="username"
										v-model="email"
										placeholder="Correo electrónico"
										class="form-control form-control-lg text-4 has-icon"
										id="login-email"
										name="login-email"
									/>
								</div>
							</div>
						</div>
						<div class="row">
							<div class="form-group m-0">
								<label class="form-label color-main font-weight-semibold">Contraseña: <span class="text-color-danger">*</span></label>
								<div class="form-icon position-relative">
									<i class="fa-solid fa-key text-4 color-main position-absolute left-15 top-50pct transform3dy-n50"></i>
									<input
										required
										:minlength="pwdMinLength"
										autocomplete="current-password"
										:type="showPwd ? 'text' : 'password'"
										v-model="password"
										placeholder="Contraseña"
										class="form-control form-control-lg text-4 has-icon"
										id="login-password"
										name="login-password"
									/>
									<i id="toogle-pwd" :class="showPwd ? 'fa-eye-slash' : 'fa-eye'" class="fa-solid text-4 color-main position-absolute right-15 top-50pct transform3dy-n50 hand" @click="showPwd = !showPwd" title="Mostrar / ocultar contraseña"></i>
								</div>
							</div>
						</div>
					</div>
					<div class="card-footer main">
						<div class="d-flex flex-column flex-md-row justify-content-md-between align-items-center gap-2">
							<span v-if="$conf.msalConfig.enabled" class="w-100 w-md-auto">
								<button type="button" class="btn btn-gray w-100 w-md-auto" @click.prevent="recoverDo('recover')" title="Recuperar contraseña...">
									<i class="fa-solid fa-user-gear me-1"></i>RECUPERAR CONTRASEÑA
								</button>
								<!-- <button type="button" class="btn btn-gray" @click.prevent="signin" title="Ingreso usuarios externos...">
									AUTENTICACIÓN EXTERNA <i class="fa-solid fa-up-right-from-square ms-1"></i>
								</button>
								<button type="button" class="btn btn-gray" @click.prevent="authStore.loginWithProvider('google')" title="Ingresar con Google">
									<i class="fa-brands fa-google"></i>
								</button>
								<button type="button" class="btn btn-gray ms-2" @click.prevent="authStore.loginWithProvider('outlook')" title="Ingresar con Outlook">
									<i class="fa-brands fa-microsoft"></i>
								</button>
								<button type="button" class="btn btn-gray ms-2" @click.prevent="authStore.loginWithProvider('facebook')" title="Ingresar con Facebook">
									<i class="fa-brands fa-facebook"></i>
								</button> -->
							</span>
							<span v-else class="w-100 w-md-auto">&nbsp;</span>
							<button type="button" class="btn btn-main w-100 w-md-auto" @click.prevent="login" title="Ingresar">
								INGRESAR <i class="fa-solid fa-caret-right ms-1"></i>
							</button>
						</div>
						<!-- <div class="bt mt-3 pt-3 pb-1 text-center font-weight-semibold text-size-md d-flex align-items-center justify-content-center">
							<a href="#" @click.prevent="recoverDo('recover')" title="Recuperar contraseña..."><i class="fa-solid fa-user-gear"></i> Recuperar contraseña</a>
							<a href="#" @click.prevent="recoverDo('resend')" title="Reenviar correo de activación..."><i class="fa-solid fa-envelope"></i> Reenviar</a>
							<router-link class="" :to="{ name: 'registro' }" title="Registrarse en el sistema...">
								Registrarse <i class="fa-solid fa-user-plus"></i
							></router-link>
						</div> -->
					</div>
				</div>
			</div>
			<div class="col-md-12">
				<div class="col"></div>
			</div>
		</div>

		<div class="row" id="recover-zone" v-if="zone == 'recover'">
			<div class="col d-flex align-items-center justify-content-center">
				<div class="card col-12 col-md-5">
					<div class="card-header main">
						<span v-if="action == 'recover'"><i class="fa-solid fa-user-gear"></i>Recuperar contraseña</span>
						<span v-else><i class="fa-solid fa-envelope me-3"></i>Reenviar correo de activación</span>
					</div>
					<div class="card-body pt-3 pb-2">
						<div class="row" v-if="action == 'register'">
							<div class="col">
								<div class="form-group">
									<label class="form-label color-main font-weight-semibold">Nombres: <span class="text-color-danger">*</span></label>
									<div class="form-icon">
										<input
											required
											type="text"
											v-model="firstName"
											placeholder="Nombres"
											autocomplete="off"
											class="form-control form-control-lg text-4"
											id="recover-first-name"
											name="recover-first-name"
										/>
									</div>
								</div>
							</div>
							<div class="col">
								<div class="form-group">
									<label class="form-label color-main font-weight-semibold">Apellidos: <span class="text-color-danger">*</span></label>
									<div class="form-icon">
										<input
											required
											type="text"
											v-model="lastName"
											placeholder="Apellidos"
											autocomplete="off"
											class="form-control form-control-lg text-4"
											id="recover-last-name"
											name="recover-last-name"
										/>
									</div>
								</div>
							</div>
						</div>
						<div class="row">
							<div class="form-group">
								<label class="form-label color-main font-weight-semibold">Correo electrónico: <span class="text-color-danger">*</span></label>
								<div class="form-icon position-relative">
									<i class="fa-solid fa-envelope text-4 color-main position-absolute left-15 top-50pct transform3dy-n50"></i>
									<input
										required
										email
										type="text"
										inputmode="email"
										autocomplete="off"
										v-model="email"
										placeholder="Correo electrónico"
										class="form-control form-control-lg text-4 has-icon"
										id="recover-email"
										name="recover-email"
									/>
								</div>
							</div>
						</div>
						<div class="row">
							<div class="col-md-12 mb-2 text-center">
								<p class="mb-0 msg"><i class="fa-solid fa-circle-info me-1 color-main"></i> Ingrese el correo electrónico que registró en el sistema.</p>
							</div>
						</div>
					</div>
					<div class="card-footer main">
						<div class="d-flex justify-content-between">
							<button type="button" class="btn btn-gray" @click.prevent="recoverBack"><i class="fa-solid fa-caret-left me-1"></i> VOLVER</button>
							<button type="button" class="btn btn-main" @click.prevent="recover" v-if="action == 'recover'">
								RECUPERAR<i class="fa-solid fa-caret-right ms-1"></i>
							</button>
							<button type="button" class="btn btn-main" @click.prevent="resend" v-if="action == 'resend'">
								REENVIAR<i class="fa-solid fa-caret-right ms-1"></i>
							</button>
							<button type="button" class="btn btn-main" @click.prevent="register" v-if="action == 'register'">
								REGISTRARSE<i class="fa-solid fa-caret-right ms-1"></i>
							</button>
						</div>
					</div>
				</div>
			</div>
		</div>

		<div class="row" id="activate-zone" v-if="zone == 'activate'">
			<div class="col d-flex align-items-center justify-content-center">
				<div class="card col-12 col-md-5">
					<div class="card-header main" v-if="routeName == 'activar'"><i class="fa-solid fa-user-plus"></i> Activar cuenta</div>
					<div class="card-header main" v-else><i class="fa-solid fa-user-gear"></i> Restaurar contraseña</div>
					<div class="card-body pt-3 pb-4">
						<div class="row">
							<div class="form-group">
								<label class="form-label color-main font-weight-semibold">Correo electrónico:</label>
								<div class="form-icon position-relative">
									<i class="fa-solid fa-envelope text-4 color-main position-absolute left-15 top-50pct transform3dy-n50"></i>
									<input
										required
										email
										disabled
										type="text"
										autocomplete="off"
										v-model="email"
										placeholder="Correo electrónico"
										class="form-control form-control-lg text-4 has-icon"
										id="activate-email"
										name="activate-email"
									/>
								</div>
							</div>
						</div>
						<div class="row" v-if="!esSso">
							<div class="col">
								<div class="form-group m-0">
									<label class="form-label color-main font-weight-semibold">Nueva contraseña: <span class="text-color-danger">*</span></label>
									<div class="form-icon position-relative">
										<i class="fa-solid fa-key text-4 color-main position-absolute left-15 top-50pct transform3dy-n50"></i>
										<input
											required
											:minlength="pwdMinLength"
											autocomplete="new-password"
											type="password"
											v-model="password"
											placeholder="Contraseña"
											class="form-control form-control-lg text-4 has-icon"
											id="activate-password"
											name="activate-password"
										/>
									</div>
								</div>
							</div>
							<div class="col">
								<div class="form-group m-0">
									<label class="form-label color-main font-weight-semibold">Confirmar contraseña: <span class="text-color-danger">*</span></label>
									<div class="form-icon position-relative">
										<i class="fa-solid fa-key text-4 color-main position-absolute left-15 top-50pct transform3dy-n50"></i>
										<input
											required
											:minlength="pwdMinLength"
											autocomplete="new-password"
											type="password"
											v-model="password1"
											equalsTo="activate-password"
											placeholder="Confirmar contraseña"
											class="form-control form-control-lg text-4 has-icon"
											id="activate-password-confirm"
											name="activate-password-confirm"
										/>
									</div>
								</div>
							</div>
						</div>
					</div>
					<div class="card-footer main">
						<div class="d-flex justify-content-center">
							<button type="button" :class="pwdBtnClass" @click.prevent="reset('activar')" v-if="routeName == 'activar'">
								ACTIVAR CUENTA<i class="fa-solid fa-caret-right ms-2"></i>
							</button>
							<button type="button" :class="pwdBtnClass" @click.prevent="reset('resetear')" v-else>
								ESTABLECER CONTRASEÑA<i class="fa-solid fa-caret-right ms-2"></i>
							</button>
						</div>
					</div>
				</div>
			</div>
		</div>
	</div>
</template>
