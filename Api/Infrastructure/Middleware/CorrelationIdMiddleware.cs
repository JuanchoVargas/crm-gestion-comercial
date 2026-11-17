using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Serilog.Context;

namespace Nemedi.CRM.Api.Infrastructure.Middleware;

public class CorrelationIdMiddleware {
	public const string HeaderName = "x-correlation-id";
	private readonly RequestDelegate _next;

	public CorrelationIdMiddleware(RequestDelegate next) {
		_next = next;
	}

	/// <summary>Clave en HttpContext.Items donde queda el código de la petición en curso.</summary>
	public const string ItemKey = "CorrelationId";

	/// <summary>
	/// Código de seguimiento de la petición (el que se registró en los logs y viaja en la
	/// cabecera x-correlation-id). Si el middleware no corrió, el de la cabecera o el
	/// TraceIdentifier.
	/// </summary>
	public static string Get(HttpContext? context) {
		if (context == null) return string.Empty;
		if (context.Items.TryGetValue(ItemKey, out var v) && v is string s && !string.IsNullOrWhiteSpace(s)) return s;
		if (context.Request.Headers.TryGetValue(HeaderName, out var h) && IsValid(h.ToString())) return h.ToString();
		return context.TraceIdentifier ?? string.Empty;
	}

	/// <summary>
	/// El código que manda el cliente se acepta solo si tiene forma de código: 1 a 64
	/// caracteres [A-Za-z0-9._-] (el front manda un UUID). Es el que el usuario le dicta a
	/// soporte y el que queda en el log, así que no se repiten textos arbitrarios.
	/// </summary>
	public static bool IsValid(string? value) {
		if (string.IsNullOrEmpty(value) || value.Length > 64) return false;
		foreach (var c in value) {
			if (!(char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_' || c == '.')) return false;
		}
		return true;
	}

	public async Task InvokeAsync(HttpContext context) {
		var correlationId = GetOrCreateCorrelationId(context);
		context.Items[ItemKey] = correlationId;

		// Add to response header for client visibility
		context.Response.OnStarting(() => {
			// Siempre el código que quedó en el log (si el cliente mandó uno no válido, el generado)
			context.Response.Headers[HeaderName] = correlationId;
			return Task.CompletedTask;
		});

		// Push to Serilog log context so it's attached to all logs in this request scope
		using (LogContext.PushProperty("CorrelationId", correlationId)) {
			await _next(context);
		}
	}

	private static string GetOrCreateCorrelationId(HttpContext context) {
		if (context.Request.Headers.TryGetValue(HeaderName, out var values)) {
			var headerValue = values.ToString();
			if (IsValid(headerValue))
				return headerValue;
		}
		return Guid.NewGuid().ToString("n");
	}
}

public static class CorrelationIdMiddlewareExtensions {
	public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder app) {
		return app.UseMiddleware<CorrelationIdMiddleware>();
	}
}
