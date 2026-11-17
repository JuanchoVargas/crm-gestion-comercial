using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Infrastructure;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Domain.Entities;
using System.Text.Json;
using System.Security.Claims;
using DevExtreme.AspNet.Data;
using DevExtreme.AspNet.Data.ResponseModel;
using DevExtreme.AspNet.Data.Helpers; // ensure extension resolution (some versions)

namespace Nemedi.CRM.Api.Controllers.Admin;

// Unified Admin-only Suppliers controller (DX listing, filtering, CRUD, activate/deactivate, soft delete)
[ApiController]
[Route("api/v1/admin/Suppliers")]
[Authorize(Policy = "AdminOnly")] // Admin or SuperAdmin
public class SuppliersAdminController : ControllerBase {
	private readonly ApplicationDbContext _db;
	private readonly ILogger<SuppliersAdminController> _logger;
	public SuppliersAdminController(ApplicationDbContext db, ILogger<SuppliersAdminController> logger) { _db = db; _logger = logger; }

	// DevExtreme load request DTOs
	public class DxSort { public string? selector { get; set; } public bool desc { get; set; } }
	public class DxUserData { public bool? activeOnly { get; set; } }
	public class DxLoadRequest {
		public int? skip { get; set; }
		public int? take { get; set; }
		public string? searchValue { get; set; }
		public List<DxSort>? sort { get; set; }
		public DxUserData? userData { get; set; }
		public JsonElement? filter { get; set; }
	}

