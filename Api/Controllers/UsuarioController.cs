using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using System.ComponentModel.DataAnnotations;
using System.Text;
using Nemedi.CRM.Api.Infrastructure.Email;
using System.Text.Json;
using DevExtreme.AspNet.Data;
using DevExtreme.AspNet.Data.ResponseModel;
using System.Text.Json.Nodes;

namespace Nemedi.CRM.Api.Controllers;

[ApiController]
[Route("v1/usuario")] // v1 only
public class UsuarioController : ControllerBase {
	private readonly UserManager<User> _userManager;
	private readonly ITenantManagementService _tenantService;
	private readonly IEmailService _emailService;
	private readonly EmailSettings _emailSettings;
	private readonly ILogger<UsuarioController> _logger;

	private readonly Nemedi.CRM.Api.Infrastructure.AppPaths? _appPaths;

	public UsuarioController(UserManager<User> userManager, ITenantManagementService tenantService, IEmailService emailService, EmailSettings emailSettings, ILogger<UsuarioController> logger, Nemedi.CRM.Api.Infrastructure.AppPaths appPaths) {
		_userManager = userManager;
		_tenantService = tenantService;
		_emailService = emailService;
		_emailSettings = emailSettings;
		_logger = logger;
		_appPaths = appPaths;
	}

	// DevExtreme helpers
	public class DxUserData { public bool? activeOnly { get; set; } }

	[HttpPost("todos/dx")]
	[Authorize(Policy = "AdminOnly")]
	public async Task<IActionResult> UsuariosDx([FromBody] DataSourceLoadOptionsBase loadOptions, [FromQuery] bool? activeOnly = null, [FromQuery] string? search = null) {
		var isSuperAdmin = User.IsInRole("SuperAdmin") || User.Claims.Any(c => c.Type == System.Security.Claims.ClaimTypes.Role && c.Value == "SuperAdmin");
		var query = isSuperAdmin
			? _userManager.Users.IgnoreQueryFilters()
			: _userManager.Users;

		if (activeOnly == true) query = query.Where(u => u.IsActive);
		if (!string.IsNullOrWhiteSpace(search)) {
			var s = search.ToLower();
			query = query.Where(u => (u.FirstName != null && u.FirstName.ToLower().Contains(s))
				|| (u.LastName != null && u.LastName.ToLower().Contains(s))
				|| (u.Email != null && u.Email.ToLower().Contains(s)));
		}

		// Proyección antes de DataSourceLoader
		// IMPORTANT: include roleId and roles as placeholders so DevExtreme can compile expressions
		// (actual roles will be enriched after DataSourceLoader executes)
		var projected = query.AsNoTracking().Select(u => new {
			id = u.Id,
			email = u.Email,
			firstName = u.FirstName,
			lastName = u.LastName,
			name = ((u.FirstName ?? "") + " " + (u.LastName ?? "")).Trim(),
			isActive = u.IsActive,
			tenantId = u.TenantId,
			phoneNumber = u.PhoneNumber,
			// roleId must be a string (GUID) in this project; use empty string placeholder and
			// fill with the real role Ids in EnrichUserRolesRecursiveAsync.
			roleId = string.Empty,
			roles = new string[0]
		});

		loadOptions.RequireTotalCount = true;
		var baseResult = await DataSourceLoader.LoadAsync(projected, loadOptions);

		// Serializar a JsonNode para enriquecer preservando estructura (soporta agrupación)
		var json = System.Text.Json.JsonSerializer.Serialize(baseResult);
		var node = JsonNode.Parse(json)!.AsObject();
		if (node.TryGetPropertyValue("data", out var dataNode) && dataNode is JsonArray dataArray) {
			await EnrichUserRolesRecursiveAsync(dataArray);
		}
		return new JsonResult(node);
	}

