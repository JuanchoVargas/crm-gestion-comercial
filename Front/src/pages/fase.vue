<script setup>
import { useRouter } from "vue-router";

const router = useRouter();
const volver = () => router.push({ name: "producto" });
</script>

<template>
  <div class="container content">
    <div class="card content">
      <div class="card-body text-center py-5">
        <i class="fa-solid fa-rocket fa-3x mb-4" style="color: var(--bs-primary, #0d6efd)"></i>
        <h3 class="mb-3">Disponible en la siguiente fase</h3>
        <p class="text-muted mb-4">
          Este módulo aún no hace parte del alcance del piloto.<br />
          Se habilitará en una próxima fase del proyecto.
        </p>
        <button class="btn btn-main" @click="volver">
          <i class="fa-solid fa-arrow-left me-2"></i>
          Volver al catálogo
        </button>
      </div>
    </div>
  </div>
</template>
