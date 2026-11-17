using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nemedi.CRM.Api.Infrastructure.Middleware;

namespace Nemedi.CRM.Api.Infrastructure;

/// <summary>
/// Respuestas de error del servidor sin detalles técnicos (oct 2026).
/// Antes varios endpoints devolvían ex.Message, la traza (stackTrace) o el mensaje de la
/// excepción interna en el cuerpo del 500: aunque el front ya no lo muestre, viajaba en la
/// respuesta y se veía en las herramientas de desarrollo del navegador. Ahora el cliente
/// recibe un mensaje genérico con el código de seguimiento, y la excepción completa (con
/// traza) queda SOLO en el log, asociada a ese mismo código (CorrelationId).
/// </summary>
public static class ServerErrors {
	/// <summary>
	/// Texto para el usuario: el motivo de la pantalla (opcional), el aviso genérico y el
	/// código de seguimiento. El código va dentro del texto porque muchas pantallas muestran
	/// tal cual el campo "error" de la respuesta; mismo formato que mensajeDeError del front.
	/// </summary>
	public static string Message(string? userMessage, string? correlationId) {
		var texto = (string.IsNullOrWhiteSpace(userMessage) ? "" : userMessage.Trim().TrimEnd('.') + ". ") + "Ocurrió un error en el servidor.";
		return string.IsNullOrWhiteSpace(correlationId)
			? texto + " Intente de nuevo."
			: $"{texto} Si continúa, avise a soporte con este código: {correlationId}";
	}

	/// <summary>
	/// Registra la excepción en el log (con su traza y el código de seguimiento) y devuelve un
	/// 500 { error, correlationId } sin ningún dato de la excepción.
	/// </summary>
	/// <param name="userMessage">Texto en español para el usuario (sin datos de la excepción).</param>
	public static ObjectResult Result(ControllerBase controller, Exception ex, string? userMessage = null) {
		var context = controller.HttpContext;
		var correlationId = CorrelationIdMiddleware.Get(context);
		Log(context, ex, correlationId);
		return new ObjectResult(new { error = Message(userMessage, correlationId), correlationId }) { StatusCode = StatusCodes.Status500InternalServerError };
	}

	/// <summary>Registra la excepción con el código de seguimiento de la petición.</summary>
	public static void Log(HttpContext? context, Exception ex, string? correlationId = null) {
		var logger = context?.RequestServices?.GetService<ILoggerFactory>()?.CreateLogger("Nemedi.CRM.Api.ServerErrors");
		logger?.LogError(ex, "Error del servidor en {Method} {Path} (código de seguimiento {CorrelationId})",
			context?.Request.Method, context?.Request.Path.Value, correlationId ?? CorrelationIdMiddleware.Get(context));
	}
}
