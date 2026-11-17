using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Nemedi.CRM.Domain.Services;
using Nemedi.CRM.Infrastructure.Data;
using System.Security.Claims;

namespace Nemedi.CRM.Api.Middleware;

public class TenantClaimMiddleware {
    private readonly RequestDelegate _next;

    public TenantClaimMiddleware(RequestDelegate next) {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context) {
        if (context.User.Identity?.IsAuthenticated == true) {
            // Obtener el TenantId del usuario desde la base de datos
            var userEmail = context.User.FindFirst(ClaimTypes.Email)?.Value;
            if (!string.IsNullOrEmpty(userEmail)) {
                using var scope = context.RequestServices.CreateScope();
                var dbContext = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

                var user = await dbContext.Users
                    .FirstOrDefaultAsync(u => u.Email == userEmail);

                if (user != null) {
                    // Agregar el TenantId como claim
                    var tenantIdClaim = new Claim("TenantId", user.TenantId);
                    var identity = context.User.Identity as ClaimsIdentity;
                    identity?.AddClaim(tenantIdClaim);
                }
            }
        }

        await _next(context);
    }
}

public static class TenantClaimMiddlewareExtensions {
    public static IApplicationBuilder UseTenantClaimMiddleware(this IApplicationBuilder builder) {
        return builder.UseMiddleware<TenantClaimMiddleware>();
    }
}