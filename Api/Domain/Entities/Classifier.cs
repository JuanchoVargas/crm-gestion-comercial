namespace Nemedi.CRM.Domain.Entities;

public class ClassifierType {
	public int Id { get; set; }
	public string Code { get; set; } = string.Empty; // e.g., country, state, city
	public string Name { get; set; } = string.Empty;
	public bool IsActive { get; set; } = true;
	public bool IsHierarchical { get; set; } = false;
	public byte Scope { get; set; } = 0; // 0=Global, 1=Tenant
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public bool IsDeleted { get; set; } = false;
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation
	public ICollection<Classifier> Classifiers { get; set; } = new List<Classifier>();
}

public class Classifier {
	public int Id { get; set; }
	public int TypeId { get; set; }
	public string? TenantId { get; set; } // null when global
	public string? Code { get; set; }
	public string Name { get; set; } = string.Empty;
	public string? Description { get; set; }
	public int? ParentId { get; set; }
	public int SortOrder { get; set; } = 0;
	public bool IsActive { get; set; } = true;
	public bool IsDeleted { get; set; } = false;
	public byte[]? RowVersion { get; set; }
	public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
	public DateTime? UpdatedAt { get; set; }
	public string CreatedBy { get; set; } = string.Empty;
	public string? UpdatedBy { get; set; }

	// Navigation
	public ClassifierType Type { get; set; } = null!;
	public Classifier? Parent { get; set; }
	public ICollection<Classifier> Children { get; set; } = new List<Classifier>();
}
