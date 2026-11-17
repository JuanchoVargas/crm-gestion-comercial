using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using System.Security.Claims;

namespace Nemedi.CRM.Domain.Services;

public interface ITenantManagementService {
    Task<Tenant> CreateTenantAsync(Tenant tenant, string createdBy);
    Task<Tenant?> GetTenantByIdAsync(Guid tenantId);
    Task<Tenant?> GetTenantByCodeAsync(string code);
    Task<Tenant?> GetTenantByIdentificationAsync(string identificationNumber);
    Task<Tenant?> GetTenantByEmailDomainAsync(string email);
    Task<IEnumerable<Tenant>> GetAllTenantsAsync();
    Task<IEnumerable<Tenant>> GetAllTenantsWithUsersAsync();
    Task<IEnumerable<Tenant>> GetActiveTenantsAsync();
    Task UpdateTenantAsync(Tenant tenant, string updatedBy);
    Task DeactivateTenantAsync(Guid tenantId, string deactivatedBy);
    Task ReactivateTenantAsync(Guid tenantId, string reactivatedBy);
    Task DeleteTenantAsync(Guid tenantId, string deletedBy);
    Task<bool> IsTenantCodeUniqueAsync(string code, Guid? excludeTenantId = null);
    Task<bool> IsIdentificationUniqueAsync(string identificationNumber, Guid? excludeTenantId = null);
    Task<Tenant> GetOrCreateDefaultTenantAsync();
}

/// <summary>
/// Conflicto de negocio al crear o editar un tenant (código o identificación repetidos). El
/// controller responde 409 con este texto; cualquier otra InvalidOperationException (las de EF,
/// por ejemplo) es un error del servidor y no se le muestra al cliente (oct 2026).
/// </summary>
public class TenantConflictException : InvalidOperationException {
    public TenantConflictException(string message) : base(message) { }
}

public class TenantManagementService : ITenantManagementService {
    private readonly ApplicationDbContext _context;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public TenantManagementService(ApplicationDbContext context, IHttpContextAccessor httpContextAccessor) {
        _context = context;
        _httpContextAccessor = httpContextAccessor;
    }

    private string? GetCurrentUserRole() {
        return _httpContextAccessor.HttpContext?.User.FindFirst(ClaimTypes.Role)?.Value;
    }

    private Guid? GetCurrentUserTenantId() {
        var tenantIdClaim = _httpContextAccessor.HttpContext?.User.FindFirst("TenantId")?.Value;
        return Guid.TryParse(tenantIdClaim, out var tenantId) ? tenantId : null;
    }

    private bool IsSuperAdmin() {
        var role = GetCurrentUserRole();
        return role == "SuperAdmin";
    }

    private IQueryable<Tenant> ApplyTenantFilter(IQueryable<Tenant> query) {
        // Permitir consultas anónimas (p.ej. durante login/registro) para resolución de tenant
        var httpContext = _httpContextAccessor.HttpContext;
        if (httpContext == null || httpContext.User?.Identity?.IsAuthenticated != true) {
            return query;
        }

        if (IsSuperAdmin()) {
            // SuperAdmin puede ver todos los tenants
            return query;
        }

        var userTenantId = GetCurrentUserTenantId();
        if (userTenantId.HasValue) {
            // Admin normal solo puede ver su propio tenant
            return query.Where(t => t.Id == userTenantId.Value);
        }

        // Si no hay tenant asignado, no filtrar adicionalmente
        return query;
    }

    public async Task<Tenant> CreateTenantAsync(Tenant tenant, string createdBy) {
        // Validaciones
        if (!await IsTenantCodeUniqueAsync(tenant.Code)) {
            throw new TenantConflictException("El código del tenant ya existe");
        }

        if (!await IsIdentificationUniqueAsync(tenant.IdentificationNumber)) {
            throw new TenantConflictException("El número de identificación ya existe");
        }

        tenant.CreatedBy = createdBy;
        tenant.CreatedAt = DateTime.UtcNow;

        _context.Tenants.Add(tenant);
        await _context.SaveChangesAsync();

        return tenant;
    }

    public async Task<Tenant?> GetTenantByIdAsync(Guid tenantId) {
        var query = _context.Tenants
            .Where(t => t.Id == tenantId);

        query = ApplyTenantFilter(query);

        return await query.FirstOrDefaultAsync();
    }

