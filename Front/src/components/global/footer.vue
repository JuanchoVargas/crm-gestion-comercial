<script setup>
import { ref } from "vue";
defineProps({
	msg: String,
	pluginOptions: {
		stickyEnabled: true,
		stickyEffect: "shrink",
		stickyEnableOnBoxed: true,
		stickyEnableOnMobile: false,
		stickyChangeLogo: true,
		stickyStartAt: 120,
		stickyHeaderContainerHeight: 70,
	},
});
const count = ref(0);
</script>

<template>
	<footer id="footer" class="footer-texts-more-lighten bg-main-500 mt-4">
		<div class="footer-copyright bg-trans">
			<div class="container">
				<div class="row pb-4 pt-4">
					<div class="col text-center">
						<p class="text-color-white font-weight-semibold">
							© Copyright {{ new Date().getFullYear() }} - NEMEDI NETWORKS S.A.S. - Todos los derechos reservados - CRM v1.0.20261022.2
							<span class="text-color-white" v-if="$env == 'development'"> - Ambiente de pruebas.</span>
						</p>
					</div>
				</div>
			</div>
		</div>
	</footer>
</template>




































