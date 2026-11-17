using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Domain.Entities;
using System.Security.Claims;
using DevExtreme.AspNet.Data;

using Nemedi.CRM.Api.Infrastructure;

namespace Nemedi.CRM.Api.Controllers.Admin;

/// <summary>
/// Admin controller para gestionar Grupos de Producto (Product Groups).
/// Endpoints de CRUD, busqueda y DX (DataExtreme para DataGrid).
/// </summary>
[ApiController]
[Route("api/v1/admin/product-groups")]
[Authorize(Policy = "AdminOnly")]
public class ProductGroupsController : ControllerBase {
    private readonly ApplicationDbContext _db;
    private readonly ILogger<ProductGroupsController> _logger;

    public ProductGroupsController(ApplicationDbContext db, ILogger<ProductGroupsController> logger) {
        _db = db;
        _logger = logger;
    }

    /// <summary>
    /// DevExtreme DataGrid load endpoint con paginacion, busqueda y filtros.
    /// </summary>
    [HttpPost("dx")]
    public async Task<IActionResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions, [FromQuery] bool? activeOnly = null, [FromQuery] string? search = null) {
        var isSuperAdmin = User.IsInRole("SuperAdmin") || User.Claims.Any(c => c.Type == ClaimTypes.Role && c.Value == "SuperAdmin");
        var query = isSuperAdmin
            ? _db.ProductGroups.IgnoreQueryFilters().Where(g => !g.IsDeleted)
            : _db.ProductGroups.Where(g => !g.IsDeleted);

        if (activeOnly == true)
            query = query.Where(g => g.IsActive);

        if (!string.IsNullOrWhiteSpace(search)) {
            var s = search.ToLower();
            query = query.Where(g =>
                g.Name.ToLower().Contains(s) ||
                (g.Description != null && g.Description.ToLower().Contains(s))
            );
        }

        var projected = query.AsNoTracking().Select(g => new {
            id = g.Id,
            shortCode = g.ShortCode,
            // Orden estable por código con NULL AL FINAL ("ZZZ": las letras ordenan tras los dígitos en collation lingüística); ver Docs/17
            codeSort = g.ShortCode ?? "ZZZ",
            name = g.Name,
            description = g.Description,
            tenantId = g.TenantId,
            isActive = g.IsActive,
            createdAt = g.CreatedAt,
            createdBy = g.CreatedBy,
            updatedAt = g.UpdatedAt,
            updatedBy = g.UpdatedBy
        });

        // B1: orden por código de registro por defecto (server-side); el usuario
        // puede reordenar desde la grid. Ver Docs/17-orden-por-codigo.md.
        DxDefaults.EnsureDefaultSort(loadOptions, "codeSort");
        loadOptions.RequireTotalCount = true;
        var result = await DataSourceLoader.LoadAsync(projected, loadOptions);
        return Ok(result);
    }

    /// <summary>DTO para crear/actualizar grupo de producto.</summary>
    public record UpsertProductGroupRequest(
        string Name,
        string? Description = null,
        bool IsActive = true,
        string? ShortCode = null
    );

    private static bool IsValidShortCode(string? v, int width) =>
        string.IsNullOrWhiteSpace(v) || (v.Trim().Length == width && v.Trim().All(char.IsAsciiDigit));

    /// <summary>Crear nuevo grupo de producto.</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] UpsertProductGroupRequest req) {
        if (req is null)
            return BadRequest(new { error = "Body requerido" });

        if (string.IsNullOrWhiteSpace(req.Name))
            return BadRequest(new { error = "Name es requerido" });

        string tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        if (string.IsNullOrWhiteSpace(tenantId))
            return Unauthorized(new { error = "Tenant no encontrado en el token" });

        var normalizedName = req.Name.Trim();

        // Validar unicidad Name por tenant (case-insensitive)
        if (await _db.ProductGroups.AnyAsync(g =>
            g.TenantId == tenantId &&
            g.Name.ToLower() == normalizedName.ToLower()))
            return Conflict(new { error = "Ya existe un grupo de producto con este nombre" });

        if (!IsValidShortCode(req.ShortCode, 2))
            return BadRequest(new { error = "ShortCode debe ser numérico de 2 dígitos" });
        var shortCode = string.IsNullOrWhiteSpace(req.ShortCode) ? null : req.ShortCode.Trim();
        if (shortCode != null && await _db.ProductGroups.AnyAsync(g => g.TenantId == tenantId && g.ShortCode == shortCode))
            return Conflict(new { error = "Ya existe un grupo con este código corto" });

        // HOTFIX 23/07: el código corto lo asigna el SERVIDOR al guardar — ningún maestro queda con NULL.
        // 2026-10-08: solo cuentan los grupos NO borrados (los desactivados conservan su código) y, si el
        // mayor ya es 99, se usa el menor código libre. Reutilizar el código de un grupo borrado no repite
        // SKUs: dentro de una marca (MM) los distingue el consecutivo PPPP, que nunca se repite
        // (BrandProductCounters); GG es informativo. UQ_ProductGroups_Tenant_ShortCode excluye los borrados.
        if (shortCode == null) {
            var existing = await _db.ProductGroups.IgnoreQueryFilters()
                .Where(g => g.TenantId == tenantId && !g.IsDeleted)
                .Select(g => g.ShortCode)
                .ToListAsync();
            shortCode = Nemedi.CRM.Api.Infrastructure.EntityCodes.NextShortCode(existing, 2, fillGaps: true);
            if (shortCode == null)
                return Conflict(new { error = "No quedan códigos de grupo disponibles: los 99 códigos (del 01 al 99) ya están asignados a grupos existentes, incluidos los desactivados." });
        }

        var userName = GetUserName();

        var entity = new ProductGroup {
            TenantId = tenantId,
            ShortCode = shortCode,
            Name = normalizedName,
            Description = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim(),
            IsActive = req.IsActive,
            CreatedBy = userName
        };

        _db.ProductGroups.Add(entity);
        await _db.SaveChangesAsync();

        return CreatedAtAction(
            nameof(GetById),
            new { id = entity.Id },
            new { id = entity.Id, name = entity.Name, shortCode = entity.ShortCode }
        );
    }

    /// <summary>Obtener grupo de producto por ID.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id) {
        var entity = await _db.ProductGroups.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        return Ok(new {
            id = entity.Id,
            shortCode = entity.ShortCode,
            name = entity.Name,
            description = entity.Description,
            tenantId = entity.TenantId,
            isActive = entity.IsActive,
            createdAt = entity.CreatedAt,
            createdBy = entity.CreatedBy,
            updatedAt = entity.UpdatedAt,
            updatedBy = entity.UpdatedBy
        });
    }

    /// <summary>Actualizar grupo de producto.</summary>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpsertProductGroupRequest req) {
        var entity = await _db.ProductGroups.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        var normalizedName = req.Name.Trim();

        // Validar unicidad Name (excluir registro actual)
        if (await _db.ProductGroups.AnyAsync(g =>
            g.TenantId == entity.TenantId &&
            g.Name.ToLower() == normalizedName.ToLower() &&
            g.Id != id))
            return Conflict(new { error = "Ya existe un grupo de producto con este nombre" });

        var newShort = string.IsNullOrWhiteSpace(req.ShortCode) ? null : req.ShortCode.Trim();
        // Cinturón (Sprint 1): un payload sin código NUNCA borra el código existente.
        if (newShort != null && newShort != entity.ShortCode) {
            if (!IsValidShortCode(newShort, 2))
                return BadRequest(new { error = "ShortCode debe ser numérico de 2 dígitos" });
            // Editable solo mientras no existan SKUs generados con este código
            var hasSkus = await _db.ProductPresentations.AnyAsync(pp => pp.Sku != null && !pp.IsDeleted && pp.Product.ProductGroupId == id);
            if (hasSkus)
                return Conflict(new { error = "No se puede cambiar el código corto: ya existen SKUs generados con él" });
            if (newShort != null && await _db.ProductGroups.AnyAsync(g => g.TenantId == entity.TenantId && g.ShortCode == newShort && g.Id != id))
                return Conflict(new { error = "Ya existe un grupo con este código corto" });
            entity.ShortCode = newShort;
        }

        entity.Name = normalizedName;
        entity.Description = req.Description?.Trim();
        entity.IsActive = req.IsActive;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();

        return Ok(new { id = entity.Id, message = "Grupo de producto actualizado exitosamente" });
    }

    /// <summary>Activar grupo de producto.</summary>
    [HttpPut("{id:guid}/activate")]
    public async Task<IActionResult> Activate(Guid id) {
        var entity = await _db.ProductGroups.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        entity.IsActive = true;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Grupo de producto activado" });
    }

    /// <summary>Desactivar grupo de producto.</summary>
    [HttpPut("{id:guid}/deactivate")]
    public async Task<IActionResult> Deactivate(Guid id) {
        var entity = await _db.ProductGroups.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        entity.IsActive = false;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Grupo de producto desactivado" });
    }

    /// <summary>Eliminar grupo de producto (soft delete).</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id) {
        var entity = await _db.ProductGroups.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        // Guard: check Products
        if (await _db.Products.AnyAsync(p => p.ProductGroupId == id))
            return Conflict(new { error = "No se puede eliminar: hay productos que referencian este grupo" });

        // Guard: check BrandGroups
        if (await _db.BrandGroups.AnyAsync(bg => bg.ProductGroupId == id))
            return Conflict(new { error = "No se puede eliminar: hay asociaciones marca-grupo que lo referencian" });

        entity.IsDeleted = true;
        entity.IsActive = false;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Grupo de producto eliminado" });
    }

    /// <summary>Obtener subgrupos de un grupo.</summary>
    [HttpGet("{id:guid}/subgroups")]
    public async Task<IActionResult> GetSubgroups(Guid id) {
        var groupExists = await _db.ProductGroups.AnyAsync(g => g.Id == id);
        if (!groupExists)
            return NotFound();

        var subgroups = await _db.ProductSubgroups
            .AsNoTracking()
            .Where(s => s.ProductGroupId == id && !s.IsDeleted)
            // B1: dropdowns ordenados por código de registro (nulls al final)
            .OrderBy(s => s.ShortCode == null).ThenBy(s => s.ShortCode).ThenBy(s => s.Name)
            .Select(s => new {
                id = s.Id,
                name = s.Name,
                description = s.Description,
                isActive = s.IsActive
            })
            .ToListAsync();

        return Ok(subgroups);
    }

    /// <summary>Listar grupos de producto (busqueda simple sin DX).</summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool? activeOnly = null, [FromQuery] string? search = null) {
        var query = _db.ProductGroups.AsQueryable();

        if (activeOnly == true)
            query = query.Where(g => g.IsActive);

        if (!string.IsNullOrWhiteSpace(search)) {
            var s = search.ToLower();
            query = query.Where(g => g.Name.ToLower().Contains(s));
        }

        var items = await query.AsNoTracking()
            // B1: dropdowns ordenados por código de registro (nulls al final)
            .OrderBy(g => g.ShortCode == null).ThenBy(g => g.ShortCode).ThenBy(g => g.Name)
            .Select(g => new {
                id = g.Id,
                shortCode = g.ShortCode,
                // Orden estable por código con NULL AL FINAL ("ZZZ": las letras ordenan tras los dígitos en collation lingüística); ver Docs/17
                codeSort = g.ShortCode ?? "ZZZ",
                name = g.Name,
                description = g.Description,
                isActive = g.IsActive
            })
            .ToListAsync();

        return Ok(items);
    }

    /// <summary>Obtener nombre de usuario del token/claims.</summary>
    private string GetUserName() => User.GetUserName();
}
