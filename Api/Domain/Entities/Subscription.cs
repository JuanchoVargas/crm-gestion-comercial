namespace Nemedi.CRM.Domain.Entities;

public class Subscription {
	public Guid Id { get; set; } = Guid.NewGuid();
	public string TenantId { get; set; } = string.Empty;
	public string PlanName { get; set; } = string.Empty;
	public SubscriptionStatus Status { get; set; } = SubscriptionStatus.Active;
	public DateTime StartDate { get; set; } = DateTime.UtcNow;
	public DateTime EndDate { get; set; }
	public decimal Price { get; set; }
	public string Currency { get; set; } = "COP";
	public int MaxUsers { get; set; } = 10;
	public bool IsTrial { get; set; } = false;
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public bool IsDeleted { get; set; } = false;
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }
}

public enum SubscriptionStatus {
	Active,
	Expired,
	Cancelled,
	Suspended
}