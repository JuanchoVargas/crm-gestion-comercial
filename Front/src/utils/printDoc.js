// Bloque 5/6 — impresión print-friendly básica (HTML por ahora; el PDF formal
// llega con el módulo de PDFs). Abre una ventana nueva con un documento mínimo
// y dispara la impresión del navegador. Reutilizable para ENT-, OC, etc.

const escapeHtml = (s) =>
	String(s ?? "")
		.replace(/&/g, "&amp;")
		.replace(/</g, "&lt;")
		.replace(/>/g, "&gt;")
		.replace(/"/g, "&quot;");

const BASE_CSS = `
  * { box-sizing: border-box; }
  body { font-family: Arial, Helvetica, sans-serif; color: #222; margin: 24px; font-size: 12px; }
  .doc-head { display: flex; justify-content: space-between; align-items: flex-start; border-bottom: 2px solid #0d6efd; padding-bottom: 8px; margin-bottom: 12px; }
  .doc-title { font-size: 18px; font-weight: 700; color: #0d6efd; }
  .doc-meta { text-align: right; font-size: 12px; }
  .doc-meta strong { display: inline-block; min-width: 70px; text-align: left; }
  h2 { font-size: 14px; margin: 8px 0; }
  table { width: 100%; border-collapse: collapse; margin-top: 8px; }
  th, td { border: 1px solid #ccc; padding: 5px 7px; text-align: left; }
  th { background: #f1f5f9; }
  td.num, th.num { text-align: right; }
  tfoot td { font-weight: 700; }
  .muted { color: #666; }
`;

/**
 * Abre una ventana e imprime un documento HTML mínimo.
 * @param {string} title  título de la ventana/pestaña
 * @param {string} innerHtml  contenido del <body>
 */
export function printHtml(title, innerHtml) {
	const w = window.open("", "_blank", "width=900,height=700");
	if (!w) {
		alert("El navegador bloqueó la ventana de impresión. Permita las ventanas emergentes para imprimir.");
		return;
	}
	w.document.write(
		`<!DOCTYPE html><html lang="es"><head><meta charset="utf-8"><title>${escapeHtml(title)}</title><style>${BASE_CSS}</style></head><body>${innerHtml}</body></html>`
	);
	w.document.close();
	w.focus();
	// Pequeño respiro para que el layout se aplique antes de imprimir.
	setTimeout(() => {
		w.print();
	}, 250);
}

export { escapeHtml };
