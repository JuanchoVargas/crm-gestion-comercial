using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Infrastructure;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using DevExtreme.AspNet.Data;
using DevExtreme.AspNet.Data.ResponseModel;

namespace Nemedi.CRM.Api.Controllers.Admin;

/// <summary>
/// Bloque 2 — Vendedores (spec funcional §5.9). Entidad de primera clase que
/// reemplaza el texto libre de vendedor en la salida y es la base del futuro
/// módulo de Presupuesto. Código VEN-###### asignado por el servidor.
/// </summary>
[Authorize(Roles = "SuperAdmin,Admin")]
[ApiController]
[Route("api/v1/admin/sellers")]
public class SellersController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly ILogger<SellersController> _logger;

    public SellersController(ApplicationDbContext db, ILogger<SellersController> logger)
    {
        _db = db;
        _logger = logger;
    }

    public record SellerRequest(string Name, string? UserId, bool IsActive);

    // ── Grid DevExtreme ──
    [HttpPost("dx")]
    public async Task<LoadResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions)
    {
        var query = _db.Sellers
            .AsNoTracking()
            .Select(s => new
            {
                id = s.Id,
                code = s.Code,
                name = s.Name,
                userId = s.UserId,
                userName = s.User != null ? (s.User.FirstName + " " + s.User.LastName).Trim() : null,
                isActive = s.IsActive,
                createdAt = s.CreatedAt
            });
        loadOptions.RequireTotalCount = true;
        return await DataSourceLoader.LoadAsync(query, loadOptions);
    }

    // ── Lookup (dropdown de la venta) ──
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool activeOnly = true)
    {
        var query = _db.Sellers.AsNoTracking();
        if (activeOnly) query = query.Where(s => s.IsActive);
        var items = await query
            .OrderBy(s => s.Name)
            .Select(s => new { id = s.Id, code = s.Code, name = s.Name, isActive = s.IsActive, userId = s.UserId })
            .ToListAsync();
        return Ok(items);
    }

    // Bloque 2 — vendedor vinculado al usuario logueado (para preasignar la salida).
    // Vendedor logueado → su propio Seller; un admin sin Seller → null.
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var userId = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (string.IsNullOrWhiteSpace(userId)) return Ok((object?)null);
        var seller = await _db.Sellers.AsNoTracking()
            .Where(s => s.UserId == userId && s.IsActive)
            .Select(s => new { id = s.Id, code = s.Code, name = s.Name })
            .FirstOrDefaultAsync();
        return Ok((object?)seller);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var s = await _db.Sellers.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new { id = x.Id, code = x.Code, name = x.Name, userId = x.UserId, isActive = x.IsActive })
            .FirstOrDefaultAsync();
        if (s == null) return NotFound(new { error = "Vendedor no encontrado." });
        return Ok(s);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] SellerRequest req)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(tenantId)) return Unauthorized(new { error = "Tenant no encontrado en el token" });
        if (string.IsNullOrWhiteSpace(req.Name)) return BadRequest(new { error = "El nombre es requerido." });

        var userName = User.GetUserName();
        var (linkOk, normalizedUserId, linkError) = await ValidateUserLinkAsync(tenantId, req.UserId);
        if (!linkOk) return BadRequest(new { error = linkError });

        var isRelational = _db.Database.IsRelational();
        await using var tx = isRelational ? await _db.Database.BeginTransactionAsync() : null;

        // Código VEN-###### del servidor
        var code = await EntityCodes.NextAsync(_db, tenantId, EntityCodes.Sellers, async () => {
            var codes = await _db.Sellers.IgnoreQueryFilters()
                .Where(s => s.TenantId == tenantId).Select(s => s.Code).ToListAsync();
            return EntityCodes.MaxExistingConsecutive(codes, EntityCodes.Sellers);
        });
        while (await _db.Sellers.IgnoreQueryFilters().AnyAsync(s => s.TenantId == tenantId && s.Code == code))
            code = await EntityCodes.NextAsync(_db, tenantId, EntityCodes.Sellers, () => Task.FromResult(0));

        var seller = new Seller
        {
            TenantId = tenantId,
            Code = code,
            Name = req.Name.Trim(),
            UserId = normalizedUserId,
            IsActive = req.IsActive,
            CreatedBy = userName
        };
        _db.Sellers.Add(seller);
        await _db.SaveChangesAsync();
        if (tx != null) await tx.CommitAsync();

        return CreatedAtAction(nameof(GetById), new { id = seller.Id }, new { id = seller.Id, code = seller.Code });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] SellerRequest req)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var seller = await _db.Sellers.FirstOrDefaultAsync(s => s.Id == id);
        if (seller == null) return NotFound(new { error = "Vendedor no encontrado." });
        if (string.IsNullOrWhiteSpace(req.Name)) return BadRequest(new { error = "El nombre es requerido." });

        var (linkOk, normalizedUserId, linkError) = await ValidateUserLinkAsync(tenantId, req.UserId);
        if (!linkOk) return BadRequest(new { error = linkError });

        seller.Name = req.Name.Trim();
        seller.UserId = normalizedUserId;
        seller.IsActive = req.IsActive;
        seller.UpdatedAt = DateTime.UtcNow;
        seller.UpdatedBy = User.GetUserName();
        await _db.SaveChangesAsync();
        return Ok(new { id = seller.Id });
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var seller = await _db.Sellers.FirstOrDefaultAsync(s => s.Id == id);
        if (seller == null) return NotFound(new { error = "Vendedor no encontrado." });
        seller.IsDeleted = true;
        seller.IsActive = false;
        seller.UpdatedAt = DateTime.UtcNow;
        seller.UpdatedBy = User.GetUserName();
        await _db.SaveChangesAsync();
        return Ok(new { id = seller.Id, deleted = true });
    }

    // Valida que el usuario exista en el tenant (si se envía). Devuelve
    // (ok, userIdNormalizado, error). UserId nulo/vacío = vendedor sin login (válido).
    private async Task<(bool ok, string? userId, string? error)> ValidateUserLinkAsync(string tenantId, string? userId)
    {
        if (string.IsNullOrWhiteSpace(userId)) return (true, null, null);
        var exists = await _db.Users.AnyAsync(u => u.Id == userId && u.TenantId == tenantId);
        if (!exists) return (false, null, "El usuario a vincular no existe en el tenant.");
        return (true, userId, null);
    }
}
