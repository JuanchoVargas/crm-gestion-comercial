<script setup>
import { onMounted } from "vue";
import { useRouter } from "vue-router";
import { useAuthStore } from "@/stores";

const router = useRouter();
const auth = useAuthStore();

onMounted(() => {
  // Admin users go straight to the dashboard
  if (auth.user && (auth.esAdmin || auth.esSuperAdmin)) {
    router.replace({ name: "dashboard" });
  }
});
</script>

<template>
  <div class="container pt-4 pb-4 content text-center">
    <p class="text-muted mt-5">Bienvenido a NemediCRM</p>
  </div>
</template>
