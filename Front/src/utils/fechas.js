// Fechas — punto único de zona horaria del front (auditoría H6 / Bloque 4, 2026-09-18).
//
// Contrato con el API:
//   - Todo DateTime llega como instante UTC con "Z" ("2026-09-18T01:00:00.0000000Z").
//   - Se muestra SIEMPRE en hora Colombia (America/Bogota), no en la del navegador:
//     si alguien entra desde otro huso debe ver la hora del negocio.
//   - Los rangos desde/hasta se envían como instantes "Z" de inicio de día y de
//     inicio del día siguiente (límite superior EXCLUSIVO) calculados en Colombia.
//   - Colombia no tiene horario de verano: UTC-5 fijo.
//
// Antes: 14 formateadores locales distintos; los que hacían `new Date(v)` sobre una
// cadena sin "Z" mostraban la fecha de MAÑANA después de las 7 pm.

export const ZONA = "America/Bogota";
const OFFSET = "-05:00";

/** Convierte lo que venga (string ISO con/sin Z, Date, número) a Date. Sin zona → se asume UTC. */
export function aFecha(v) {
	if (v == null || v === "") return null;
	if (v instanceof Date) return isNaN(v.getTime()) ? null : v;
	if (typeof v === "number") return new Date(v);
	let s = String(v).trim();
	if (/^\d{4}-\d{2}-\d{2}$/.test(s)) s += "T00:00:00Z"; // fecha sola del API = día UTC
	else if (/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d+)?)?$/.test(s)) s += "Z"; // sin zona = UTC
	const d = new Date(s);
	return isNaN(d.getTime()) ? null : d;
}

const fmtFecha = new Intl.DateTimeFormat("es-CO", { timeZone: ZONA, day: "2-digit", month: "2-digit", year: "numeric" });
const fmtFechaHora = new Intl.DateTimeFormat("es-CO", { timeZone: ZONA, day: "2-digit", month: "2-digit", year: "numeric", hour: "2-digit", minute: "2-digit", hour12: false });
const fmtHora = new Intl.DateTimeFormat("es-CO", { timeZone: ZONA, hour: "2-digit", minute: "2-digit", hour12: false });

/** "18/09/2026" en hora Colombia. Vacío si no hay valor. */
export function formatFecha(v) {
	const d = aFecha(v);
	return d ? fmtFecha.format(d) : "";
}

/** "18/09/2026 20:13" en hora Colombia. */
export function formatFechaHora(v) {
	const d = aFecha(v);
	return d ? fmtFechaHora.format(d).replace(",", "") : "";
}

/** "20:13" en hora Colombia. */
export function formatHora(v) {
	const d = aFecha(v);
	return d ? fmtHora.format(d) : "";
}

/** Para `customize-text` de DxColumn: recibe {value}. */
export const celdaFecha = (c) => formatFecha(c?.value);
export const celdaFechaHora = (c) => formatFechaHora(c?.value);

/** Partes (año, mes, día...) de un instante en hora Colombia. */
export function partesColombia(v) {
	const d = aFecha(v);
	if (!d) return null;
	const p = Object.fromEntries(
		new Intl.DateTimeFormat("en-CA", { timeZone: ZONA, year: "numeric", month: "2-digit", day: "2-digit", hour: "2-digit", minute: "2-digit", second: "2-digit", hour12: false })
			.formatToParts(d).filter((x) => x.type !== "literal").map((x) => [x.type, x.value]),
	);
	return { year: +p.year, month: +p.month, day: +p.day, hour: +p.hour % 24, minute: +p.minute, second: +p.second };
}

/** "YYYY-MM-DD" del día en Colombia de un instante (para agrupar/comparar por día). */
export function diaColombia(v) {
	const p = partesColombia(v);
	return p ? `${p.year}-${String(p.month).padStart(2, "0")}-${String(p.day).padStart(2, "0")}` : "";
}

/** Un DxDateBox type="date" entrega un Date a medianoche LOCAL del navegador: se toman sus Y/M/D como día calendario. */
function ymdDelPicker(d) {
	const x = d instanceof Date ? d : new Date(d);
	return { y: x.getFullYear(), m: x.getMonth() + 1, d: x.getDate() };
}
const iso = (y, m, d, hh = 0, mm = 0, ss = 0) =>
	new Date(`${y}-${String(m).padStart(2, "0")}-${String(d).padStart(2, "0")}T${String(hh).padStart(2, "0")}:${String(mm).padStart(2, "0")}:${String(ss).padStart(2, "0")}${OFFSET}`).toISOString();

/** Instante "Z" del inicio del día (00:00 Colombia) del día elegido en un DxDateBox. */
export function inicioDiaZ(pickerDate) {
	if (!pickerDate) return null;
	const { y, m, d } = ymdDelPicker(pickerDate);
	return iso(y, m, d);
}

/** Instante "Z" del inicio del día SIGUIENTE (límite superior exclusivo) del día elegido. */
export function finDiaExclusivoZ(pickerDate) {
	if (!pickerDate) return null;
	const { y, m, d } = ymdDelPicker(pickerDate);
	const next = new Date(Date.UTC(y, m - 1, d + 1));
	return iso(next.getUTCFullYear(), next.getUTCMonth() + 1, next.getUTCDate());
}

/** Date (medianoche local del navegador) que representa HOY en Colombia — para inicializar un DxDateBox. */
export function hoyColombia() {
	const p = partesColombia(new Date());
	return new Date(p.year, p.month - 1, p.day);
}

/** Date que representa el primer día del mes en curso en Colombia. */
export function primerDiaMesColombia() {
	const p = partesColombia(new Date());
	return new Date(p.year, p.month - 1, 1);
}

/** "YYYYMMDD" de hoy en Colombia, para nombres de archivo (catalogo_TONNER_20261006.xlsx). */
export function fechaArchivoColombia() {
	return diaColombia(new Date()).replace(/-/g, "");
}

/**
 * Para exportDataGrid ({ customizeCell }): las columnas de fecha salen en Colombia como
 * texto "dd/MM/yyyy HH:mm" en vez del instante UTC crudo (que Excel mostraba corrido 5 h).
 * Se detecta por el valor (ISO/Date) o por el nombre del campo.
 */
export function customizeCellFechas({ gridCell, excelCell }) {
	if (!gridCell || gridCell.rowType !== "data") return;
	const v = gridCell.value;
	const campo = gridCell.column?.dataField || "";
	const pareceFecha = v instanceof Date || (typeof v === "string" && /^\d{4}-\d{2}-\d{2}T/.test(v)) || /(date|At|fecha)$/i.test(campo);
	if (!pareceFecha) return;
	const d = aFecha(v);
	if (!d) return;
	const p = partesColombia(d);
	const soloFecha = p.hour === 0 && p.minute === 0 && p.second === 0; // fechas "de calendario" (esperada, válida hasta) van a medianoche Colombia
	excelCell.value = soloFecha ? formatFecha(d) : formatFechaHora(d);
	excelCell.alignment = { horizontal: "right" };
}
