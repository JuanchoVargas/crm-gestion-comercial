using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nemedi.CRM.Domain.Services;

namespace Nemedi.CRM.Api.Controllers;

[ApiController]
[Route("v1/[controller]")]
[Authorize]
public class ClassifierTypesController : ControllerBase {
	private readonly IClassifierService _svc;
	private static readonly string[] AdminAllowedTypeCodes = { "group", "subgroup", "unit_of_measure" };
	public ClassifierTypesController(IClassifierService svc) { _svc = svc; }

	[HttpGet]
	public async Task<IActionResult> GetTypes([FromQuery] bool activeOnly = true) {
		var items = await _svc.GetTypesAsync(activeOnly);
		if (!User.IsInRole("SuperAdmin"))
			items = items.Where(t => AdminAllowedTypeCodes.Contains(t.Code)).ToList();
		return Ok(new { items });
	}
}
