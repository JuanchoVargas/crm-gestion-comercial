using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Nemedi.CRM.Domain.Services;

namespace Nemedi.CRM.Infrastructure.Data.Services;

public class ClassifierService : IClassifierService {
	private readonly ApplicationDbContext _db;
	private readonly IMemoryCache _cache;
	private static readonly MemoryCacheEntryOptions DefaultCacheOptions = new() {
		SlidingExpiration = TimeSpan.FromMinutes(10),
		AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(2)
	};

	public ClassifierService(ApplicationDbContext db, IMemoryCache cache) {
		_db = db; _cache = cache;
	}

	public async Task<IReadOnlyList<ClassifierTypeDto>> GetTypesAsync(bool activeOnly = true, CancellationToken ct = default) {
		var cacheKey = $"classifier-types:{activeOnly}";
		if (_cache.TryGetValue(cacheKey, out IReadOnlyList<ClassifierTypeDto>? cached) && cached != null)
			return cached;

		var q = _db.ClassifierTypes.AsNoTracking();
		if (activeOnly) q = q.Where(t => t.IsActive);
		var items = await q
				.OrderBy(t => t.Name)
				.Select(t => new ClassifierTypeDto(t.Id, t.Code, t.Name, t.IsActive, t.IsHierarchical, t.Scope))
				.ToListAsync(ct);
		_cache.Set(cacheKey, items, DefaultCacheOptions);
		return items;
	}

	public async Task<PagedResult<ClassifierDto>> GetClassifiersAsync(string typeCode, int? parentId = null, string? q = null, bool activeOnly = true, int? page = null, int? pageSize = null, CancellationToken ct = default) {
		// Resolve typeId first (cached via types cache)
		var types = await GetTypesAsync(activeOnly: false, ct);
		var type = types.FirstOrDefault(t => string.Equals(t.Code, typeCode, StringComparison.OrdinalIgnoreCase));
		if (type is null)
			return new PagedResult<ClassifierDto>(Array.Empty<ClassifierDto>());

		// Use a coarse-grained cache only for unfiltered lists (no q and no paging)
		var canCacheList = string.IsNullOrWhiteSpace(q) && page is null && pageSize is null;
		var cacheKey = $"classifiers:typeId={type.Id}:parentId={(parentId?.ToString() ?? "null")}:activeOnly={activeOnly}";
		if (canCacheList && _cache.TryGetValue(cacheKey, out IReadOnlyList<ClassifierDto>? cached) && cached != null)
			return new PagedResult<ClassifierDto>(cached);

		var query = _db.Classifiers.AsNoTracking().Where(c => c.TypeId == type.Id);
		if (activeOnly) query = query.Where(c => c.IsActive);
		if (parentId.HasValue) query = query.Where(c => c.ParentId == parentId.Value);
		if (!string.IsNullOrWhiteSpace(q)) {
			var ql = q.ToLower();
			query = query.Where(c => (c.Name.ToLower().Contains(ql)) || (c.Code != null && c.Code.ToLower().Contains(ql)));
		}
		query = query.OrderBy(c => c.SortOrder).ThenBy(c => c.Name);

		if (page.HasValue && pageSize.HasValue && page.Value > 0 && pageSize.Value > 0) {
			var total = await query.CountAsync(ct);
			var items = await query.Skip((page.Value - 1) * pageSize.Value).Take(pageSize.Value)
					.Select(c => new ClassifierDto(c.Id, c.Code, c.Name, c.ParentId, c.TypeId, c.Description))
					.ToListAsync(ct);
			return new PagedResult<ClassifierDto>(items, total, page, pageSize);
		} else {
			var items = await query
					.Select(c => new ClassifierDto(c.Id, c.Code, c.Name, c.ParentId, c.TypeId, c.Description))
					.ToListAsync(ct);
			if (canCacheList)
				_cache.Set(cacheKey, items, DefaultCacheOptions);
			return new PagedResult<ClassifierDto>(items);
		}
	}

	public void InvalidateTypes() {
		// Clear both cached variants
		_cache.Remove("classifier-types:true");
		_cache.Remove("classifier-types:False");
		_cache.Remove("classifier-types:false");
	}

	public void InvalidateClassifiersByTypeId(int typeId) {
		// Coarse invalidation: drop all parent variants for the given type
		foreach (var parent in new int?[] { null, 0 }) {
			_cache.Remove($"classifiers:typeId={typeId}:parentId={(parent?.ToString() ?? "null")}:activeOnly=True");
			_cache.Remove($"classifiers:typeId={typeId}:parentId={(parent?.ToString() ?? "null")}:activeOnly=true");
			_cache.Remove($"classifiers:typeId={typeId}:parentId={(parent?.ToString() ?? "null")}:activeOnly=False");
			_cache.Remove($"classifiers:typeId={typeId}:parentId={(parent?.ToString() ?? "null")}:activeOnly=false");
		}
	}

	public void InvalidateClassifiersByTypeAndParent(int typeId, int? parentId) {
		_cache.Remove($"classifiers:typeId={typeId}:parentId={(parentId?.ToString() ?? "null")}:activeOnly=True");
		_cache.Remove($"classifiers:typeId={typeId}:parentId={(parentId?.ToString() ?? "null")}:activeOnly=true");
		_cache.Remove($"classifiers:typeId={typeId}:parentId={(parentId?.ToString() ?? "null")}:activeOnly=False");
		_cache.Remove($"classifiers:typeId={typeId}:parentId={(parentId?.ToString() ?? "null")}:activeOnly=false");
	}
}
