<script setup>
// Cambio de contraseña obligatorio (contraseña temporal) o voluntario.
// El backend restringe todo excepto auth mientras must_change_pwd esté en el
// token; al cambiar, /v1/auth/change-password devuelve un token nuevo.
import { ref, computed } from "vue";
import { useRouter } from "vue-router";
import api from "@/utils/api";
import { useAuthStore } from "@/stores";
import { showError, showSuccess } from "@/utils/confirm";

const router = useRouter();
const auth = useAuthStore();

const current = ref("");
const nueva = ref("");
const confirmacion = ref("");
const saving = ref(false);

const esObligatorio = computed(
  () => !!(auth.user?.mustChangePassword || auth.user?.MustChangePassword),
);

const cambiar = async () => {
  if (!current.value || !nueva.value) {
    showError("Ingrese la contraseña actual y la nueva");
    return;
  }
  if (nueva.value.length < 8) {
    showError("La contraseña nueva debe tener al menos 8 caracteres");
    return;
  }
  if (nueva.value !== confirmacion.value) {
    showError("La confirmación no coincide con la contraseña nueva");
    return;
  }
  saving.value = true;
  try {
    const r = await api().post("/api/v1/auth/change-password", {
      currentPassword: current.value,
      newPassword: nueva.value,
    });
    // Token nuevo sin el claim de bloqueo + limpiar el flag local
    if (r.data?.token) {
      auth.token = r.data.token;
      if (auth.user) {
        auth.user = { ...auth.user, mustChangePassword: false, MustChangePassword: false, token: r.data.token };
      }
    }
    showSuccess("Contraseña actualizada");
    router.push({ name: "inicio" });
  } catch (e) {
    showError(e.response?.data?.details || e.response?.data?.Details || e.response?.data?.error || "No se pudo cambiar la contraseña");
  } finally {
    saving.value = false;
  }
};
</script>

<template>
  <div class="container content">
    <div class="row justify-content-center">
      <div class="col-md-6 col-lg-5">
        <div class="card content mt-4">
          <div class="card-header main">
            <i class="fa-solid fa-key me-1"></i> Cambiar contraseña
          </div>
          <div class="card-body pt-3 pb-4">
            <div v-if="esObligatorio" class="alert alert-warning">
              <i class="fa-solid fa-triangle-exclamation me-1"></i>
              Su contraseña es temporal: debe cambiarla para continuar usando el sistema.
            </div>
            <div class="mb-3">
              <label class="form-label">Contraseña actual</label>
              <input v-model="current" type="password" class="form-control" autocomplete="current-password" />
            </div>
            <div class="mb-3">
              <label class="form-label">Contraseña nueva</label>
              <input v-model="nueva" type="password" class="form-control" autocomplete="new-password" />
              <small class="text-muted">Mínimo 8 caracteres.</small>
            </div>
            <div class="mb-3">
              <label class="form-label">Confirmar contraseña nueva</label>
              <input v-model="confirmacion" type="password" class="form-control" autocomplete="new-password" />
            </div>
            <button class="btn btn-main w-100" :disabled="saving" @click="cambiar">
              <i class="fa-solid fa-save me-1"></i>
              {{ saving ? "Guardando..." : "Cambiar contraseña" }}
            </button>
          </div>
        </div>
      </div>
    </div>
  </div>
</template>
