using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using System.ComponentModel.DataAnnotations;
using DevExtreme.AspNet.Data;
using DevExtreme.AspNet.Data.ResponseModel;
using Nemedi.CRM.Api.Infrastructure;

namespace Nemedi.CRM.Api.Controllers;

[ApiController]
// Prefijo literal "api/": en producción IIS monta la app en /api y la regla
// AdminApiPrefix reescribe api/v1/admin/* -> api/api/v1/admin/*. Con la ruta
// vieja ("v1/admin/...") esa reescritura dejaba a este controller en 404.
[Route("api/v1/admin/[controller]")]
[Authorize(Policy = "AdminOnly")] // Permite tanto Admin como SuperAdmin
public class TenantsController : ControllerBase {
    private readonly ITenantManagementService _tenantService;

    public TenantsController(ITenantManagementService tenantService) {
        _tenantService = tenantService;
    }

    // DevExtreme DataSource endpoint
    [HttpPost("dx")]
    public async Task<IActionResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions, [FromQuery] bool? activeOnly = null, [FromQuery] string? search = null) {
        // Servicio expone métodos ya filtrados por tenant según política interna; aquí aplicamos filtros adicionales.
        var all = await _tenantService.GetAllTenantsAsync();
        var query = all.AsQueryable();
        if (activeOnly == true) query = query.Where(t => t.IsActive);
        if (!string.IsNullOrWhiteSpace(search)) {
            var s = search.ToLower();
            query = query.Where(t =>
                (t.BusinessName != null && t.BusinessName.ToLower().Contains(s)) ||
                (t.CommercialName != null && t.CommercialName.ToLower().Contains(s)) ||
                (t.Code != null && t.Code.ToLower().Contains(s)) ||
                (t.IdentificationNumber != null && t.IdentificationNumber.ToLower().Contains(s))
            );
        }
        // Proyección previa
        var projected = query.Select(t => new {
            id = t.Id,
            code = t.Code,
            businessName = t.BusinessName,
            commercialName = t.CommercialName,
            identificationNumber = t.IdentificationNumber,
            city = t.City,
            country = t.Country,
            isActive = t.IsActive,
            status = t.Status.ToString(),
            maxUsers = t.MaxUsers
        });
        loadOptions.RequireTotalCount = true;
        // 'projected' is an IQueryable over an in-memory EnumerableQuery (from GetAllTenantsAsync())
        // DevExtreme async loader requires a LINQ provider that supports async; when we only have
        // IEnumerable we must use the synchronous loader to avoid NotSupportedException.
        var result = DataSourceLoader.Load(projected, loadOptions);
        return Ok(result);
    }

    /// <summary>
    /// Obtiene todos los tenants con sus usuarios asociados
    /// </summary>
    [HttpGet("with-users")]
    [ProducesResponseType(typeof(IEnumerable<TenantWithUsersDto>), 200)]
    public async Task<IActionResult> GetTenantsWithUsers() {
        try {
            // Relajar filtros de tenant: ITenantManagementService ya permite consultas anónimas/tenantless para lectura
            var tenants = await _tenantService.GetAllTenantsWithUsersAsync();
            var result = tenants.Select(t => new TenantWithUsersDto {
                Id = t.Id,
                Code = t.Code,
                BusinessName = t.BusinessName,
                IsActive = t.IsActive,
                Status = t.Status.ToString(),
                Users = (t.Users ?? new List<User>()).Select(u => new TenantUserDto {
                    Id = u.Id,
                    Email = u.Email ?? string.Empty,
                    FirstName = u.FirstName,
                    LastName = u.LastName,
                    IsActive = u.IsActive
                }).ToList()
            });
            return Ok(result);
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudieron obtener los tenants con sus usuarios.");
        }
    }

    /// <summary>
    /// Obtiene todos los tenants
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<Tenant>), 200)]
    public async Task<IActionResult> GetTenants() {
        try {
            var tenants = await _tenantService.GetAllTenantsAsync();
            return Ok(tenants);
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudieron obtener los tenants.");
        }
    }

    /// <summary>
    /// Obtiene todos los tenants activos
    /// </summary>
    [HttpGet("active")]
    [ProducesResponseType(typeof(IEnumerable<Tenant>), 200)]
    public async Task<IActionResult> GetActiveTenants() {
        try {
            var tenants = await _tenantService.GetActiveTenantsAsync();
            return Ok(tenants);
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudieron obtener los tenants activos.");
        }
    }

    /// <summary>
    /// Obtiene un tenant por ID
    /// </summary>
    [HttpGet("{id}")]
    [ProducesResponseType(typeof(Tenant), 200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> GetTenant(Guid id) {
        try {
            var tenant = await _tenantService.GetTenantByIdAsync(id);
            if (tenant == null) {
                return NotFound(new { Error = "Tenant no encontrado", TenantId = id });
            }
            return Ok(tenant);
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudo obtener el tenant.");
        }
    }

    /// <summary>
    /// Obtiene un tenant por código
    /// </summary>
    [HttpGet("by-code/{code}")]
    [ProducesResponseType(typeof(Tenant), 200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> GetTenantByCode(string code) {
        try {
            var tenant = await _tenantService.GetTenantByCodeAsync(code);
            if (tenant == null) {
                return NotFound(new { Error = "Tenant no encontrado", Code = code });
            }
            return Ok(tenant);
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudo obtener el tenant.");
        }
    }

    /// <summary>
    /// Obtiene un tenant por número de identificación
    /// </summary>
    [HttpGet("by-identification/{identification}")]
    [ProducesResponseType(typeof(Tenant), 200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> GetTenantByIdentification(string identification) {
        try {
            var tenant = await _tenantService.GetTenantByIdentificationAsync(identification);
            if (tenant == null) {
                return NotFound(new { Error = "Tenant no encontrado", Identification = identification });
            }
            return Ok(tenant);
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudo obtener el tenant.");
        }
    }

    /// <summary>
    /// Crea un nuevo tenant
    /// </summary>
    [HttpPost]
    [Authorize(Policy = "SuperAdminOnly")]
    [ProducesResponseType(typeof(Tenant), 201)]
    [ProducesResponseType(400)]
    [ProducesResponseType(409)]
    public async Task<IActionResult> CreateTenant([FromBody] CreateTenantRequest request) {
        try {
            if (!ModelState.IsValid) {
                return BadRequest(new { Error = "Datos inválidos", Details = ModelState });
            }

            var tenant = MapToTenant(request);
            var createdTenant = await _tenantService.CreateTenantAsync(tenant, User.Identity?.Name ?? "SYSTEM");
            return CreatedAtAction(nameof(GetTenant), new { id = createdTenant.Id }, createdTenant);
        } catch (TenantConflictException ex) {
            return Conflict(new { Error = "Conflicto de datos", Details = ex.Message });
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudo crear el tenant.");
        }
    }

    /// <summary>
    /// Actualiza un tenant existente
    /// </summary>
    [HttpPut("{id}")]
    [Authorize(Policy = "SuperAdminOnly")]
    [ProducesResponseType(typeof(Tenant), 200)]
    [ProducesResponseType(400)]
    [ProducesResponseType(404)]
    [ProducesResponseType(409)]
    public async Task<IActionResult> UpdateTenant(Guid id, [FromBody] UpdateTenantRequest request) {
        try {
            if (!ModelState.IsValid) {
                return BadRequest(new { Error = "Datos inválidos", Details = ModelState });
            }

            var tenant = await _tenantService.GetTenantByIdAsync(id);
            if (tenant == null) {
                return NotFound(new { Error = "Tenant no encontrado", TenantId = id });
            }

            UpdateTenantFromRequest(tenant, request);
            await _tenantService.UpdateTenantAsync(tenant, User.Identity?.Name ?? "SYSTEM");
            return Ok(tenant);
        } catch (TenantConflictException ex) {
            return Conflict(new { Error = "Conflicto de datos", Details = ex.Message });
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudo actualizar el tenant.");
        }
    }

    /// <summary>
    /// Desactiva un tenant
    /// </summary>
    [HttpPost("{id}/deactivate")]
    [Authorize(Policy = "SuperAdminOnly")]
    [ProducesResponseType(200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> DeactivateTenant(Guid id) {
        try {
            await _tenantService.DeactivateTenantAsync(id, User.Identity?.Name ?? "SYSTEM");
            return Ok(new { Message = "Tenant desactivado exitosamente", TenantId = id });
        } catch (KeyNotFoundException) {
            return NotFound(new { Error = "Tenant no encontrado", TenantId = id });
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudo desactivar el tenant.");
        }
    }

    /// <summary>
    /// Reactiva un tenant
    /// </summary>
    [HttpPost("{id}/activate")]
    [Authorize(Policy = "SuperAdminOnly")]
    [ProducesResponseType(200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> ReactivateTenant(Guid id) {
        try {
            await _tenantService.ReactivateTenantAsync(id, User.Identity?.Name ?? "SYSTEM");
            return Ok(new { Message = "Tenant reactivado exitosamente", TenantId = id });
        } catch (KeyNotFoundException) {
            return NotFound(new { Error = "Tenant no encontrado", TenantId = id });
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudo reactivar el tenant.");
        }
    }

    /// <summary>
    /// Elimina un tenant (soft delete)
    /// </summary>
    [HttpDelete("{id}")]
    [Authorize(Policy = "SuperAdminOnly")]
    [ProducesResponseType(200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> DeleteTenant(Guid id) {
        try {
            await _tenantService.DeleteTenantAsync(id, User.Identity?.Name ?? "SYSTEM");
            return Ok(new { Message = "Tenant eliminado exitosamente", TenantId = id });
        } catch (KeyNotFoundException) {
            return NotFound(new { Error = "Tenant no encontrado", TenantId = id });
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudo eliminar el tenant.");
        }
    }

    /// <summary>
    /// Verifica unicidad del código de tenant
    /// </summary>
    [HttpGet("validate-code")]
    [ProducesResponseType(typeof(bool), 200)]
    public async Task<IActionResult> ValidateTenantCode([FromQuery] string code, [FromQuery] Guid? excludeId = null) {
        try {
            var isUnique = await _tenantService.IsTenantCodeUniqueAsync(code, excludeId);
            return Ok(new { IsUnique = isUnique, Code = code });
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudo validar el código.");
        }
    }

    /// <summary>
    /// Verifica unicidad del número de identificación
    /// </summary>
    [HttpGet("validate-identification")]
    [ProducesResponseType(typeof(bool), 200)]
    public async Task<IActionResult> ValidateIdentification([FromQuery] string identification, [FromQuery] Guid? excludeId = null) {
        try {
            var isUnique = await _tenantService.IsIdentificationUniqueAsync(identification, excludeId);
            return Ok(new { IsUnique = isUnique, Identification = identification });
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudo validar la identificación.");
        }
    }

    /// <summary>
    /// Asegura que existe el tenant por defecto (NEMEDI NETWORKS S.A.S.)
    /// </summary>
    [HttpPost("ensure-default")]
    [ProducesResponseType(typeof(Tenant), 200)]
    public async Task<IActionResult> EnsureDefaultTenant() {
        try {
            var defaultTenant = await _tenantService.GetOrCreateDefaultTenantAsync();
            return Ok(new { Message = "Tenant predeterminado verificado/creado", Tenant = defaultTenant });
        } catch (Exception ex) {
            return ServerErrors.Result(this, ex, "No se pudo verificar el tenant predeterminado.");
        }
    }

    private Tenant MapToTenant(CreateTenantRequest request) {
        return new Tenant {
            Code = request.Code,
            BusinessName = request.BusinessName,
            CommercialName = request.CommercialName ?? string.Empty,
            PersonType = request.PersonType,
            IdentificationType = request.IdentificationType,
            IdentificationNumber = request.IdentificationNumber,
            VerificationDigit = request.VerificationDigit ?? string.Empty,
            LegalRepresentativeName = request.LegalRepresentativeName ?? string.Empty,
            LegalRepresentativeId = request.LegalRepresentativeId ?? string.Empty,
            LegalRepresentativeEmail = request.LegalRepresentativeEmail ?? string.Empty,
            LegalRepresentativePhone = request.LegalRepresentativePhone ?? string.Empty,
            TaxRegime = request.TaxRegime ?? string.Empty,
            IsTaxPayer = request.IsTaxPayer,
            TaxAddress = request.TaxAddress ?? string.Empty,
            TaxCity = request.TaxCity ?? string.Empty,
            TaxDepartment = request.TaxDepartment ?? string.Empty,
            ContactName = request.ContactName ?? string.Empty,
            ContactEmail = request.ContactEmail ?? string.Empty,
            ContactPhone = request.ContactPhone ?? string.Empty,
            Address = request.Address ?? string.Empty,
            City = request.City ?? string.Empty,
            Department = request.Department ?? string.Empty,
            Country = request.Country ?? "Colombia",
            TimeZone = request.TimeZone ?? "SA Pacific Standard Time",
            Language = request.Language ?? "es-CO",
            Currency = request.Currency ?? "COP",
            MaxUsers = request.MaxUsers,
            IsActive = true,
            Status = TenantStatus.Active
        };
    }

    private void UpdateTenantFromRequest(Tenant tenant, UpdateTenantRequest request) {
        tenant.BusinessName = request.BusinessName;
        tenant.CommercialName = request.CommercialName ?? string.Empty;
        tenant.PersonType = request.PersonType;
        tenant.IdentificationType = request.IdentificationType;
        tenant.IdentificationNumber = request.IdentificationNumber;
        tenant.VerificationDigit = request.VerificationDigit ?? string.Empty;
        tenant.LegalRepresentativeName = request.LegalRepresentativeName ?? string.Empty;
        tenant.LegalRepresentativeId = request.LegalRepresentativeId ?? string.Empty;
        tenant.LegalRepresentativeEmail = request.LegalRepresentativeEmail ?? string.Empty;
        tenant.LegalRepresentativePhone = request.LegalRepresentativePhone ?? string.Empty;
        tenant.TaxRegime = request.TaxRegime ?? string.Empty;
        tenant.IsTaxPayer = request.IsTaxPayer;
        tenant.TaxAddress = request.TaxAddress ?? string.Empty;
        tenant.TaxCity = request.TaxCity ?? string.Empty;
        tenant.TaxDepartment = request.TaxDepartment ?? string.Empty;
        tenant.ContactName = request.ContactName ?? string.Empty;
        tenant.ContactEmail = request.ContactEmail ?? string.Empty;
        tenant.ContactPhone = request.ContactPhone ?? string.Empty;
        tenant.Address = request.Address ?? string.Empty;
        tenant.City = request.City ?? string.Empty;
        tenant.Department = request.Department ?? string.Empty;
        tenant.Country = request.Country ?? "Colombia";
        tenant.TimeZone = request.TimeZone ?? "SA Pacific Standard Time";
        tenant.Language = request.Language ?? "es-CO";
        tenant.Currency = request.Currency ?? "COP";
        tenant.MaxUsers = request.MaxUsers;
    }
}

// Request models para validación
public class CreateTenantRequest {
    [Required(ErrorMessage = "El código es obligatorio")]
    [StringLength(20, MinimumLength = 2, ErrorMessage = "El código debe tener entre 2 y 20 caracteres")]
    public string Code { get; set; } = string.Empty;

    [Required(ErrorMessage = "La razón social es obligatoria")]
    [StringLength(200, ErrorMessage = "La razón social no puede exceder 200 caracteres")]
    public string BusinessName { get; set; } = string.Empty;

    [StringLength(200, ErrorMessage = "El nombre comercial no puede exceder 200 caracteres")]
    public string? CommercialName { get; set; }

    [Required(ErrorMessage = "El tipo de persona es obligatorio")]
    public PersonType PersonType { get; set; }

    [Required(ErrorMessage = "El tipo de identificación es obligatorio")]
    public IdentificationType IdentificationType { get; set; }

    [Required(ErrorMessage = "El número de identificación es obligatorio")]
    [StringLength(20, ErrorMessage = "El número de identificación no puede exceder 20 caracteres")]
    public string IdentificationNumber { get; set; } = string.Empty;

    [StringLength(1, ErrorMessage = "El dígito de verificación debe ser un carácter")]
    public string? VerificationDigit { get; set; }

    [StringLength(200, ErrorMessage = "El nombre del representante legal no puede exceder 200 caracteres")]
    public string? LegalRepresentativeName { get; set; }

    [StringLength(20, ErrorMessage = "La identificación del representante legal no puede exceder 20 caracteres")]
    public string? LegalRepresentativeId { get; set; }

    [EmailAddress(ErrorMessage = "El email del representante legal no es válido")]
    public string? LegalRepresentativeEmail { get; set; }

    [Phone(ErrorMessage = "El teléfono del representante legal no es válido")]
    public string? LegalRepresentativePhone { get; set; }

    [StringLength(50, ErrorMessage = "El régimen tributario no puede exceder 50 caracteres")]
    public string? TaxRegime { get; set; }

    public bool IsTaxPayer { get; set; } = true;

    [StringLength(300, ErrorMessage = "La dirección fiscal no puede exceder 300 caracteres")]
    public string? TaxAddress { get; set; }

    [StringLength(100, ErrorMessage = "La ciudad fiscal no puede exceder 100 caracteres")]
    public string? TaxCity { get; set; }

    [StringLength(100, ErrorMessage = "El departamento fiscal no puede exceder 100 caracteres")]
    public string? TaxDepartment { get; set; }

    [StringLength(200, ErrorMessage = "El nombre de contacto no puede exceder 200 caracteres")]
    public string? ContactName { get; set; }

    [EmailAddress(ErrorMessage = "El email de contacto no es válido")]
    public string? ContactEmail { get; set; }

    [Phone(ErrorMessage = "El teléfono de contacto no es válido")]
    public string? ContactPhone { get; set; }

    [StringLength(300, ErrorMessage = "La dirección no puede exceder 300 caracteres")]
    public string? Address { get; set; }

    [StringLength(100, ErrorMessage = "La ciudad no puede exceder 100 caracteres")]
    public string? City { get; set; }

    [StringLength(100, ErrorMessage = "El departamento no puede exceder 100 caracteres")]
    public string? Department { get; set; }

    [StringLength(100, ErrorMessage = "El país no puede exceder 100 caracteres")]
    public string? Country { get; set; } = "Colombia";

    [StringLength(100, ErrorMessage = "La zona horaria no puede exceder 100 caracteres")]
    public string? TimeZone { get; set; } = "SA Pacific Standard Time";

    [StringLength(10, ErrorMessage = "El idioma no puede exceder 10 caracteres")]
    public string? Language { get; set; } = "es-CO";

    [StringLength(3, ErrorMessage = "La moneda debe ser de 3 caracteres")]
    public string? Currency { get; set; } = "COP";

    [Range(1, 10000, ErrorMessage = "El máximo de usuarios debe estar entre 1 y 10000")]
    public int MaxUsers { get; set; } = 50;
}

public class UpdateTenantRequest : CreateTenantRequest {
    // Hereda todas las propiedades de CreateTenantRequest
    // Se puede agregar propiedades adicionales específicas de actualización si es necesario
}

// Dtos para consulta con usuarios
public class TenantWithUsersDto {
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string BusinessName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public string Status { get; set; } = string.Empty;
    public List<TenantUserDto> Users { get; set; } = new();
}

public class TenantUserDto {
    public string Id { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
}