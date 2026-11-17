import { escapeHtml } from "@/utils/errores";

// Reusable confirmation helper — uses SweetAlert (msg.confirm) instead of window.confirm/alert
export function confirmAction(message) {
	return new Promise((resolve) => {
		if (window.msg && window.msg.confirm) {
			window.msg.confirm({
				textCancel: "CANCELAR",
				textOk: "CONFIRMAR",
				text: message,
				onConfirm: () => resolve(true),
				onCancel: () => resolve(false),
			});
		} else {
			resolve(window.confirm(message));
		}
	});
}

// Show error message without using alert()
export function showError(message, title = "Error") {
	if (window.msg && window.msg.error) {
		window.msg.error(title, message);
	} else {
		console.error(message);
	}
}

// Show warning message
export function showWarning(message, title = "Advertencia") {
	if (window.swal) {
		window.swal({
			type: "warning",
			title: title,
			html: message,
			showCancelButton: false,
			showConfirmButton: true,
			confirmButtonText: "ENTENDIDO",
		});
	} else {
		console.warn(title, message);
	}
}

// Show success message
export function showSuccess(message, title = "Éxito") {
	if (window.msg && window.msg.success) {
		window.msg.success(title, message);
	}
}

/**
 * Confirmación breve tras generar una plantilla (oct 2026), con el mismo aviso de
 * éxito de la app. Sin cierre automático a propósito: en SweetAlert2 7.x el
 * temporizador de un aviso reemplazado cierra el siguiente aviso que se abra.
 */
export function showDownloadOk(fileName) {
	showSuccess(`Se generó <b>${escapeHtml(fileName)}</b>. Si no la ve, revise las descargas del navegador.`, "Plantilla generada");
}
