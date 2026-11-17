using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;

namespace Nemedi.CRM.Infrastructure.Data;

public partial class ApplicationDbContext {
	partial void OnModelCreatingPartial(ModelBuilder modelBuilder) {
		modelBuilder.Entity<Subscription>(entity => {
			entity.HasKey(e => e.Id);
			entity.Property(e => e.TenantId).IsRequired().HasMaxLength(50);
			entity.Property(e => e.PlanName).IsRequired().HasMaxLength(100);
			entity.Property(e => e.Currency).HasMaxLength(3).HasDefaultValue("COP");
			entity.Property(e => e.MaxUsers).HasDefaultValue(10);
			entity.HasIndex(e => new { e.TenantId, e.Status });
		});
	}
}