    public async Task<Tenant?> GetTenantByCodeAsync(string code) {
        var query = _context.Tenants
            .Where(t => t.Code == code);

        query = ApplyTenantFilter(query);

        return await query.FirstOrDefaultAsync();
    }

    public async Task<Tenant?> GetTenantByIdentificationAsync(string identificationNumber) {
        var query = _context.Tenants
            .Where(t => t.IdentificationNumber == identificationNumber);

        query = ApplyTenantFilter(query);

        return await query.FirstOrDefaultAsync();
    }

    public async Task<IEnumerable<Tenant>> GetAllTenantsAsync() {
        var query = _context.Tenants.AsQueryable();
        query = ApplyTenantFilter(query);

        return await query
            .OrderBy(t => t.BusinessName)
            .ToListAsync();
    }

    public async Task<IEnumerable<Tenant>> GetAllTenantsWithUsersAsync() {
        var query = _context.Tenants.AsQueryable();
        query = ApplyTenantFilter(query);

        var tenants = await query
            .OrderBy(t => t.BusinessName)
            .ToListAsync();

        // Populate Users in-memory since Tenant.Users nav is ignored in the EF model
        var tenantIds = tenants.Select(t => t.Id.ToString()).ToList();
        var users = await _context.Users
            .Where(u => tenantIds.Contains(u.TenantId))
            .AsNoTracking()
            .ToListAsync();

        foreach (var t in tenants) {
            t.Users = users.Where(u => u.TenantId == t.Id.ToString()).ToList();
        }

        return tenants;
    }

    public async Task<IEnumerable<Tenant>> GetActiveTenantsAsync() {
        var query = _context.Tenants
            .Where(t => t.IsActive && t.Status == TenantStatus.Active);

        query = ApplyTenantFilter(query);

        return await query
            .OrderBy(t => t.BusinessName)
            .ToListAsync();
    }

    public async Task UpdateTenantAsync(Tenant tenant, string updatedBy) {
        var existingTenant = await _context.Tenants.FindAsync(tenant.Id);
        if (existingTenant == null) {
            throw new KeyNotFoundException("Tenant no encontrado");
        }

        // Validar unicidad si cambió el código
        if (existingTenant.Code != tenant.Code && !await IsTenantCodeUniqueAsync(tenant.Code, tenant.Id)) {
            throw new TenantConflictException("El código del tenant ya existe");
        }

        // Validar unicidad si cambió la identificación
        if (existingTenant.IdentificationNumber != tenant.IdentificationNumber &&
            !await IsIdentificationUniqueAsync(tenant.IdentificationNumber, tenant.Id)) {
            throw new TenantConflictException("El número de identificación ya existe");
        }

        tenant.UpdatedBy = updatedBy;
        tenant.UpdatedAt = DateTime.UtcNow;

        _context.Entry(existingTenant).CurrentValues.SetValues(tenant);
        await _context.SaveChangesAsync();
    }

    public async Task DeactivateTenantAsync(Guid tenantId, string deactivatedBy) {
        var tenant = await _context.Tenants.FindAsync(tenantId);
        if (tenant == null) {
            throw new KeyNotFoundException("Tenant no encontrado");
        }

        tenant.IsActive = false;
        tenant.Status = TenantStatus.Inactive;
        tenant.DeactivatedAt = DateTime.UtcNow;
        tenant.DeactivatedBy = deactivatedBy;

        await _context.SaveChangesAsync();
    }

    public async Task ReactivateTenantAsync(Guid tenantId, string reactivatedBy) {
        var tenant = await _context.Tenants.FindAsync(tenantId);
        if (tenant == null) {
            throw new KeyNotFoundException("Tenant no encontrado");
        }

        tenant.IsActive = true;
        tenant.Status = TenantStatus.Active;
        tenant.DeactivatedAt = null;
        tenant.DeactivatedBy = null;
        tenant.UpdatedBy = reactivatedBy;
        tenant.UpdatedAt = DateTime.UtcNow;

        await _context.SaveChangesAsync();
    }

    public async Task DeleteTenantAsync(Guid tenantId, string deletedBy) {
        var tenant = await _context.Tenants.FindAsync(tenantId);
        if (tenant == null) {
            throw new KeyNotFoundException("Tenant no encontrado");
        }

        // Soft delete
        tenant.Status = TenantStatus.Deleted;
        tenant.IsActive = false;
        tenant.DeactivatedAt = DateTime.UtcNow;
        tenant.DeactivatedBy = deletedBy;

        await _context.SaveChangesAsync();
    }

