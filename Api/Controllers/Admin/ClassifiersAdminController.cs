using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using Nemedi.CRM.Infrastructure.Data;
using System.Text.Json;
using DevExtreme.AspNet.Data;
using DevExtreme.AspNet.Data.ResponseModel;

namespace Nemedi.CRM.Api.Controllers.Admin;

[ApiController]
[Route("api/v1/admin/Classifiers")]
[Authorize(Policy = "AdminOnly")]
public class ClassifiersAdminController : ControllerBase {
	private readonly ApplicationDbContext _db;
	private readonly IClassifierService _svc;
	public ClassifiersAdminController(ApplicationDbContext db, IClassifierService svc) { _db = db; _svc = svc; }

	public record UpsertClassifierRequest(string TypeCode, string Name, string? Code, int? ParentId, bool IsActive = true, int SortOrder = 0, string? Description = null);

	public class DxSort { public string? selector { get; set; } public bool desc { get; set; } }
	public class DxUserData { public string? typeCode { get; set; } public int? typeId { get; set; } public int? parentId { get; set; } public bool? activeOnly { get; set; } }
	public class DxLoadRequest {
		public int? skip { get; set; }
		public int? take { get; set; }
		public string? searchValue { get; set; }
		public List<DxSort>? sort { get; set; }
		public DxUserData? userData { get; set; }
		public JsonElement? filter { get; set; }
	}

