using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;

namespace Nemedi.CRM.Api.Controllers;

[ApiController]
[Route("v1/[controller]")]
[Authorize]
public class SubscriptionsController : ControllerBase {
    private readonly ISubscriptionService _subscriptionService;

    public SubscriptionsController(ISubscriptionService subscriptionService) {
        _subscriptionService = subscriptionService;
    }

    /// <summary>
    /// Obtiene la suscripción activa del tenant actual
    /// </summary>
    [HttpGet("current")]
    [Authorize(Policy = "AdminOnly")]
    public async Task<ActionResult<Subscription>> GetCurrentSubscription() {
        var tenantId = User.FindFirst("tenant_id")?.Value;
        if (string.IsNullOrEmpty(tenantId)) {
            return BadRequest("Tenant ID not found in token");
        }

        var subscription = await _subscriptionService.GetActiveSubscriptionAsync(tenantId);
        if (subscription == null) {
            return NotFound("No active subscription found for this tenant");
        }

        return Ok(subscription);
    }

    /// <summary>
    /// Verifica si la suscripción del tenant actual es válida
    /// </summary>
    [HttpGet("status")]
    // 2026-09-17 (H9 / Bloque 2C): la política "UserOnly" nunca existió en Program.cs
    // → InvalidOperationException (500) en cualquier request, incluso anónima
    // (detectado por AuthPolicyTests). Cualquier usuario autenticado del tenant
    // puede consultar el estado de su suscripción.
    [Authorize]
    public async Task<ActionResult<SubscriptionStatusResponse>> GetSubscriptionStatus() {
        var tenantId = User.FindFirst("tenant_id")?.Value;
        if (string.IsNullOrEmpty(tenantId)) {
            return BadRequest("Tenant ID not found in token");
        }

        var isValid = await _subscriptionService.IsSubscriptionValidAsync(tenantId);
        var subscription = await _subscriptionService.GetActiveSubscriptionAsync(tenantId);

        return Ok(new SubscriptionStatusResponse {
            IsValid = isValid,
            Status = subscription?.Status ?? SubscriptionStatus.Expired,
            EndDate = subscription?.EndDate,
            DaysRemaining = subscription != null && subscription.EndDate > DateTime.UtcNow
                ? (int)(subscription.EndDate - DateTime.UtcNow).TotalDays
                : 0
        });
    }

    /// <summary>
    /// Obtiene suscripciones próximas a expirar (solo para SuperAdmin)
    /// </summary>
    [HttpGet("expiring/{daysAhead}")]
    [Authorize(Policy = "SuperAdminOnly")]
    public async Task<ActionResult<IEnumerable<Subscription>>> GetExpiringSubscriptions(int daysAhead = 30) {
        var subscriptions = await _subscriptionService.GetExpiringSubscriptionsAsync(daysAhead);
        return Ok(subscriptions);
    }
}

public class SubscriptionStatusResponse {
    public bool IsValid { get; set; }
    public SubscriptionStatus Status { get; set; }
    public DateTime? EndDate { get; set; }
    public int DaysRemaining { get; set; }
}