    public async Task<bool> IsTenantCodeUniqueAsync(string code, Guid? excludeTenantId = null) {
        var query = _context.Tenants.Where(t => t.Code == code);
        if (excludeTenantId.HasValue) {
            query = query.Where(t => t.Id != excludeTenantId.Value);
        }
        return !await query.AnyAsync();
    }

    public async Task<bool> IsIdentificationUniqueAsync(string identificationNumber, Guid? excludeTenantId = null) {
        var query = _context.Tenants.Where(t => t.IdentificationNumber == identificationNumber);
        if (excludeTenantId.HasValue) {
            query = query.Where(t => t.Id != excludeTenantId.Value);
        }
        return !await query.AnyAsync();
    }

    public async Task<Tenant> GetOrCreateDefaultTenantAsync() {
        var defaultTenant = await _context.Tenants.FirstOrDefaultAsync(t => t.Code == "NEMEDI");
        if (defaultTenant != null) {
            return defaultTenant;
        }

        // Crear tenant por defecto (NEMEDI NETWORKS S.A.S.) - Usando datos de seeding
        var tenant = new Tenant {
            Id = Guid.Parse("550e8400-e29b-41d4-a716-446655440000"),
            Code = "NEMEDI",
            BusinessName = "NEMEDI NETWORKS S.A.S.",
            CommercialName = "NEMEDI NETWORKS",
            PersonType = PersonType.Juridica,
            IdentificationType = IdentificationType.NIT,
            IdentificationNumber = "999000001",
            VerificationDigit = "8",
            LegalRepresentativeName = "Administrador Demo",
            LegalRepresentativeId = "1000000001",
            LegalRepresentativeEmail = "admin@example.com",
            LegalRepresentativePhone = "+57 601 000 0000",
            TaxRegime = "Común",
            IsTaxPayer = true,
            TaxAddress = "Dirección Demo 1",
            TaxCity = "Bogotá",
            TaxDepartment = "Cundinamarca",
            ContactName = "Administrador Demo",
            ContactEmail = "admin@example.com",
            ContactPhone = "+57 601 000 0000",
            ContactMobile = "+57 601 000 0000",
            Website = "https://www.example.com",
            Address = "Dirección Demo 1",
            AddressComplement = "Oficina Demo",
            City = "Bogotá",
            Department = "Cundinamarca",
            Country = "Colombia",
            PostalCode = "000000",
            BankName = "Banco Demo",
            BankAccountNumber = "000-000000-1",
            BankAccountType = "Corriente",
            PaymentTerms = "30 días",
            TimeZone = "America/Bogota",
            Language = "es",
            Currency = "COP",
            MaxUsers = 50,
            IsActive = true,
            Status = TenantStatus.Active,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "System"
        };

        _context.Tenants.Add(tenant);
        await _context.SaveChangesAsync();

        // Crear usuario, roles y suscripción para NEMEDI
        await CreateNemediUserRolesAndSubscriptionAsync(tenant.Id);

        // Crear tenant DEMO si no existe
        await CreateDemoTenantIfNotExistsAsync();

        return tenant;
    }

