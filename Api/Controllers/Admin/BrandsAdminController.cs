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
/// Admin controller para gestionar Marcas (Brands).
/// Endpoints de CRUD, búsqueda y DX (DataExtreme para DataGrid).
/// </summary>
[ApiController]
[Route("api/v1/admin/Brands")]
[Authorize(Policy = "AdminOnly")]
public class BrandsAdminController : ControllerBase {
    private readonly ApplicationDbContext _db;
    private readonly ILogger<BrandsAdminController> _logger;

    public BrandsAdminController(ApplicationDbContext db, ILogger<BrandsAdminController> logger) {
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
            ? _db.Brands.IgnoreQueryFilters().Where(b => !b.IsDeleted)
            : _db.Brands.Where(b => !b.IsDeleted);

        if (activeOnly == true)
            query = query.Where(b => b.IsActive);

        if (!string.IsNullOrWhiteSpace(search)) {
            var s = search.ToLower();
            query = query.Where(b =>
                b.Name.ToLower().Contains(s) ||
                b.Code.ToLower().Contains(s) ||
                (b.Description != null && b.Description.ToLower().Contains(s))
            );
        }

        // Projection previa para minimizar columnas
        var projected = query.AsNoTracking().Select(b => new {
            id = b.Id,
            code = b.Code,
            shortCode = b.ShortCode,
            // Orden estable por código con NULL AL FINAL ("ZZZ": las letras ordenan tras los dígitos en collation lingüística); ver Docs/17
            codeSort = b.ShortCode ?? "ZZZ",
            name = b.Name,
            description = b.Description,
            tenantId = b.TenantId,
            pricingMode = b.PricingMode,
            defaultDiscountPct = b.DefaultDiscountPct,
            defaultMarginPct = b.DefaultMarginPct,
            isActive = b.IsActive,
            createdAt = b.CreatedAt,
            createdBy = b.CreatedBy,
            updatedAt = b.UpdatedAt,
            updatedBy = b.UpdatedBy
        });

        // B1: orden por código de registro por defecto (server-side); el usuario
        // puede reordenar desde la grid. Ver Docs/17-orden-por-codigo.md.
        DxDefaults.EnsureDefaultSort(loadOptions, "codeSort");
        loadOptions.RequireTotalCount = true;
        var result = await DataSourceLoader.LoadAsync(projected, loadOptions);
        return Ok(result);
    }

    /// <summary>DTO para crear/actualizar marca.</summary>
    public record UpsertBrandRequest(
        string Code,
        string Name,
        string? Description = null,
        bool IsActive = true,
        PricingMode PricingMode = PricingMode.COST_MARGIN,
        decimal? DefaultDiscountPct = null,
        decimal? DefaultMarginPct = null,
        string? ShortCode = null
    );

    private static bool IsValidShortCode(string? v, int width) =>
        string.IsNullOrWhiteSpace(v) || (v.Trim().Length == width && v.Trim().All(char.IsAsciiDigit));

    /// <summary>Crear nueva marca.</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] UpsertBrandRequest req) {
        // 0) Body requerido
        if (req is null)
            return BadRequest(new { error = "Body requerido" });

        // 1) Validaciones mínimas
        if (string.IsNullOrWhiteSpace(req.Code) || string.IsNullOrWhiteSpace(req.Name))
            return BadRequest(new { error = "Code y Name son requeridos" });

        // Margen sobre venta (2026-07-21): debe ser < 100% (precio = costo ÷ (1 − margen))
        if (req.DefaultMarginPct is decimal mPct && (mPct < 0 || mPct >= 100))
            return BadRequest(new { error = "El margen sobre venta debe ser mayor o igual a 0 y menor a 100%." });

        // 2) TenantId como string NO-nullable (clave para evitar CS8072)
        string tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        if (string.IsNullOrWhiteSpace(tenantId))
            return Unauthorized(new { error = "Tenant no encontrado en el token" });

        // 3) Normalizar Code
        var normalizedCode = req.Code.Trim().ToUpperInvariant();

        // 4) Validar unicidad por TenantId + Code
        var exists = await _db.Brands.AnyAsync(b =>
            b.TenantId == tenantId &&
            b.Code == normalizedCode
        );

