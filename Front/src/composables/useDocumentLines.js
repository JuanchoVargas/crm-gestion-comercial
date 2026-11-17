import { ref, computed } from "vue";

// ── Líneas de documento (OC, cotización, venta...) ─────────────────────────
//
// Un solo lugar para la mecánica de "agregar / quitar / editar / totalizar"
// líneas de un formulario de documento, para que OC y Cotizaciones no vuelvan
// a desincronizarse (fix 2026-09-01, Bloque 1).
//
// Reglas que este composable garantiza:
//  - Cada línea nace con un `_uid` ÚNICO → úselo como :key del v-for. Con
//    :key="idx" DevExtreme reutiliza los editores de la fila borrada y la fila
//    siguiente hereda estado interno (valor/foco) que no le corresponde.
//  - Cada línea es un objeto NUEVO (nunca se hace push del mismo objeto dos
//    veces): el mismo producto puede ir en dos líneas distintas.
//  - No hay validación de duplicados aquí: el negocio (misma presentación dos
//    veces) lo decide cada pantalla si lo necesita.
//
// Uso:
//   const { lines, addLine, removeLine, setLines, clear, lineTotal, total } =
//     useDocumentLines({ qtyField: "quantity", priceField: "unitPrice" });
//   <div v-for="line in lines" :key="line._uid">...</div>

let seq = 0;
export const newLineUid = () => `ln-${Date.now().toString(36)}-${++seq}`;

export function useDocumentLines({ qtyField = "quantity", priceField = "unitPrice" } = {}) {
	const lines = ref([]);

	/** Agrega una línea nueva (copia de `data` + `_uid`) al final y la devuelve. */
	const addLine = (data = {}) => {
		const line = { _uid: newLineUid(), ...data };
		lines.value.push(line);
		return line;
	};

	/** Quita una línea por índice o por `_uid`. */
	const removeLine = (target) => {
		const idx = typeof target === "number" ? target : lines.value.findIndex((l) => l._uid === target);
		if (idx >= 0) lines.value.splice(idx, 1);
	};

	/** Reemplaza todas las líneas (p.ej. al abrir un borrador para editar). */
	const setLines = (arr) => {
		lines.value = (arr || []).map((l) => ({ _uid: newLineUid(), ...l }));
	};

	const clear = () => { lines.value = []; };

	/** Aplica cambios a una línea (por índice o `_uid`). */
	const updateLine = (target, patch) => {
		const line = typeof target === "number" ? lines.value[target] : lines.value.find((l) => l._uid === target);
		if (line) Object.assign(line, patch);
		return line;
	};

	const lineTotal = (l) => (Number(l?.[qtyField]) || 0) * (Number(l?.[priceField]) || 0);
	const total = computed(() => lines.value.reduce((sum, l) => sum + lineTotal(l), 0));
	const count = computed(() => lines.value.length);

	return { lines, addLine, removeLine, setLines, clear, updateLine, lineTotal, total, count };
}
