using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Infrastructure.Data;
using System.ComponentModel.DataAnnotations;

namespace Nemedi.CRM.Api.Controllers;

// Legacy compatibility for old front endpoints like 'clasificador/obtener' and 'clasificador/id/{id}'
[ApiController]
[Route("clasificador")] // no version prefix on purpose to match the legacy calls
public class LegacyClassifierController : ControllerBase {
	private readonly ApplicationDbContext _db;
	public LegacyClassifierController(ApplicationDbContext db) { _db = db; }

	public record WhereRequest([Required] int[] ids, string? nombre);

	[HttpPost("obtener")]
	public async Task<IActionResult> Obtener([FromBody] int[] ids) {
		var q = _db.Classifiers.AsNoTracking().Where(c => !c.IsDeleted);
		if (ids != null && ids.Length > 0) {
			// Interpret ids as classifier type ids (legacy store usage)
			q = q.Where(c => ids.Contains(c.TypeId));
		}
		var data = await q.OrderBy(c => c.Name).Select(c => new {
			id = c.Id,
			nombre = c.Name,
			codigo = c.Code,
			padreId = c.ParentId,
			tipoId = c.TypeId,
			activo = c.IsActive
		}).ToListAsync();
		return Ok(data);
	}

	[HttpPost("donde")]
	public async Task<IActionResult> Donde([FromBody] WhereRequest req) {
		var q = _db.Classifiers.AsNoTracking().Where(c => !c.IsDeleted);
		if (req.ids != null && req.ids.Length > 0) {
			q = q.Where(c => req.ids.Contains(c.TypeId));
		}
		if (!string.IsNullOrWhiteSpace(req.nombre)) {
			var s = req.nombre.ToLower();
			q = q.Where(c => c.Name.ToLower().Contains(s) || (c.Code != null && c.Code.ToLower().Contains(s)));
		}
		var data = await q.OrderBy(c => c.Name).Select(c => new {
			id = c.Id,
			nombre = c.Name,
			codigo = c.Code,
			padreId = c.ParentId,
			tipoId = c.TypeId,
			activo = c.IsActive
		}).ToListAsync();
		return Ok(data);
	}

	[HttpGet("id/{id:int}")]
	public async Task<IActionResult> PorId([FromRoute] int id) {
		var c = await _db.Classifiers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
		if (c == null) return NotFound();
		return Ok(new { id = c.Id, nombre = c.Name, codigo = c.Code, padreId = c.ParentId, tipoId = c.TypeId, activo = c.IsActive });
	}
}
