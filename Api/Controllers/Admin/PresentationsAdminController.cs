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
/// Admin controller para gestionar Presentaciones (Presentations).
/// Endpoints de CRUD, busqueda y DX (DataExtreme para DataGrid).
/// </summary>
[ApiController]
[Route("api/v1/admin/presentations")]
[Authorize(Policy = "AdminOnly")]
public class PresentationsAdminController : ControllerBase {
    private readonly ApplicationDbContext _db;
    private readonly ILogger<PresentationsAdminController> _logger;

    public PresentationsAdminController(ApplicationDbContext db, ILogger<PresentationsAdminController> logger) {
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
            ? _db.Presentations.IgnoreQueryFilters().Where(p => !p.IsDeleted)
            : _db.Presentations.Where(p => !p.IsDeleted);

        if (activeOnly == true)
            query = query.Where(p => p.IsActive);

        if (!string.IsNullOrWhiteSpace(search)) {
            var s = search.ToLower();
            query = query.Where(p =>
                p.Name.ToLower().Contains(s) ||
                (p.Description != null && p.Description.ToLower().Contains(s))
            );
        }

        var projected = query.AsNoTracking().Select(p => new {
            id = p.Id,
            shortCode = p.ShortCode,
            // Orden estable por código con NULL AL FINAL ("ZZZ": las letras ordenan tras los dígitos en collation lingüística); ver Docs/17
            codeSort = p.ShortCode ?? "ZZZ",
            defaultContent = p.DefaultContent,
            defaultUnitOfMeasureId = p.DefaultUnitOfMeasureId,
            defaultUnitAbbreviation = p.DefaultUnitOfMeasure != null ? p.DefaultUnitOfMeasure.Abbreviation : null,
            name = p.Name,
            description = p.Description,
            tenantId = p.TenantId,
            isActive = p.IsActive,
            createdAt = p.CreatedAt,
            createdBy = p.CreatedBy,
            updatedAt = p.UpdatedAt,
            updatedBy = p.UpdatedBy
        });

        // B1: orden por código de registro por defecto (server-side); el usuario
        // puede reordenar desde la grid. Ver Docs/17-orden-por-codigo.md.
        DxDefaults.EnsureDefaultSort(loadOptions, "codeSort");
        loadOptions.RequireTotalCount = true;
        var result = await DataSourceLoader.LoadAsync(projected, loadOptions);
        return Ok(result);
    }

    /// <summary>DTO para crear/actualizar presentacion.</summary>
    public record UpsertPresentationRequest(
        string Name,
        string? Description = null,
        bool IsActive = true,
        string? ShortCode = null,
        decimal? DefaultContent = null,
        Guid? DefaultUnitOfMeasureId = null
    );

    private static bool IsValidShortCode(string? v, int width) =>
        string.IsNullOrWhiteSpace(v) || (v.Trim().Length == width && v.Trim().All(char.IsAsciiDigit));

    /// <summary>Crear nueva presentacion.</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] UpsertPresentationRequest req) {
        if (req is null)
            return BadRequest(new { error = "Body requerido" });

        if (string.IsNullOrWhiteSpace(req.Name))
            return BadRequest(new { error = "Name es requerido" });

        string tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        if (string.IsNullOrWhiteSpace(tenantId))
            return Unauthorized(new { error = "Tenant no encontrado en el token" });

        var normalizedName = req.Name.Trim();

        // Validar unicidad Name por tenant (case-insensitive)
        if (await _db.Presentations.AnyAsync(p =>
            p.TenantId == tenantId &&
            p.Name.ToLower() == normalizedName.ToLower()))
            return Conflict(new { error = "Ya existe una presentacion con este nombre" });

        if (!IsValidShortCode(req.ShortCode, 2))
            return BadRequest(new { error = "ShortCode debe ser numérico de 2 dígitos" });
        var shortCode = string.IsNullOrWhiteSpace(req.ShortCode) ? null : req.ShortCode.Trim();
        if (shortCode != null && await _db.Presentations.AnyAsync(x => x.TenantId == tenantId && x.ShortCode == shortCode))
            return Conflict(new { error = "Ya existe una presentación con este código corto" });

        // HOTFIX 21/07: el código corto lo asigna el SERVIDOR al guardar
        // (siguiente 2 dígitos libre después del mayor existente). Antes era
        // opcional y quedaba NULL — presentaciones sin segmento EE del SKU.
        if (shortCode == null) {
            var existing = await _db.Presentations.IgnoreQueryFilters()
                .Where(p => p.TenantId == tenantId)
                .Select(p => p.ShortCode)
                .ToListAsync();
            shortCode = Nemedi.CRM.Api.Infrastructure.EntityCodes.NextShortCode(existing, 2);
            if (shortCode == null)
                return Conflict(new { error = "No quedan códigos cortos de presentación disponibles (máximo 99)." });
        }

        var userName = GetUserName();

        // Unidad de medida OBLIGATORIA (cliente 16/07: reporte mensual de ventas
        // por unidad — una presentación sin unidad no se puede consolidar).
        if (!req.DefaultUnitOfMeasureId.HasValue)
            return BadRequest(new { error = "La unidad de medida es requerida" });
        if (!await _db.UnitOfMeasures.AnyAsync(u => u.Id == req.DefaultUnitOfMeasureId.Value))
            return BadRequest(new { error = "Unidad de medida por defecto no encontrada" });

        var entity = new Presentation {
            TenantId = tenantId,
            ShortCode = shortCode,
            DefaultContent = req.DefaultContent,
            DefaultUnitOfMeasureId = req.DefaultUnitOfMeasureId,
            Name = normalizedName,
            Description = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim(),
            IsActive = req.IsActive,
            CreatedBy = userName
        };

