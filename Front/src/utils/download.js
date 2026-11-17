import { saveAs } from "file-saver";

/**
 * Descarga de archivos que llegan por axios como blob.
 *
 * Bug 24/07: la plantilla se guardaba con el UUID del blob y SIN extensión
 * ("2f76c799-b421-…", 7,7 KB), así que Windows no la abría con Excel. El
 * contenido y el endpoint estaban bien (Content-Type xlsx + Content-Disposition
 * con el nombre); lo que fallaba era la ENTREGA en el front:
 *
 *  1. Se armaba un <a href="blob:…" download="…"> a mano. Cuando el navegador
 *     ignora el atributo `download` sobre un blob URL —pasa en varios motores y
 *     en configuraciones administradas— el archivo cae con el UUID del blob y
 *     sin extensión, que es exactamente el síntoma reportado. Ahora se usa
 *     `file-saver`, que ya maneja esos casos y es lo que usan los export de las
 *     grids de este mismo proyecto.
 *  2. El `revokeObjectURL()` se llamaba de forma síncrona tras el click (otra
 *     causa conocida de descargas sin nombre); `saveAs` se encarga de la vida
 *     del object URL.
 *  3. El Blob se creaba SIN tipo MIME y el nombre se inventaba en cada pantalla,
 *     ignorando el `Content-Disposition` que el servidor sí manda bien.
 *
 * OJO: en desarrollo el front (:3000) y el API (:5000) son orígenes distintos,
 * así que el header solo se puede leer porque el API lo publica con
 * `Access-Control-Expose-Headers: Content-Disposition` (ver Program.cs). Si no
 * llegara, se usa `fallbackName` — nunca el UUID.
 */

/** Extrae el nombre de archivo de un header Content-Disposition. */
export function parseFilename(contentDisposition) {
	if (!contentDisposition) return null;
	// filename*=UTF-8''nombre%20con%20acentos.xlsx  (tiene prioridad)
	const extended = /filename\*\s*=\s*([^']*)''([^;]+)/i.exec(contentDisposition);
	if (extended?.[2]) {
		try {
			return decodeURIComponent(extended[2].trim().replace(/^"|"$/g, ""));
		} catch {
			/* sigue con filename simple */
		}
	}
	const simple = /filename\s*=\s*("([^"]+)"|[^;]+)/i.exec(contentDisposition);
	if (simple) return (simple[2] ?? simple[1]).trim();
	return null;
}

/**
 * Guarda la respuesta de axios (responseType: "blob") como archivo.
 * @param {object} response respuesta de axios
 * @param {string} fallbackName nombre a usar si el header no viene
 * @param {{preferServerName?: boolean}} [opts] `preferServerName: false` fuerza
 *        el nombre local (p.ej. reportes con marca de tiempo, que el servidor
 *        no distingue entre sí).
 * @returns {string} el nombre con el que se guardó
 */
export function downloadBlobResponse(response, fallbackName, opts = {}) {
	const { preferServerName = true } = opts;
	const headers = response?.headers || {};
	const disposition =
		headers["content-disposition"] || headers["Content-Disposition"];
	const type =
		headers["content-type"] ||
		headers["Content-Type"] ||
		"application/octet-stream";

	const filename =
		(preferServerName ? parseFilename(disposition) : null) || fallbackName;

	saveAs(new Blob([response.data], { type }), filename);
	return filename;
}

export default downloadBlobResponse;
