<script setup>
// Selector agrupado y buscable para el wizard de marca (pasos 3 y 4):
// listas largas (105 subgrupos, 35 presentaciones) en secciones colapsables
// por grupo/envase, con buscador en vivo, contador y checkbox por sección,
// resumen de seleccionadas (chips) y alta rápida (por grupo + global).
import { ref, computed } from "vue";

const props = defineProps({
  // [{ key, label, items: [{ id, label, search, selectable }] }]
  groups: { type: Array, default: () => [] },
  modelValue: { type: Array, default: () => [] }, // ids seleccionados
  readonly: Boolean,
  quickAdd: Boolean, // botón "Crear ... en [sección]" al final de cada sección
  globalQuickAdd: Boolean, // botón "Crear ..." al final (sin contexto de grupo)
  quickAddLabel: { type: String, default: "Crear nuevo" },
  // Prefijo del botón por sección; se le concatena el nombre de la sección:
  // "Crear subgrupo en" + "TONER" → "Crear subgrupo en TONER".
  sectionQuickAddLabel: { type: String, default: "Crear en" },
  emptyText: { type: String, default: "No hay elementos." },
  searchPlaceholder: {
    type: String,
    default: "Buscar por nombre, contenido o unidad...",
  },
});
const emit = defineEmits(["update:modelValue", "quick-add"]);

const search = ref("");
const collapsed = ref(new Set());
const norm = (s) => (s ?? "").toString().toLowerCase().trim();
const isSelected = (id) => props.modelValue.includes(id);

const toggle = (id) => {
  if (props.readonly) return;
  const set = new Set(props.modelValue);
  set.has(id) ? set.delete(id) : set.add(id);
  emit("update:modelValue", [...set]);
};

const filteredGroups = computed(() => {
  const q = norm(search.value);
  return props.groups
    .map((g) => ({
      ...g,
      items: q
        ? g.items.filter((it) => norm(`${it.search ?? ""} ${it.label}`).includes(q))
        : g.items,
    }))
    // Con quick-add por sección, se conservan las secciones vacías (sin búsqueda)
    // para poder crear el primer elemento dentro del grupo. Al buscar, se ocultan
    // las que no tienen coincidencias.
    .filter((g) => g.items.length > 0 || (props.quickAdd && !q));
});

const groupStats = (g) => {
  const selectable = g.items.filter((it) => it.selectable !== false);
  return {
    total: selectable.length,
    selected: selectable.filter((it) => isSelected(it.id)).length,
  };
};
const groupAllSelected = (g) => {
  const s = groupStats(g);
  return s.total > 0 && s.selected === s.total;
};
const groupSomeSelected = (g) => {
  const s = groupStats(g);
  return s.selected > 0 && s.selected < s.total;
};
const toggleGroup = (g) => {
  if (props.readonly) return;
  const ids = g.items.filter((it) => it.selectable !== false).map((it) => it.id);
  const set = new Set(props.modelValue);
  const all = ids.every((id) => set.has(id));
  ids.forEach((id) => (all ? set.delete(id) : set.add(id)));
  emit("update:modelValue", [...set]);
};

// Al buscar, se ignora el colapso (para no ocultar resultados).
const isCollapsed = (key) => collapsed.value.has(key) && !search.value;
const toggleCollapse = (key) => {
  const set = new Set(collapsed.value);
  set.has(key) ? set.delete(key) : set.add(key);
  collapsed.value = set;
};

// Chips de seleccionadas (de todos los grupos, no solo los filtrados).
const selectedChips = computed(() => {
  const byId = new Map();
  for (const g of props.groups) for (const it of g.items) byId.set(it.id, it);
  return props.modelValue.map((id) => byId.get(id)).filter(Boolean);
});
</script>