        _db.Presentations.Add(entity);
        await _db.SaveChangesAsync();

        return CreatedAtAction(
            nameof(GetById),
            new { id = entity.Id },
            new { id = entity.Id, name = entity.Name, shortCode = entity.ShortCode }
        );
    }

    /// <summary>Obtener presentacion por ID.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id) {
        var entity = await _db.Presentations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        return Ok(new {
            id = entity.Id,
            shortCode = entity.ShortCode,
            defaultContent = entity.DefaultContent,
            defaultUnitOfMeasureId = entity.DefaultUnitOfMeasureId,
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

    /// <summary>Actualizar presentacion.</summary>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpsertPresentationRequest req) {
        var entity = await _db.Presentations.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        var normalizedName = req.Name.Trim();

        // Validar unicidad Name (excluir registro actual)
        if (await _db.Presentations.AnyAsync(p =>
            p.TenantId == entity.TenantId &&
            p.Name.ToLower() == normalizedName.ToLower() &&
            p.Id != id))
            return Conflict(new { error = "Ya existe una presentacion con este nombre" });

        var newShort = string.IsNullOrWhiteSpace(req.ShortCode) ? null : req.ShortCode.Trim();
        // Cinturón (Sprint 1): un payload sin código NUNCA borra el código existente.
        // El form viejo no enviaba shortCode y cada edición vaciaba el código.
        if (newShort != null && newShort != entity.ShortCode) {
            if (!IsValidShortCode(newShort, 2))
                return BadRequest(new { error = "ShortCode debe ser numérico de 2 dígitos" });
            var hasSkus = await _db.ProductPresentations.AnyAsync(pp => pp.Sku != null && !pp.IsDeleted && pp.BrandPresentation.PresentationId == id);
            if (hasSkus)
                return Conflict(new { error = "No se puede cambiar el código corto: ya existen SKUs generados con él" });
            if (newShort != null && await _db.Presentations.AnyAsync(x => x.TenantId == entity.TenantId && x.ShortCode == newShort && x.Id != id))
                return Conflict(new { error = "Ya existe una presentación con este código corto" });
            entity.ShortCode = newShort;
        }

        // Unidad OBLIGATORIA también al editar; un null entrante ya no borra
        // la unidad ni el contenido existentes (cinturón Sprint 1).
        if (!req.DefaultUnitOfMeasureId.HasValue && entity.DefaultUnitOfMeasureId == null)
            return BadRequest(new { error = "La unidad de medida es requerida" });
        if (req.DefaultUnitOfMeasureId.HasValue) {
            if (!await _db.UnitOfMeasures.AnyAsync(u => u.Id == req.DefaultUnitOfMeasureId.Value))
                return BadRequest(new { error = "Unidad de medida por defecto no encontrada" });
            entity.DefaultUnitOfMeasureId = req.DefaultUnitOfMeasureId;
        }
        if (req.DefaultContent != null)
            entity.DefaultContent = req.DefaultContent;

        entity.Name = normalizedName;
        entity.Description = req.Description?.Trim();
        entity.IsActive = req.IsActive;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();

        return Ok(new { id = entity.Id, message = "Presentacion actualizada exitosamente" });
    }

    /// <summary>Activar presentacion.</summary>
    [HttpPut("{id:guid}/activate")]
    public async Task<IActionResult> Activate(Guid id) {
        var entity = await _db.Presentations.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        entity.IsActive = true;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Presentacion activada" });
    }

    /// <summary>Desactivar presentacion.</summary>
    [HttpPut("{id:guid}/deactivate")]
    public async Task<IActionResult> Deactivate(Guid id) {
        var entity = await _db.Presentations.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        entity.IsActive = false;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Presentacion desactivada" });
    }

    /// <summary>Eliminar presentacion (soft delete).</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id) {
        var entity = await _db.Presentations.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        // Guard: check BrandPresentations
        if (await _db.BrandPresentations.AnyAsync(bp => bp.PresentationId == id))
            return Conflict(new { error = "No se puede eliminar: hay presentaciones de marca que la referencian" });

        entity.IsDeleted = true;
        entity.IsActive = false;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Presentacion eliminada" });
    }

    /// <summary>Listar presentaciones (busqueda simple sin DX).</summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool? activeOnly = null, [FromQuery] string? search = null) {
        var query = _db.Presentations.AsQueryable();

        if (activeOnly == true)
            query = query.Where(p => p.IsActive);

        if (!string.IsNullOrWhiteSpace(search)) {
            var s = search.ToLower();
            query = query.Where(p => p.Name.ToLower().Contains(s));
        }

        var items = await query.AsNoTracking()
            // B1: dropdowns ordenados por código de registro (nulls al final)
            .OrderBy(p => p.ShortCode == null).ThenBy(p => p.ShortCode).ThenBy(p => p.Name)
            .Select(p => new {
                id = p.Id,
                name = p.Name,
                shortCode = p.ShortCode,
                // Orden estable por código con NULL AL FINAL ("ZZZ": las letras ordenan tras los dígitos en collation lingüística); ver Docs/17
                codeSort = p.ShortCode ?? "ZZZ",
                description = p.Description,
                defaultContent = p.DefaultContent,
                defaultUnitOfMeasureId = p.DefaultUnitOfMeasureId,
                defaultUnitAbbreviation = p.DefaultUnitOfMeasure != null ? p.DefaultUnitOfMeasure.Abbreviation : null,
                isActive = p.IsActive
            })
            .ToListAsync();

        return Ok(items);
    }

    /// <summary>Obtener nombre de usuario del token/claims.</summary>
    private string GetUserName() => User.GetUserName();
}
