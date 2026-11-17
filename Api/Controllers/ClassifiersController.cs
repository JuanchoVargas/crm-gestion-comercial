using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Infrastructure.Data;

namespace Nemedi.CRM.Api.Controllers;

[ApiController]
[Route("v1/[controller]")]
[Authorize]
public class ClassifiersController : ControllerBase {
	private readonly ApplicationDbContext _db;
	public ClassifiersController(ApplicationDbContext db) { _db = db; }

	[HttpGet]
	public async Task<IActionResult> Get([FromQuery] int? typeId = null, [FromQuery] string? typeCode = null, [FromQuery] int? parentId = null, [FromQuery] bool activeOnly = true, [FromQuery] string? q = null) {
		var query = _db.Classifiers.AsNoTracking().Where(c => !c.IsDeleted);
		if (!typeId.HasValue && !string.IsNullOrWhiteSpace(typeCode)) {
			typeId = await _db.ClassifierTypes.Where(t => t.Code == typeCode).Select(t => (int?)t.Id).FirstOrDefaultAsync();
			if (!typeId.HasValue) return Ok(new { items = Array.Empty<object>() });
		}
		if (typeId.HasValue) query = query.Where(c => c.TypeId == typeId.Value);
		if (parentId.HasValue) query = query.Where(c => c.ParentId == parentId.Value);
		if (activeOnly) query = query.Where(c => c.IsActive);
		if (!string.IsNullOrWhiteSpace(q)) {
			var s = q.ToLower();
			query = query.Where(c => c.Name.ToLower().Contains(s) || (c.Code != null && c.Code.ToLower().Contains(s)));
		}
		var items = await query.OrderBy(c => c.Name).Select(c => new { id = c.Id, name = c.Name, code = c.Code, description = c.Description, parentId = c.ParentId, typeId = c.TypeId, isActive = c.IsActive }).ToListAsync();
		return Ok(new { items });
	}

	public record QueryRequest(int[]? typeIds, int[]? excludeTypeIds, int? parentId, bool activeOnly = true, string? q = null);

	[HttpPost("query")]
	public async Task<IActionResult> Query([FromBody] QueryRequest req) {
		var query = _db.Classifiers.AsNoTracking().Where(c => !c.IsDeleted);
		if (req.typeIds != null && req.typeIds.Length > 0) query = query.Where(c => req.typeIds.Contains(c.TypeId));
		if (req.excludeTypeIds != null && req.excludeTypeIds.Length > 0) query = query.Where(c => !req.excludeTypeIds.Contains(c.TypeId));
		if (req.parentId.HasValue) query = query.Where(c => c.ParentId == req.parentId.Value);
		if (req.activeOnly) query = query.Where(c => c.IsActive);
		if (!string.IsNullOrWhiteSpace(req.q)) {
			var s = req.q.ToLower();
			query = query.Where(c => c.Name.ToLower().Contains(s) || (c.Code != null && c.Code.ToLower().Contains(s)));
		}
		var items = await query.OrderBy(c => c.Name).Select(c => new { id = c.Id, name = c.Name, code = c.Code, description = c.Description, parentId = c.ParentId, typeId = c.TypeId, isActive = c.IsActive }).ToListAsync();
		return Ok(new { items });
	}

	[HttpGet("{id:int}")]
	public async Task<IActionResult> GetById([FromRoute] int id) {
		var c = await _db.Classifiers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
		if (c == null) return NotFound();
		return Ok(new { id = c.Id, name = c.Name, code = c.Code, description = c.Description, parentId = c.ParentId, typeId = c.TypeId });
	}
}