    private async Task CreateNemediUserRolesAndSubscriptionAsync(Guid tenantId) {
        // Crear usuario para NEMEDI
        var nemediUser = new User {
            Id = "550e8400-e29b-41d4-a716-446655440001",
            TenantId = tenantId.ToString(),
            FirstName = "Admin",
            LastName = "Demo",
            UserName = "admin@example.com",
            Email = "admin@example.com",
            EmailConfirmed = true,
            PhoneNumber = "+57 601 000 0000",
            PhoneNumberConfirmed = true,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        _context.Users.Add(nemediUser);
        await _context.SaveChangesAsync();

        // Roles globales: no crear roles por tenant

        // Crear suscripción para NEMEDI (sin expiración)
        var subscription = new Subscription {
            Id = Guid.Parse("550e8400-e29b-41d4-a716-446655440009"),
            TenantId = tenantId.ToString(),
            PlanName = "Enterprise Provider",
            Status = SubscriptionStatus.Active,
            StartDate = DateTime.UtcNow,
            EndDate = DateTime.UtcNow.AddYears(100), // Nunca expira
            Price = 0,
            Currency = "COP",
            MaxUsers = 100,
            IsTrial = false,
            CreatedAt = DateTime.UtcNow
        };

        _context.Subscriptions.Add(subscription);
        await _context.SaveChangesAsync();
    }

    private async Task CreateDemoTenantIfNotExistsAsync() {
        var demoTenant = await _context.Tenants.FirstOrDefaultAsync(t => t.Code == "DEMO");
        if (demoTenant != null) {
            return; // Ya existe
        }

        // Crear tenant COMERCIAL DEMO S.A.S.
        var tenant = new Tenant {
            Id = Guid.Parse("550e8400-e29b-41d4-a716-446655440005"),
            Code = "DEMO",
            BusinessName = "COMERCIAL DEMO S.A.S.",
            CommercialName = "COMERCIAL DEMO",
            PersonType = PersonType.Juridica,
            IdentificationType = IdentificationType.NIT,
            IdentificationNumber = "999000002",
            VerificationDigit = "7",
            LegalRepresentativeName = "Usuario Demo",
            LegalRepresentativeId = "1000000002",
            LegalRepresentativeEmail = "admin@demo.example.com",
            LegalRepresentativePhone = "+57 601 000 0001",
            TaxRegime = "Común",
            IsTaxPayer = true,
            TaxAddress = "Dirección Demo 2",
            TaxCity = "Medellín",
            TaxDepartment = "Antioquia",
            ContactName = "Usuario Demo",
            ContactEmail = "admin@demo.example.com",
            ContactPhone = "+57 601 000 0001",
            ContactMobile = "+57 601 000 0001",
            Website = "https://www.example.com",
            Address = "Dirección Demo 2",
            AddressComplement = "Oficina Demo",
            City = "Medellín",
            Department = "Antioquia",
            Country = "Colombia",
            PostalCode = "000000",
            BankName = "Banco Demo",
            BankAccountNumber = "000-000000-2",
            BankAccountType = "Corriente",
            PaymentTerms = "15 días",
            TimeZone = "America/Bogota",
            Language = "es",
            Currency = "COP",
            MaxUsers = 25,
            IsActive = true,
            Status = TenantStatus.Active,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "System"
        };

        _context.Tenants.Add(tenant);
        await _context.SaveChangesAsync();

        // Crear usuario para DEMO
        var demoUser = new User {
            Id = "550e8400-e29b-41d4-a716-446655440006",
            TenantId = tenant.Id.ToString(),
            FirstName = "Usuario",
            LastName = "Demo",
            UserName = "admin@demo.example.com",
            Email = "admin@demo.example.com",
            EmailConfirmed = true,
            PhoneNumber = "+57 601 000 0001",
            PhoneNumberConfirmed = true,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        _context.Users.Add(demoUser);
        await _context.SaveChangesAsync();

        // Roles globales: no crear roles por tenant

        // Crear suscripción para DEMO
        var subscription = new Subscription {
            Id = Guid.Parse("550e8400-e29b-41d4-a716-446655440010"),
            TenantId = tenant.Id.ToString(),
            PlanName = "Professional",
            Status = SubscriptionStatus.Active,
            StartDate = DateTime.UtcNow,
            EndDate = DateTime.UtcNow.AddYears(1),
            Price = 100000, // Precio anual en COP
            Currency = "COP",
            MaxUsers = 25,
            IsTrial = true,
            CreatedAt = DateTime.UtcNow
        };

        _context.Subscriptions.Add(subscription);
        await _context.SaveChangesAsync();
    }

    public async Task<Tenant?> GetTenantByEmailDomainAsync(string email) {
        if (string.IsNullOrEmpty(email) || !email.Contains("@")) {
            return null;
        }

        var domain = email.Split('@')[1].ToLower();

        string tenantCode;
        switch (domain) {
            case "example.com":
                tenantCode = "NEMEDI";
                break;
            case "demo.example.com":
                tenantCode = "DEMO";
                break;
            default:
                // Para dominios no reconocidos, intentar buscar por dominio personalizado
                // o devolver null para indicar que no se puede determinar el tenant
                return null;
        }

        return await GetTenantByCodeAsync(tenantCode);
    }
}