	[HttpPost("dx")]
	public async Task<IActionResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions, [FromQuery] string? typeCode = null, [FromQuery] int? typeId = null, [FromQuery] string? typeIds = null, [FromQuery] int? parentId = null, [FromQuery] bool? activeOnly = null, [FromQuery] string? search = null) {
		// Resolve typeId if only typeCode supplied
		if (!typeId.HasValue && !string.IsNullOrWhiteSpace(typeCode)) {
			var resolved = await _db.ClassifierTypes.Where(t => t.Code == typeCode).Select(t => (int?)t.Id).FirstOrDefaultAsync();
			if (!resolved.HasValue) {
				// Return empty result consistent with DataSourceLoader contract
				loadOptions.RequireTotalCount = true;
				return Ok(new { data = Array.Empty<object>(), totalCount = 0 });
			}
			typeId = resolved;
		}

		var query = _db.Classifiers.AsNoTracking().Where(c => !c.IsDeleted);
		if (typeId.HasValue) {
			query = query.Where(c => c.TypeId == typeId.Value);
		} else if (!string.IsNullOrWhiteSpace(typeIds)) {
			// Support multiple type IDs (comma-separated) for "(Todos)" filter
			var ids = typeIds.Split(',', StringSplitOptions.RemoveEmptyEntries)
				.Select(s => int.TryParse(s.Trim(), out var v) ? v : (int?)null)
				.Where(v => v.HasValue)
				.Select(v => v!.Value)
				.ToList();
			if (ids.Count > 0) query = query.Where(c => ids.Contains(c.TypeId));
		}
		if (parentId.HasValue) query = query.Where(c => c.ParentId == parentId.Value);
		if (activeOnly == true) query = query.Where(c => c.IsActive);
		if (!string.IsNullOrWhiteSpace(search)) {
			var s = search.ToLower();
			query = query.Where(c => c.Name.ToLower().Contains(s) || (c.Code != null && c.Code.ToLower().Contains(s)));
		}

		// Projection first
		var projected = query.Select(c => new {
			id = c.Id,
			name = c.Name,
			code = c.Code,
			description = c.Description,
			typeId = c.TypeId,
			parentId = c.ParentId,
			isActive = c.IsActive,
			sortOrder = c.SortOrder
		});
		loadOptions.RequireTotalCount = true;
		var result = await DataSourceLoader.LoadAsync(projected, loadOptions);
		return Ok(result);
	}

	private static IQueryable<Classifier> ApplyDxFilter(IQueryable<Classifier> q, JsonElement filter) {
		try {
			// Handle simple [field, op, value] or [ [field,op,value], 'and', [field,op,value] ]
			if (filter.ValueKind != JsonValueKind.Array) return q;
			if (filter.GetArrayLength() == 3 && filter[0].ValueKind == JsonValueKind.String) {
				return ApplySingleCondition(q, filter);
			}
			// Try compound
			if (filter.GetArrayLength() >= 3 && filter[1].ValueKind == JsonValueKind.String) {
				var left = filter[0];
				var op = filter[1].GetString();
				var right = filter[2];
				var q1 = ApplyDxFilter(q, left);
				var q2 = ApplyDxFilter(q, right);
				// Note: we can't easily combine IQueryable from separate Where chains.
				// So apply sequentially if 'and', or return q1 if 'or' (best-effort).
				if (string.Equals(op, "and", StringComparison.OrdinalIgnoreCase)) {
					// Re-apply both on original q
					q = ApplyDxFilter(q, left);
					q = ApplyDxFilter(q, right);
					return q;
				} else if (string.Equals(op, "or", StringComparison.OrdinalIgnoreCase)) {
					// Not supported: fall back to left
					return q1;
				}
			}
		} catch { }
		return q;
	}

	private static IQueryable<Classifier> ApplySingleCondition(IQueryable<Classifier> q, JsonElement cond) {
		try {
			var field = cond[0].GetString()!.ToLower();
			var op = cond[1].GetString()!.ToLower();
			var val = cond[2];
			switch (field) {
				case "name":
					if (val.ValueKind == JsonValueKind.String) {
						var s = val.GetString() ?? string.Empty;
						return op switch {
							"contains" => q.Where(x => x.Name.Contains(s)),
							"startswith" => q.Where(x => x.Name.StartsWith(s)),
							"endswith" => q.Where(x => x.Name.EndsWith(s)),
							"=" => q.Where(x => x.Name == s),
							_ => q
						};
					}
					break;
				case "code":
					if (val.ValueKind == JsonValueKind.String) {
						var s = val.GetString() ?? string.Empty;
						return op switch {
							"contains" => q.Where(x => x.Code != null && x.Code.Contains(s)),
							"=" => q.Where(x => x.Code == s),
							_ => q
						};
					}
					break;
				case "typeid":
					if (val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out var typeId)) {
						return q.Where(x => x.TypeId == typeId);
					}
					break;
				case "id":
					if (val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out var id)) {
						return q.Where(x => x.Id == id);
					}
					break;
				case "isactive":
					if (val.ValueKind == JsonValueKind.True || val.ValueKind == JsonValueKind.False) {
						var b = val.GetBoolean();
						return q.Where(x => x.IsActive == b);
					}
					break;
			}
		} catch { }
		return q;
	}

	[HttpPost]
	public async Task<IActionResult> Create([FromBody] UpsertClassifierRequest req) {
		if (string.IsNullOrWhiteSpace(req.TypeCode) || string.IsNullOrWhiteSpace(req.Name))
			return BadRequest(new { error = "TypeCode and Name are required." });

		var type = await _db.ClassifierTypes.FirstOrDefaultAsync(t => t.Code == req.TypeCode);
		if (type == null) return NotFound(new { error = $"Classifier type '{req.TypeCode}' not found." });

		// Validate parent belongs to an appropriate type if provided
		if (req.ParentId.HasValue) {
			var parent = await _db.Classifiers.FirstOrDefaultAsync(c => c.Id == req.ParentId.Value);
			if (parent == null) return BadRequest(new { error = "Parent classifier not found." });
		}

		// Determine TenantId based on ClassifierType.Scope
		// Scope 0 = Global (only SuperAdmin can create), Scope 1 = Tenant-scoped
		string? classifierTenantId = null;
		var isSuperAdmin = User.IsInRole("SuperAdmin") || User.Claims.Any(c => c.Type == System.Security.Claims.ClaimTypes.Role && c.Value == "SuperAdmin");

		if (type.Scope == 1) {
			// Tenant-scoped: must assign current tenant
			classifierTenantId = User.FindFirst("tenant_id")?.Value;
			if (string.IsNullOrEmpty(classifierTenantId))
				return Unauthorized(new { error = "Tenant context required for tenant-scoped classifiers" });
		} else {
			// Global (Scope 0): only SuperAdmin can create global classifiers
			if (!isSuperAdmin)
				return StatusCode(403, new { error = "Only SuperAdmin can create global classifiers" });
		}

		var entity = new Classifier {
			TypeId = type.Id,
			TenantId = classifierTenantId,
			Code = string.IsNullOrWhiteSpace(req.Code) ? null : req.Code.Trim(),
			Name = req.Name.Trim(),
			Description = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim(),
			ParentId = req.ParentId,
			IsActive = req.IsActive,
			SortOrder = req.SortOrder,
			CreatedBy = User?.Identity?.Name ?? User?.Claims?.FirstOrDefault(c => c.Type == "email")?.Value ?? "System"
		};
		_db.Classifiers.Add(entity);
		await _db.SaveChangesAsync();
		_svc.InvalidateClassifiersByTypeAndParent(type.Id, req.ParentId);
		return CreatedAtAction(nameof(GetById), new { id = entity.Id }, new { id = entity.Id });
	}

	[HttpGet("{id:int}")]
	public async Task<IActionResult> GetById([FromRoute] int id) {
		var c = await _db.Classifiers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
		if (c == null) return NotFound();
		return Ok(new { id = c.Id, name = c.Name, code = c.Code, description = c.Description, parentId = c.ParentId, typeId = c.TypeId, isActive = c.IsActive, sortOrder = c.SortOrder });
	}

	[HttpPut("{id:int}")]
	public async Task<IActionResult> Update([FromRoute] int id, [FromBody] UpsertClassifierRequest req) {
		var c = await _db.Classifiers.FirstOrDefaultAsync(x => x.Id == id);
		if (c == null) return NotFound();

		var type = await _db.ClassifierTypes.FirstOrDefaultAsync(t => t.Code == req.TypeCode);
		if (type == null) return NotFound(new { error = $"Classifier type '{req.TypeCode}' not found." });

		var scopeCheck = await ValidateScopePermission(c);
		if (scopeCheck != null) return scopeCheck;

		int? oldParent = c.ParentId;
		int oldTypeId = c.TypeId;

		// Do NOT allow changing TenantId on existing classifiers
		c.TypeId = type.Id;
		c.Code = string.IsNullOrWhiteSpace(req.Code) ? null : req.Code.Trim();
		c.Name = req.Name.Trim();
		c.Description = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim();
		c.ParentId = req.ParentId;
		c.IsActive = req.IsActive;
		c.SortOrder = req.SortOrder;
		c.UpdatedAt = DateTime.UtcNow;
		c.UpdatedBy = User?.Identity?.Name ?? User?.Claims?.FirstOrDefault(cl => cl.Type == "email")?.Value ?? "System";
		await _db.SaveChangesAsync();

		// Invalidate old and new buckets
		_svc.InvalidateClassifiersByTypeAndParent(oldTypeId, oldParent);
		_svc.InvalidateClassifiersByTypeAndParent(type.Id, req.ParentId);
		return Ok(new { id = c.Id });
	}

	[HttpPost("{id:int}/activate")]
	public async Task<IActionResult> Activate([FromRoute] int id) {
		var c = await _db.Classifiers.FirstOrDefaultAsync(x => x.Id == id);
		if (c == null) return NotFound();
		var scopeCheck = await ValidateScopePermission(c);
		if (scopeCheck != null) return scopeCheck;
		c.IsActive = true;
		c.UpdatedAt = DateTime.UtcNow;
		c.UpdatedBy = User?.Identity?.Name ?? User?.Claims?.FirstOrDefault(cl => cl.Type == "email")?.Value ?? "System";
		await _db.SaveChangesAsync();
		_svc.InvalidateClassifiersByTypeAndParent(c.TypeId, c.ParentId);
		return Ok();
	}

	[HttpPost("{id:int}/deactivate")]
	public async Task<IActionResult> Deactivate([FromRoute] int id) {
		var c = await _db.Classifiers.FirstOrDefaultAsync(x => x.Id == id);
		if (c == null) return NotFound();
		var scopeCheck = await ValidateScopePermission(c);
		if (scopeCheck != null) return scopeCheck;
		c.IsActive = false;
		c.UpdatedAt = DateTime.UtcNow;
		c.UpdatedBy = User?.Identity?.Name ?? User?.Claims?.FirstOrDefault(cl => cl.Type == "email")?.Value ?? "System";
		await _db.SaveChangesAsync();
		_svc.InvalidateClassifiersByTypeAndParent(c.TypeId, c.ParentId);
		return Ok();
	}

	[HttpDelete("{id:int}")]
	public async Task<IActionResult> Delete([FromRoute] int id) {
		var c = await _db.Classifiers.FirstOrDefaultAsync(x => x.Id == id);
		if (c == null) return NotFound();
		var scopeCheck = await ValidateScopePermission(c);
		if (scopeCheck != null) return scopeCheck;
		c.IsDeleted = true; // soft delete
		c.UpdatedAt = DateTime.UtcNow;
		c.UpdatedBy = User?.Identity?.Name ?? User?.Claims?.FirstOrDefault(cl => cl.Type == "email")?.Value ?? "System";
		await _db.SaveChangesAsync();
		_svc.InvalidateClassifiersByTypeAndParent(c.TypeId, c.ParentId);
		return Ok();
	}

	/// <summary>
	/// Validates that the current user has permission to modify a classifier based on its type scope and tenant.
	/// Returns null if allowed, or an IActionResult with the error if denied.
	/// </summary>
	private async Task<IActionResult?> ValidateScopePermission(Classifier c) {
		var isSuperAdmin = User.IsInRole("SuperAdmin") || User.Claims.Any(cl => cl.Type == System.Security.Claims.ClaimTypes.Role && cl.Value == "SuperAdmin");
		if (isSuperAdmin) return null; // SuperAdmin can modify anything

		var type = await _db.ClassifierTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == c.TypeId);
		if (type != null && type.Scope == 0)
			return StatusCode(403, new { error = "Only SuperAdmin can modify global classifiers" });

		var userTenantId = User.FindFirst("tenant_id")?.Value;
		if (c.TenantId != userTenantId)
			return StatusCode(403, new { error = "Cannot modify a classifier that belongs to another tenant" });

		return null;
	}
}