	private async Task EnrichUserRolesRecursiveAsync(JsonArray array) {
		// Determine if caller is SuperAdmin (affects whether we can ignore query filters when resolving users)
		var callerIsSuperAdmin = User.IsInRole("SuperAdmin") || User.Claims.Any(c => c.Type == System.Security.Claims.ClaimTypes.Role && c.Value == "SuperAdmin");
		foreach (var elem in array) {
			if (elem is JsonObject obj) {
				// Nodo de grupo: tiene 'items'
				if (obj.TryGetPropertyValue("items", out var itemsNode) && itemsNode is JsonArray itemsArr) {
					await EnrichUserRolesRecursiveAsync(itemsArr);
					continue;
				}
				// Registro hoja: enriquecer si hay 'id'
				if (!obj.TryGetPropertyValue("id", out var idNode)) continue;
				var idStr = idNode?.GetValue<string?>();
				if (string.IsNullOrWhiteSpace(idStr)) continue;
				try {
					User? user = null;
					// Try standard lookup first
					user = await _userManager.FindByIdAsync(idStr);
					// If not found and caller is SuperAdmin, try ignoring query filters
					if (user == null && callerIsSuperAdmin) {
						try {
							user = await _userManager.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == idStr);
						} catch (Exception ex) {
							_logger.LogDebug(ex, "EnrichUserRoles: IgnoreQueryFilters search failed for id={Id}", idStr);
						}
					}
					if (user == null) {
						// If projection already contained roles, use them
						if (obj.TryGetPropertyValue("roles", out var projectedRoles) && projectedRoles is JsonArray projArr && projArr.Count > 0) {
							_logger.LogDebug("EnrichUserRoles: user not found for id={Id} but projection contains roles, using them", idStr);
							// try to resolve first role to a GUID if RoleManager is available
							var roleNamesFromProj = projArr.Select(x => x?.GetValue<string?>()).Where(s => !string.IsNullOrWhiteSpace(s)).ToArray();
							string resolvedFromProj = string.Empty;
							var roleManagerLocal = HttpContext.RequestServices.GetService<RoleManager<Role>>();
							if (roleManagerLocal != null) {
								foreach (var rn in roleNamesFromProj) {
									try {
										if (string.IsNullOrWhiteSpace(rn)) continue;
										var rEnt = await roleManagerLocal.FindByNameAsync(rn);
										if (rEnt != null) { resolvedFromProj = rEnt.Id ?? string.Empty; break; }
									} catch (Exception ex) {
										_logger.LogDebug(ex, "EnrichUserRoles: error resolving role from projection for rn={Rn}", rn);
									}
								}
							}
							obj["roleId"] = string.IsNullOrWhiteSpace(resolvedFromProj) ? (roleNamesFromProj.FirstOrDefault() ?? string.Empty) : resolvedFromProj;
							obj["roles"] = projArr;
							continue;
						}
						// Could not resolve user; set empty roles and continue
						obj["roleId"] = string.Empty;
						obj["roles"] = new JsonArray();
						_logger.LogDebug("EnrichUserRoles: user not found for id={Id}", idStr);
						continue;
					}
					var roles = (await _userManager.GetRolesAsync(user))?.ToList() ?? new List<string>();
					// Fallback: if no roles returned, try reading role claims from the user (some setups store roles as claims)
					if (!roles.Any()) {
						try {
							var claims = await _userManager.GetClaimsAsync(user);
							var roleClaims = claims.Where(c => c.Type == System.Security.Claims.ClaimTypes.Role).Select(c => c.Value).Where(v => !string.IsNullOrWhiteSpace(v)).ToList();
							if (roleClaims.Any()) {
								roles = roleClaims;
								_logger.LogDebug("EnrichUserRoles: extracted roles from claims for user {Id} => {Roles}", user.Id, string.Join(',', roles));
							}
						} catch (Exception ex) {
							_logger.LogDebug(ex, "EnrichUserRoles: error reading claims for user {Id}", user.Id);
						}
					}
					_logger.LogDebug("EnrichUserRoles: resolved user id={Id}. rolesCount={Count}", user.Id, roles?.Count ?? 0);
					if (roles != null && roles.Any()) {
						_logger.LogDebug("EnrichUserRoles: roles for user {Id} => {Roles}", user.Id, string.Join(',', roles));
					}
					string resolvedRoleId = string.Empty;
					var roleManager = HttpContext.RequestServices.GetService<RoleManager<Role>>();
					if (roleManager != null && roles != null) {
						// Prefer resolving by role name using RoleManager; try several fallbacks
						foreach (var roleName in roles) {
							try {
								if (string.IsNullOrWhiteSpace(roleName)) continue;
								var roleEnt = await roleManager.FindByNameAsync(roleName);
								if (roleEnt == null) {
									// try looking up by normalized or direct match in Roles set
									roleEnt = roleManager.Roles.AsNoTracking().FirstOrDefault(r => r.Name == roleName || r.NormalizedName == roleName.ToUpperInvariant() || r.Id == roleName);
								}
								if (roleEnt != null) { resolvedRoleId = roleEnt.Id ?? string.Empty; break; }
							} catch (Exception ex) {
								_logger.LogDebug(ex, "EnrichUserRoles: error resolving role entity for roleName={RoleName}", roleName);
							}
						}
					}
					// Fallback: if RoleManager not available or resolution failed, use the first role name as roleId (keeps UI working)
					if (string.IsNullOrWhiteSpace(resolvedRoleId) && roles != null && roles.Any()) {
						resolvedRoleId = roles.First();
						_logger.LogDebug("EnrichUserRoles: using first role name as roleId fallback for user {Id} => {Role}", user.Id, resolvedRoleId);
					}
					obj["roleId"] = resolvedRoleId ?? string.Empty;
					obj["roles"] = new JsonArray((roles ?? Enumerable.Empty<string>()).Select(r => JsonValue.Create(r)).ToArray());
				} catch (Exception ex) {
					_logger.LogDebug(ex, "EnrichUserRoles: unexpected error while enriching id={Id}", idStr);
					obj["roleId"] = string.Empty;
					obj["roles"] = new JsonArray();
				}
			}
		}
	}
	public record EmailLoginRequest(string Name, string Email);
	// RoleId se conserva por compatibilidad con clientes viejos pero se IGNORA: el registro anónimo
	// siempre asigna el rol básico "User" (ver Registrar).
	public record RegisterUserRequest(string? RoleId, string FirstName, string LastName, string Email);
	public record ActivateOrResetRequest([Required][EmailAddress] string Email, string? Password, string Code, string? FirstName, string? LastName);
	public record EmailOnlyRequest([Required][EmailAddress] string Email);

	private Task<User?> FindUserByEmailAnyTenantAsync(string email) {
		var emailUpper = email?.ToUpperInvariant();
		return _userManager.Users
			.IgnoreQueryFilters()
			.FirstOrDefaultAsync(u => (u.NormalizedEmail != null && u.NormalizedEmail == emailUpper) || u.Email == email);
	}

	[HttpPost("email")]
	[AllowAnonymous]
	public async Task<IActionResult> Email([FromBody] EmailLoginRequest req) {
		var user = await FindUserByEmailAnyTenantAsync(req.Email);
		if (user is null) {
			var tenant = await _tenantService.GetTenantByEmailDomainAsync(req.Email);
			if (tenant == null)
				return BadRequest(new { message = "No se pudo determinar el tenant para este dominio de email" });

			user = new User {
				UserName = req.Email,
				Email = req.Email,
				FirstName = req.Name?.Split(' ').FirstOrDefault() ?? string.Empty,
				LastName = req.Name?.Contains(' ') == true ? req.Name[(req.Name.IndexOf(' ') + 1)..] : string.Empty,
				TenantId = tenant.Id.ToString(),
				EmailConfirmed = true,
				IsActive = true,
			};
			var result = await _userManager.CreateAsync(user);
			if (!result.Succeeded)
				return BadRequest(new { message = string.Join(", ", result.Errors.Select(e => e.Description)) });
			await _userManager.AddToRoleAsync(user, "User");
		}

		var roles = await _userManager.GetRolesAsync(user);
		// Resolve role id (GUID) using RoleManager when available. Fall back to empty string if not resolvable.
		var roleManager = HttpContext.RequestServices.GetService<RoleManager<Role>>();
		string resolvedRoleId = string.Empty;
		if (roleManager != null) {
			foreach (var rn in roles) {
				try {
					var r = await roleManager.FindByNameAsync(rn);
					if (r != null) { resolvedRoleId = r.Id ?? string.Empty; break; }
				} catch { /* ignore resolution errors */ }
			}
		}
		var usuario = new {
			id = user.Id,
			email = user.Email,
			firstName = user.FirstName,
			lastName = user.LastName,
			isActive = user.IsActive,
			emailConfirmed = user.EmailConfirmed,
			roleId = resolvedRoleId,
			roles
		};
		return Ok(new { usuario, token = string.Empty });
	}

	[HttpPost("registrar")]
	[AllowAnonymous]
	public async Task<IActionResult> Registrar([FromBody] RegisterUserRequest req) {
		var exists = await FindUserByEmailAnyTenantAsync(req.Email);
		if (exists != null)
			return Conflict(new { result = new { errors = new[] { new { code = "DuplicateUserName", description = "Ya existe un usuario con ese correo" } } } });

		var tenant = await _tenantService.GetTenantByEmailDomainAsync(req.Email);
		if (tenant == null)
			return BadRequest(new { message = "No se pudo determinar el tenant para este dominio de email" });

		var user = new User {
			UserName = req.Email,
			Email = req.Email,
			FirstName = req.FirstName,
			LastName = req.LastName,
			TenantId = tenant.Id.ToString(),
			EmailConfirmed = false,
			IsActive = true,
		};
		var result = await _userManager.CreateAsync(user, Guid.NewGuid().ToString("N") + "aA*1");
		if (!result.Succeeded)
			return BadRequest(new { message = string.Join(", ", result.Errors.Select(e => e.Description)) });
		// Registro anónimo (oct 2026): SIEMPRE el rol básico "User"; el RoleId que mande el cliente se
		// ignora. Antes se buscaba por Id o por nombre, y cualquiera con un buzón de los dominios de los
		// tenants podía darse de alta como Admin o SuperAdmin. Los roles los asigna un Admin desde la
		// gestión de usuarios.
		await _userManager.AddToRoleAsync(user, "User");

		// Enviar correo de activación
		var confirmToken = await _userManager.GenerateEmailConfirmationTokenAsync(user);
		var confirmTokenUrlSafe = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(confirmToken));

		var emailParam = Convert.ToBase64String(Encoding.UTF8.GetBytes(user.Email));
		var activarUrl = (_appPaths?.FrontBaseUrl ?? "http://localhost:3000/").TrimEnd('/') + $"/activar?e={Uri.EscapeDataString(emailParam)}&c={Uri.EscapeDataString(confirmTokenUrlSafe)}";

		var body = $@"<p>Hola <strong>{user.FirstName}</strong>,</p>