        if (exists)
            return Conflict(new { error = "Este código de marca ya existe" });

        // Código SKU (2 dígitos, segmento MM del SKU) AUTOMÁTICO en servidor, como el
        // resto de maestros (EntityCodes): el cliente ya NO lo digita — req.ShortCode
        // se ignora a propósito, así la colisión es imposible por diseño (contador
        // atómico: el mayor del tenant + 1). Ancho fijo 2 → tope 99 marcas; suficiente
        // para Demo. Si algún día se agota, se responde 409 con mensaje claro:
        // NUNCA crece a 3 dígitos en silencio (rompería el formato MMGGSSS-PPPP-EE).
        var existingShort = await _db.Brands.IgnoreQueryFilters()
            .Where(b => b.TenantId == tenantId)
            .Select(b => b.ShortCode)
            .ToListAsync();
        var shortCode = Nemedi.CRM.Api.Infrastructure.EntityCodes.NextShortCode(existingShort, 2);
        if (shortCode == null)
            return Conflict(new { error = "No quedan códigos SKU de marca disponibles (máximo 99: el segmento MM del SKU es de 2 dígitos)." });

        // 5) Crear entidad
        var userName = GetUserName();

        var brand = new Brand {
            TenantId = tenantId,
            ShortCode = shortCode,
            Code = normalizedCode,
            Name = req.Name.Trim(),
            Description = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim(),
            PricingMode = req.PricingMode,
            DefaultDiscountPct = req.DefaultDiscountPct,
            DefaultMarginPct = req.DefaultMarginPct,
            IsActive = req.IsActive,
            CreatedBy = userName
        };

        _db.Brands.Add(brand);
        await _db.SaveChangesAsync();

