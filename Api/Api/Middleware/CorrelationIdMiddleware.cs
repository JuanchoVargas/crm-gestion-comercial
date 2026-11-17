using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Nemedi.CRM.Domain.Services;

namespace Nemedi.CRM.Api.Middleware;

public class CorrelationIdMiddleware {
	private readonly RequestDelegate _next;

	public CorrelationIdMiddleware(RequestDelegate next) {
		_next = next;
	}

	public async Task InvokeAsync(HttpContext context, ICorrelationIdService correlationIdService) {
		var correlationId = correlationIdService.GetCorrelationId();

		// Verificar si el header ya existe antes de agregarlo
		if (!context.Response.Headers.ContainsKey("x-correlation-id")) {
			try {
				context.Response.Headers["x-correlation-id"] = correlationId;
			} catch (Exception ex) {
				// Log the error but don't fail the request
				var logger = context.RequestServices.GetRequiredService<ILogger<CorrelationIdMiddleware>>();
				logger.LogWarning(ex, "Failed to add correlation ID header");
			}
		}

		await _next(context);
	}
}

public static class CorrelationIdMiddlewareExtensions {
	public static IApplicationBuilder UseCorrelationIdMiddleware(this IApplicationBuilder builder) {
		return builder.UseMiddleware<CorrelationIdMiddleware>();
	}
}