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
/// Admin controller para gestionar Unidades de Medida (Units of Measure).
/// Endpoints de CRUD, busqueda y DX (DataExtreme para DataGrid).
/// </summary>
[ApiController]
[Route("api/v1/admin/units-of-measure")]
[Authorize(Policy = "AdminOnly")]
public class UnitsOfMeasureController : ControllerBase {
    private readonly ApplicationDbContext _db;
    private readonly ILogger<UnitsOfMeasureController> _logger;

    public UnitsOfMeasureController(ApplicationDbContext db, ILogger<UnitsOfMeasureController> logger) {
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
            ? _db.UnitOfMeasures.IgnoreQueryFilters().Where(u => !u.IsDeleted)
            : _db.UnitOfMeasures.Where(u => !u.IsDeleted);

        if (activeOnly == true)
            query = query.Where(u => u.IsActive);

        if (!string.IsNullOrWhiteSpace(search)) {
            var s = search.ToLower();
            query = query.Where(u =>
                u.Name.ToLower().Contains(s) ||
                u.Abbreviation.ToLower().Contains(s)
            );
        }

        var projected = query.AsNoTracking().Select(u => new {
            id = u.Id,
            shortCode = u.ShortCode,
            // Orden estable por código con NULL AL FINAL ("ZZZ": las letras ordenan tras los dígitos en collation lingüística); ver Docs/17
            codeSort = u.ShortCode ?? "ZZZ",
            name = u.Name,
            abbreviation = u.Abbreviation,
            tenantId = u.TenantId,
            isActive = u.IsActive,
            createdAt = u.CreatedAt,
            createdBy = u.CreatedBy,
            updatedAt = u.UpdatedAt,
            updatedBy = u.UpdatedBy
        });

        // B1: orden por código de registro por defecto (server-side); el usuario
        // puede reordenar desde la grid. Ver Docs/17-orden-por-codigo.md.
        DxDefaults.EnsureDefaultSort(loadOptions, "codeSort");
        loadOptions.RequireTotalCount = true;
        var result = await DataSourceLoader.LoadAsync(projected, loadOptions);
        return Ok(result);
    }

    /// <summary>DTO para crear/actualizar unidad de medida.</summary>
    public record UpsertUnitOfMeasureRequest(
        string Name,
        string Abbreviation,
        bool IsActive = true,
        string? ShortCode = null
    );

    private static bool IsValidShortCode(string? v, int width) =>
        string.IsNullOrWhiteSpace(v) || (v.Trim().Length == width && v.Trim().All(char.IsAsciiDigit));

    /// <summary>Crear nueva unidad de medida.</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] UpsertUnitOfMeasureRequest req) {
        if (req is null)
            return BadRequest(new { error = "Body requerido" });

        if (string.IsNullOrWhiteSpace(req.Name) || string.IsNullOrWhiteSpace(req.Abbreviation))
            return BadRequest(new { error = "Name y Abbreviation son requeridos" });

        string tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        if (string.IsNullOrWhiteSpace(tenantId))
            return Unauthorized(new { error = "Tenant no encontrado en el token" });

        var normalizedName = req.Name.Trim();
        var normalizedAbbrev = req.Abbreviation.Trim();

        // Validar unicidad Name por tenant (case-insensitive)
        if (await _db.UnitOfMeasures.AnyAsync(u =>
            u.TenantId == tenantId &&
            u.Name.ToLower() == normalizedName.ToLower()))
            return Conflict(new { error = "Ya existe una unidad de medida con este nombre" });

        // Validar unicidad Abbreviation por tenant (case-insensitive)
        if (await _db.UnitOfMeasures.AnyAsync(u =>
            u.TenantId == tenantId &&
            u.Abbreviation.ToLower() == normalizedAbbrev.ToLower()))
            return Conflict(new { error = "Ya existe una unidad de medida con esta abreviatura" });

        if (!IsValidShortCode(req.ShortCode, 2))
            return BadRequest(new { error = "ShortCode debe ser numérico de 2 dígitos" });
        var shortCode = string.IsNullOrWhiteSpace(req.ShortCode) ? null : req.ShortCode.Trim();
        if (shortCode != null && await _db.UnitOfMeasures.AnyAsync(x => x.TenantId == tenantId && x.ShortCode == shortCode))
            return Conflict(new { error = "Ya existe una unidad con este código corto" });

        // HOTFIX 23/07: el código corto lo asigna el SERVIDOR al guardar
        // (siguiente 2 dígitos libre) — ningún maestro queda con código NULL.
        if (shortCode == null) {
            var existing = await _db.UnitOfMeasures.IgnoreQueryFilters()
                .Where(u => u.TenantId == tenantId)
                .Select(u => u.ShortCode)
                .ToListAsync();
            shortCode = Nemedi.CRM.Api.Infrastructure.EntityCodes.NextShortCode(existing, 2);
            if (shortCode == null)
                return Conflict(new { error = "No quedan códigos cortos de unidad disponibles (máximo 99)." });
        }

        var userName = GetUserName();

        var entity = new UnitOfMeasure {
            TenantId = tenantId,
            ShortCode = shortCode,
            Name = normalizedName,
            Abbreviation = normalizedAbbrev,
            IsActive = req.IsActive,
            CreatedBy = userName
        };

        _db.UnitOfMeasures.Add(entity);
        await _db.SaveChangesAsync();

