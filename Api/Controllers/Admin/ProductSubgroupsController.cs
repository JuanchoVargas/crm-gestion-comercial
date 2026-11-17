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
/// Admin controller para gestionar Subgrupos de Producto (Product Subgroups).
/// Endpoints de CRUD, busqueda y DX (DataExtreme para DataGrid).
/// </summary>
[ApiController]
[Route("api/v1/admin/product-subgroups")]
[Authorize(Policy = "AdminOnly")]
public class ProductSubgroupsController : ControllerBase {
    private readonly ApplicationDbContext _db;
    private readonly ILogger<ProductSubgroupsController> _logger;

    public ProductSubgroupsController(ApplicationDbContext db, ILogger<ProductSubgroupsController> logger) {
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
            ? _db.ProductSubgroups.IgnoreQueryFilters().Where(s => !s.IsDeleted)
            : _db.ProductSubgroups.Where(s => !s.IsDeleted);

        if (activeOnly == true)
            query = query.Where(s => s.IsActive);

        if (!string.IsNullOrWhiteSpace(search)) {
            var s = search.ToLower();
            query = query.Where(sg =>
                sg.Name.ToLower().Contains(s) ||
                (sg.Description != null && sg.Description.ToLower().Contains(s))
            );
        }

        var projected = query.AsNoTracking().Select(s => new {
            id = s.Id,
            shortCode = s.ShortCode,
            // Orden estable por código con NULL AL FINAL ("ZZZ": las letras ordenan tras los dígitos en collation lingüística); ver Docs/17
            codeSort = s.ShortCode ?? "ZZZ",
            productGroupId = s.ProductGroupId,
            productGroupName = s.ProductGroup.Name,
            name = s.Name,
            description = s.Description,
            tenantId = s.TenantId,
            isActive = s.IsActive,
            createdAt = s.CreatedAt,
            createdBy = s.CreatedBy,
            updatedAt = s.UpdatedAt,
            updatedBy = s.UpdatedBy
        });

        // B1: orden por código de registro por defecto (server-side); el usuario
        // puede reordenar desde la grid. Ver Docs/17-orden-por-codigo.md.
        DxDefaults.EnsureDefaultSort(loadOptions, "codeSort");
        loadOptions.RequireTotalCount = true;
        var result = await DataSourceLoader.LoadAsync(projected, loadOptions);
        return Ok(result);
    }

    /// <summary>DTO para crear/actualizar subgrupo de producto.</summary>
    public record UpsertProductSubgroupRequest(
        Guid ProductGroupId,
        string Name,
        string? Description = null,
        bool IsActive = true,
        string? ShortCode = null
    );

    private static bool IsValidShortCode(string? v, int width) =>
        string.IsNullOrWhiteSpace(v) || (v.Trim().Length == width && v.Trim().All(char.IsAsciiDigit));

    /// <summary>Crear nuevo subgrupo de producto.</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] UpsertProductSubgroupRequest req) {
        if (req is null)
            return BadRequest(new { error = "Body requerido" });

        if (string.IsNullOrWhiteSpace(req.Name))
            return BadRequest(new { error = "Name es requerido" });

        if (req.ProductGroupId == Guid.Empty)
            return BadRequest(new { error = "ProductGroupId es requerido" });

        string tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        if (string.IsNullOrWhiteSpace(tenantId))
            return Unauthorized(new { error = "Tenant no encontrado en el token" });

        // Validar que el grupo padre existe
        var groupExists = await _db.ProductGroups.AnyAsync(g => g.Id == req.ProductGroupId);
        if (!groupExists)
            return BadRequest(new { error = "El grupo de producto especificado no existe" });

        var normalizedName = req.Name.Trim();

        // Validar unicidad Name dentro del mismo grupo (TenantId + ProductGroupId + Name, case-insensitive)
        if (await _db.ProductSubgroups.AnyAsync(s =>
            s.TenantId == tenantId &&
            s.ProductGroupId == req.ProductGroupId &&
            s.Name.ToLower() == normalizedName.ToLower()))
            return Conflict(new { error = "Ya existe un subgrupo con este nombre en el mismo grupo" });

        if (!IsValidShortCode(req.ShortCode, 3))
            return BadRequest(new { error = "ShortCode debe ser numérico de 3 dígitos" });
        var shortCode = string.IsNullOrWhiteSpace(req.ShortCode) ? null : req.ShortCode.Trim();
        if (shortCode != null && await _db.ProductSubgroups.AnyAsync(x => x.TenantId == tenantId && x.ShortCode == shortCode))
            return Conflict(new { error = "Ya existe un subgrupo con este código corto" });

        // HOTFIX 23/07: el código corto lo asigna el SERVIDOR al guardar — ningún maestro queda con NULL.
        // 2026-10-08: igual que en grupos, solo cuentan los NO borrados y, al llegar a 999, se usa el menor
        // código libre. El consecutivo PPPP del SKU hace que reutilizar un SSS borrado no repita SKUs.
        if (shortCode == null) {
            var existing = await _db.ProductSubgroups.IgnoreQueryFilters()
                .Where(s => s.TenantId == tenantId && !s.IsDeleted)
                .Select(s => s.ShortCode)
                .ToListAsync();
            shortCode = Nemedi.CRM.Api.Infrastructure.EntityCodes.NextShortCode(existing, 3, fillGaps: true);
            if (shortCode == null)
                return Conflict(new { error = "No quedan códigos de subgrupo disponibles: los 999 códigos (del 001 al 999) ya están asignados a subgrupos existentes, incluidos los desactivados." });
        }

        var userName = GetUserName();

        var entity = new ProductSubgroup {
            TenantId = tenantId,
            ShortCode = shortCode,
            ProductGroupId = req.ProductGroupId,
            Name = normalizedName,
            Description = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim(),
            IsActive = req.IsActive,
            CreatedBy = userName
        };

