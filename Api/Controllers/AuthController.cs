using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Infrastructure;

namespace Nemedi.CRM.Api.Controllers;

[ApiController]
[Route("v1/auth")]
public class AuthController : ControllerBase {
    private readonly UserManager<User> _userManager;
    private readonly SignInManager<User> _signInManager;
    private readonly ITenantManagementService _tenantService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<AuthController> _logger;

    public AuthController(
        UserManager<User> userManager,
        SignInManager<User> signInManager,
        ITenantManagementService tenantService,
        IConfiguration configuration,
        ILogger<AuthController> logger) {
        _userManager = userManager;
        _signInManager = signInManager;
        _tenantService = tenantService;
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>
    /// Endpoint de prueba para verificar conectividad
    /// </summary>
    [HttpGet("ping")]
    [AllowAnonymous]
    public IActionResult Ping() {
        return Ok(new { message = "API is running", timestamp = DateTime.UtcNow });
    }

    /// <summary>
    /// Inicia sesión de usuario
    /// </summary>
    [HttpPost("login")]
    [AllowAnonymous] // 2026-09-17 (H9): público por diseño; el resto del ensamblado exige token (FallbackPolicy)
    [ProducesResponseType(typeof(LoginResponse), 200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(401)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request) {
        try {
            if (!ModelState.IsValid) {
                return BadRequest(new { Error = "Datos inválidos", Details = ModelState });
            }

            // 🔴 BREAKPOINT: Validación de entrada completada
            // Nota: Ignorar filtros globales de tenant para poder resolver el usuario por email antes de validar tenant
            var normalizedEmail = _userManager.NormalizeEmail(request.Email);
            var user = await _userManager.Users
                .IgnoreQueryFilters()
                .SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail);
            if (user == null) {
                return UnauthorizedWithLog("Credenciales inválidas", reasonCode: "user-not-found", email: request.Email);
            }

            // 🔴 BREAKPOINT: Usuario encontrado, verificar contraseña
            // 2026-09-18 (Bloque 8, hallazgo H11): el login nunca verificaba IsActive — un usuario
            // "desactivado" desde la pantalla de usuarios seguía pudiendo entrar. Mismo mensaje
            // genérico que las demás causas (no revelar si la cuenta existe).
            if (!user.IsActive || user.DeletedAt != null) {
                return UnauthorizedWithLog("Credenciales inválidas", reasonCode: "inactive", email: request.Email);
            }
            var result = await _signInManager.CheckPasswordSignInAsync(user, request.Password, false);
            if (!result.Succeeded) {
                return UnauthorizedWithLog("Credenciales inválidas", reasonCode: "bad-password", email: request.Email);
            }

            // 🔴 BREAKPOINT: Contraseña verificada, determinar/validar tenant
            // Preferir X-Tenant-Id del header; fallback al dominio del email si no viene
            var headerTenantId = HttpContext.Request.Headers["X-Tenant-Id"].FirstOrDefault();
            Tenant? tenant = null;
            if (!string.IsNullOrWhiteSpace(headerTenantId) && Guid.TryParse(headerTenantId, out var tid)) {
                tenant = await _tenantService.GetTenantByIdAsync(tid);
                if (tenant == null) {
                    return UnauthorizedWithLog("Tenant inválido", reasonCode: "invalid-tenant-header", email: request.Email, tenantId: headerTenantId);
                }
                // Validar que el usuario pertenece al tenant indicado
                if (!string.Equals(user.TenantId, tenant.Id.ToString(), StringComparison.OrdinalIgnoreCase)) {
                    return UnauthorizedWithLog("Credenciales inválidas", reasonCode: "tenant-mismatch", email: request.Email, tenantId: tenant.Id.ToString());
                }
            } else {
                // Fallback: resolver por dominio de email
                tenant = await _tenantService.GetTenantByEmailDomainAsync(request.Email);
                // Obtener el tenant directamente desde la BD usando el TenantId del usuario
                if (tenant == null && Guid.TryParse(user.TenantId, out var userTenantId)) {
                    tenant = await _tenantService.GetTenantByIdAsync(userTenantId);
                }
                if (tenant == null) {
                    return UnauthorizedWithLog("No se pudo determinar el tenant para este dominio de email", reasonCode: "tenant-not-found-by-domain", email: request.Email);
                }
                // Asegurar coherencia con el usuario
                if (!string.Equals(user.TenantId, tenant.Id.ToString(), StringComparison.OrdinalIgnoreCase)) {
                    return UnauthorizedWithLog("Credenciales inválidas", reasonCode: "tenant-mismatch", email: request.Email, tenantId: tenant.Id.ToString());
                }
            }

            // 🔴 BREAKPOINT: Tenant determinado, obtener roles
            var roles = await _userManager.GetRolesAsync(user);

            // 🔴 BREAKPOINT: Roles obtenidos, generar token
            var token = GenerateJwtToken(user, tenant, roles);

            // Actualizar último login
            user.LastLoginAt = DateTime.UtcNow;
            await _userManager.UpdateAsync(user);

            var responseUser = new UserDto {
                Id = user.Id,
                Email = user.Email!,
                FirstName = user.FirstName,
                LastName = user.LastName,
                TenantId = tenant.Id.ToString(),
                TenantName = tenant.BusinessName,
                Roles = roles.ToList(),
                MustChangePassword = user.MustChangePassword
            };

            var expiresAt = DateTime.UtcNow.AddHours(8);
            // Respuesta compatible con el Front: soporta `user` y `usuario`
            return Ok(new {
                token,
                user = responseUser,
                usuario = responseUser,
                expires = expiresAt,
                ExpiresAt = expiresAt
            });
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudo iniciar sesión.");
        }
    }

    /// <summary>
    /// Cambio de contraseña del usuario autenticado. Si tenía contraseña
    /// temporal (MustChangePassword), la limpia y emite un token nuevo sin el
    /// claim de bloqueo — el token anterior queda restringido a auth hasta expirar.
    /// </summary>
    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request) {
        try {
            if (!ModelState.IsValid)
                return BadRequest(new { Error = "Datos inválidos", Details = ModelState });

            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(userId))
                return Unauthorized(new { Error = "Usuario no autenticado" });

            var user = await _userManager.FindByIdAsync(userId);
            if (user == null)
                return Unauthorized(new { Error = "Usuario no encontrado" });

            var result = await _userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
            if (!result.Succeeded) {
                return BadRequest(new {
                    Error = "No se pudo cambiar la contraseña",
                    Details = string.Join(", ", result.Errors.Select(e => e.Description))
                });
            }

            user.MustChangePassword = false;
            await _userManager.UpdateAsync(user);

            // Token nuevo sin el claim must_change_pwd para continuar la sesión
            var tenant = await _tenantService.GetTenantByIdAsync(Guid.Parse(user.TenantId!));
            if (tenant == null)
                return Ok(new { message = "Contraseña actualizada. Vuelva a iniciar sesión." });
            var roles = await _userManager.GetRolesAsync(user);
            var token = GenerateJwtToken(user, tenant, roles);
            return Ok(new { message = "Contraseña actualizada", token });
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudo cambiar la contraseña.");
        }
    }

    /// <summary>
    /// Registra un nuevo usuario
    /// </summary>
    [HttpPost("register")]
    [ProducesResponseType(typeof(RegisterResponse), 201)]
    [ProducesResponseType(400)]
    [ProducesResponseType(409)]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request) {
        try {
            if (!ModelState.IsValid) {
                return BadRequest(new { Error = "Datos inválidos", Details = ModelState });
            }

            // Determinar tenant (preferir header si viene; fallback por dominio de email)
            Tenant? tenant = null;
            var headerTenantId = HttpContext.Request.Headers["X-Tenant-Id"].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(headerTenantId) && Guid.TryParse(headerTenantId, out var tid)) {
                tenant = await _tenantService.GetTenantByIdAsync(tid);
            }
            if (tenant == null) {
                tenant = await _tenantService.GetTenantByEmailDomainAsync(request.Email);
            }
            if (tenant == null) {
                return BadRequest(new { Error = "No se pudo determinar el tenant para este dominio de email" });
            }

            // Verificar si el email ya existe dentro del tenant
            var normalizedEmail = _userManager.NormalizeEmail(request.Email);
            var existingUser = await _userManager.Users
                .IgnoreQueryFilters()
                .Where(u => u.TenantId == tenant.Id.ToString())
                .SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail);
            if (existingUser != null) {
                return Conflict(new { Error = "El email ya está registrado" });
            }

            // Crear usuario
            var user = new User {
                UserName = request.Email,
                Email = request.Email,
                FirstName = request.FirstName,
                LastName = request.LastName,
                TenantId = tenant.Id.ToString(),
                EmailConfirmed = true,
                PhoneNumber = request.PhoneNumber,
                PhoneNumberConfirmed = !string.IsNullOrEmpty(request.PhoneNumber),
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            };

            var result = await _userManager.CreateAsync(user, request.Password);
            if (!result.Succeeded) {
                return BadRequest(new {
                    Error = "Error al crear usuario",
                    Details = string.Join(", ", result.Errors.Select(e => e.Description))
                });
            }

            // Asignar rol por defecto
            await _userManager.AddToRoleAsync(user, "User");

            var response = new RegisterResponse {
                UserId = user.Id,
                Email = user.Email!,
                Message = "Usuario registrado exitosamente"
            };

            return CreatedAtAction(nameof(GetCurrentUser), new { }, response);
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudo registrar el usuario.");
        }
    }

    /// <summary>
    /// Valida si un email está disponible
    /// </summary>
    [HttpPost("validate-email")]
    [AllowAnonymous] // 2026-09-17 (H9): lo usa el registro público de login.vue (validarEmailUnico) antes de tener sesión
    [ProducesResponseType(typeof(EmailValidationResponse), 200)]
    public async Task<IActionResult> ValidateEmail([FromBody] EmailValidationRequest request) {
        try {
            // 🔴 BREAKPOINT: Inicio validación de email (tenant-scoped)
            // Resolver tenant como en login
            Tenant? tenant = null;
            var headerTenantId = HttpContext.Request.Headers["X-Tenant-Id"].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(headerTenantId) && Guid.TryParse(headerTenantId, out var tid)) {
                tenant = await _tenantService.GetTenantByIdAsync(tid);
            }
            if (tenant == null) {
                tenant = await _tenantService.GetTenantByEmailDomainAsync(request.Email);
            }
            if (tenant == null) {
                return BadRequest(new { Error = "No se pudo determinar el tenant para este dominio de email" });
            }

            // Buscar usuario ignorando filtros globales pero acotando por TenantId
            var normalizedEmail = _userManager.NormalizeEmail(request.Email);
            var user = await _userManager.Users
                .IgnoreQueryFilters()
                .Where(u => u.TenantId == tenant.Id.ToString())
                .SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail);

            var isAvailable = user == null;
            var response = new EmailValidationResponse {
                Email = request.Email,
                IsAvailable = isAvailable,
                Message = isAvailable ? "Email disponible" : "Email ya registrado"
            };
            return Ok(response);
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudo validar el correo.");
        }
    }

    /// <summary>
    /// Obtiene información del usuario actual
    /// </summary>
    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType(typeof(UserDto), 200)]
    public async Task<IActionResult> GetCurrentUser() {
        try {
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(userId)) {
                return Unauthorized(new { Error = "Usuario no autenticado" });
            }

            var user = await _userManager.FindByIdAsync(userId);
            if (user == null) {
                return NotFound(new { Error = "Usuario no encontrado" });
            }

            var tenant = await _tenantService.GetTenantByIdAsync(Guid.Parse(user.TenantId!));
            var roles = await _userManager.GetRolesAsync(user);

            var userDto = new UserDto {
                Id = user.Id,
                Email = user.Email!,
                FirstName = user.FirstName,
                LastName = user.LastName,
                TenantId = user.TenantId!,
                TenantName = tenant?.BusinessName ?? "Unknown",
                Roles = roles.ToList()
            };

            return Ok(userDto);
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudo obtener el usuario actual.");
        }
    }

    /// <summary>
    /// Cierra sesión del usuario
    /// </summary>
    [HttpPost("logout")]
    [AllowAnonymous]
    [ProducesResponseType(200)]
    public async Task<IActionResult> Logout() {
        try {
            // Log de entrada: detectar bearer y tenant header
            var corrId = Nemedi.CRM.Api.Infrastructure.Middleware.CorrelationIdMiddleware.Get(HttpContext);
            var remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();
            var authHeader = HttpContext.Request.Headers["Authorization"].FirstOrDefault();
            var hasBearer = !string.IsNullOrEmpty(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);
            var headerTenantIdIn = HttpContext.Request.Headers["X-Tenant-Id"].FirstOrDefault();
            _logger.LogInformation("AuthLogoutRequest: CorrId={CorrelationId} HasBearer={HasBearer} HeaderTenantId={HeaderTenantId} RemoteIP={RemoteIP}",
                corrId, hasBearer, headerTenantIdIn, remoteIp);

            // Si hay usuario autenticado, cerrar la sesión del esquema de cookies (si aplica)
            if (User?.Identity?.IsAuthenticated == true) {
                // Controlar el intento de SignOut por configuración
                var enableCookieSignOut = _configuration.GetValue<bool>("Auth:EnableCookieSignOut");
                if (enableCookieSignOut) {
                    // En APIs con JWT, normalmente no hay esquema de cookies registrado.
                    // Intentar cerrar sesión solo si el esquema existe; si no, omitir sin fallar.
                    try {
                        await _signInManager.SignOutAsync();
                    } catch (InvalidOperationException ex) {
                        // "No sign-out authentication handlers are registered" -> esperado cuando no hay cookies
                        _logger.LogDebug(ex, "Logout: No sign-out handlers registered; skipping cookie sign-out");
                    }
                } else {
                    _logger.LogDebug("Logout: Cookie sign-out disabled by configuration");
                }
            }
            var principal = User;
            var authenticated = principal?.Identity?.IsAuthenticated == true;
            var userId = authenticated ? principal!.FindFirstValue(ClaimTypes.NameIdentifier) : null;
            var email = authenticated ? principal!.FindFirstValue(ClaimTypes.Email) : null;
            _logger.LogInformation("AuthLogout: CorrId={CorrelationId} Authenticated={Authenticated} UserId={UserId} Email={Email} RemoteIP={RemoteIP}",
                corrId, authenticated, userId, email, remoteIp);
            return Ok(new { Message = "Sesión cerrada exitosamente", CorrelationId = corrId });
        } catch (Exception ex) {
            // Sin ex.Message en la respuesta: la excepción va al log con el código de seguimiento
            return ServerErrors.Result(this, ex, "No se pudo cerrar la sesión.");
        }
    }

    // Helper para responder 401 y registrar contexto de la causa sin exponer detalles al cliente
    private IActionResult UnauthorizedWithLog(string message, string reasonCode, string? email = null, string? tenantId = null) {
        var corrId = Nemedi.CRM.Api.Infrastructure.Middleware.CorrelationIdMiddleware.Get(HttpContext);
        var remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();
        _logger.LogWarning(
            "AuthLogin Unauthorized: Reason={Reason} Email={Email} TenantId={TenantId} CorrelationId={CorrelationId} RemoteIP={RemoteIP}",
            reasonCode, email, tenantId, corrId, remoteIp);
        return Unauthorized(new { Error = message });
    }

    private string GenerateJwtToken(User user, Tenant tenant, IList<string> roles) {
        // 🔴 BREAKPOINT: Inicio generación de token
        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id),
            new Claim(ClaimTypes.Email, user.Email!),
            new Claim(ClaimTypes.GivenName, user.FirstName),
            new Claim(ClaimTypes.Surname, user.LastName),
            new Claim("TenantId", tenant.Id.ToString()),
            new Claim("tenant_id", tenant.Id.ToString()),
            new Claim("tenant_code", tenant.Code),
            new Claim("tenant_name", tenant.BusinessName)
        };

        // 🔴 BREAKPOINT: Claims básicos agregados, agregar roles
        foreach (var role in roles) {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        // Contraseña temporal pendiente: el claim restringe la API a auth
        // (ver MustChangePasswordFilter) sin consultar la BD por request.
        if (user.MustChangePassword) {
            claims.Add(new Claim("must_change_pwd", "true"));
        }

        // 🔴 BREAKPOINT: Todos los claims agregados, crear token
        // Sin fallback: JwtKeyGuard es el único lector de Jwt:Key (Program.cs la valida al arrancar)
        var jwtKey = JwtKeyGuard.ObtenerClave(_configuration);
        var jwtIssuer = _configuration["Jwt:Issuer"] ?? "NemediCRM";
        var jwtAudience = _configuration["Jwt:Audience"] ?? "NemediCRM";

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: jwtIssuer,
            audience: jwtAudience,
            claims: claims,
            expires: DateTime.Now.AddHours(8),
            signingCredentials: creds
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

// Request/Response Models
public class LoginRequest {
    [Required]
    [EmailAddress]
    public string Email { get; set; } = null!;

    [Required]
    public string Password { get; set; } = null!;
}

public class LoginResponse {
    public string Token { get; set; } = null!;
    public UserDto User { get; set; } = null!;
    public DateTime ExpiresAt { get; set; }
}

public class RegisterRequest {
    [Required]
    [EmailAddress]
    public string Email { get; set; } = null!;

    [Required]
    public string Password { get; set; } = null!;

    [Required]
    public string FirstName { get; set; } = null!;

    [Required]
    public string LastName { get; set; } = null!;

    public string? PhoneNumber { get; set; }
}

public class RegisterResponse {
    public string UserId { get; set; } = null!;
    public string Email { get; set; } = null!;
    public string Message { get; set; } = null!;
}

public class EmailValidationRequest {
    [Required]
    [EmailAddress]
    public string Email { get; set; } = null!;
}

public class EmailValidationResponse {
    public string Email { get; set; } = null!;
    public bool IsAvailable { get; set; }
    public string Message { get; set; } = null!;
}

public class UserDto {
    public string Id { get; set; } = null!;
    public string Email { get; set; } = null!;
    public string FirstName { get; set; } = null!;
    public string LastName { get; set; } = null!;
    public string TenantId { get; set; } = null!;
    public string TenantName { get; set; } = null!;
    public List<string> Roles { get; set; } = null!;
    public bool MustChangePassword { get; set; }
}

public class ChangePasswordRequest {
    [Required]
    public string CurrentPassword { get; set; } = null!;

    [Required]
    [MinLength(8)]
    public string NewPassword { get; set; } = null!;
}