	[HttpPost("dx")]
	public async Task<IActionResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions, [FromQuery] bool? activeOnly = null, [FromQuery] string? search = null) {
		var isSuperAdmin = User.IsInRole("SuperAdmin") || User.Claims.Any(c => c.Type == ClaimTypes.Role && c.Value == "SuperAdmin");
		var query = isSuperAdmin
			? _db.Suppliers.IgnoreQueryFilters().Where(s => !s.IsDeleted)
			: _db.Suppliers.Where(s => !s.IsDeleted);

		if (activeOnly == true) query = query.Where(s => s.IsActive);

		if (!string.IsNullOrWhiteSpace(search)) {
			var s = search.ToLower();
			query = query.Where(sp =>
				sp.Name.ToLower().Contains(s) ||
				sp.Code.ToLower().Contains(s) ||
				(!string.IsNullOrEmpty(sp.DocumentNumber) && sp.DocumentNumber.ToLower().Contains(s)) ||
				(!string.IsNullOrEmpty(sp.City) && sp.City.ToLower().Contains(s)) ||
				(!string.IsNullOrEmpty(sp.Department) && sp.Department.ToLower().Contains(s)) ||
				(sp.ContactName != null && sp.ContactName.ToLower().Contains(s)) ||
				(sp.Email != null && sp.Email.ToLower().Contains(s))
			);
		}

		// Projection BEFORE DataSourceLoader to minimize column set
		var projected = query.AsNoTracking().Select(s => new {
			id = s.Id,
			name = s.Name,
			code = s.Code,
			tenantId = s.TenantId,
			documentType = s.DocumentType,
			documentNumber = s.DocumentNumber,
			department = s.Department,
			city = s.City,
			contactName = s.ContactName,
			email = s.Email,
			phone = s.Phone,
			phone2 = s.Phone2,
			address = s.Address,
			isActive = s.IsActive,
			createdAt = s.CreatedAt
		});

		loadOptions.RequireTotalCount = true;
		var result = await DataSourceLoader.LoadAsync(projected, loadOptions);
		return Ok(result);
	}

	public record UpsertSupplierRequest(
			string? Code,   // HOTFIX 21/07: en creación lo asigna el SERVIDOR (EntityCodes); si viene, se respeta (compatibilidad API)
			string Name,
			string? DocumentType,
			string? DocumentNumber,
			string? Department,
			string? City,
			string? ContactName,
			string? Address,
			string? Phone,
			string? Phone2,
			string? Email,
			bool IsActive = true,
			// H4 (Bloque 9): la UI manda ids de clasificador; Department/City (texto) se siguen aceptando (API vieja)
			int? DepartmentId = null,
			int? CityId = null
	);

	private async Task<string?> ApplyGeoAsync(Supplier entity, UpsertSupplierRequest req) {
		var (geo, error) = await GeoClassifierResolver.ResolveAsync(_db, req.DepartmentId, req.Department, req.CityId, req.City);
		if (error != null) return error;
		entity.DepartmentClassifierId = geo!.DepartmentId;
		entity.Department = geo.DepartmentName;
		entity.CityClassifierId = geo.CityId;
		entity.City = geo.CityName;
		return null;
	}

	[HttpPost]
	public async Task<IActionResult> Create([FromBody] UpsertSupplierRequest req) {
		if (string.IsNullOrWhiteSpace(req.Name)) return BadRequest(new { error = "Name required" });
		var tenantId = User?.FindFirst("tenant_id")?.Value ?? string.Empty;
		if (string.IsNullOrWhiteSpace(tenantId)) return Unauthorized(new { error = "Tenant no encontrado en el token" });
		var (geoCheck, geoError) = await GeoClassifierResolver.ResolveAsync(_db, req.DepartmentId, req.Department, req.CityId, req.City);
		if (geoError != null) return BadRequest(new { error = geoError });

		var isRelational = _db.Database.IsRelational();
		await using var tx = isRelational ? await _db.Database.BeginTransactionAsync() : null;

		string normalizedCode;
		if (string.IsNullOrWhiteSpace(req.Code)) {
			// Consecutivo del SERVIDOR (decisión 21/07). Los códigos libres
			// existentes (p.ej. NIT) se conservan y no cuentan como consecutivo.
			normalizedCode = await EntityCodes.NextAsync(_db, tenantId, EntityCodes.Suppliers, async () => {
				var codes = await _db.Suppliers.IgnoreQueryFilters()
					.Where(s => s.TenantId == tenantId).Select(s => s.Code).ToListAsync();
				return EntityCodes.MaxExistingConsecutive(codes, EntityCodes.Suppliers);
			});
			while (await _db.Suppliers.IgnoreQueryFilters().AnyAsync(s => s.TenantId == tenantId && s.Code == normalizedCode))
				normalizedCode = await EntityCodes.NextAsync(_db, tenantId, EntityCodes.Suppliers, () => Task.FromResult(0));
		} else {
			normalizedCode = req.Code.Trim().ToUpperInvariant();
			if (await _db.Suppliers.AnyAsync(s => s.Code == normalizedCode)) return Conflict(new { error = "Code already exists" });
		}
		var userName = User?.Identity?.Name ?? User?.Claims?.FirstOrDefault(c => c.Type == "email")?.Value ?? "System";
		var entity = new Supplier {
			TenantId = tenantId,
			Code = normalizedCode,
			Name = req.Name.Trim(),
			DocumentType = req.DocumentType?.Trim().ToUpperInvariant() ?? string.Empty,
			DocumentNumber = req.DocumentNumber?.Trim() ?? string.Empty,
			DepartmentClassifierId = geoCheck!.DepartmentId, Department = geoCheck.DepartmentName,   // H4: FK + nombre canónico
			CityClassifierId = geoCheck.CityId, City = geoCheck.CityName,
			ContactName = req.ContactName?.Trim() ?? string.Empty,
			Address = req.Address?.Trim() ?? string.Empty,
			Phone = req.Phone?.Replace(" ", "").Trim() ?? string.Empty,
			Phone2 = string.IsNullOrWhiteSpace(req.Phone2) ? null : req.Phone2.Replace(" ", "").Trim(),
			Email = req.Email?.Trim() ?? string.Empty,
			IsActive = req.IsActive,
			CreatedBy = userName
		};
		_db.Suppliers.Add(entity);
		await _db.SaveChangesAsync();
		if (tx != null) await tx.CommitAsync();
		return CreatedAtAction(nameof(GetById), new { id = entity.Id }, new { id = entity.Id, code = entity.Code });
	}

	/// <summary>
	/// Lookup liviano de proveedores activos (para selectores del frontend).
	/// </summary>
	[HttpGet]
	public async Task<IActionResult> GetAll([FromQuery] bool activeOnly = false) {
		var query = _db.Suppliers.Where(s => !s.IsDeleted);
		if (activeOnly) query = query.Where(s => s.IsActive);
		var items = await query.AsNoTracking()
			.OrderBy(s => s.Name)
			.Select(s => new { id = s.Id, code = s.Code, name = s.Name })
			.ToListAsync();
		return Ok(new { items });
	}

	[HttpGet("{id:guid}")]
	public async Task<IActionResult> GetById(Guid id) {
		var s = await _db.Suppliers.AsNoTracking().Where(x => x.Id == id).Select(x => new {
			id = x.Id, tenantId = x.TenantId, code = x.Code, name = x.Name, contactName = x.ContactName,
			documentType = x.DocumentType, documentNumber = x.DocumentNumber,
			department = x.Department, city = x.City,
			departmentId = x.DepartmentClassifierId, cityId = x.CityClassifierId,   // H4 (Bloque 9)
			address = x.Address, phone = x.Phone, phone2 = x.Phone2, email = x.Email,
			isActive = x.IsActive, createdAt = x.CreatedAt, updatedAt = x.UpdatedAt, createdBy = x.CreatedBy, updatedBy = x.UpdatedBy
		}).FirstOrDefaultAsync();
		if (s == null) return NotFound();
		return Ok(s);
	}

	[HttpPut("{id:guid}")]
	public async Task<IActionResult> Update(Guid id, [FromBody] UpsertSupplierRequest req) {
		var s = await _db.Suppliers.FirstOrDefaultAsync(x => x.Id == id);
		if (s == null) return NotFound();
		// El código es del servidor: un payload sin código NUNCA lo borra
		var normalizedCode = string.IsNullOrWhiteSpace(req.Code) ? s.Code : req.Code.Trim().ToUpperInvariant();
		if (await _db.Suppliers.AnyAsync(x => x.Code == normalizedCode && x.Id != id)) return Conflict(new { error = "Code already exists" });
		s.Code = normalizedCode;
		s.Name = req.Name.Trim();
		s.DocumentType = req.DocumentType?.Trim().ToUpperInvariant() ?? string.Empty;
		s.DocumentNumber = req.DocumentNumber?.Trim() ?? string.Empty;
		var geoError = await ApplyGeoAsync(s, req);   // H4: FK + nombre canónico
		if (geoError != null) return BadRequest(new { error = geoError });
		s.ContactName = req.ContactName?.Trim() ?? string.Empty;
		s.Address = req.Address?.Trim() ?? string.Empty;
		s.Phone = req.Phone?.Replace(" ", "").Trim() ?? string.Empty;
		s.Phone2 = string.IsNullOrWhiteSpace(req.Phone2) ? null : req.Phone2.Replace(" ", "").Trim();
		s.Email = req.Email?.Trim() ?? string.Empty;
		s.IsActive = req.IsActive;
		s.UpdatedAt = DateTime.UtcNow;
		s.UpdatedBy = User?.Identity?.Name ?? User?.Claims?.FirstOrDefault(c => c.Type == "email")?.Value ?? "System";
		await _db.SaveChangesAsync();
		return Ok(new { id = s.Id });
	}

	// ── Vínculo proveedor↔marcas (Bloque 5/6) ─────────────────────────────
	// "¿Qué marcas le compro a este proveedor?" Alimenta el Sugerido de compra
	// (agrupa faltantes por proveedor vía la marca del producto) y precarga el
	// proveedor al generar la OC.

	// PrimaryBrandIds (#4a): marcas para las que ESTE proveedor es el principal
	// (subconjunto de BrandIds). A lo sumo un principal por marca (índice único).
	public record SetSupplierBrandsRequest(List<Guid>? BrandIds, List<Guid>? PrimaryBrandIds = null);

	[HttpGet("{id:guid}/brands")]
	public async Task<IActionResult> GetBrands(Guid id) {
		var supplier = await _db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
		if (supplier == null) return NotFound();
		var items = await _db.SupplierBrands.AsNoTracking()
			.Where(sb => sb.SupplierId == id)
			.Join(_db.Brands, sb => sb.BrandId, b => b.Id,
				(sb, b) => new { brandId = b.Id, code = b.Code, name = b.Name, isPrimary = sb.IsPrimary ?? false })
			.OrderBy(x => x.name)
			.ToListAsync();
		return Ok(new { items });
	}

	[HttpPut("{id:guid}/brands")]
	public async Task<IActionResult> SetBrands(Guid id, [FromBody] SetSupplierBrandsRequest req) {
		var tenantId = User?.FindFirst("tenant_id")?.Value ?? string.Empty;
		if (string.IsNullOrWhiteSpace(tenantId)) return Unauthorized(new { error = "Tenant no encontrado en el token" });
		var supplier = await _db.Suppliers.FirstOrDefaultAsync(s => s.Id == id);
		if (supplier == null) return NotFound();

		var wanted = (req.BrandIds ?? new List<Guid>()).Distinct().ToHashSet();
		if (wanted.Count > 0) {
			// _db.Brands ya está filtrado por tenant y no-borrado
			var validCount = await _db.Brands.CountAsync(b => wanted.Contains(b.Id));
			if (validCount != wanted.Count) return BadRequest(new { error = "Una o más marcas no existen." });
		}

		// Principales: solo entre las marcas seleccionadas.
		var primary = (req.PrimaryBrandIds ?? new List<Guid>()).Distinct().Where(b => wanted.Contains(b)).ToHashSet();
		// Pre-chequeo: ninguna de esas marcas puede tener YA otro proveedor principal.
		foreach (var bId in primary) {
			var otherPrimary = await _db.SupplierBrands
				.Where(sb => sb.BrandId == bId && sb.SupplierId != id && sb.IsPrimary == true)
				.Select(sb => sb.Supplier.Name)
				.FirstOrDefaultAsync();
			if (otherPrimary != null) {
				var brandName = await _db.Brands.Where(b => b.Id == bId).Select(b => b.Name).FirstOrDefaultAsync();
				return Conflict(new { error = $"La marca '{brandName}' ya tiene a '{otherPrimary}' como proveedor principal. Quítelo primero." });
			}
		}

		var userName = User?.Identity?.Name ?? User?.Claims?.FirstOrDefault(c => c.Type == "email")?.Value ?? "System";
		// Traer TODOS los vínculos (incluidos los soft-deleted) para reactivar en
		// vez de duplicar y no chocar con el índice único filtrado.
		var existing = await _db.SupplierBrands.IgnoreQueryFilters()
			.Where(sb => sb.TenantId == tenantId && sb.SupplierId == id)
			.ToListAsync();

		foreach (var link in existing.Where(l => !l.IsDeleted && !wanted.Contains(l.BrandId))) {
			link.IsDeleted = true; link.IsPrimary = null; link.UpdatedAt = DateTime.UtcNow; link.UpdatedBy = userName;
		}
		foreach (var brandId in wanted) {
			var link = existing.FirstOrDefault(l => l.BrandId == brandId);
			bool? isPrimary = primary.Contains(brandId) ? true : null;
			if (link == null) {
				_db.SupplierBrands.Add(new SupplierBrand {
					TenantId = tenantId, SupplierId = id, BrandId = brandId, IsPrimary = isPrimary, CreatedBy = userName
				});
			} else {
				link.IsDeleted = false; link.IsPrimary = isPrimary; link.UpdatedAt = DateTime.UtcNow; link.UpdatedBy = userName;
			}
		}
		await _db.SaveChangesAsync();
		return Ok(new { id, count = wanted.Count, primary = primary.Count });
	}

	[HttpPost("{id:guid}/activate")]
	public async Task<IActionResult> Activate(Guid id) {
		var s = await _db.Suppliers.FirstOrDefaultAsync(x => x.Id == id);
		if (s == null) return NotFound();
		s.IsActive = true;
		s.UpdatedAt = DateTime.UtcNow;
		s.UpdatedBy = User?.Identity?.Name ?? User?.Claims?.FirstOrDefault(c => c.Type == "email")?.Value ?? "System";
		await _db.SaveChangesAsync();
		return Ok();
	}

	[HttpPost("{id:guid}/deactivate")]
	public async Task<IActionResult> Deactivate(Guid id) {
		var s = await _db.Suppliers.FirstOrDefaultAsync(x => x.Id == id);
		if (s == null) return NotFound();
		s.IsActive = false;
		s.UpdatedAt = DateTime.UtcNow;
		s.UpdatedBy = User?.Identity?.Name ?? User?.Claims?.FirstOrDefault(c => c.Type == "email")?.Value ?? "System";
		await _db.SaveChangesAsync();
		return Ok();
	}

	/// <summary>
	/// Eliminar proveedor (soft delete).
	///
	/// Se niega si tiene órdenes de compra abiertas (oct 2026, mismo caso que el borrado de
	/// un producto o una bodega con existencias). El borrado es lógico y no borra las
	/// órdenes: las esconde. "Pendientes por ingresar" une con el proveedor, así que la OC
	/// entera desaparecería de la pantalla donde se vigila lo que está por llegar — sin que
	/// nadie se entere de que quedó mercancía pedida y sin recibir.
	/// </summary>
	[HttpDelete("{id:guid}")]
	public async Task<IActionResult> Delete(Guid id) {
		var s = await _db.Suppliers.FirstOrDefaultAsync(x => x.Id == id);
		if (s == null) return NotFound();

		// Abiertas = emitidas o recibidas a medias. Un borrador no compromete nada y una
		// orden recibida, cancelada o cerrada ya no espera mercancía.
		var abiertas = await _db.PurchaseOrders
			.Where(po => po.SupplierId == id
					  && (po.Status == PurchaseOrderStatus.ISSUED || po.Status == PurchaseOrderStatus.PARTIAL))
			.Select(po => new { po.DocNumber, po.Status })
			.ToListAsync();

		if (abiertas.Count > 0) {
			var numeros = string.Join(", ", abiertas.Select(o => o.DocNumber).Where(n => !string.IsNullOrWhiteSpace(n)).Take(5));
			var y_mas = abiertas.Count > 5 ? $" y {abiertas.Count - 5} más" : "";
			return Conflict(new {
				error = $"El proveedor '{s.Name}' tiene {abiertas.Count} orden(es) de compra abierta(s)" +
						(string.IsNullOrWhiteSpace(numeros) ? "" : $": {numeros}{y_mas}") +
						". Recíbalas o cancélelas antes de eliminarlo; si se borra con órdenes abiertas, " +
						"esas órdenes desaparecen de Pendientes por ingresar aunque la mercancía siga sin llegar.",
			});
		}

		s.IsDeleted = true;
		s.IsActive = false;
		s.UpdatedAt = DateTime.UtcNow;
		s.UpdatedBy = User?.Identity?.Name ?? User?.Claims?.FirstOrDefault(c => c.Type == "email")?.Value ?? "System";
		await _db.SaveChangesAsync();
		return Ok(new { id = s.Id, deleted = true });
	}
}
