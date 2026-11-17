using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Infrastructure;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Domain;
using Nemedi.CRM.Domain.Entities;
using System.Security.Claims;
using DevExtreme.AspNet.Data;

namespace Nemedi.CRM.Api.Controllers.Admin;

/// <summary>
/// Sprint 3 / 2 — Clientes adaptados a la spec funcional (§5.11): barrio,
/// localidad de Bogotá con RUTA DERIVADA (BogotaRoutes, nunca editable a
/// mano), días de crédito, observaciones y la asignación de listas de
/// precios: DefaultPriceListId = lista GENERAL (lpId de la spec) +
/// CustomerBrandPriceLists = overrides por marca (decisión 16/07).
/// REGLA DURA: un cliente no puede quedar con marcas sin lista efectiva —
/// la general cubre todo; sin general, TODAS las marcas activas necesitan
/// asignación explícita.
/// </summary>
[ApiController]
[Route("api/v1/admin/customers")]
[Authorize(Policy = "AdminOnly")]
public partial class CustomersAdminController : ControllerBase {
	private readonly ApplicationDbContext _db;
	private readonly ILogger<CustomersAdminController> _logger;
	public CustomersAdminController(ApplicationDbContext db, ILogger<CustomersAdminController> logger) { _db = db; _logger = logger; }

	private string GetUserName() => User.GetUserName();

	/// <summary>Plazos de crédito permitidos (decisión cliente 21/07): dropdown
	/// fijo en la UI y validación dura aquí. 0 = contado.</summary>
	public static class CreditTerms {
		public static readonly int[] Allowed = { 0, 8, 10, 15, 30 };
	}

