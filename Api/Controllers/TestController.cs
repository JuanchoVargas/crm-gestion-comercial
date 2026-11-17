using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Nemedi.CRM.Api.Controllers;

[ApiController]
[Route("v1/test")]
public class TestController : ControllerBase {
	// 2026-09-17 (H9): ping/health son públicos a propósito (monitoreo sin token).
	// Con Pilot:Enabled=true siguen dando 403 (Test está en Excluded) — pendiente
	// decidir si el health-check entra al piloto.
	[HttpGet("ping")]
	[AllowAnonymous]
	public IActionResult Ping() {
		return Ok(new { message = "API is running", timestamp = DateTime.UtcNow });
	}

	[HttpGet("health")]
	[AllowAnonymous]
	public IActionResult Health() {
		return Ok(new { status = "healthy", environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "unknown" });
	}
}
