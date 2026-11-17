using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Identity;
using Nemedi.CRM.Api.Infrastructure.Email;
using Nemedi.CRM.Domain.Entities;
using System.Net.Sockets;
using System.Diagnostics;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Api.Infrastructure;
using Nemedi.CRM.Api.Infrastructure.Middleware;
using Nemedi.CRM.Domain.Services;

namespace Nemedi.CRM.Api.Controllers;

[ApiController]
[Route("v1/diag")]
public class DiagnosticsController : ControllerBase {
	private readonly IEmailService _emailService;
	private readonly IWebHostEnvironment _env;
	private readonly EmailSettings _settings;
	private readonly UserManager<User> _userManager;
	private readonly ApplicationDbContext _db;
	private readonly ITenantService _tenantService;
	private readonly Nemedi.CRM.Api.Infrastructure.AppPaths? _appPaths;

	public DiagnosticsController(IEmailService emailService, IWebHostEnvironment env, EmailSettings settings, UserManager<User> userManager, ApplicationDbContext db, ITenantService tenantService, Nemedi.CRM.Api.Infrastructure.AppPaths appPaths) {
		_emailService = emailService;
		_env = env;
		_settings = settings;
		_userManager = userManager;
		_db = db;
		_tenantService = tenantService;
		_appPaths = appPaths;
	}

	public record MailTestRequest(string To, string? Subject, string? BodyHtml);

