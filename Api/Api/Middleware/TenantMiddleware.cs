using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Nemedi.CRM.Domain.Services;

namespace Nemedi.CRM.Api.Middleware;

public class TenantMiddleware {
	private readonly RequestDelegate _next;

	public TenantMiddleware(RequestDelegate next) {
		_next = next;
	}

	public async Task InvokeAsync(HttpContext context, ITenantService tenantService) {
		var tenantId = context.Request.Headers["X-Tenant-Id"].ToString();
		if (string.IsNullOrEmpty(tenantId)) {
			context.Response.StatusCode = StatusCodes.Status400BadRequest;
			await context.Response.WriteAsync("X-Tenant-Id header is required");
			return;
		}

		await _next(context);
	}
}

public static class TenantMiddlewareExtensions {
	public static IApplicationBuilder UseTenantMiddleware(this IApplicationBuilder builder) {
		return builder.UseMiddleware<TenantMiddleware>();
	}
}