<p>Tu cuenta ha sido creada. Para activarla por favor haz clic en el siguiente botón:</p>
<p style='margin:16px 0'><a href='{activarUrl}' style='background:#0056b3;color:#fff;padding:10px 18px;border-radius:4px;text-decoration:none' target='_blank'>Activar mi cuenta</a></p>
<p>Si el botón no funciona, copia y pega este enlace en tu navegador:<br/><small>{activarUrl}</small></p>";

		// Tenant logo: served by Front at /store/img/{tenantId}.png
		var baseUrl = (_appPaths?.FrontBaseUrl ?? "http://localhost:3000/").TrimEnd('/');
		var tenantLogoUrl = $"{baseUrl}/store/img/{tenant.Id}.png";
		try {
			await _emailService.SendUsingTemplateAsync(user.Email, "Activa tu cuenta", body,
				tenant.BusinessName,
				tenant.ContactPhone,
				tenant.Address,
				tenant.City,
				tenant.Department,
				tenant.Country,
				tenantLogoUrl,
				tenant.BusinessName);
		} catch (Exception ex) {
			var corrId = HttpContext.Request.Headers["x-correlation-id"].FirstOrDefault() ?? HttpContext.TraceIdentifier;
			_logger.LogError(ex, "Email send failed on /usuario/registrar. CorrId={CorrelationId} To={ToEmail}", corrId, user.Email);
		}

		return Ok(new { usuario = new { user.Id, user.Email, user.FirstName, user.LastName }, message = "Usuario registrado. Revise su correo para activación." });
	}

	[HttpPost("recuperar")]
	[AllowAnonymous]
	public async Task<IActionResult> Recuperar([FromBody] EmailOnlyRequest body) {
		if (!ModelState.IsValid || string.IsNullOrWhiteSpace(body.Email))
			return BadRequest(new { message = "Correo requerido" });

		var user = await FindUserByEmailAnyTenantAsync(body.Email);
		// Mensaje genérico por seguridad
		if (user == null)
			return Ok(new { message = "Si el correo existe, recibirá instrucciones para recuperar su contraseña." });

		// Genera token de recuperación y envía el correo
		var token = await _userManager.GeneratePasswordResetTokenAsync(user);
		var tokenUrlSafe = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

		// Obtener tenant y componer URL al Front
		var tenantId = Guid.TryParse(user.TenantId, out var tid) ? tid : (await _tenantService.GetTenantByEmailDomainAsync(user.Email!))?.Id ?? Guid.Empty;
		var tenant = tenantId != Guid.Empty ? await _tenantService.GetTenantByIdAsync(tenantId) : null;

		var emailParam = Convert.ToBase64String(Encoding.UTF8.GetBytes(user.Email!));
		var resetUrl = (_appPaths?.FrontBaseUrl ?? "http://localhost:3000/").TrimEnd('/') + $"/recuperar?e={Uri.EscapeDataString(emailParam)}&c={Uri.EscapeDataString(tokenUrlSafe)}";

		var bodyHtml = $@"<p>Hola <strong>{user.FirstName}</strong>,</p>
<p>Recibimos una solicitud para restablecer tu contraseña. Si fuiste tú, restablécela con el siguiente botón:</p>
<p style='margin:16px 0'><a href='{resetUrl}' style='background:#0056b3;color:#fff;padding:10px 18px;border-radius:4px;text-decoration:none' target='_blank'>Restablecer contraseña</a></p>
<p>Si no solicitaste este cambio, puedes ignorar este correo.</p>";

		var baseUrl2 = (_appPaths?.FrontBaseUrl ?? "http://localhost:3000/").TrimEnd('/');
		// Verifica si la imagen existe en disco usando PhysicalRootDir\store o LocalStoreDir
		string? logoUrl2 = null;
		var baseStore = !string.IsNullOrWhiteSpace(_appPaths?.PhysicalRootDir) ? Path.Combine(_appPaths!.PhysicalRootDir, "store") : _emailSettings.LocalStoreDir;
		if (tenant != null && !string.IsNullOrWhiteSpace(baseStore)) {
			var logoPath = Path.Combine(baseStore!, "img", $"{tenant.Id}.png");
			if (System.IO.File.Exists(logoPath)) {
				logoUrl2 = $"{baseUrl2}/store/img/{tenant.Id}.png";
			}
		}
		try {
			await _emailService.SendUsingTemplateAsync(user.Email!, "Recupera tu contraseña", bodyHtml,
				tenant?.BusinessName ?? "",
				tenant?.ContactPhone,
				tenant?.Address,
				tenant?.City,
				tenant?.Department,
				tenant?.Country,
				logoUrl2,
				tenant?.BusinessName ?? "");
		} catch (Exception ex) {
			var corrId = HttpContext.Request.Headers["x-correlation-id"].FirstOrDefault() ?? HttpContext.TraceIdentifier;
			_logger.LogError(ex, "Email send failed on /usuario/recuperar. CorrId={CorrelationId} To={ToEmail}", corrId, user.Email);
		}

		return Ok(new { message = "Si el correo existe, recibirá instrucciones para recuperar su contraseña." });
	}

	[HttpPost("reenviar")]
	[AllowAnonymous]
	public async Task<IActionResult> Reenviar([FromBody] EmailOnlyRequest body) {
		if (!ModelState.IsValid || string.IsNullOrWhiteSpace(body.Email))
			return BadRequest(new { message = "Correo requerido" });
		var user = await FindUserByEmailAnyTenantAsync(body.Email);
		// Mensaje genérico por seguridad
		if (user == null)
			return Ok(new { message = "Si el correo existe, reenviamos el correo de activación." });

		if (user.EmailConfirmed)
			return Ok(new { message = "El correo ya está confirmado." });

		// Genera token de activación y envía el correo
		var token = await _userManager.GenerateEmailConfirmationTokenAsync(user);
		var tokenUrlSafe = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

		var tenantId = Guid.TryParse(user.TenantId, out var tid) ? tid : (await _tenantService.GetTenantByEmailDomainAsync(user.Email!))?.Id ?? Guid.Empty;
		var tenant = tenantId != Guid.Empty ? await _tenantService.GetTenantByIdAsync(tenantId) : null;

		var emailParam = Convert.ToBase64String(Encoding.UTF8.GetBytes(user.Email!));
		var activarUrl = (_appPaths?.FrontBaseUrl ?? "http://localhost:3000/").TrimEnd('/') + $"/activar?e={Uri.EscapeDataString(emailParam)}&c={Uri.EscapeDataString(tokenUrlSafe)}";

		var bodyHtml = $@"<p>Hola <strong>{user.FirstName}</strong>,</p>
<p>Para activar tu cuenta por favor utiliza el siguiente botón:</p>
<p style='margin:16px 0'><a href='{activarUrl}' style='background:#0056b3;color:#fff;padding:10px 18px;border-radius:4px;text-decoration:none' target='_blank'>Activar mi cuenta</a></p>
<p>Enlace directo:<br/><small>{activarUrl}</small></p>";

		var baseUrl3 = (_appPaths?.FrontBaseUrl ?? "http://localhost:3000/").TrimEnd('/');
		var logoUrl3 = tenant != null ? $"{baseUrl3}/store/img/{tenant.Id}.png" : null;
		try {
			await _emailService.SendUsingTemplateAsync(user.Email!, "Activa tu cuenta", bodyHtml,
				tenant?.BusinessName ?? "",
				tenant?.ContactPhone,
				tenant?.Address,
				tenant?.City,
				tenant?.Department,
				tenant?.Country,
				logoUrl3,
				tenant?.BusinessName ?? "");
		} catch (Exception ex) {
			var corrId = HttpContext.Request.Headers["x-correlation-id"].FirstOrDefault() ?? HttpContext.TraceIdentifier;
			_logger.LogError(ex, "Email send failed on /usuario/reenviar. CorrId={CorrelationId} To={ToEmail}", corrId, user.Email);
		}

		return Ok(new { message = "Si el correo existe, reenviamos el correo de activación." });
	}

	[HttpPost("activar")]
	[AllowAnonymous]
	public async Task<IActionResult> Activar([FromBody] ActivateOrResetRequest req) {
		var user = await FindUserByEmailAnyTenantAsync(req.Email);
		if (user is null)
			return NotFound(new { success = false, message = "Usuario no encontrado" });

		if (string.IsNullOrWhiteSpace(req.Code))
			return BadRequest(new { success = false, message = "Código de activación requerido" });

		string decodedToken;
		try {
			decodedToken = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(req.Code));
		} catch {
			return BadRequest(new { success = false, message = "Código inválido" });
		}

		var confirm = await _userManager.ConfirmEmailAsync(user, decodedToken);
		if (!confirm.Succeeded)
			return BadRequest(new { success = false, message = string.Join(", ", confirm.Errors.Select(e => e.Description)) });

		// Si viene una contraseña, establecerla usando ResetPassword
		if (!string.IsNullOrWhiteSpace(req.Password)) {
			var resetToken = await _userManager.GeneratePasswordResetTokenAsync(user);
			var reset = await _userManager.ResetPasswordAsync(user, resetToken, req.Password!);
			if (!reset.Succeeded)
				return BadRequest(new { success = false, message = string.Join(", ", reset.Errors.Select(e => e.Description)) });
		}

		return Ok(new { success = true, user = new { user.Id, user.Email, user.FirstName, user.LastName } });
	}

	[HttpPost("resetear")]
	[AllowAnonymous]
	public async Task<IActionResult> Resetear([FromBody] ActivateOrResetRequest req) {
		var user = await FindUserByEmailAnyTenantAsync(req.Email);
		if (user is null)
			return NotFound(new { success = false, message = "Usuario no encontrado" });
		if (string.IsNullOrWhiteSpace(req.Password))
			return BadRequest(new { success = false, message = "Contraseña requerida" });
		if (string.IsNullOrWhiteSpace(req.Code))
			return BadRequest(new { success = false, message = "Código de restablecimiento requerido" });

		string decodedToken;
		try {
			decodedToken = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(req.Code));
		} catch {
			return BadRequest(new { success = false, message = "Código inválido" });
		}

		var reset = await _userManager.ResetPasswordAsync(user, decodedToken, req.Password!);
		if (!reset.Succeeded)
			return BadRequest(new { success = false, message = string.Join(", ", reset.Errors.Select(e => e.Description)) });

		return Ok(new { success = true, user = new { user.Id, user.Email, user.FirstName, user.LastName } });
	}

	[HttpPost("porEmail")]
	public async Task<IActionResult> PorEmail([FromBody] string email) {
		var user = await FindUserByEmailAnyTenantAsync(email);
		if (user is null) return Ok(null);
		return Ok(new {
			user.Id,
			user.Email,
			user.FirstName,
			user.LastName,
			user.IsActive,
			user.PhoneNumber,
			user.TenantId
		});
	}

	[HttpPost("porRol")]
	public async Task<IActionResult> PorRol([FromBody] string roleId, [FromServices] RoleManager<Role> roleManager) {
		// Resolve incoming role identifier (could be GUID, name, or legacy numeric code)
		string roleName = "User";
		if (roleManager != null) {
			// try by id
			var byId = await roleManager.FindByIdAsync(roleId);
			if (byId != null) roleName = byId.Name ?? "User";
			else {
				// try by name
				var byName = await roleManager.FindByNameAsync(roleId);
				if (byName != null) roleName = byName.Name ?? "User";
			}
		} else {
			// legacy numeric mapping (e.g., "1" -> Admin)
			if (int.TryParse(roleId, out var rnum)) roleName = rnum == 1 ? "Admin" : "User";
		}
		var users = _userManager.Users.Where(u => true).ToList();
		var result = new List<object>();
		foreach (var u in users) {
			var roles = await _userManager.GetRolesAsync(u);
			if (roles.Contains(roleName))
				result.Add(new { u.Id, u.Email, u.FirstName, u.LastName });
		}
		return Ok(result);
	}

	[HttpPost("porDocumento")]
	public IActionResult PorDocumento([FromBody] string documentNumber)
			=> Ok(null);

	// 2026-10-08: SOLO Admin/SuperAdmin. Antes solo pedía sesión (FallbackPolicy), así que cualquier
	// usuario autenticado —incluido un rol User creado por el registro anónimo— podía crear o editar
	// usuarios, asignarse roles y cambiar contraseñas de otros. Las pantallas que lo llaman
	// (usuario.vue /admin/usuarios, tenant-users.vue) ya son de administración; el cambio de contraseña
	// propio va por /api/v1/auth/change-password, no por aquí.
	[HttpPost("ed")]
	[Authorize(Policy = "AdminOnly")]
	public async Task<IActionResult> EditOrCreate([FromBody] JsonElement dto) {
		try {
			// Extraer id como string (soporta "" para nuevo, GUID, numeric etc.)
			string? dtoIdStr = null;
			if (dto.ValueKind == JsonValueKind.Object && dto.TryGetProperty("id", out var idProp)) {
				if (idProp.ValueKind == JsonValueKind.String) {
					var s = idProp.GetString();
					if (!string.IsNullOrWhiteSpace(s)) dtoIdStr = s;
				} else if (idProp.ValueKind == JsonValueKind.Number) {
					dtoIdStr = idProp.ToString();
				} else if (idProp.ValueKind == JsonValueKind.Null) {
					dtoIdStr = null;
				}
			}

			// Helpers
			static string? GetStringProp(JsonElement root, string propName) {
				if (root.ValueKind != JsonValueKind.Object) return null;
				if (!root.TryGetProperty(propName, out var p) || p.ValueKind == JsonValueKind.Null) return null;
				return p.ValueKind == JsonValueKind.String ? p.GetString() : p.ToString();
			}
			static bool? GetBoolProp(JsonElement root, string propName) {
				if (root.ValueKind != JsonValueKind.Object) return null;
				if (!root.TryGetProperty(propName, out var p) || p.ValueKind == JsonValueKind.Null) return null;
				if (p.ValueKind == JsonValueKind.True) return true;
				if (p.ValueKind == JsonValueKind.False) return false;
				if (p.ValueKind == JsonValueKind.String && bool.TryParse(p.GetString(), out bool bv)) return bv;
				return null;
			}
			static JsonElement? GetElem(JsonElement root, string propName) {
				if (root.ValueKind != JsonValueKind.Object) return null;
				if (!root.TryGetProperty(propName, out var p)) return null;
				return p;
			}

			// Email obligatorio
			string email = (GetStringProp(dto, "email") ?? string.Empty).Trim();
			if (string.IsNullOrWhiteSpace(email)) return BadRequest(new { message = "Email requerido" });

			// RoleManager si está registrado
			RoleManager<Role>? roleManager = HttpContext.RequestServices.GetService<RoleManager<Role>>();

			// Resolver nombre de rol desde roleId (soporta id GUID/string/number o nombre)
			async Task<string?> ResolveRoleNameAsync(JsonElement? roleElem) {
				if (roleElem == null || roleElem.Value.ValueKind == JsonValueKind.Undefined || roleElem.Value.ValueKind == JsonValueKind.Null) return null;
				try {
					var re = roleElem.Value;
					// Si tenemos RoleManager, intentar por Id o por Name
					if (roleManager != null) {
						// si es string -> puede ser Id o Name
						if (re.ValueKind == JsonValueKind.String) {
							var s = re.GetString();
							if (!string.IsNullOrWhiteSpace(s)) {
								// intentar por Id
								var byId = await roleManager.FindByIdAsync(s);
								if (byId != null) return byId.Name;
								// intentar por nombre
								var byName = await roleManager.FindByNameAsync(s);
								if (byName != null) return byName.Name;
							}
						}
						// si es number -> mapear simple
						if (re.ValueKind == JsonValueKind.Number && re.TryGetInt32(out int iv)) {
							// mapear 1->Admin, otros->User
							return iv == 1 ? "Admin" : "User";
						}
						// fallback: consultar roles por contenido textual
						var txt = re.ToString();
						if (!string.IsNullOrWhiteSpace(txt)) {
							var role = roleManager.Roles.AsNoTracking().FirstOrDefault(r => r.Id == txt || r.Name == txt);
							if (role != null) return role.Name;
						}
					}

					// Sin RoleManager o sin coincidencia: mapeos simples
					if (re.ValueKind == JsonValueKind.Number && re.TryGetInt32(out int iv2)) return iv2 == 1 ? "Admin" : "User";
					if (re.ValueKind == JsonValueKind.String) {
						var s2 = re.GetString() ?? string.Empty;
						if (string.Equals(s2, "Admin", StringComparison.OrdinalIgnoreCase) || s2 == "1") return "Admin";
						return "User";
					}
					var sFallback = re.ToString();
					if (int.TryParse(sFallback, out int iv3)) return iv3 == 1 ? "Admin" : "User";
					if (string.Equals(sFallback, "Admin", StringComparison.OrdinalIgnoreCase)) return "Admin";
				} catch { /* ignore */ }
				return "User";
			}

			// Registrar contexto inicial: headers y claims para diagnóstico
			var headers = Request.Headers.Select(h => new { Key = h.Key, Value = string.Join(',', h.Value.ToArray()) }).ToArray();
			var claims = User.Claims.Select(c => new { c.Type, c.Value }).ToArray();
			string? xTenant = Request.Headers.ContainsKey("X-Tenant-Id") ? Request.Headers["X-Tenant-Id"].ToString() : null;
			var dtoTenant = GetStringProp(dto, "tenantId");
			_logger.LogDebug("EditOrCreate invoked. dtoIdStr={DtoIdStr} email={Email} X-Tenant-Header={XTenant} dtoTenant={DtoTenant} Claims={Claims} Headers={Headers}", dtoIdStr, email, xTenant, dtoTenant, JsonSerializer.Serialize(claims), JsonSerializer.Serialize(headers));

			// Determinar si el caller es SuperAdmin (esto afecta la búsqueda por id)
			bool isSuperAdmin = User.IsInRole("SuperAdmin") || User.Claims.Any(c => c.Type == System.Security.Claims.ClaimTypes.Role && c.Value == "SuperAdmin");
			_logger.LogDebug("EditOrCreate role-check. isSuperAdmin={IsSuperAdmin}", isSuperAdmin);

			// Determinar usuario objetivo: si viene id (no vacío) buscar por Id, sino por email
			User? targetUser = null;
			if (!string.IsNullOrWhiteSpace(dtoIdStr)) {
				// Buscar respetando filtros (tenant) primero
				targetUser = await _userManager.FindByIdAsync(dtoIdStr);
				_logger.LogDebug("FindByIdAsync result for id={DtoIdStr}: {Found}", dtoIdStr, targetUser != null);
				if (targetUser == null) {
					// Si es SuperAdmin, intentar ignorar filtros y buscar por id en todo el conjunto
					if (isSuperAdmin) {
						try {
							targetUser = await _userManager.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == dtoIdStr);
							_logger.LogDebug("IgnoreQueryFilters firstOrDefault for id={DtoIdStr}: {Found2}", dtoIdStr, targetUser != null);
						} catch (Exception ex) {
							_logger.LogWarning(ex, "IgnoreQueryFilters search failed for id={DtoIdStr}", dtoIdStr);
							targetUser = null;
						}
						if (targetUser == null) {
							_logger.LogInformation("User not found by id even after IgnoreQueryFilters. dtoIdStr={DtoIdStr}", dtoIdStr);
							return NotFound(new { message = "Usuario no encontrado por id" });
						}
					} else {
						return NotFound(new { message = "Usuario no encontrado por id" });
					}
				}
			} else {
				targetUser = await FindUserByEmailAnyTenantAsync(email);
			}

			// Campos del DTO
			string? tenantIdDto = GetStringProp(dto, "tenantId");
			string? firstName = GetStringProp(dto, "firstName") ?? string.Empty;
			string? lastName = GetStringProp(dto, "lastName") ?? string.Empty;
			string? phoneNumber = GetStringProp(dto, "phoneNumber");
			bool? isActiveDto = GetBoolProp(dto, "isActive");
			bool? emailConfirmedDto = GetBoolProp(dto, "emailConfirmed");
			string? password = GetStringProp(dto, "password");
			string? p1 = GetStringProp(dto, "password1");
			if (!string.IsNullOrEmpty(p1) && password != p1) return BadRequest(new { message = "Las contraseñas no coinciden" });

			// Si no existe y no se proporcionó id -> Crear
			if (targetUser == null) {
				// Verificar duplicado por email
				var existsByEmail = await FindUserByEmailAnyTenantAsync(email);
				if (existsByEmail != null) return Conflict(new { message = "Ya existe un usuario con ese correo" });

				// Determinar tenantId (si viene y es GUID ok, si no, resolver por dominio)
				Guid tenantGuid;
				if (!string.IsNullOrWhiteSpace(tenantIdDto) && Guid.TryParse(tenantIdDto, out tenantGuid)) {
					tenantIdDto = tenantGuid.ToString();
				} else {
					var tenant = await _tenantService.GetTenantByEmailDomainAsync(email);
					if (tenant == null) return BadRequest(new { message = "No se pudo determinar el tenant para este dominio de email" });
					tenantGuid = tenant.Id;
					tenantIdDto = tenantGuid.ToString();
				}

				var newUser = new User {
					UserName = email,
					Email = email,
					FirstName = firstName,
					LastName = lastName,
					TenantId = tenantIdDto,
					EmailConfirmed = emailConfirmedDto ?? false,
					IsActive = isActiveDto ?? true,
					PhoneNumber = phoneNumber
				};

				IdentityResult createResult;
				if (!string.IsNullOrWhiteSpace(password)) {
					createResult = await _userManager.CreateAsync(newUser, password);
				} else {
					createResult = await _userManager.CreateAsync(newUser, Guid.NewGuid().ToString("N") + "aA*1");
				}
				if (!createResult.Succeeded) return BadRequest(new { message = string.Join(", ", createResult.Errors.Select(e => e.Description)) });

				// Asignar rol si viene
				JsonElement? roleElem = GetElem(dto, "roleId");
				string? roleName = await ResolveRoleNameAsync(roleElem);
				if (!string.IsNullOrWhiteSpace(roleName)) {
					await _userManager.AddToRoleAsync(newUser, roleName);
				} else {
					await _userManager.AddToRoleAsync(newUser, "User");
				}

				return Ok(new { user = new { newUser.Id, newUser.Email, newUser.FirstName, newUser.LastName } });
			}

			// Actualizar existente
			// Si se intenta cambiar el email, verificar que no colisione con otro usuario
			if (!string.Equals(targetUser.Email, email, StringComparison.OrdinalIgnoreCase)) {
				var byEmail = await FindUserByEmailAnyTenantAsync(email);
				if (byEmail != null && byEmail.Id != targetUser.Id) return Conflict(new { message = "El correo ya está en uso por otro usuario" });
				targetUser.Email = email;
				targetUser.UserName = email;
			}

			targetUser.FirstName = firstName ?? targetUser.FirstName;
			targetUser.LastName = lastName ?? targetUser.LastName;
			if (isActiveDto != null) targetUser.IsActive = isActiveDto.Value;
			if (emailConfirmedDto != null) targetUser.EmailConfirmed = emailConfirmedDto.Value;
			if (phoneNumber != null) targetUser.PhoneNumber = phoneNumber;
			if (isSuperAdmin && !string.IsNullOrWhiteSpace(tenantIdDto) && Guid.TryParse(tenantIdDto, out var parsedTid)) targetUser.TenantId = parsedTid.ToString();

			var updResult = await _userManager.UpdateAsync(targetUser);
			if (!updResult.Succeeded) return BadRequest(new { message = string.Join(", ", updResult.Errors.Select(e => e.Description)) });

			// Cambiar contraseña si viene
			if (!string.IsNullOrWhiteSpace(password)) {
				var resetToken = await _userManager.GeneratePasswordResetTokenAsync(targetUser);
				var resetRes = await _userManager.ResetPasswordAsync(targetUser, resetToken, password);
				if (!resetRes.Succeeded) return BadRequest(new { message = string.Join(", ", resetRes.Errors.Select(e => e.Description)) });
			}

			// Manejar rol si se proporcionó roleId
			if (dto.TryGetProperty("roleId", out var _)) {
				JsonElement? roleElem2 = GetElem(dto, "roleId");
				string? targetRole = await ResolveRoleNameAsync(roleElem2);
				if (!string.IsNullOrWhiteSpace(targetRole)) {
					var currentRoles = await _userManager.GetRolesAsync(targetUser);
					foreach (var cr in currentRoles) {
						if (!string.Equals(cr, targetRole, StringComparison.OrdinalIgnoreCase)) {
							await _userManager.RemoveFromRoleAsync(targetUser, cr);
						}
					}
					if (!currentRoles.Contains(targetRole)) {
						await _userManager.AddToRoleAsync(targetUser, targetRole);
					}
				}
			}

			return Ok(new { user = new { targetUser.Id, targetUser.Email, targetUser.FirstName, targetUser.LastName } });
		} catch (Exception ex) {
			_logger.LogError(ex, "Error en EditOrCreate /usuario/ed");
			return StatusCode(500, new { message = "Error interno" });
		}
	}

	/// <summary>
	/// 2026-09-18 (H10 / Bloque 8): "eliminar" un usuario ya NO borra la fila (UserManager.DeleteAsync
	/// dejaba cero rastro; en el incidente H9 no se pudo auditar nada). Es una DESACTIVACIÓN con
	/// auditoría: IsActive=false, DeletedAt/DeletedBy, lockout permanente y SecurityStamp nuevo
	/// (invalida tokens). Un soft delete con IsDeleted no libera el correo igual, porque Identity
	/// tiene índice único sobre NormalizedEmail/NormalizedUserName; por eso se desactiva.
	/// Solo un Admin/SuperAdmin del MISMO tenant (o SuperAdmin) puede hacerlo; nadie se elimina a sí mismo.
	/// </summary>
	[HttpPost("eliminar")]
	[Authorize(Policy = "AdminOnly")]
	public async Task<IActionResult> Eliminar([FromBody] string email) {
		var user = await FindUserByEmailAnyTenantAsync(email);
		if (user is null) return Ok(new { removed = 0 });
		var callerTenant = User.FindFirst("tenant_id")?.Value ?? "";
		var callerEmail = User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value ?? User.Identity?.Name ?? "?";
		var isSuperAdmin = User.IsInRole("SuperAdmin");
		if (!isSuperAdmin && !string.Equals(user.TenantId, callerTenant, StringComparison.OrdinalIgnoreCase))
			return NotFound(new { message = "Usuario no encontrado" });
		if (string.Equals(user.Email, callerEmail, StringComparison.OrdinalIgnoreCase))
			return BadRequest(new { message = "No puede eliminar su propio usuario." });
		if (user.DeletedAt != null) return Ok(new { removed = 0, message = "El usuario ya estaba eliminado." });

		user.IsActive = false;
		user.DeletedAt = DateTime.UtcNow;
		user.DeletedBy = callerEmail;
		user.LockoutEnabled = true;
		user.LockoutEnd = DateTimeOffset.MaxValue;
		var result = await _userManager.UpdateAsync(user);
		if (result.Succeeded) await _userManager.UpdateSecurityStampAsync(user);
		return Ok(new { removed = result.Succeeded ? 1 : 0, deactivated = result.Succeeded });
	}

	[HttpGet("roles")]
	public IActionResult Roles() {
		{
			var roleManager = HttpContext.RequestServices.GetService<RoleManager<Role>>();
			if (roleManager == null) {
				// Fallback simple list if no RoleManager is registered
				return Ok(new[] {
					new { id = 1, name = "Admin", description = "Administrador del sistema" },
					new { id = 8, name = "User", description = "Usuario estándar" }
				});
			}
			var roles = roleManager.Roles
				.AsNoTracking()
				.Select(r => new {
					id = r.Id,
					name = r.Name,
					// Asume que la entidad Role tiene la propiedad Description
					description = (r.Description ?? string.Empty)
				})
				.ToList();
			return Ok(roles);
		}
	}
}