        return CreatedAtAction(
            nameof(GetById),
            new { id = brand.Id },
            new { id = brand.Id, code = brand.Code, name = brand.Name, shortCode = brand.ShortCode }
        );
    }

    /// <summary>Obtener marca por ID.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id) {
        var brand = await _db.Brands.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (brand == null)
            return NotFound();

        return Ok(new {
            id = brand.Id,
            code = brand.Code,
            shortCode = brand.ShortCode,
            name = brand.Name,
            description = brand.Description,
            tenantId = brand.TenantId,
            pricingMode = brand.PricingMode,
            defaultDiscountPct = brand.DefaultDiscountPct,
            defaultMarginPct = brand.DefaultMarginPct,
            isActive = brand.IsActive,
            createdAt = brand.CreatedAt,
            createdBy = brand.CreatedBy,
            updatedAt = brand.UpdatedAt,
            updatedBy = brand.UpdatedBy
        });
    }

    /// <summary>Actualizar marca.</summary>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpsertBrandRequest req) {
        var brand = await _db.Brands.FirstOrDefaultAsync(x => x.Id == id);
        if (brand == null)
            return NotFound();

        // Margen sobre venta (2026-07-21): debe ser < 100% (precio = costo ÷ (1 − margen))
        if (req.DefaultMarginPct is decimal mPct && (mPct < 0 || mPct >= 100))
            return BadRequest(new { error = "El margen sobre venta debe ser mayor o igual a 0 y menor a 100%." });

        var normalizedCode = req.Code.Trim().ToUpperInvariant();

        // Validar unicidad (excluir el registro actual)
        if (await _db.Brands.AnyAsync(b => b.TenantId == brand.TenantId && b.Code == normalizedCode && b.Id != id))
            return Conflict(new { error = "Este código de marca ya existe" });

        var newShort = string.IsNullOrWhiteSpace(req.ShortCode) ? null : req.ShortCode.Trim();
        // Cinturón (Sprint 1): un payload sin código NUNCA borra el código existente.
        if (newShort != null && newShort != brand.ShortCode) {
            if (!IsValidShortCode(newShort, 2))
                return BadRequest(new { error = "ShortCode debe ser numérico de 2 dígitos" });
            // Editable solo mientras no existan SKUs generados con este código
            var hasSkus = await _db.ProductPresentations.AnyAsync(pp => pp.Sku != null && !pp.IsDeleted && pp.Product.BrandId == id);
            if (hasSkus)
                return Conflict(new { error = "No se puede cambiar el código corto: ya existen SKUs generados con él" });
            if (newShort != null && await _db.Brands.AnyAsync(b => b.TenantId == brand.TenantId && b.ShortCode == newShort && b.Id != id))
                return Conflict(new { error = "Ya existe una marca con este código corto" });
            brand.ShortCode = newShort;
        }

        brand.Code = normalizedCode;
        brand.Name = req.Name.Trim();
        brand.Description = req.Description?.Trim();
        brand.PricingMode = req.PricingMode;
        brand.DefaultDiscountPct = req.DefaultDiscountPct;
        brand.DefaultMarginPct = req.DefaultMarginPct;
        brand.IsActive = req.IsActive;
        brand.UpdatedAt = DateTime.UtcNow;
        brand.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();

        return Ok(new { id = brand.Id, message = "Marca actualizada exitosamente" });
    }

    /// <summary>Activar marca.</summary>
    [HttpPut("{id:guid}/activate")]
    public async Task<IActionResult> Activate(Guid id) {
        var brand = await _db.Brands.FirstOrDefaultAsync(x => x.Id == id);
        if (brand == null)
            return NotFound();

        brand.IsActive = true;
        brand.UpdatedAt = DateTime.UtcNow;
        brand.UpdatedBy = User?.Identity?.Name ?? "System";
        await _db.SaveChangesAsync();

        return Ok(new { message = "Marca activada" });
    }

    /// <summary>Desactivar marca.</summary>
    [HttpPut("{id:guid}/deactivate")]
    public async Task<IActionResult> Deactivate(Guid id) {
        var brand = await _db.Brands.FirstOrDefaultAsync(x => x.Id == id);
        if (brand == null)
            return NotFound();

        brand.IsActive = false;
        brand.UpdatedAt = DateTime.UtcNow;
        brand.UpdatedBy = User?.Identity?.Name ?? "System";
        await _db.SaveChangesAsync();

        return Ok(new { message = "Marca desactivada" });
    }

    /// <summary>Eliminar marca (soft delete).</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id) {
        var brand = await _db.Brands.FirstOrDefaultAsync(x => x.Id == id);
        if (brand == null)
            return NotFound();

        brand.IsDeleted = true;
        brand.UpdatedAt = DateTime.UtcNow;
        brand.UpdatedBy = User?.Identity?.Name ?? "System";
        await _db.SaveChangesAsync();

        return Ok(new { message = "Marca eliminada" });
    }

    /// <summary>Obtener nombre de usuario del token/claims.</summary>
    private string GetUserName() => User.GetUserName();

    /// <summary>
    /// Listar marcas (búsqueda simple sin DX).
    /// <para><c>configuredOnly=true</c>: solo marcas con el asistente completado, es decir
    /// con AL MENOS un grupo Y AL MENOS una presentación habilitados. Una marca sin
    /// parametrizar no puede recibir productos (los desplegables dependientes quedarían
    /// vacíos), así que no debe ofrecerse al crear producto ni al pedir la plantilla.</para>
    /// <para><c>withProductsOnly=true</c>: solo marcas que ya tienen productos — el criterio
    /// de los módulos de precios, donde ofrecer una marca sin productos no tiene nada que
    /// precificar.</para>
    /// <para><c>includeBrandId</c>: fuerza la inclusión de esa marca aunque no cumpla el
    /// filtro. Es para EDICIÓN: un producto viejo cuya marca quedó sin parametrizar debe
    /// seguir mostrando su marca actual.</para>
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> List(
            [FromQuery] bool? activeOnly = null,
            [FromQuery] string? search = null,
            [FromQuery] bool? configuredOnly = null,
            [FromQuery] bool? withProductsOnly = null,
            [FromQuery] Guid? includeBrandId = null) {
        var query = _db.Brands.AsQueryable();

        if (activeOnly == true)
            query = query.Where(b => b.IsActive);

        if (configuredOnly == true) {
            query = query.Where(b =>
                b.Id == includeBrandId ||
                (b.BrandGroups.Any(bg => !bg.IsDeleted) && b.BrandPresentations.Any(bp => !bp.IsDeleted && bp.IsActive)));
        }

        if (withProductsOnly == true) {
            query = query.Where(b =>
                b.Id == includeBrandId ||
                b.Products.Any(p => !p.IsDeleted));
        }

        if (!string.IsNullOrWhiteSpace(search)) {
            var s = search.ToLower();
            query = query.Where(b => b.Name.ToLower().Contains(s) || b.Code.ToLower().Contains(s));
        }

        var brands = await query.AsNoTracking()
            // B1: dropdowns ordenados por código de registro (nulls al final)
            .OrderBy(b => b.ShortCode == null).ThenBy(b => b.ShortCode).ThenBy(b => b.Code)
            .Select(b => new {
                id = b.Id,
                code = b.Code,
                shortCode = b.ShortCode,
                // Orden estable por código con NULL AL FINAL ("ZZZ": las letras ordenan tras los dígitos en collation lingüística); ver Docs/17
                codeSort = b.ShortCode ?? "ZZZ",
                name = b.Name,
                description = b.Description,
                pricingMode = b.PricingMode,
                defaultDiscountPct = b.DefaultDiscountPct,
                defaultMarginPct = b.DefaultMarginPct,
                isActive = b.IsActive
            })
            .ToListAsync();

        return Ok(brands);
    }

    // ─────────────────────────────────────────────────────────────
    // BrandGroup sub-resource endpoints
    // ─────────────────────────────────────────────────────────────

    /// <summary>Listar grupos asociados a una marca.</summary>
    [HttpGet("{brandId:guid}/groups")]
    public async Task<IActionResult> GetBrandGroups(Guid brandId) {
        var brand = await _db.Brands.FirstOrDefaultAsync(b => b.Id == brandId);
        if (brand == null)
            return NotFound(new { error = "Marca no encontrada" });

        var groups = await _db.BrandGroups
            .AsNoTracking()
            .Where(bg => bg.BrandId == brandId)
            // B1: wizard y cascadas ordenados por código de registro
            .OrderBy(bg => bg.ProductGroup.ShortCode == null).ThenBy(bg => bg.ProductGroup.ShortCode).ThenBy(bg => bg.ProductGroup.Name)
            .Select(bg => new {
                id = bg.Id,
                brandId = bg.BrandId,
                productGroupId = bg.ProductGroupId,
                productGroupName = bg.ProductGroup.Name,
                productGroupShortCode = bg.ProductGroup.ShortCode,
                createdAt = bg.CreatedAt
            })
            .ToListAsync();

        return Ok(groups);
    }

    /// <summary>DTO para agregar grupo a marca.</summary>
    public record AddBrandGroupRequest(Guid ProductGroupId);

    /// <summary>Asociar grupo a marca.</summary>
    [HttpPost("{brandId:guid}/groups")]
    public async Task<IActionResult> AddBrandGroup(Guid brandId, [FromBody] AddBrandGroupRequest req) {
        if (req is null)
            return BadRequest(new { error = "Body requerido" });

        string tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(tenantId))
            return Unauthorized(new { error = "Tenant no encontrado en el token" });

        var brand = await _db.Brands.FirstOrDefaultAsync(b => b.Id == brandId);
        if (brand == null)
            return NotFound(new { error = "Marca no encontrada" });

        var productGroup = await _db.ProductGroups.FirstOrDefaultAsync(pg => pg.Id == req.ProductGroupId);
        if (productGroup == null)
            return BadRequest(new { error = "Grupo de producto no encontrado" });

        var alreadyExists = await _db.BrandGroups.AnyAsync(bg =>
            bg.BrandId == brandId && bg.ProductGroupId == req.ProductGroupId);
        if (alreadyExists)
            return Conflict(new { error = "Este grupo ya está asociado a la marca" });

        var entity = new BrandGroup {
            TenantId = tenantId,
            BrandId = brandId,
            ProductGroupId = req.ProductGroupId,
            CreatedBy = GetUserName()
        };

        _db.BrandGroups.Add(entity);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(GetBrandGroups), new { brandId }, new {
            id = entity.Id,
            brandId = entity.BrandId,
            productGroupId = entity.ProductGroupId,
            productGroupName = productGroup.Name
        });
    }

    /// <summary>Eliminar asociación grupo-marca (soft delete).</summary>
    [HttpDelete("{brandId:guid}/groups/{brandGroupId:guid}")]
    public async Task<IActionResult> DeleteBrandGroup(Guid brandId, Guid brandGroupId) {
        var brandGroup = await _db.BrandGroups.FirstOrDefaultAsync(bg => bg.Id == brandGroupId && bg.BrandId == brandId);
        if (brandGroup == null)
            return NotFound(new { error = "Asociación grupo-marca no encontrada" });

        brandGroup.IsDeleted = true;
        brandGroup.UpdatedAt = DateTime.UtcNow;
        brandGroup.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Asociación grupo-marca eliminada" });
    }

    // ─────────────────────────────────────────────────────────────
    // BrandSubgroup sub-resource endpoints (parametrización de marca)
    // ─────────────────────────────────────────────────────────────

    /// <summary>Listar subgrupos asociados a una marca.</summary>
    [HttpGet("{brandId:guid}/subgroups")]
    public async Task<IActionResult> GetBrandSubgroups(Guid brandId) {
        var brand = await _db.Brands.FirstOrDefaultAsync(b => b.Id == brandId);
        if (brand == null)
            return NotFound(new { error = "Marca no encontrada" });

        var subgroups = await _db.BrandSubgroups
            .AsNoTracking()
            .Where(bs => bs.BrandId == brandId)
            // B1: wizard y cascadas ordenados por código de registro
            .OrderBy(bs => bs.ProductSubgroup.ShortCode == null).ThenBy(bs => bs.ProductSubgroup.ShortCode).ThenBy(bs => bs.ProductSubgroup.Name)
            .Select(bs => new {
                id = bs.Id,
                brandId = bs.BrandId,
                productSubgroupId = bs.ProductSubgroupId,
                productSubgroupName = bs.ProductSubgroup.Name,
                productSubgroupShortCode = bs.ProductSubgroup.ShortCode,
                productGroupId = bs.ProductSubgroup.ProductGroupId,
                createdAt = bs.CreatedAt
            })
            .ToListAsync();

        return Ok(subgroups);
    }

    /// <summary>DTO para agregar subgrupo a marca.</summary>
    public record AddBrandSubgroupRequest(Guid ProductSubgroupId);

    /// <summary>Asociar subgrupo a marca. El grupo padre del subgrupo debe estar asociado a la marca.</summary>
    [HttpPost("{brandId:guid}/subgroups")]
    public async Task<IActionResult> AddBrandSubgroup(Guid brandId, [FromBody] AddBrandSubgroupRequest req) {
        if (req is null)
            return BadRequest(new { error = "Body requerido" });

        string tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(tenantId))
            return Unauthorized(new { error = "Tenant no encontrado en el token" });

        var brand = await _db.Brands.FirstOrDefaultAsync(b => b.Id == brandId);
        if (brand == null)
            return NotFound(new { error = "Marca no encontrada" });

        var subgroup = await _db.ProductSubgroups.FirstOrDefaultAsync(s => s.Id == req.ProductSubgroupId);
        if (subgroup == null)
            return BadRequest(new { error = "Subgrupo de producto no encontrado" });

        var parentGroupLinked = await _db.BrandGroups.AnyAsync(bg =>
            bg.BrandId == brandId && bg.ProductGroupId == subgroup.ProductGroupId && !bg.IsDeleted);
        if (!parentGroupLinked)
            return BadRequest(new { error = "El grupo padre del subgrupo no está asociado a la marca" });

        var alreadyExists = await _db.BrandSubgroups.AnyAsync(bs =>
            bs.BrandId == brandId && bs.ProductSubgroupId == req.ProductSubgroupId);
        if (alreadyExists)
            return Conflict(new { error = "Este subgrupo ya está asociado a la marca" });

        var entity = new BrandSubgroup {
            TenantId = tenantId,
            BrandId = brandId,
            ProductSubgroupId = req.ProductSubgroupId,
            CreatedBy = GetUserName()
        };

        _db.BrandSubgroups.Add(entity);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(GetBrandSubgroups), new { brandId }, new {
            id = entity.Id,
            brandId = entity.BrandId,
            productSubgroupId = entity.ProductSubgroupId,
            productSubgroupName = subgroup.Name
        });
    }

    /// <summary>Eliminar asociación subgrupo-marca (soft delete).</summary>
    [HttpDelete("{brandId:guid}/subgroups/{brandSubgroupId:guid}")]
    public async Task<IActionResult> DeleteBrandSubgroup(Guid brandId, Guid brandSubgroupId) {
        var brandSubgroup = await _db.BrandSubgroups.FirstOrDefaultAsync(bs => bs.Id == brandSubgroupId && bs.BrandId == brandId);
        if (brandSubgroup == null)
            return NotFound(new { error = "Asociación subgrupo-marca no encontrada" });

        brandSubgroup.IsDeleted = true;
        brandSubgroup.UpdatedAt = DateTime.UtcNow;
        brandSubgroup.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Asociación subgrupo-marca eliminada" });
    }

    // ─────────────────────────────────────────────────────────────
    // BrandPresentation sub-resource endpoints
    // ─────────────────────────────────────────────────────────────

    /// <summary>Listar presentaciones de una marca.</summary>
    [HttpGet("{brandId:guid}/presentations")]
    public async Task<IActionResult> GetBrandPresentations(Guid brandId) {
        var brand = await _db.Brands.FirstOrDefaultAsync(b => b.Id == brandId);
        if (brand == null)
            return NotFound(new { error = "Marca no encontrada" });

        var presentations = await _db.BrandPresentations
            .AsNoTracking()
            .Where(bp => bp.BrandId == brandId)
            // B1: wizard y cascadas ordenados por código de registro
            .OrderBy(bp => bp.Presentation.ShortCode == null).ThenBy(bp => bp.Presentation.ShortCode).ThenBy(bp => bp.DisplayName)
            .Select(bp => new {
                id = bp.Id,
                brandId = bp.BrandId,
                presentationId = bp.PresentationId,
                presentationName = bp.Presentation.Name,
                presentationShortCode = bp.Presentation.ShortCode,
                unitOfMeasureId = bp.UnitOfMeasureId,
                unitOfMeasureName = bp.UnitOfMeasure.Name,
                unitAbbreviation = bp.UnitOfMeasure.Abbreviation,
                content = bp.Content,
                displayName = bp.DisplayName,
                isActive = bp.IsActive,
                createdAt = bp.CreatedAt
            })
            .ToListAsync();

        return Ok(presentations);
    }

    /// <summary>DTO para crear/actualizar presentación de marca.</summary>
    public record UpsertBrandPresentationRequest(Guid PresentationId, Guid UnitOfMeasureId, decimal Content, bool IsActive = true);

    /// <summary>Crear presentación de marca.</summary>
    [HttpPost("{brandId:guid}/presentations")]
    public async Task<IActionResult> CreateBrandPresentation(Guid brandId, [FromBody] UpsertBrandPresentationRequest req) {
        if (req is null)
            return BadRequest(new { error = "Body requerido" });

        string tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(tenantId))
            return Unauthorized(new { error = "Tenant no encontrado en el token" });

        var brand = await _db.Brands.FirstOrDefaultAsync(b => b.Id == brandId);
        if (brand == null)
            return NotFound(new { error = "Marca no encontrada" });

        var pres = await _db.Presentations.FirstOrDefaultAsync(p => p.Id == req.PresentationId);
        if (pres == null)
            return BadRequest(new { error = "Presentación no encontrada" });

        var uom = await _db.UnitOfMeasures.FirstOrDefaultAsync(u => u.Id == req.UnitOfMeasureId);
        if (uom == null)
            return BadRequest(new { error = "Unidad de medida no encontrada" });

        if (req.Content <= 0)
            return BadRequest(new { error = "Content debe ser mayor a 0" });

        var alreadyExists = await _db.BrandPresentations.AnyAsync(bp =>
            bp.TenantId == tenantId &&
            bp.BrandId == brandId &&
            bp.PresentationId == req.PresentationId &&
            bp.Content == req.Content);
        if (alreadyExists)
            return Conflict(new { error = "Ya existe una presentación con esta combinación de marca, presentación y contenido" });

        var entity = new BrandPresentation {
            TenantId = tenantId,
            BrandId = brandId,
            PresentationId = req.PresentationId,
            UnitOfMeasureId = req.UnitOfMeasureId,
            Content = req.Content,
            DisplayName = $"{pres.Name} {req.Content.ToString(System.Globalization.CultureInfo.InvariantCulture)}{uom.Abbreviation}",
            IsActive = req.IsActive,
            CreatedBy = GetUserName()
        };

        _db.BrandPresentations.Add(entity);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(GetBrandPresentations), new { brandId }, new {
            id = entity.Id,
            brandId = entity.BrandId,
            presentationId = entity.PresentationId,
            presentationName = pres.Name,
            unitOfMeasureId = entity.UnitOfMeasureId,
            unitOfMeasureName = uom.Name,
            unitAbbreviation = uom.Abbreviation,
            content = entity.Content,
            displayName = entity.DisplayName,
            isActive = entity.IsActive
        });
    }

    /// <summary>Actualizar presentación de marca.</summary>
    [HttpPut("{brandId:guid}/presentations/{id:guid}")]
    public async Task<IActionResult> UpdateBrandPresentation(Guid brandId, Guid id, [FromBody] UpsertBrandPresentationRequest req) {
        if (req is null)
            return BadRequest(new { error = "Body requerido" });

        var entity = await _db.BrandPresentations.FirstOrDefaultAsync(bp => bp.Id == id && bp.BrandId == brandId);
        if (entity == null)
            return NotFound(new { error = "Presentación de marca no encontrada" });

        var pres = await _db.Presentations.FirstOrDefaultAsync(p => p.Id == req.PresentationId);
        if (pres == null)
            return BadRequest(new { error = "Presentación no encontrada" });

        var uom = await _db.UnitOfMeasures.FirstOrDefaultAsync(u => u.Id == req.UnitOfMeasureId);
        if (uom == null)
            return BadRequest(new { error = "Unidad de medida no encontrada" });

        if (req.Content <= 0)
            return BadRequest(new { error = "Content debe ser mayor a 0" });

        // Uniqueness check excluding current record
        var alreadyExists = await _db.BrandPresentations.AnyAsync(bp =>
            bp.TenantId == entity.TenantId &&
            bp.BrandId == brandId &&
            bp.PresentationId == req.PresentationId &&
            bp.Content == req.Content &&
            bp.Id != id);
        if (alreadyExists)
            return Conflict(new { error = "Ya existe una presentación con esta combinación de marca, presentación y contenido" });

        entity.PresentationId = req.PresentationId;
        entity.UnitOfMeasureId = req.UnitOfMeasureId;
        entity.Content = req.Content;
        entity.DisplayName = $"{pres.Name} {req.Content.ToString(System.Globalization.CultureInfo.InvariantCulture)}{uom.Abbreviation}";
        entity.IsActive = req.IsActive;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();

        return Ok(new {
            id = entity.Id,
            displayName = entity.DisplayName,
            message = "Presentación de marca actualizada exitosamente"
        });
    }

    /// <summary>Eliminar presentación de marca (soft delete).</summary>
    [HttpDelete("{brandId:guid}/presentations/{id:guid}")]
    public async Task<IActionResult> DeleteBrandPresentation(Guid brandId, Guid id) {
        var entity = await _db.BrandPresentations.FirstOrDefaultAsync(bp => bp.Id == id && bp.BrandId == brandId);
        if (entity == null)
            return NotFound(new { error = "Presentación de marca no encontrada" });

        // Guard: check if any ProductPresentations reference this BrandPresentation
        var inUse = await _db.ProductPresentations.AnyAsync(pp => pp.BrandPresentationId == id);
        if (inUse)
            return Conflict(new { error = "No se puede eliminar: hay productos usando esta presentación" });

        entity.IsDeleted = true;
        entity.UpdatedAt = DateTime.UtcNow;
        entity.UpdatedBy = GetUserName();
        await _db.SaveChangesAsync();

        return Ok(new { message = "Presentación de marca eliminada" });
    }
}
