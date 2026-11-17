using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using System.Net;

namespace Nemedi.CRM.Api.Middleware;

public class SubscriptionEnforcementMiddleware {
	private readonly RequestDelegate _next;

	public SubscriptionEnforcementMiddleware(RequestDelegate next) {
		_next = next;
	}

	public async Task InvokeAsync(HttpContext context, ISubscriptionService subscriptionService) {
		var tenantId = context.Request.Headers["X-Tenant-Id"].ToString();
		if (!string.IsNullOrEmpty(tenantId)) {
			var subscription = await subscriptionService.GetActiveSubscriptionAsync(tenantId);
			if (subscription == null || subscription.Status != SubscriptionStatus.Active || subscription.EndDate < DateTime.UtcNow) {
				var problemDetails = new ProblemDetails {
					Type = "https://tools.ietf.org/html/rfc7231#section-6.5.2",
					Title = "Payment Required",
					Status = (int)HttpStatusCode.PaymentRequired,
					Detail = "La suscripción ha expirado. Por favor, renueve su suscripción para continuar.",
					Instance = context.Request.Path
				};

				context.Response.StatusCode = (int)HttpStatusCode.PaymentRequired;
				context.Response.ContentType = "application/problem+json";
				await context.Response.WriteAsJsonAsync(problemDetails);
				return;
			}
		}

		await _next(context);
	}
}

public static class SubscriptionEnforcementMiddlewareExtensions {
	public static IApplicationBuilder UseSubscriptionEnforcement(this IApplicationBuilder builder) {
		return builder.UseMiddleware<SubscriptionEnforcementMiddleware>();
	}
}