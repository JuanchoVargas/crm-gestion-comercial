using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Nemedi.CRM.Api.Filters;

public class IdempotencyFilter : IActionFilter {
	private static readonly Dictionary<string, object> _idempotencyStore = new();

	public void OnActionExecuting(ActionExecutingContext context) {
		var request = context.HttpContext.Request;

		// Solo para POST sensibles
		if (request.Method == "POST" && IsSensitiveEndpoint(request.Path)) {
			var idempotencyKey = request.Headers["Idempotency-Key"].ToString();
			if (!string.IsNullOrEmpty(idempotencyKey)) {
				if (_idempotencyStore.ContainsKey(idempotencyKey)) {
					// Devolver resultado anterior
					var previousResult = _idempotencyStore[idempotencyKey];
					context.Result = new ObjectResult(previousResult) { StatusCode = 200 };
					return;
				} else {
					// Almacenar clave para respuesta futura
					context.HttpContext.Items["IdempotencyKey"] = idempotencyKey;
				}
			} else {
				// Idempotency-Key requerido para endpoints sensibles
				context.Result = new ConflictObjectResult(new ProblemDetails {
					Title = "Idempotency Key Required",
					Detail = "Este endpoint requiere un header Idempotency-Key para evitar duplicados.",
					Status = 409
				});
				return;
			}
		}
	}

	public void OnActionExecuted(ActionExecutedContext context) {
		// Almacenar resultado si hay Idempotency-Key
		if (context.HttpContext.Items.ContainsKey("IdempotencyKey")) {
			var key = context.HttpContext.Items["IdempotencyKey"] as string;
			if (!string.IsNullOrEmpty(key) && context.Result is ObjectResult objectResult && objectResult.Value != null) {
				_idempotencyStore[key] = objectResult.Value;
			}
		}
	}

	private bool IsSensitiveEndpoint(string path) {
		// Placeholder: definir qué endpoints son sensibles (pagos, creaciones importantes)
		return path.Contains("/api/payments") || path.Contains("/api/subscriptions");
	}
}