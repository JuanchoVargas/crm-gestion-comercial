<script setup>
import { onMounted, ref, toRaw } from "vue";
import { useAuthStore } from "@/stores";
import { useRoute, useRouter } from "vue-router";
import api from "@/utils/api";
const route = useRoute(),
	router = useRouter();
const auth = useAuthStore();
let baseUrl = import.meta.env.BASE_URL;
let cursosAltoGobierno = ref([]),
	cursosCapacitacion = ref([]);
// Dev diagnostics state
const diag = ref(null);
const loadingDiag = ref(false);
const diagError = ref(null);
async function loadDiag(deep = false) {
	loadingDiag.value = true;
	diagError.value = null;
	try {
		const client = api();
		const res = await client.get(`/api/v1/diag/tenant-filters`, { params: { deep } });
		diag.value = res.data;
	} catch (err) {
		console.error("diag error =>", err);
		diagError.value = err?.message || "Error cargando diagnóstico";
	} finally {
		loadingDiag.value = false;
	}
}
// mailTest removed with legacy course store
function go(dependencia) {
	var modal = bootstrap.Modal.getInstance(document.getElementById("modal-ag"));
	modal.hide();
	modal.dispose();
	router.push({ name: "oferta", params: { por: dependencia } });
}
onMounted(async () => {
	// 202306020122: Si esta recuperando la contraseña
	if (route.query.c) {
		const lastPath = router.options.history.state.back;
		console.log("lastPath =>", lastPath);
		// router.push({ path: '/register', query: route.query });
	} else {
		console.log("_config =>", window._config);
		// cursosCapacitacion.value = await cursoStore.PublicadosPorDependenciaId(_config.dependencia.capacitacion);
		// cursosAltoGobierno.value = await cursoStore.PublicadosPorDependenciaId(_config.dependencia.alto_gobierno);
		// console.log("cursosCapacitacion =>", cursosCapacitacion.value);
		// console.log("cursosAltoGobierno =>", cursosAltoGobierno.value);
		// 202503210918: Muestra aviso en la carga de la página
		// setTimeout(async function () {
		//   var el = document.getElementById('modal-aviso');
		//   console.log("el =>", el);
		//   var modalAviso = new bootstrap.Modal(el);
		//   console.log("modalAviso =>", modalAviso);
		//   modalAviso.show();
		//   cursosCapacitacion.value = await cursoStore.PublicadosPorDependenciaId(_config.dependencia.capacitacion);
		//   cursosAltoGobierno.value = await cursoStore.PublicadosPorDependenciaId(_config.dependencia.alto_gobierno);
		//   console.log("cursosCapacitacion =>", cursosCapacitacion.value);
		//   console.log("cursosAltoGobierno =>", cursosAltoGobierno.value);
		//   setTimeout(function () {
		//     modalAviso.hide();
		//   }, 60000);
		// }, 1000);
	}
});
</script>

<template></template>
<style>
.modal-dialog {
	width: auto !important;
	max-width: 730px;
	/* Adjust this value as needed */
}
</style>