	[HttpPost("dx")]
	public async Task<IActionResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions, [FromQuery] bool? activeOnly = null, [FromQuery] string? search = null) {
		var isSuperAdmin = User.IsInRole("SuperAdmin") || User.Claims.Any(c => c.Type == ClaimTypes.Role && c.Value == "SuperAdmin");
		var query = isSuperAdmin
			? _db.Customers.IgnoreQueryFilters().Where(c => !c.IsDeleted)
			: _db.Customers.Where(c => !c.IsDeleted);

		if (activeOnly == true) query = query.Where(c => c.IsActive);

		// Buscador de la grid (sep 2026): mismos campos de siempre, ahora sin tildes
		// ("bogota" encuentra "Bogotá") y desde 2 caracteres — ver CustomerSearch.
		query = CustomerSearch.Apply(query, search, _db);

		var projected = query.AsNoTracking().Select(c => new {
			id = c.Id,
			name = c.Name,
			code = c.Code,
			tenantId = c.TenantId,
			documentType = c.DocumentType,
			documentNumber = c.DocumentNumber,
			department = c.Department,
			city = c.City,
			neighborhood = c.Neighborhood,
			locality = c.Locality,
			route = c.Route,
			creditDays = c.CreditDays,
			contactName = c.ContactName,
			email = c.Email,
			phone = c.Phone,
			phone2 = c.Phone2,
			address = c.Address,
			defaultPriceListId = c.DefaultPriceListId,
			defaultPriceListName = c.DefaultPriceList != null ? c.DefaultPriceList.Name : null,
			brandOverridesCount = c.BrandPriceLists.Count(b => !b.IsDeleted),
			isActive = c.IsActive,
			createdAt = c.CreatedAt,
			// Orden por código de registro (criterio único, Docs/17)
			codeSort = c.Code
		});

		DxDefaults.EnsureDefaultSort(loadOptions, "codeSort");
		loadOptions.RequireTotalCount = true;
		var result = await DataSourceLoader.LoadAsync(projected, loadOptions);
		return Ok(result);
	}

	/// <summary>Localidades de Bogotá con su ruta (mapa VERBATIM de la spec §5.11) para el dropdown.</summary>
	[HttpGet("localities")]
	public IActionResult Localities() =>
		Ok(BogotaRoutes.RutaPorLocalidad.Select(kv => new { locality = kv.Key, route = kv.Value }).ToList());

	public record UpsertCustomerRequest(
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
		string? Neighborhood = null,
		string? Locality = null,
		int CreditDays = 0,
		string? Notes = null,
		Guid? DefaultPriceListId = null,
		int? ZoneClassifierId = null,
		bool IsActive = true,
		// H4 (Bloque 6, 2026-09-18): la UI manda los ids de clasificador; Department/City (texto)
		// se siguen aceptando (import Excel / API vieja) y se resuelven por nombre sin tildes ni mayúsculas.
		int? DepartmentId = null,
		int? CityId = null
	);

	// ── H4 (Bloque 6): departamento/ciudad como clasificadores — resolvedor compartido con Proveedores (Bloque 9) ──
	private async Task ApplyGeoAsync(Customer entity, UpsertCustomerRequest req) {
		var (geo, error) = await GeoClassifierResolver.ResolveAsync(_db, req.DepartmentId, req.Department, req.CityId, req.City);
		if (error != null) throw new InvalidOperationException(error); // ya validado en ValidateAsync; no debería pasar
		entity.DepartmentClassifierId = geo!.DepartmentId;
		entity.Department = geo.DepartmentName;
		entity.CityClassifierId = geo.CityId;
		entity.City = geo.CityName;
	}

	private async Task<string?> ValidateAsync(UpsertCustomerRequest req, Guid? existingId) {
		// Código: ya no es requerido — en creación lo asigna el servidor (21/07)
		if (string.IsNullOrWhiteSpace(req.Name))
			return "El nombre es requerido.";
		// H4 (Bloque 6): departamento/ciudad deben existir en clasificadores (por id o por nombre)
		var (_, geoError) = await GeoClassifierResolver.ResolveAsync(_db, req.DepartmentId, req.Department, req.CityId, req.City);
		if (geoError != null) return geoError;
		if (string.IsNullOrWhiteSpace(req.Locality))
			return "La localidad es requerida (para fuera de Bogotá use 'MUNICIPIO / OTRO').";
		if (!BogotaRoutes.IsValid(req.Locality))
			return $"Localidad inválida: '{req.Locality}'. Use una localidad de Bogotá o 'MUNICIPIO / OTRO'.";
		// Plazos fijos (decisión 21/07): Contado (0), 8, 10, 15 o 30 días
		if (!CreditTerms.Allowed.Contains(req.CreditDays))
			return $"Días de crédito inválidos: use {string.Join(", ", CreditTerms.Allowed)} (0 = contado).";
		if (req.DefaultPriceListId is Guid listId && !await _db.PriceLists.AnyAsync(p => p.Id == listId && p.IsActive))
			return "La lista de precios general no existe o está inactiva.";

		// REGLA DURA (decisión 16/07): sin lista general, TODAS las marcas
		// activas deben tener asignación explícita — sin lista no hay precio.
		if (req.DefaultPriceListId == null) {
			var missing = await BrandsWithoutExplicitListAsync(existingId);
			if (missing.Count > 0) {
				// Estado "cero listas": el error genérico ("asigne una lista general
				// o cubra todas las marcas") es un callejón sin salida cuando NO hay
				// ninguna lista que asignar. Se devuelve un mensaje accionable.
				var hayListas = await _db.PriceLists.AnyAsync(p => p.IsActive);
				if (!hayListas)
					return "No hay listas de precios creadas. Cree al menos una lista en Precios de venta → Listas de precios antes de registrar clientes.";
				return "El cliente quedaría con marcas sin lista de precios: asigne una lista general o " +
					$"cubra todas las marcas ({string.Join(", ", missing.Take(5))}{(missing.Count > 5 ? "…" : "")}).";
			}
		}
		return null;
	}

	private async Task<List<string>> BrandsWithoutExplicitListAsync(Guid? customerId) {
		var covered = customerId is Guid id
			? await _db.CustomerBrandPriceLists.Where(cb => cb.CustomerId == id).Select(cb => cb.BrandId).ToListAsync()
			: new List<Guid>();
		return await _db.Brands
			.Where(b => b.IsActive && !covered.Contains(b.Id))
			.OrderBy(b => b.ShortCode == null).ThenBy(b => b.ShortCode)
			.Select(b => b.Name)
			.ToListAsync();
	}

	[HttpPost]
	public async Task<IActionResult> Create([FromBody] UpsertCustomerRequest req) {
		var tenantId = User?.FindFirst("tenant_id")?.Value ?? string.Empty;
		if (string.IsNullOrWhiteSpace(tenantId)) return Unauthorized(new { error = "Tenant no encontrado en el token" });

		var error = await ValidateAsync(req, existingId: null);
		if (error != null) return BadRequest(new { error });

		var isRelational = _db.Database.IsRelational();
		await using var tx = isRelational ? await _db.Database.BeginTransactionAsync() : null;

		string normalizedCode;
		if (string.IsNullOrWhiteSpace(req.Code)) {
			// Consecutivo del SERVIDOR (decisión 21/07). El contador arranca
			// después del mayor consecutivo existente; los códigos libres
			// existentes se conservan tal cual.
			normalizedCode = await EntityCodes.NextAsync(_db, tenantId, EntityCodes.Customers, async () => {
				var codes = await _db.Customers.IgnoreQueryFilters()
					.Where(c => c.TenantId == tenantId).Select(c => c.Code).ToListAsync();
				return EntityCodes.MaxExistingConsecutive(codes, EntityCodes.Customers);
			});
			// Cinturón: si un código manual viejo choca con el consecutivo, avanzar
			while (await _db.Customers.IgnoreQueryFilters().AnyAsync(c => c.TenantId == tenantId && c.Code == normalizedCode))
				normalizedCode = await EntityCodes.NextAsync(_db, tenantId, EntityCodes.Customers, () => Task.FromResult(0));
		} else {
			normalizedCode = req.Code.Trim().ToUpperInvariant();
			if (await _db.Customers.AnyAsync(c => c.Code == normalizedCode)) return Conflict(new { error = "Ya existe un cliente con ese código." });
		}

		var locality = req.Locality!.Trim();
		var entity = new Customer {
			TenantId = tenantId,
			Code = normalizedCode,
			Name = req.Name.Trim(),
			DocumentType = req.DocumentType?.Trim().ToUpperInvariant() ?? "NIT",
			DocumentNumber = req.DocumentNumber?.Trim() ?? string.Empty,
			ContactName = req.ContactName?.Trim() ?? string.Empty,
			Address = req.Address?.Trim() ?? string.Empty,
			Phone = req.Phone?.Replace(" ", "").Trim() ?? string.Empty,
			Phone2 = string.IsNullOrWhiteSpace(req.Phone2) ? null : req.Phone2.Replace(" ", "").Trim(),
			Email = req.Email?.Trim() ?? string.Empty,
			Neighborhood = req.Neighborhood?.Trim(),
			Locality = locality,
			Route = BogotaRoutes.Resolve(locality),   // SIEMPRE derivada
			CreditDays = req.CreditDays,
			Notes = req.Notes?.Trim(),
			DefaultPriceListId = req.DefaultPriceListId,
			ZoneClassifierId = req.ZoneClassifierId,
			IsActive = req.IsActive,
			CreatedBy = GetUserName()
		};
		await ApplyGeoAsync(entity, req);   // H4: FK + nombre canónico de departamento/ciudad
		_db.Customers.Add(entity);
		await _db.SaveChangesAsync();
		if (tx != null) await tx.CommitAsync();
		return CreatedAtAction(nameof(GetById), new { id = entity.Id }, new { id = entity.Id, code = entity.Code, route = entity.Route });
	}

	[HttpGet]
	public async Task<IActionResult> GetAll([FromQuery] bool activeOnly = false) {
		var query = _db.Customers.Where(c => !c.IsDeleted);
		if (activeOnly) query = query.Where(c => c.IsActive);
		var items = await query.AsNoTracking()
			.OrderBy(c => c.Code)
			.Select(c => new { id = c.Id, code = c.Code, name = c.Name, route = c.Route, creditDays = c.CreditDays })
			.ToListAsync();
		return Ok(new { items });
	}

	[HttpGet("{id:guid}")]
	public async Task<IActionResult> GetById(Guid id) {
		var c = await _db.Customers.AsNoTracking()
			.Where(x => x.Id == id)
			.Select(x => new {
				id = x.Id,
				code = x.Code,
				name = x.Name,
				documentType = x.DocumentType,
				documentNumber = x.DocumentNumber,
				department = x.Department,
				city = x.City,
				departmentId = x.DepartmentClassifierId,
				cityId = x.CityClassifierId,
				address = x.Address,
				neighborhood = x.Neighborhood,
				locality = x.Locality,
				route = x.Route,
				creditDays = x.CreditDays,
				notes = x.Notes,
				phone = x.Phone,
				phone2 = x.Phone2,
				email = x.Email,
				contactName = x.ContactName,
				defaultPriceListId = x.DefaultPriceListId,
				zoneClassifierId = x.ZoneClassifierId,
				isActive = x.IsActive
			})
			.FirstOrDefaultAsync();
		if (c == null) return NotFound();
		return Ok(c);
	}

	[HttpPut("{id:guid}")]
	public async Task<IActionResult> Update(Guid id, [FromBody] UpsertCustomerRequest req) {
		var c = await _db.Customers.FirstOrDefaultAsync(x => x.Id == id);
		if (c == null) return NotFound();

		var error = await ValidateAsync(req, existingId: id);
		if (error != null) return BadRequest(new { error });

		// El código es del servidor: un payload sin código NUNCA lo borra (mismo
		// cinturón que ShortCode de maestros, Sprint 1)
		var normalizedCode = string.IsNullOrWhiteSpace(req.Code) ? c.Code : req.Code.Trim().ToUpperInvariant();
		if (await _db.Customers.AnyAsync(x => x.Code == normalizedCode && x.Id != id)) return Conflict(new { error = "Ya existe un cliente con ese código." });

		var locality = req.Locality!.Trim();
		c.Code = normalizedCode;
		c.Name = req.Name.Trim();
		c.DocumentType = req.DocumentType?.Trim().ToUpperInvariant() ?? c.DocumentType;
		c.DocumentNumber = req.DocumentNumber?.Trim() ?? string.Empty;
		await ApplyGeoAsync(c, req);   // H4: FK + nombre canónico de departamento/ciudad
		c.ContactName = req.ContactName?.Trim() ?? string.Empty;
		c.Address = req.Address?.Trim() ?? string.Empty;
		c.Phone = req.Phone?.Replace(" ", "").Trim() ?? string.Empty;
		c.Phone2 = string.IsNullOrWhiteSpace(req.Phone2) ? null : req.Phone2.Replace(" ", "").Trim();
		c.Email = req.Email?.Trim() ?? string.Empty;
		c.Neighborhood = req.Neighborhood?.Trim();
		c.Locality = locality;
		c.Route = BogotaRoutes.Resolve(locality);   // SIEMPRE derivada, jamás del payload
		c.CreditDays = req.CreditDays;
		c.Notes = req.Notes?.Trim();
		c.DefaultPriceListId = req.DefaultPriceListId;
		c.ZoneClassifierId = req.ZoneClassifierId;
		c.IsActive = req.IsActive;
		c.UpdatedAt = DateTime.UtcNow;
		c.UpdatedBy = GetUserName();
		await _db.SaveChangesAsync();
		return Ok(new { id = c.Id, route = c.Route });
	}

	// ─────────────────────────────────────────────
	// Asignación de listas cliente×marca (2c)
	// ─────────────────────────────────────────────

	/// <summary>Grid de asignación: TODAS las marcas activas con su lista
	/// efectiva (override de marca o la general del cliente).</summary>
	[HttpGet("{id:guid}/brand-price-lists")]
	public async Task<IActionResult> GetBrandPriceLists(Guid id) {
		var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id);
		if (customer == null) return NotFound();

		var overrides = await _db.CustomerBrandPriceLists.AsNoTracking()
			.Where(cb => cb.CustomerId == id)
			.ToDictionaryAsync(cb => cb.BrandId, cb => cb.PriceListId);

		var brands = await _db.Brands.AsNoTracking()
			.Where(b => b.IsActive)
			.Select(b => new { b.Id, b.ShortCode, b.Name })
			.ToListAsync();

		var rows = brands
			.OrderBy(b => b.ShortCode ?? "￿").ThenBy(b => b.Name)
			.Select(b => new {
				brandId = b.Id,
				shortCode = b.ShortCode,
				name = b.Name,
				priceListId = overrides.TryGetValue(b.Id, out var pl) ? (Guid?)pl : null,
				effectivePriceListId = overrides.TryGetValue(b.Id, out var pl2) ? (Guid?)pl2 : customer.DefaultPriceListId
			})
			.ToList();

		return Ok(new { defaultPriceListId = customer.DefaultPriceListId, rows });
	}

	public record BrandPriceListRow(Guid BrandId, Guid? PriceListId);
	public record SaveBrandPriceListsRequest(Guid? DefaultPriceListId, List<BrandPriceListRow> Rows);

	/// <summary>Guarda la asignación completa: lista general + overrides por
	/// marca (priceListId null = quitar el override; aplica la general).
	/// REGLA DURA: ninguna marca activa puede quedar sin lista efectiva.</summary>
	[HttpPut("{id:guid}/brand-price-lists")]
	public async Task<IActionResult> SaveBrandPriceLists(Guid id, [FromBody] SaveBrandPriceListsRequest req) {
		var tenantId = User?.FindFirst("tenant_id")?.Value ?? string.Empty;
		if (string.IsNullOrWhiteSpace(tenantId)) return Unauthorized();
		if (req?.Rows == null) return BadRequest(new { error = "Body requerido" });

		var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == id);
		if (customer == null) return NotFound();

		// Validar listas referenciadas
		var listIds = req.Rows.Where(r => r.PriceListId.HasValue).Select(r => r.PriceListId!.Value)
			.Concat(req.DefaultPriceListId.HasValue ? new[] { req.DefaultPriceListId.Value } : Array.Empty<Guid>())
			.Distinct().ToList();
		var validLists = await _db.PriceLists.Where(p => listIds.Contains(p.Id) && p.IsActive).Select(p => p.Id).ToListAsync();
		if (validLists.Count != listIds.Count)
			return BadRequest(new { error = "Alguna lista de precios no existe o está inactiva." });

		var brandIds = req.Rows.Select(r => r.BrandId).ToList();
		var validBrands = await _db.Brands.Where(b => brandIds.Contains(b.Id)).Select(b => b.Id).ToListAsync();
		if (validBrands.Count != brandIds.Distinct().Count())
			return BadRequest(new { error = "Alguna marca no existe o no pertenece al tenant." });

		// REGLA DURA: sin general, todas las marcas activas necesitan override explícito
		if (req.DefaultPriceListId == null) {
			var explicitBrands = req.Rows.Where(r => r.PriceListId.HasValue).Select(r => r.BrandId).ToHashSet();
			var missing = await _db.Brands
				.Where(b => b.IsActive && !explicitBrands.Contains(b.Id))
				.OrderBy(b => b.ShortCode == null).ThenBy(b => b.ShortCode)
				.Select(b => b.Name)
				.ToListAsync();
			if (missing.Count > 0)
				return BadRequest(new {
					error = "El cliente quedaría con marcas sin lista de precios: asigne una lista general o " +
						$"cubra todas las marcas ({string.Join(", ", missing.Take(5))}{(missing.Count > 5 ? "…" : "")})."
				});
		}

		var user = GetUserName();
		var now = DateTime.UtcNow;
		var existing = await _db.CustomerBrandPriceLists
			.Where(cb => cb.CustomerId == id)
			.ToListAsync();

		var isRelational = _db.Database.IsRelational();
		await using var tx = isRelational ? await _db.Database.BeginTransactionAsync() : null;

		customer.DefaultPriceListId = req.DefaultPriceListId;
		customer.UpdatedAt = now;
		customer.UpdatedBy = user;

		foreach (var row in req.Rows) {
			var current = existing.FirstOrDefault(cb => cb.BrandId == row.BrandId);
			if (row.PriceListId is Guid pl) {
				if (current == null) {
					_db.CustomerBrandPriceLists.Add(new CustomerBrandPriceList {
						TenantId = tenantId,
						CustomerId = id,
						BrandId = row.BrandId,
						PriceListId = pl,
						CreatedBy = user
					});
				} else if (current.PriceListId != pl) {
					current.PriceListId = pl;
					current.UpdatedAt = now;
					current.UpdatedBy = user;
				}
			} else if (current != null) {
				// sin override → aplica la lista general
				current.IsDeleted = true;
				current.UpdatedAt = now;
				current.UpdatedBy = user;
			}
		}

		await _db.SaveChangesAsync();
		if (tx != null) await tx.CommitAsync();

		return Ok(new { saved = req.Rows.Count, defaultPriceListId = customer.DefaultPriceListId });
	}

	[HttpPost("{id:guid}/activate")]
	public async Task<IActionResult> Activate(Guid id) {
		var c = await _db.Customers.FirstOrDefaultAsync(x => x.Id == id);
		if (c == null) return NotFound();
		c.IsActive = true;
		c.UpdatedAt = DateTime.UtcNow;
		c.UpdatedBy = GetUserName();
		await _db.SaveChangesAsync();
		return Ok();
	}

	[HttpPost("{id:guid}/deactivate")]
	public async Task<IActionResult> Deactivate(Guid id) {
		var c = await _db.Customers.FirstOrDefaultAsync(x => x.Id == id);
		if (c == null) return NotFound();
		c.IsActive = false;
		c.UpdatedAt = DateTime.UtcNow;
		c.UpdatedBy = GetUserName();
		await _db.SaveChangesAsync();
		return Ok();
	}

	/// <summary>
	/// Eliminar cliente (soft delete).
	///
	/// Se niega si tiene ventas confirmadas con saldo por cobrar (oct 2026). El borrado es
	/// lógico y no borra las ventas: las esconde. Ventas, Cuentas y el Cierre diario unen
	/// con el cliente, así que una deuda viva desaparecería de todas las pantallas donde se
	/// cobra, sin dejar rastro de que alguien debe plata.
	///
	/// OJO: borrar un cliente también esconde sus ventas YA PAGADAS, sus cotizaciones y sus
	/// pedidos. Eso no se bloquea —haría a los clientes prácticamente ineliminables— pero
	/// es el mismo problema de fondo y se arregla mostrando la fila marcada, como se hizo
	/// en Existencias. Pendiente.
	/// </summary>
	[HttpDelete("{id:guid}")]
	public async Task<IActionResult> Delete(Guid id) {
		var c = await _db.Customers.FirstOrDefaultAsync(x => x.Id == id);
		if (c == null) return NotFound();

		var conDeuda = await _db.SalesDocuments
			.Where(sd => sd.CustomerId == id && sd.Status == SalesDocumentStatus.CONFIRMED)
			.Select(sd => new {
				sd.DocNumber,
				Saldo = sd.Total - sd.Payments.Where(p => !p.IsDeleted).Sum(p => p.Amount),
			})
			.Where(x => x.Saldo > 0)
			.ToListAsync();

		if (conDeuda.Count > 0) {
			var total = conDeuda.Sum(x => x.Saldo);
			var numeros = string.Join(", ", conDeuda.Select(x => x.DocNumber).Where(n => !string.IsNullOrWhiteSpace(n)).Take(5));
			var y_mas = conDeuda.Count > 5 ? $" y {conDeuda.Count - 5} más" : "";
			return Conflict(new {
				error = $"El cliente '{c.Name}' tiene {conDeuda.Count} venta(s) con saldo por cobrar " +
						$"por ${total:N0}" + (string.IsNullOrWhiteSpace(numeros) ? "" : $" ({numeros}{y_mas})") +
						". Registre el cobro o anule esas ventas antes de eliminarlo; si se borra con saldo " +
						"pendiente, esa deuda desaparece de Ventas y de Cuentas aunque siga sin cobrarse.",
			});
		}

		c.IsDeleted = true;
		c.IsActive = false;
		c.UpdatedAt = DateTime.UtcNow;
		c.UpdatedBy = GetUserName();
		await _db.SaveChangesAsync();
		return Ok(new { id = c.Id, deleted = true });
	}
}