        return CreatedAtAction(
            nameof(GetById),
            new { id = entity.Id },
            new { id = entity.Id, name = entity.Name, abbreviation = entity.Abbreviation, shortCode = entity.ShortCode }
        );
    }

    /// <summary>Obtener unidad de medida por ID.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id) {
        var entity = await _db.UnitOfMeasures.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        return Ok(new {
            id = entity.Id,
            shortCode = entity.ShortCode,
            name = entity.Name,
            abbreviation = entity.Abbreviation,
            tenantId = entity.TenantId,
            isActive = entity.IsActive,
            createdAt = entity.CreatedAt,
            createdBy = entity.CreatedBy,
            updatedAt = entity.UpdatedAt,
            updatedBy = entity.UpdatedBy
        });
    }

    /// <summary>Actualizar unidad de medida.</summary>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpsertUnitOfMeasureRequest req) {
        var entity = await _db.UnitOfMeasures.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        var normalizedName = req.Name.Trim();
        var normalizedAbbrev = req.Abbreviation.Trim();

        // Validar unicidad Name (excluir registro actual)
        if (await _db.UnitOfMeasures.AnyAsync(u =>
            u.TenantId == entity.TenantId &&
            u.Name.ToLower() == normalizedName.ToLower() &&
            u.Id != id))
            return Conflict(new { error = "Ya existe una unidad de medida con este nombre" });

        // Validar unicidad Abbreviation (excluir registro actual)
        if (await _db.UnitOfMeasures.AnyAsync(u =>
            u.TenantId == entity.TenantId &&
            u.Abbreviation.ToLower() == normalizedAbbrev.ToLower() &&
            u.Id != id))
            return Conflict(new { error = "Ya existe una unidad de medida con esta abreviatura" });

        var newShort = string.IsNullOrWhiteSpace(req.ShortCode) ? null : req.ShortCode.Trim();
        // Cinturón (Sprint 1): un payload sin código NUNCA borra el código existente.
        // Un form viejo que no enviaba shortCode dejó registros sin código en el piloto.
        if (newShort != null && newShort != entity.ShortCode) {
            if (!IsValidShortCode(newShort, 2))
                return BadRequest(new { error = "ShortCode debe ser numérico de 2 dígitos" });
            if (newShort != null && await _db.UnitOfMeasures.AnyAsync(x => x.TenantId == entity.TenantId && x.ShortCode == newShort && x.Id != id))
                return Conflict(new { error = "Ya existe una unidad con este código corto" });
            entity.ShortCode = newShort;
        }

        entity.Name = normalizedName;
        entity.Abbreviation = normalizedAbbrev;
        entity.IsActive = req.IsActive;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();

        return Ok(new { id = entity.Id, message = "Unidad de medida actualizada exitosamente" });
    }

    /// <summary>Activar unidad de medida.</summary>
    [HttpPut("{id:guid}/activate")]
    public async Task<IActionResult> Activate(Guid id) {
        var entity = await _db.UnitOfMeasures.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        entity.IsActive = true;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Unidad de medida activada" });
    }

    /// <summary>Desactivar unidad de medida.</summary>
    [HttpPut("{id:guid}/deactivate")]
    public async Task<IActionResult> Deactivate(Guid id) {
        var entity = await _db.UnitOfMeasures.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        entity.IsActive = false;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Unidad de medida desactivada" });
    }

    /// <summary>Eliminar unidad de medida (soft delete).</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id) {
        var entity = await _db.UnitOfMeasures.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        // Guard: check BrandPresentations
        if (await _db.BrandPresentations.AnyAsync(bp => bp.UnitOfMeasureId == id))
            return Conflict(new { error = "No se puede eliminar: hay presentaciones de marca que la referencian" });

        // Guard: check Products
        if (await _db.Products.AnyAsync(p => p.UnitOfMeasureId == id))
            return Conflict(new { error = "No se puede eliminar: hay productos que la referencian" });

        entity.IsDeleted = true;
        entity.IsActive = false;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Unidad de medida eliminada" });
    }

    /// <summary>Listar unidades de medida (busqueda simple sin DX).</summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool? activeOnly = null, [FromQuery] string? search = null) {
        var query = _db.UnitOfMeasures.AsQueryable();

        if (activeOnly == true)
            query = query.Where(u => u.IsActive);

        if (!string.IsNullOrWhiteSpace(search)) {
            var s = search.ToLower();
            query = query.Where(u => u.Name.ToLower().Contains(s) || u.Abbreviation.ToLower().Contains(s));
        }

        var items = await query.AsNoTracking()
            // B1: dropdowns ordenados por código de registro (nulls al final)
            .OrderBy(u => u.ShortCode == null).ThenBy(u => u.ShortCode).ThenBy(u => u.Name)
            .Select(u => new {
                id = u.Id,
                shortCode = u.ShortCode,
                // Orden estable por código con NULL AL FINAL ("ZZZ": las letras ordenan tras los dígitos en collation lingüística); ver Docs/17
                codeSort = u.ShortCode ?? "ZZZ",
                name = u.Name,
                abbreviation = u.Abbreviation,
                isActive = u.IsActive
            })
            .ToListAsync();

        return Ok(items);
    }

    /// <summary>Obtener nombre de usuario del token/claims.</summary>
    private string GetUserName() => User.GetUserName();
}