	[HttpPost("mail-test")]
	[AllowAnonymous]
	public async Task<IActionResult> MailTest([FromBody] MailTestRequest req, int? timeoutMs = 12000) {
		// Solo anónimo en Development; en otros ambientes exigir Admin
		if (!_env.IsDevelopment()) {
			if (!(User?.Identity?.IsAuthenticated == true) || !User.IsInRole("Admin")) {
				return Forbid();
			}
		}
		if (string.IsNullOrWhiteSpace(req.To)) return BadRequest(new { message = "To requerido" });
		var subject = string.IsNullOrWhiteSpace(req.Subject) ? "NemediCRM Mail Test" : req.Subject!;
		var body = string.IsNullOrWhiteSpace(req.BodyHtml) ? "<p>Prueba de envío de correo desde NemediCRM.</p>" : req.BodyHtml!;
		try {
			using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(Math.Max(1000, timeoutMs ?? 12000)));
			await _emailService.SendAsync(req.To, subject, body, cts.Token);
			return Ok(new { sent = true, to = req.To });
		} catch (OperationCanceledException) {
			return StatusCode(504, new { sent = false, reason = "timeout", timeoutMs = timeoutMs ?? 12000 });
		} catch (Exception ex) {
			// Detalle de la excepción solo en Development; fuera, genérico con el código de seguimiento
			if (!_env.IsDevelopment()) return ServerErrors.Result(this, ex, "No se pudo enviar el correo de prueba.");
			return StatusCode(500, new {
				sent = false,
				error = ex.Message,
				type = ex.GetType().FullName,
				inner = ex.InnerException?.Message,
				stack = ex.ToString()
			});
		}
	}

	[HttpGet("tenant-filters")]
	[AllowAnonymous]
	public async Task<IActionResult> TenantFilters(bool deep = false) {
		if (!_env.IsDevelopment()) {
			if (!(User?.Identity?.IsAuthenticated == true) || !User.IsInRole("Admin")) {
				return Forbid();
			}
		}

		// Conteos respetando filtros globales
		var counts = new {
			Tenants = await _db.Tenants.CountAsync(),
			Users = await _db.Users.CountAsync(),
			Subscriptions = await _db.Subscriptions.CountAsync(),
			Products = await _db.Products.CountAsync(),
			Presentations = await _db.Presentations.CountAsync(),
			Warehouses = await _db.Warehouses.CountAsync(),
			InventoryItems = await _db.InventoryItems.CountAsync(),
			Suppliers = await _db.Suppliers.CountAsync(),
			PriceLists = await _db.PriceLists.CountAsync(),
			PriceListItems = await _db.PriceListsItems.CountAsync()
		};

		object? deepCheck = null;
		if (deep) {
			// Validar que no se crucen tenants vía joins típicos
			var join1 = await _db.ProductPresentations
				.Include(pp => pp.Product)
				.Select(pp => new { Pres = pp.Id, ProdTenant = pp.Product.TenantId })
				.OrderBy(pp => pp.Pres)
				.Take(5)
				.ToListAsync();
			var join2 = await _db.PriceListsItems
				.Include(i => i.PriceList)
				.Select(i => new { Item = i.Id, ListTenant = i.PriceList.TenantId })
				.OrderBy(i => i.Item)
				.Take(5)
				.ToListAsync();
			deepCheck = new { ProductPresentations = join1, PriceListItems = join2 };
		}

		var corrId = HttpContext.Request.Headers[CorrelationIdMiddleware.HeaderName].FirstOrDefault()
			?? HttpContext.TraceIdentifier;
		var effectiveTenant = _tenantService.GetTenantId();

		return Ok(new {
			message = "Tenant filter diagnostics",
			correlationId = corrId,
			tenantId = effectiveTenant,
			counts,
			deep = deep ? deepCheck : null
		});
	}

	[HttpGet("email-config")]
	[AllowAnonymous]
	public IActionResult EmailConfig() {
		if (!_env.IsDevelopment()) {
			if (!(User?.Identity?.IsAuthenticated == true) || !User.IsInRole("Admin")) {
				return Forbid();
			}
		}
		// Usar PhysicalRootDir\store o LocalStoreDir como base para el template
		var baseStore = !string.IsNullOrWhiteSpace(_appPaths?.PhysicalRootDir) ? System.IO.Path.Combine(_appPaths!.PhysicalRootDir, "store") : (_settings.LocalStoreDir ?? string.Empty);
		string templatePath;
		if (!string.IsNullOrWhiteSpace(_settings.TemplatePath)) {
			templatePath = _settings.TemplatePath!;
		} else {
			templatePath = string.IsNullOrWhiteSpace(baseStore) ? string.Empty : System.IO.Path.Combine(baseStore, "tpl", "mail.html");
			if (!System.IO.File.Exists(templatePath) && !string.IsNullOrWhiteSpace(baseStore)) {
				templatePath = System.IO.Path.Combine(baseStore, "tpl", "mail.html");
			}
		}
		var exists = !string.IsNullOrEmpty(templatePath) && System.IO.File.Exists(templatePath);
		return Ok(new {
			host = _settings.Host,
			port = _settings.Port,
			enableSsl = _settings.EnableSsl,
			from = string.IsNullOrWhiteSpace(_settings.From) ? _settings.Username : _settings.From,
			fromName = _settings.FromName,
			credentialsConfigured = !string.IsNullOrWhiteSpace(_settings.Username) && !string.IsNullOrWhiteSpace(_settings.Password),
			templatePath,
			templateExists = exists,
			frontBaseUrl = _appPaths?.FrontBaseUrl ?? "http://localhost:3000/",
			smtpTimeoutMs = _settings.SmtpTimeoutMs
		});
	}

	[HttpGet("smtp-probe")]
	[AllowAnonymous]
	public async Task<IActionResult> SmtpProbe(int? timeoutMs = 4000) {
		if (!_env.IsDevelopment()) {
			if (!(User?.Identity?.IsAuthenticated == true) || !User.IsInRole("Admin")) {
				return Forbid();
			}
		}
		var sw = Stopwatch.StartNew();
		try {
			using var client = new TcpClient();
			var connectTask = client.ConnectAsync(_settings.Host, _settings.Port);
			var delayTask = Task.Delay(timeoutMs ?? 4000);
			var finished = await Task.WhenAny(connectTask, delayTask);
			sw.Stop();
			if (finished == delayTask) {
				return Ok(new { reachable = false, reason = "timeout", elapsedMs = sw.ElapsedMilliseconds, host = _settings.Host, port = _settings.Port });
			}
			if (client.Connected) {
				client.Close();
				return Ok(new { reachable = true, elapsedMs = sw.ElapsedMilliseconds, host = _settings.Host, port = _settings.Port });
			}
			return Ok(new { reachable = false, reason = "not connected", elapsedMs = sw.ElapsedMilliseconds, host = _settings.Host, port = _settings.Port });
		} catch (Exception ex) {
			sw.Stop();
			// Fuera de Development, sin el mensaje de la excepción: va al log con el código de seguimiento
			var reason = ex.Message;
			if (!_env.IsDevelopment()) {
				ServerErrors.Log(HttpContext, ex);
				reason = "error de conexión";
			}
			return Ok(new { reachable = false, reason, elapsedMs = sw.ElapsedMilliseconds, host = _settings.Host, port = _settings.Port });
		}
	}

	// Roles del usuario actual (requiere autenticación)
	[HttpGet("my-roles")]
	[Authorize]
	public async Task<IActionResult> MyRoles() {
		try {
			var userId = User?.FindFirstValue(ClaimTypes.NameIdentifier) ?? User?.FindFirstValue("sub");
			if (string.IsNullOrEmpty(userId)) {
				return Unauthorized(new { message = "Token sin identificador de usuario" });
			}

			var user = await _userManager.FindByIdAsync(userId);
			if (user == null) {
				return NotFound(new { message = "Usuario no encontrado" });
			}

			var roles = await _userManager.GetRolesAsync(user);

			return Ok(new {
				userId = user.Id,
				email = user.Email,
				tenantId = user.TenantId,
				roles
			});
		} catch (Exception ex) {
			// Detalle de la excepción solo en Development; fuera, genérico con el código de seguimiento
			if (!_env.IsDevelopment()) return ServerErrors.Result(this, ex, "No se pudieron obtener los roles del usuario.");
			return StatusCode(500, new {
				error = ex.Message,
				stack = ex.ToString()
			});
		}
	}
}
