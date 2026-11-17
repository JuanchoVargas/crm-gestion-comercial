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
/// Admin controller para gestionar Bodegas (Warehouses).
/// Endpoints de CRUD, búsqueda y DX (DataExtreme para DataGrid).
/// </summary>
[ApiController]
[Route("api/v1/admin/Warehouses")]
[Authorize(Policy = "AdminOnly")]
public class WarehousesController : ControllerBase {
    private readonly ApplicationDbContext _db;
    private readonly ILogger<WarehousesController> _logger;

    public WarehousesController(ApplicationDbContext db, ILogger<WarehousesController> logger) {
        _db = db;
        _logger = logger;
    }

    /// <summary>
    /// DevExtreme DataGrid load endpoint con paginación, búsqueda y filtros.
    /// </summary>
    [HttpPost("dx")]
    public async Task<IActionResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions, [FromQuery] bool? activeOnly = null, [FromQuery] string? search = null) {
        var isSuperAdmin = User.IsInRole("SuperAdmin") || User.Claims.Any(c => c.Type == ClaimTypes.Role && c.Value == "SuperAdmin");
        var query = isSuperAdmin
            ? _db.Warehouses.IgnoreQueryFilters().Where(w => !w.IsDeleted)
            : _db.Warehouses.Where(w => !w.IsDeleted);

        if (activeOnly == true)
            query = query.Where(w => w.IsActive);

        if (!string.IsNullOrWhiteSpace(search)) {
            var s = search.ToLower();
            query = query.Where(w =>
                w.Name.ToLower().Contains(s) ||
                w.Code.ToLower().Contains(s) ||
                (w.Address != null && w.Address.ToLower().Contains(s))
            );
        }

        var projected = query.AsNoTracking().Select(w => new {
            id = w.Id,
            code = w.Code,
            name = w.Name,
            address = w.Address,
            defaultMinStock = w.DefaultMinStock,
            defaultMaxStock = w.DefaultMaxStock,
            tenantId = w.TenantId,
            isActive = w.IsActive,
            createdAt = w.CreatedAt,
            createdBy = w.CreatedBy,
            updatedAt = w.UpdatedAt,
            updatedBy = w.UpdatedBy
        });

        loadOptions.RequireTotalCount = true;
        var result = await DataSourceLoader.LoadAsync(projected, loadOptions);
        return Ok(result);
    }

    /// <summary>DTO para crear/actualizar bodega.</summary>
    public record UpsertWarehouseRequest(
        string Code,
        string Name,
        string? Address = null,
        decimal DefaultMinStock = 0,
        decimal DefaultMaxStock = 0,
        bool IsActive = true
    );

    /// <summary>Crear nueva bodega.</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] UpsertWarehouseRequest req) {
        if (req is null)
            return BadRequest(new { error = "Body requerido" });

        if (string.IsNullOrWhiteSpace(req.Code) || string.IsNullOrWhiteSpace(req.Name))
            return BadRequest(new { error = "Code y Name son requeridos" });

        string tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        if (string.IsNullOrWhiteSpace(tenantId))
            return Unauthorized(new { error = "Tenant no encontrado en el token" });

        var normalizedCode = req.Code.Trim().ToUpperInvariant();

        var exists = await _db.Warehouses.AnyAsync(w =>
            w.TenantId == tenantId &&
            w.Code == normalizedCode
        );

        if (exists)
            return Conflict(new { error = "Este código de bodega ya existe" });

        var userName = GetUserName();

        var warehouse = new Warehouse {
            TenantId = tenantId,
            Code = normalizedCode,
            Name = req.Name.Trim(),
            Address = string.IsNullOrWhiteSpace(req.Address) ? string.Empty : req.Address.Trim(),
            DefaultMinStock = req.DefaultMinStock >= 0 ? req.DefaultMinStock : 0,
            DefaultMaxStock = req.DefaultMaxStock >= 0 ? req.DefaultMaxStock : 0,
            IsActive = req.IsActive,
            CreatedBy = userName
        };

        _db.Warehouses.Add(warehouse);
        await _db.SaveChangesAsync();

        return CreatedAtAction(
            nameof(GetById),
            new { id = warehouse.Id },
            new { id = warehouse.Id, code = warehouse.Code, name = warehouse.Name }
        );
    }

    /// <summary>Obtener bodega por ID.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id) {
        var warehouse = await _db.Warehouses.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (warehouse == null)
            return NotFound();

        return Ok(new {
            id = warehouse.Id,
            code = warehouse.Code,
            name = warehouse.Name,
            address = warehouse.Address,
            defaultMinStock = warehouse.DefaultMinStock,
            defaultMaxStock = warehouse.DefaultMaxStock,
            tenantId = warehouse.TenantId,
            isActive = warehouse.IsActive,
            createdAt = warehouse.CreatedAt,
            createdBy = warehouse.CreatedBy,
            updatedAt = warehouse.UpdatedAt,
            updatedBy = warehouse.UpdatedBy
        });
    }

    /// <summary>Actualizar bodega.</summary>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpsertWarehouseRequest req) {
        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(x => x.Id == id);
        if (warehouse == null)
            return NotFound();

        var normalizedCode = req.Code.Trim().ToUpperInvariant();

        if (await _db.Warehouses.AnyAsync(w => w.TenantId == warehouse.TenantId && w.Code == normalizedCode && w.Id != id))
            return Conflict(new { error = "Este código de bodega ya existe" });

        warehouse.Code = normalizedCode;
        warehouse.Name = req.Name.Trim();
        warehouse.Address = string.IsNullOrWhiteSpace(req.Address) ? string.Empty : req.Address.Trim();
        warehouse.DefaultMinStock = req.DefaultMinStock >= 0 ? req.DefaultMinStock : 0;
        warehouse.DefaultMaxStock = req.DefaultMaxStock >= 0 ? req.DefaultMaxStock : 0;
        warehouse.IsActive = req.IsActive;
        warehouse.UpdatedAt = DateTime.UtcNow;
        warehouse.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();

        return Ok(new { id = warehouse.Id, message = "Bodega actualizada exitosamente" });
    }

    /// <summary>Activar bodega.</summary>
    [HttpPut("{id:guid}/activate")]
    public async Task<IActionResult> Activate(Guid id) {
        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(x => x.Id == id);
        if (warehouse == null)
            return NotFound();

        warehouse.IsActive = true;
        warehouse.UpdatedAt = DateTime.UtcNow;
        warehouse.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Bodega activada" });
    }

    /// <summary>Desactivar bodega.</summary>
    [HttpPut("{id:guid}/deactivate")]
    public async Task<IActionResult> Deactivate(Guid id) {
        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(x => x.Id == id);
        if (warehouse == null)
            return NotFound();

        warehouse.IsActive = false;
        warehouse.UpdatedAt = DateTime.UtcNow;
        warehouse.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Bodega desactivada" });
    }

    /// <summary>
    /// Eliminar bodega (soft delete).
    ///
    /// Se niega si todavía tiene existencias (oct 2026, mismo caso que el borrado de un
    /// producto con stock). El borrado es lógico: no borra las existencias, las esconde.
    /// Y esconder una bodega es peor que esconder un producto, porque la bodega se une en
    /// casi todas las consultas de inventario: desaparecerían sus existencias, sus
    /// movimientos, sus entradas ENT- y las órdenes de compra pendientes dirigidas a ella.
    /// </summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id) {
        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(x => x.Id == id);
        if (warehouse == null)
            return NotFound();

        var conStock = await _db.InventoryItems
            .Where(i => i.WarehouseId == id && i.Quantity != 0)
            .Select(i => new { i.Quantity })
            .ToListAsync();
        if (conStock.Count > 0) {
            var unidades = conStock.Sum(x => x.Quantity);
            return Conflict(new {
                error = $"La bodega '{warehouse.Name}' todavía tiene {unidades:0.##} unidades en " +
                        $"{conStock.Count} producto(s). Traslade o ajuste ese inventario a cero antes de " +
                        "eliminarla; si se borra con existencias, ese stock desaparece de los reportes " +
                        "pero sigue registrado.",
            });
        }

        warehouse.IsDeleted = true;
        warehouse.IsActive = false;
        warehouse.UpdatedAt = DateTime.UtcNow;
        warehouse.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Bodega eliminada" });
    }

    /// <summary>Listar bodegas (búsqueda simple sin DX).</summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool? activeOnly = null, [FromQuery] string? search = null) {
        var query = _db.Warehouses.AsQueryable();

        if (activeOnly == true)
            query = query.Where(w => w.IsActive);

        if (!string.IsNullOrWhiteSpace(search)) {
            var s = search.ToLower();
            query = query.Where(w => w.Name.ToLower().Contains(s) || w.Code.ToLower().Contains(s));
        }

        var warehouses = await query.AsNoTracking()
            .OrderBy(w => w.Code)
            .Select(w => new {
                id = w.Id,
                code = w.Code,
                name = w.Name,
                address = w.Address,
                isActive = w.IsActive
            })
            .ToListAsync();

        return Ok(warehouses);
    }

    /// <summary>Obtener nombre de usuario del token/claims.</summary>
    private string GetUserName() => User.GetUserName();
}
