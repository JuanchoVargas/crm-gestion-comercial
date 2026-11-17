<script setup>
import { onMounted, ref } from "vue";
import Header from "./components/global/header.vue";
import Footer from "./components/global/footer.vue";
// import Loader from "@/components/global/loader.vue";
let maintenance = ref(false);
onMounted(() => {
	maintenance.value = _config.inMaintenance;
});
</script>
<template>
	<div v-if="maintenance">&nbsp;</div>
	<div class="container" v-if="maintenance">
		<div class="row">
			<div class="col-md-8 offset-md-2">
				<div class="modal-content card">
					<div class="modal-body">
						<!-- <img src="/assets/img/aviso-800.png" class="img-fluid" alt="AVISO" /> -->
					</div>
				</div>
			</div>
		</div>
	</div>
	<div v-if="maintenance">&nbsp;</div>
	<Header v-if="!maintenance" />
	<div role="main" class="main flex-grow pt-3 pb-0" v-if="!maintenance">
		<router-view v-slot="{ Component, route }">
			<transition name="fade" mode="out-in">
				<div :key="route.name">
					<component :is="Component"></component>
				</div>
			</transition>
		</router-view>
	</div>
	<Footer v-if="!maintenance" />
	<!-- <Loader v-if="!maintenance" /> -->
</template>
