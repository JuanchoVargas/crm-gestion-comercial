using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nemedi.CRM.Domain.Entities;

namespace Nemedi.CRM.Infrastructure.Data.Configurations;

public class ClassifierTypeConfiguration : IEntityTypeConfiguration<ClassifierType> {
	public void Configure(EntityTypeBuilder<ClassifierType> builder) {
		builder.ToTable("ClassifierTypes", "dbo");
		builder.HasKey(ct => ct.Id);
		builder.Property(ct => ct.Code).IsRequired().HasMaxLength(64);
		builder.Property(ct => ct.Name).IsRequired().HasMaxLength(128);
		builder.Property(ct => ct.IsActive).HasDefaultValue(true);
		builder.Property(ct => ct.IsHierarchical).HasDefaultValue(false);
		builder.Property(ct => ct.Scope).HasDefaultValue((byte)0);
		builder.Property(ct => ct.CreatedAt).HasDefaultValueSql("GETUTCDATE()");

		builder.HasIndex(ct => ct.Code).IsUnique().HasDatabaseName("UQ_ClassifierTypes_Code");
		builder.HasIndex(ct => new { ct.IsActive, ct.Scope }).HasDatabaseName("IX_ClassifierTypes_Scope_Active");
	}
}

public class ClassifierConfiguration : IEntityTypeConfiguration<Classifier> {
	public void Configure(EntityTypeBuilder<Classifier> builder) {
		builder.ToTable("Classifiers", "dbo");
		builder.HasKey(c => c.Id);

		builder.Property(c => c.TenantId).HasMaxLength(50);
		builder.Property(c => c.Code).HasMaxLength(64);
		builder.Property(c => c.Name).IsRequired().HasMaxLength(256);
		builder.Property(c => c.Description).HasMaxLength(1024);
		builder.Property(c => c.SortOrder).HasDefaultValue(0);
		builder.Property(c => c.IsActive).HasDefaultValue(true);
		builder.Property(c => c.IsDeleted).HasDefaultValue(false);
		builder.Property(c => c.CreatedAt).HasDefaultValueSql("GETUTCDATE()");
		builder.Property(c => c.RowVersion).IsRowVersion().IsConcurrencyToken();

		builder.HasOne(c => c.Type)
					 .WithMany(t => t.Classifiers)
					 .HasForeignKey(c => c.TypeId)
					 .OnDelete(DeleteBehavior.Restrict);

		builder.HasOne(c => c.Parent)
					 .WithMany(p => p.Children)
					 .HasForeignKey(c => c.ParentId)
					 .OnDelete(DeleteBehavior.Restrict);

		// Filtered unique index: (TenantId, TypeId, ParentId, Name) WHERE IsDeleted=0
		builder.HasIndex(c => new { c.TenantId, c.TypeId, c.ParentId, c.Name })
					 .HasDatabaseName("UQ_Classifiers_Tenant_Type_Parent_Name")
					 .IsUnique()
					 .HasFilter("[IsDeleted] = 0");

		builder.HasIndex(c => new { c.TypeId, c.TenantId, c.ParentId, c.SortOrder })
					 .HasDatabaseName("IX_Classifiers_Type_Tenant_Parent_Sort");

		builder.HasIndex(c => new { c.TypeId, c.Code })
					 .HasDatabaseName("IX_Classifiers_Type_Code")
					 .HasFilter("[IsDeleted] = 0");

		builder.HasIndex(c => new { c.TypeId, c.Name })
					 .HasDatabaseName("IX_Classifiers_Type_Name");
	}
}
