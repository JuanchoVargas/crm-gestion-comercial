/**
 * Mensajes de error del API para el usuario (oct 2026).
 *
 * Antes, ante cualquier error, el interceptor de api.js mostraba el texto técnico de
 * axios en inglés ("Request failed with status code 400") y las descargas pedidas como
 * blob perdían el motivo que mandaba el servidor, porque el cuerpo JSON llegaba
 * envuelto en un Blob que nadie leía. Aquí se resuelven las dos cosas para todas las
 * pantallas: el cuerpo en blob se convierte al JSON original y el mensaje sale en
 * español, priorizando el que manda el servidor.
 */

/**
 * Tamaño máximo de los Excel que se suben en los imports: igual al [RequestSizeLimit]
 * del API. Se revisa antes de subir: por encima de ~28 MB IIS responde un 404 que
 * confundiría al usuario ("No se encontró lo solicitado").
 */
export const LIMITE_ARCHIVO_BYTES = 10_000_000;
export const MENSAJE_ARCHIVO_GRANDE = "El archivo supera el tamaño permitido (10 MB).";

/** Escapa texto para pintarlo dentro de un aviso HTML (SweetAlert interpreta HTML). */
export function escapeHtml(texto) {
	return String(texto ?? "")
		.replace(/&/g, "&amp;")
		.replace(/</g, "&lt;")
		.replace(/>/g, "&gt;")
		.replace(/"/g, "&quot;")
		.replace(/'/g, "&#39;");
}

/**
 * Si el error trae el cuerpo como Blob (peticiones con responseType "blob"), lo
 * reemplaza por el JSON que mandó el servidor ({ error: "..." }). Si no es JSON
 * (HTML de IIS, texto plano, vacío) deja un objeto vacío.
 */
export async function parseBlobErrorBody(error) {
	const data = error?.response?.data;
	if (typeof Blob === "undefined" || !(data instanceof Blob)) return;
	try {
		const text = await data.text();
		error.response.data = text ? JSON.parse(text) : {};
	} catch {
		error.response.data = {};
	}
}

const PORESTADO = {
	400: "No se pudo procesar la solicitud.",
	403: "No tiene permiso para realizar esta acción.",
	404: "No se encontró lo solicitado.",
	409: "La operación entra en conflicto con información existente. Recargue la página e intente de nuevo.",
	413: MENSAJE_ARCHIVO_GRANDE,
};
// Códigos cuyo texto propio orienta mejor que el genérico de la pantalla.
const ESPECIFICOS = new Set([403, 404, 413]);

/** Texto en español por código HTTP cuando el servidor no mandó un motivo legible. */
export function mensajePorEstado(status) {
	if (!status) return "No se pudo conectar con el servidor. Revise su conexión e intente de nuevo.";
	if (status >= 500) return "Ocurrió un error en el servidor. Intente de nuevo.";
	return PORESTADO[status] || "No se pudo completar la solicitud.";
}

/** true si axios no recibió respuesta (red caída, servidor apagado): no es un error del servidor. */
export function sinRespuesta(error) {
	return !!error?.request && !error?.response;
}

/** Código de seguimiento (x-correlation-id) de la petición, para que soporte la encuentre en los logs. */
export function codigoSeguimiento(error) {
	return (
		error?.response?.headers?.["x-correlation-id"] ||
		error?.response?.data?.correlationId ||
		error?.config?.headers?.["x-correlation-id"] ||
		null
	);
}

/**
 * Motivo del error para mostrar al usuario, siempre en español y sin el texto técnico
 * de axios:
 * - Sin respuesta (error de red de axios): "No se pudo conectar…". Si ni siquiera hubo
 *   petición (error del propio código), el `fallback` de la pantalla.
 * - 5xx: el cuerpo puede traer la excepción cruda en inglés, así que NO se muestra: va
 *   el `fallback` + "Ocurrió un error en el servidor" + el código de seguimiento.
 * - 4xx: el motivo que manda el servidor ({ error } o { message }, en español). Los
 *   errores de validación automática del API (en inglés) no se muestran tal cual. Sin
 *   motivo: 403/404/413 con su texto propio; el resto, el `fallback` de la pantalla.
 * @param {{conCodigo?: boolean}} [opts] conCodigo=false si el aviso ya muestra el código aparte
 */
export function mensajeDeError(error, fallback, { conCodigo = true } = {}) {
	if (!error?.response) {
		if (error?.request) return mensajePorEstado(undefined);
		return fallback || "No se pudo completar la operación.";
	}
	const status = error.response.status;
	if (status >= 500) {
		const base = (fallback ? fallback.trim().replace(/\.?$/, ". ") : "") + "Ocurrió un error en el servidor.";
		const cod = conCodigo ? codigoSeguimiento(error) : null;
		return cod ? `${base} Si continúa, avise a soporte con este código: ${cod}` : `${base} Intente de nuevo.`;
	}
	const d = error.response.data;
	if (d && typeof d === "object" && !(typeof Blob !== "undefined" && d instanceof Blob)) {
		if (typeof d.error === "string" && d.error.trim()) return d.error;
		if (typeof d.message === "string" && d.message.trim()) return d.message;
		if (d.errors && typeof d.errors === "object") {
			const texto = Object.values(d.errors).flat().join(" ");
			if (/too large|length limit|exceeded/i.test(texto)) return PORESTADO[413];
			return fallback || "Revise los datos enviados: hay campos con valores no válidos.";
		}
	} else if (typeof d === "string" && d.trim() && d.length < 300 && !/<[a-z!]/i.test(d)) {
		return d;
	}
	if (ESPECIFICOS.has(status)) return PORESTADO[status];
	return fallback || mensajePorEstado(status);
}
