using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;

namespace Nemedi.CRM.Domain.Services;

public interface ISubscriptionService {
	Task<Subscription?> GetActiveSubscriptionAsync(string tenantId);
	Task<bool> IsSubscriptionValidAsync(string tenantId);
	Task<IEnumerable<Subscription>> GetExpiringSubscriptionsAsync(int daysAhead);
}

public class SubscriptionService : ISubscriptionService {
	private readonly ApplicationDbContext _context;

	public SubscriptionService(ApplicationDbContext context) {
		_context = context;
	}

	public async Task<Subscription?> GetActiveSubscriptionAsync(string tenantId) {
		return await _context.Subscriptions
				.Where(s => s.TenantId == tenantId && s.Status == SubscriptionStatus.Active)
				.OrderByDescending(s => s.EndDate)
				.FirstOrDefaultAsync();
	}

	public async Task<bool> IsSubscriptionValidAsync(string tenantId) {
		var subscription = await GetActiveSubscriptionAsync(tenantId);
		return subscription != null && subscription.EndDate > DateTime.UtcNow;
	}

	public async Task<IEnumerable<Subscription>> GetExpiringSubscriptionsAsync(int daysAhead) {
		var cutoffDate = DateTime.UtcNow.AddDays(daysAhead);
		return await _context.Subscriptions
				.Where(s => s.Status == SubscriptionStatus.Active && s.EndDate <= cutoffDate && s.EndDate > DateTime.UtcNow)
				.ToListAsync();
	}
}