<template>
  <div>
    <!-- Buscador -->
    <div class="input-group input-group-sm mb-2">
      <span class="input-group-text"><i class="fa-solid fa-magnifying-glass"></i></span>
      <input v-model="search" type="text" class="form-control" :placeholder="searchPlaceholder" />
      <button v-if="search" class="btn btn-outline-secondary" @click="search = ''">
        <i class="fa-solid fa-xmark"></i>
      </button>
    </div>

    <!-- Seleccionadas (siempre visibles) -->
    <div v-if="selectedChips.length" class="mb-2 p-2 border rounded bg-light">
      <small class="text-muted d-block mb-1">
        {{ selectedChips.length }} seleccionada(s):
      </small>
      <span v-for="it in selectedChips" :key="it.id" class="badge bg-primary me-1 mb-1">
        {{ it.label }}
        <i
          v-if="!readonly"
          class="fa-solid fa-xmark ms-1"
          style="cursor: pointer"
          @click="toggle(it.id)"
        ></i>
      </span>
    </div>

    <div v-if="!filteredGroups.length" class="text-muted small py-2">
      {{ search ? "Sin resultados para la búsqueda." : emptyText }}
    </div>

    <!-- Secciones por grupo/envase -->
    <div v-for="g in filteredGroups" :key="g.key" class="mb-2 border rounded">
      <div class="d-flex align-items-center px-2 py-1 bg-light" style="gap: 0.5rem">
        <input
          type="checkbox"
          class="form-check-input mt-0"
          :checked="groupAllSelected(g)"
          :indeterminate.prop="groupSomeSelected(g)"
          :disabled="readonly"
          title="Marcar/desmarcar todas las de esta sección"
          @change="toggleGroup(g)"
        />
        <span class="fw-bold flex-grow-1" style="cursor: pointer" @click="toggleCollapse(g.key)">
          <i class="fa-solid" :class="isCollapsed(g.key) ? 'fa-chevron-right' : 'fa-chevron-down'"></i>
          {{ g.label }}
          <small class="text-muted fw-normal">
            ({{ groupStats(g).selected }} de {{ groupStats(g).total }})
          </small>
        </span>
      </div>
      <div v-show="!isCollapsed(g.key)" class="row g-2 p-2">
        <div v-for="it in g.items" :key="it.id" class="col-md-4 col-lg-3">
          <div
            class="pick-item"
            :class="{ picked: isSelected(it.id), disabled: readonly || it.selectable === false }"
            :title="it.selectable === false ? 'Sin contenido/unidad por defecto — configúrelos en Presentaciones' : ''"
            @click="it.selectable !== false && toggle(it.id)"
          >
            <i :class="isSelected(it.id) ? 'fa-solid fa-square-check' : 'fa-regular fa-square'"></i>
            <span class="ms-2">{{ it.label }}</span>
          </div>
        </div>
        <!-- Alta rápida DENTRO de la sección: grupo/envase padre ya en contexto. -->
        <div v-if="quickAdd && !readonly" class="col-12">
          <button
            class="btn btn-outline-primary btn-sm"
            @click="$emit('quick-add', g.key)"
          >
            <i class="fa-solid fa-plus"></i> {{ sectionQuickAddLabel }} {{ g.label }}
          </button>
        </div>
      </div>
    </div>

    <!-- Alta rápida global -->
    <div v-if="globalQuickAdd && !readonly" class="mt-2">
      <button class="btn btn-outline-primary btn-sm" @click="$emit('quick-add', null)">
        <i class="fa-solid fa-plus"></i> {{ quickAddLabel }}
      </button>
    </div>
  </div>
</template>

<style scoped>
.pick-item {
  border: 1px solid #dee2e6;
  border-radius: 6px;
  padding: 8px 10px;
  cursor: pointer;
  user-select: none;
  font-size: 0.9rem;
}
.pick-item:hover {
  background: #f8f9fa;
}
.pick-item.picked {
  border-color: var(--bs-primary, #0d6efd);
  background: rgba(13, 110, 253, 0.08);
}
.pick-item.disabled {
  opacity: 0.5;
  cursor: not-allowed;
}
</style>
