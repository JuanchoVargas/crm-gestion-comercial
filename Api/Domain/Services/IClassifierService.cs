using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Nemedi.CRM.Domain.Services;

public interface IClassifierService {
	Task<IReadOnlyList<ClassifierTypeDto>> GetTypesAsync(bool activeOnly = true, CancellationToken ct = default);

	Task<PagedResult<ClassifierDto>> GetClassifiersAsync(
			string typeCode,
			int? parentId = null,
			string? q = null,
			bool activeOnly = true,
			int? page = null,
			int? pageSize = null,
			CancellationToken ct = default);

	// Cache invalidation hooks for mutations
	void InvalidateTypes();
	void InvalidateClassifiersByTypeId(int typeId);
	void InvalidateClassifiersByTypeAndParent(int typeId, int? parentId);
}

public record ClassifierTypeDto(int Id, string Code, string Name, bool IsActive, bool IsHierarchical, byte Scope);
public record ClassifierDto(int Id, string? Code, string Name, int? ParentId, int TypeId, string? Description);

public record PagedResult<T>(IReadOnlyList<T> Items, int? TotalCount = null, int? Page = null, int? PageSize = null);
