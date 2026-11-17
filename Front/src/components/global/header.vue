<script setup>
import { onMounted, ref } from "vue";
import { formatFechaHora } from "@/utils/fechas";
import HeaderMenu from "./header_menu.vue";
import { useAuthStore } from "@/stores";
let auth = useAuthStore();
let imageHeight = 55;
let fechaHora = ref(null);
let setTime = () => {
	// H6 (2026-09-18): el reloj del header muestra la hora del negocio (Colombia), no la del navegador.
	fechaHora.value = formatFechaHora(new Date());
};
onMounted(() => {
	var _int = setInterval(function () {
		// console.clear();
		setTime();
	}, 60000);
	setTime();
});
</script>
<template>
	<header
		id="header"
		class="header-effect-shrink"
		data-plugin-options="{'stickyEnabled': true, 'stickyEffect': 'shrink', 'stickyEnableOnBoxed': true, 'stickyEnableOnMobile': false, 'stickyChangeLogo': true, 'stickyStartAt': 120, 'stickyHeaderContainerHeight': 150}"
	>
		<div class="header-body border-top-0">
			<div class="header-top bg-dark bg-main-500">
				<div class="container">
					<div class="header-row py-2">
						<div class="header-column justify-content-start d-none d-md-flex">
							<div class="header-row">
								<nav class="header-nav-top">
								</nav>
							</div>
						</div>
						<div class="header-column w-100 d-flex justify-content-center justify-content-md-end">
							<div class="header-row">
								<nav class="header-nav-top">
									<ul class="nav nav-pills">
										<li class="nav-item text-color-white font-weight-semibold"><i class="fa-solid fa-clock me-1"></i> Fecha y hora: {{ fechaHora }}</li>
									</ul>
								</nav>
							</div>
						</div>
					</div>
				</div>
			</div>
			<div class="header-container container">
				<div class="header-row py-3 py-md-4">
					<div class="col-12 col-md-6 text-center text-md-start mb-2 mb-md-0">
						<router-link :to="{ name: 'inicio' }" class="d-inline-block">
							<h4 class="m-0">
								<img src="/assets/img/logo-crm.svg" alt="" height="28" />
							</h4>
						</router-link>
					</div>
					<div class="col-12 col-md-6 text-center text-md-end">
						<h4 class="m-0 color-main-600" v-if="auth.user">{{ auth.user.tenantName }}</h4>
					</div>
				</div>
				<div class="header-row row w-100 sub pb-2 pb-md-0">
					<div class="col pe-0">
						<HeaderMenu />
					</div>
				</div>
			</div>
		</div>
	</header>
</template>