        _db.ProductSubgroups.Add(entity);
        await _db.SaveChangesAsync();

        return CreatedAtAction(
            nameof(GetById),
            new { id = entity.Id },
            new { id = entity.Id, name = entity.Name, productGroupId = entity.ProductGroupId, shortCode = entity.ShortCode }
        );
    }

    /// <summary>Obtener subgrupo de producto por ID.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id) {
        var entity = await _db.ProductSubgroups
            .AsNoTracking()
            .Include(s => s.ProductGroup)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        return Ok(new {
            id = entity.Id,
            shortCode = entity.ShortCode,
            productGroupId = entity.ProductGroupId,
            productGroupName = entity.ProductGroup.Name,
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

    /// <summary>Actualizar subgrupo de producto.</summary>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpsertProductSubgroupRequest req) {
        var entity = await _db.ProductSubgroups.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        if (req.ProductGroupId == Guid.Empty)
            return BadRequest(new { error = "ProductGroupId es requerido" });

        // Validar que el grupo padre existe
        var groupExists = await _db.ProductGroups.AnyAsync(g => g.Id == req.ProductGroupId);
        if (!groupExists)
            return BadRequest(new { error = "El grupo de producto especificado no existe" });

        var normalizedName = req.Name.Trim();

        // Validar unicidad Name dentro del mismo grupo (excluir registro actual)
        if (await _db.ProductSubgroups.AnyAsync(s =>
            s.TenantId == entity.TenantId &&
            s.ProductGroupId == req.ProductGroupId &&
            s.Name.ToLower() == normalizedName.ToLower() &&
            s.Id != id))
            return Conflict(new { error = "Ya existe un subgrupo con este nombre en el mismo grupo" });

        entity.ProductGroupId = req.ProductGroupId;
        var newShort = string.IsNullOrWhiteSpace(req.ShortCode) ? null : req.ShortCode.Trim();
        // Cinturón (Sprint 1): un payload sin código NUNCA borra el código existente.
        if (newShort != null && newShort != entity.ShortCode) {
            if (!IsValidShortCode(newShort, 3))
                return BadRequest(new { error = "ShortCode debe ser numérico de 3 dígitos" });
            var hasSkus = await _db.ProductPresentations.AnyAsync(pp => pp.Sku != null && !pp.IsDeleted && pp.Product.ProductSubgroupId == id);
            if (hasSkus)
                return Conflict(new { error = "No se puede cambiar el código corto: ya existen SKUs generados con él" });
            if (newShort != null && await _db.ProductSubgroups.AnyAsync(x => x.TenantId == entity.TenantId && x.ShortCode == newShort && x.Id != id))
                return Conflict(new { error = "Ya existe un subgrupo con este código corto" });
            entity.ShortCode = newShort;
        }

        entity.Name = normalizedName;
        entity.Description = req.Description?.Trim();
        entity.IsActive = req.IsActive;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();

        return Ok(new { id = entity.Id, message = "Subgrupo de producto actualizado exitosamente" });
    }

    /// <summary>Activar subgrupo de producto.</summary>
    [HttpPut("{id:guid}/activate")]
    public async Task<IActionResult> Activate(Guid id) {
        var entity = await _db.ProductSubgroups.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        entity.IsActive = true;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Subgrupo de producto activado" });
    }

    /// <summary>Desactivar subgrupo de producto.</summary>
    [HttpPut("{id:guid}/deactivate")]
    public async Task<IActionResult> Deactivate(Guid id) {
        var entity = await _db.ProductSubgroups.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        entity.IsActive = false;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Subgrupo de producto desactivado" });
    }

    /// <summary>Eliminar subgrupo de producto (soft delete).</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id) {
        var entity = await _db.ProductSubgroups.FirstOrDefaultAsync(x => x.Id == id);
        if (entity == null)
            return NotFound();

        // Guard: check Products
        if (await _db.Products.AnyAsync(p => p.ProductSubgroupId == id))
            return Conflict(new { error = "No se puede eliminar: hay productos que referencian este subgrupo" });

        entity.IsDeleted = true;
        entity.IsActive = false;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Subgrupo de producto eliminado" });
    }

    /// <summary>Listar subgrupos de producto (busqueda simple sin DX).</summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool? activeOnly = null, [FromQuery] string? search = null, [FromQuery] Guid? productGroupId = null) {
        var query = _db.ProductSubgroups.AsQueryable();

        if (activeOnly == true)
            query = query.Where(s => s.IsActive);

        if (productGroupId.HasValue)
            query = query.Where(s => s.ProductGroupId == productGroupId.Value);

        if (!string.IsNullOrWhiteSpace(search)) {
            var s = search.ToLower();
            query = query.Where(sg => sg.Name.ToLower().Contains(s));
        }

        var items = await query.AsNoTracking()
            // B1: dropdowns ordenados por código de registro (nulls al final)
            .OrderBy(s => s.ShortCode == null).ThenBy(s => s.ShortCode).ThenBy(s => s.Name)
            .Select(s => new {
                id = s.Id,
                productGroupId = s.ProductGroupId,
                productGroupName = s.ProductGroup.Name,
                shortCode = s.ShortCode,
                // Orden estable por código con NULL AL FINAL ("ZZZ": las letras ordenan tras los dígitos en collation lingüística); ver Docs/17
                codeSort = s.ShortCode ?? "ZZZ",
                name = s.Name,
                description = s.Description,
                isActive = s.IsActive
            })
            .ToListAsync();

        return Ok(items);
    }

    /// <summary>Obtener nombre de usuario del token/claims.</summary>
    private string GetUserName() => User.GetUserName();
}
