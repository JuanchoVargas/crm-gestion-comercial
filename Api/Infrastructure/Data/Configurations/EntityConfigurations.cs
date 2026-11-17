using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nemedi.CRM.Domain.Entities;

namespace Nemedi.CRM.Infrastructure.Data.Configurations;

public class UserConfiguration : IEntityTypeConfiguration<User> {
	public void Configure(EntityTypeBuilder<User> builder) {
		builder.ToTable("Users", "dbo");

		builder.HasKey(u => u.Id);

		builder.Property(u => u.TenantId)
				.IsRequired()
				.HasMaxLength(50)
				.HasColumnName("TenantId");

		builder.Property(u => u.FirstName)
				.IsRequired()
				.HasMaxLength(100)
				.HasColumnName("FirstName");

		builder.Property(u => u.LastName)
				.IsRequired()
				.HasMaxLength(100)
				.HasColumnName("LastName");

		builder.Property(u => u.IsActive)
				.HasDefaultValue(true)
				.HasColumnName("IsActive");

		builder.Property(u => u.CreatedAt)
				.HasDefaultValueSql("GETUTCDATE()")
				.HasColumnName("CreatedAt");

		builder.Property(u => u.LastLoginAt)
				.HasColumnName("LastLoginAt");

		// Índices
		builder.HasIndex(u => new { u.TenantId, u.Email })
				.IsUnique()
				.HasDatabaseName("IX_Users_TenantId_Email");

		builder.HasIndex(u => u.TenantId)
				.HasDatabaseName("IX_Users_TenantId");
	}
}

public class RoleConfiguration : IEntityTypeConfiguration<Role> {
	public void Configure(EntityTypeBuilder<Role> builder) {
		builder.ToTable("Roles", "dbo");

		builder.HasKey(r => r.Id);

		// Roles globales: no mapear TenantId ni índices por tenant
		builder.Ignore(r => r.TenantId);

		builder.Property(r => r.Description)
				.HasMaxLength(500)
				.HasColumnName("Description");
		// Índices por defecto de Identity se encargan de NormalizedName (RoleNameIndex)
	}
}

public class SubscriptionConfiguration : IEntityTypeConfiguration<Subscription> {
	public void Configure(EntityTypeBuilder<Subscription> builder) {
		builder.ToTable("Subscriptions", "dbo");

		builder.HasKey(s => s.Id);

		builder.Property(s => s.TenantId)
				.IsRequired()
				.HasMaxLength(50)
				.HasColumnName("TenantId");

		builder.Property(s => s.PlanName)
				.IsRequired()
				.HasMaxLength(100)
				.HasColumnName("PlanName");

		builder.Property(s => s.Status)
				.HasConversion<string>()
				.HasColumnName("Status");

		builder.Property(s => s.StartDate)
				.HasColumnName("StartDate");

		builder.Property(s => s.EndDate)
				.HasColumnName("EndDate");

		builder.Property(s => s.Price)
				.HasColumnType("decimal(18,2)")
				.HasColumnName("Price");

		builder.Property(s => s.Currency)
				.HasMaxLength(3)
				.HasDefaultValue("COP")
				.HasColumnName("Currency");

		builder.Property(s => s.MaxUsers)
				.HasDefaultValue(10)
				.HasColumnName("MaxUsers");

		builder.Property(s => s.IsTrial)
				.HasDefaultValue(false)
				.HasColumnName("IsTrial");

		builder.Property(s => s.CreatedAt)
				.HasDefaultValueSql("GETUTCDATE()")
				.HasColumnName("CreatedAt");

		builder.Property(s => s.UpdatedAt)
				.HasColumnName("UpdatedAt");

		// RowVersion para concurrencia
		builder.Property<byte[]>("RowVersion")
				.HasColumnName("RowVersion")
				.HasDefaultValueSql("NEWID()")
				.ValueGeneratedOnAddOrUpdate()
				.IsConcurrencyToken();

		// Índices
		builder.HasIndex(s => new { s.TenantId, s.Status })
				.HasDatabaseName("IX_Subscriptions_TenantId_Status");

		builder.HasIndex(s => s.EndDate)
				.HasDatabaseName("IX_Subscriptions_EndDate");
	}
}