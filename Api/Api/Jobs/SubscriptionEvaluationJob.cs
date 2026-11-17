using Microsoft.AspNetCore.Mvc;
using Quartz;
using Nemedi.CRM.Domain.Services;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;

namespace Nemedi.CRM.Api.Jobs;

[DisallowConcurrentExecution]
public class SubscriptionEvaluationJob : IJob {
	private readonly IServiceProvider _serviceProvider;
	private readonly ILogger<SubscriptionEvaluationJob> _logger;

	public SubscriptionEvaluationJob(IServiceProvider serviceProvider, ILogger<SubscriptionEvaluationJob> logger) {
		_serviceProvider = serviceProvider;
		_logger = logger;
	}

	public async Task Execute(IJobExecutionContext context) {
		using var scope = _serviceProvider.CreateScope();
		var subscriptionService = scope.ServiceProvider.GetRequiredService<ISubscriptionService>();

		try {
			// Evaluar suscripciones expiradas
			var expiredSubscriptions = await subscriptionService.GetExpiringSubscriptionsAsync(0);
			foreach (var subscription in expiredSubscriptions) {
				subscription.Status = SubscriptionStatus.Expired;
				_logger.LogWarning("Suscripción expirada para tenant {TenantId}", subscription.TenantId);
			}

			// Avisos para suscripciones que expiran en 7 días
			var expiringSubscriptions = await subscriptionService.GetExpiringSubscriptionsAsync(7);
			foreach (var subscription in expiringSubscriptions) {
				_logger.LogInformation("Suscripción expira pronto para tenant {TenantId}: {EndDate}", subscription.TenantId, subscription.EndDate);
				// Aquí se podría enviar email o notificación
			}

			await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().SaveChangesAsync();
		} catch (Exception ex) {
			_logger.LogError(ex, "Error en evaluación de suscripciones");
		}
	}
}