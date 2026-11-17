using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using Nemedi.CRM.Infrastructure.Data;
using DevExtreme.AspNet.Data;
using DevExtreme.AspNet.Data.ResponseModel;

namespace Nemedi.CRM.Api.Controllers.Admin;

[ApiController]
[Route("api/v1/admin/ClassifierTypes")]
[Authorize(Policy = "AdminOnly")]
public class ClassifierTypesAdminController : ControllerBase {
	private readonly ApplicationDbContext _db;
	private readonly IClassifierService _svc;
	// Tipos permitidos para Admin (no SuperAdmin)
	private static readonly string[] AdminAllowedTypeCodes = { "group", "subgroup", "unit_of_measure" };
	public ClassifierTypesAdminController(ApplicationDbContext db, IClassifierService svc) { _db = db; _svc = svc; }
	private bool IsSuperAdmin => User.IsInRole("SuperAdmin");

	public class DxSort { public string? selector { get; set; } public bool desc { get; set; } }
	public class DxLoadRequest {
		public int? skip { get; set; }
		public int? take { get; set; }
		public string? searchValue { get; set; }
		public List<DxSort>? sort { get; set; }
	}

	[HttpGet]
	public async Task<IActionResult> GetAll() {
		var query = _db.ClassifierTypes.AsNoTracking();
		if (!IsSuperAdmin)
			query = query.Where(t => AdminAllowedTypeCodes.Contains(t.Code));
		var items = await query
				.OrderBy(t => t.Name)
				.Select(t => new { id = t.Id, code = t.Code, name = t.Name, isActive = t.IsActive, isHierarchical = t.IsHierarchical, scope = t.Scope })
				.ToListAsync();
		return Ok(new { items });
	}

	[HttpPost("dx")]
	public async Task<IActionResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions, [FromQuery] bool? activeOnly = null, [FromQuery] string? search = null) {
		var query = _db.ClassifierTypes.AsNoTracking();
		if (!IsSuperAdmin)
			query = query.Where(t => AdminAllowedTypeCodes.Contains(t.Code));
		if (activeOnly == true) query = query.Where(t => t.IsActive);
		if (!string.IsNullOrWhiteSpace(search)) {
			var s = search.ToLower();
			query = query.Where(t => t.Name.ToLower().Contains(s) || t.Code.ToLower().Contains(s));
		}
		var projected = query.Select(t => new {
			id = t.Id,
			code = t.Code,
			name = t.Name,
			isActive = t.IsActive,
			isHierarchical = t.IsHierarchical,
			scope = t.Scope
		});
		loadOptions.RequireTotalCount = true;
		var result = await DataSourceLoader.LoadAsync(projected, loadOptions);
		return Ok(result);
	}

	public record UpsertTypeRequest(string Code, string Name, bool IsHierarchical, byte Scope, bool IsActive = true);

	[HttpPost]
	[Authorize(Roles = "SuperAdmin")]
	public async Task<IActionResult> Create([FromBody] UpsertTypeRequest req) {
		if (string.IsNullOrWhiteSpace(req.Code) || string.IsNullOrWhiteSpace(req.Name))
			return BadRequest(new { error = "Code and Name are required." });
		var exists = await _db.ClassifierTypes.AnyAsync(t => t.Code == req.Code);
		if (exists) return Conflict(new { error = "A classifier type with the same code already exists." });

		var entity = new ClassifierType {
			Code = req.Code.Trim(),
			Name = req.Name.Trim(),
			IsActive = req.IsActive,
			IsHierarchical = req.IsHierarchical,
			Scope = req.Scope
		};
		_db.ClassifierTypes.Add(entity);
		await _db.SaveChangesAsync();
		_svc.InvalidateTypes();
		return CreatedAtAction(nameof(GetById), new { id = entity.Id }, new { id = entity.Id });
	}

	[HttpGet("{id:int}")]
	public async Task<IActionResult> GetById([FromRoute] int id) {
		var t = await _db.ClassifierTypes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
		if (t == null) return NotFound();
		if (!IsSuperAdmin && !AdminAllowedTypeCodes.Contains(t.Code))
			return NotFound();
		return Ok(new { id = t.Id, code = t.Code, name = t.Name, isActive = t.IsActive, isHierarchical = t.IsHierarchical, scope = t.Scope });
	}

	[HttpPut("{id:int}")]
	[Authorize(Roles = "SuperAdmin")]
	public async Task<IActionResult> Update([FromRoute] int id, [FromBody] UpsertTypeRequest req) {
		var t = await _db.ClassifierTypes.FirstOrDefaultAsync(x => x.Id == id);
		if (t == null) return NotFound();
		if (!string.Equals(t.Code, req.Code, StringComparison.Ordinal)) {
			var exists = await _db.ClassifierTypes.AnyAsync(x => x.Code == req.Code && x.Id != t.Id);
			if (exists) return Conflict(new { error = "Another classifier type with the same code already exists." });
		}
		t.Code = req.Code.Trim();
		t.Name = req.Name.Trim();
		t.IsActive = req.IsActive;
		t.IsHierarchical = req.IsHierarchical;
		t.Scope = req.Scope;
		await _db.SaveChangesAsync();
		_svc.InvalidateTypes();
		return Ok(new { id = t.Id });
	}

	[HttpPost("{id:int}/activate")]
	[Authorize(Roles = "SuperAdmin")]
	public async Task<IActionResult> Activate([FromRoute] int id) {
		var t = await _db.ClassifierTypes.FirstOrDefaultAsync(x => x.Id == id);
		if (t == null) return NotFound();
		t.IsActive = true;
		await _db.SaveChangesAsync();
		_svc.InvalidateTypes();
		return Ok();
	}

	[HttpPost("{id:int}/deactivate")]
	[Authorize(Roles = "SuperAdmin")]
	public async Task<IActionResult> Deactivate([FromRoute] int id) {
		var t = await _db.ClassifierTypes.FirstOrDefaultAsync(x => x.Id == id);
		if (t == null) return NotFound();
		t.IsActive = false;
		await _db.SaveChangesAsync();
		_svc.InvalidateTypes();
		return Ok();
	}
}
