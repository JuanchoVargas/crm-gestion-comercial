using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Net.Http.Headers;

namespace Nemedi.CRM.Api.Filters;

public class ConcurrencyFilter : IActionFilter {
	public void OnActionExecuting(ActionExecutingContext context) {
		var request = context.HttpContext.Request;

		// Para GET, agregar ETag si no existe
		if (request.Method == "GET") {
			var etag = request.Headers[HeaderNames.IfNoneMatch].ToString();
			if (!string.IsNullOrEmpty(etag)) {
				// Aquí se validaría el ETag contra el recurso
				// Por simplicidad, asumimos que si se envía If-None-Match, es para cache
			}
		}

		// Para PUT/PATCH, validar If-Match
		if (request.Method == "PUT" || request.Method == "PATCH") {
			var ifMatch = request.Headers[HeaderNames.IfMatch].ToString();
			if (!string.IsNullOrEmpty(ifMatch)) {
				// Aquí se validaría el ETag contra la versión actual
				// Si no coincide, devolver 412
				var currentEtag = GetCurrentEtag(context); // Método placeholder
				if (ifMatch != currentEtag) {
					context.Result = new StatusCodeResult(412); // Precondition Failed
					return;
				}
			}
		}
	}

	public void OnActionExecuted(ActionExecutedContext context) {
		// Agregar ETag a la respuesta
		if (context.HttpContext.Response.StatusCode == 200 && (context.HttpContext.Request.Method == "GET" || context.HttpContext.Request.Method == "PUT" || context.HttpContext.Request.Method == "PATCH")) {
			var etag = GenerateEtag(context); // Método placeholder
			context.HttpContext.Response.Headers[HeaderNames.ETag] = etag;
		}
	}

	private string GetCurrentEtag(ActionExecutingContext context) {
		// Placeholder: en implementación real, obtener ETag del recurso
		return "\"current-etag\"";
	}

	private string GenerateEtag(ActionExecutedContext context) {
		// Placeholder: generar ETag basado en timestamp o hash del contenido
		return $"\"{DateTime.UtcNow.Ticks}\"";
	}
}