using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using System.Text.Json;
using System.Security.Claims;
using DevExtreme.AspNet.Data;
using DevExtreme.AspNet.Data.ResponseModel;
using ClosedXML.Excel;

using Nemedi.CRM.Api.Infrastructure;

namespace Nemedi.CRM.Api.Controllers.Admin;

[ApiController]
[Route("api/v1/admin/Products")]
[Authorize(Policy = "AdminOnly")]
public partial class ProductsAdminController : ControllerBase {
	private readonly ApplicationDbContext _db;
	private readonly ITenantService _tenantService;
	private readonly ISkuGeneratorService _sku;
	private readonly ICostResolutionService _costs;
	public ProductsAdminController(ApplicationDbContext db, ITenantService tenantService, ISkuGeneratorService sku, ICostResolutionService costs) {
		_db = db;
		_tenantService = tenantService;
		_sku = sku;
		_costs = costs;
	}

	public class DxUserData { public bool? activeOnly { get; set; } public string? category { get; set; } }

	[HttpGet]
	public async Task<IActionResult> GetAll([FromQuery] bool activeOnly = false) {
		var isSuperAdmin = User.IsInRole("SuperAdmin") || User.Claims.Any(c => c.Type == ClaimTypes.Role && c.Value == "SuperAdmin");
		var query = isSuperAdmin
			? _db.Products.IgnoreQueryFilters().Where(p => !p.IsDeleted)
			: _db.Products.Where(p => !p.IsDeleted);

		if (activeOnly) query = query.Where(p => p.IsActive);

		var items = await query.AsNoTracking()
			// B1: listados ordenados por código de registro
			.OrderBy(p => p.Code)
			.Select(p => new {
				id = p.Id,
				name = p.Name,
				code = p.Code,
				brandId = p.BrandId,
				brandName = p.Brand != null ? p.Brand.Name : null
			})
			.ToListAsync();

		return Ok(new { items });
	}

	[HttpPost("dx")]
	public async Task<IActionResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions, [FromQuery] bool? activeOnly = null, [FromQuery] string? category = null, [FromQuery] string? search = null) {
		var isSuperAdmin = User.IsInRole("SuperAdmin") || User.Claims.Any(c => c.Type == ClaimTypes.Role && c.Value == "SuperAdmin");
		var query = isSuperAdmin
			? _db.Products.IgnoreQueryFilters().Where(p => !p.IsDeleted)
			: _db.Products.Where(p => !p.IsDeleted);

		if (activeOnly == true) query = query.Where(p => p.IsActive);
		if (!string.IsNullOrWhiteSpace(search)) {
			var s = search.ToLower();
			query = query.Where(p => p.Name.ToLower().Contains(s) || p.Code.ToLower().Contains(s));
		}

		var projected = query.AsNoTracking().Select(p => new {
			id = p.Id,
			name = p.Name,
			code = p.Code,
			tenantId = p.TenantId,
			description = p.Description,
			isActive = p.IsActive,
			pricingModeOverride = p.PricingModeOverride,
			customDiscountPct = p.CustomDiscountPct,
			customMarginPct = p.CustomMarginPct,
			manufacturerRef = p.ManufacturerRef,
			brandConsecutive = p.BrandConsecutive,
			productGroupId = p.ProductGroupId,
			productSubgroupId = p.ProductSubgroupId,
			unitOfMeasureId = p.UnitOfMeasureId,
			brandId = p.BrandId,
			brandName = p.Brand != null ? p.Brand.Name : (string?)null,
			productGroupName = p.ProductGroup != null ? p.ProductGroup.Name : (string?)null,
			productSubgroupName = p.ProductSubgroup != null ? p.ProductSubgroup.Name : (string?)null,
			unitOfMeasureName = p.UnitOfMeasure != null ? p.UnitOfMeasure.Name : (string?)null,
			unitOfMeasureAbbreviation = p.UnitOfMeasure != null ? p.UnitOfMeasure.Abbreviation : (string?)null,
			presentationCount = p.ProductPresentations.Count(pp => !pp.IsDeleted),
			createdAt = p.CreatedAt,
			updatedAt = p.UpdatedAt
		});

		// B1: orden por código de registro por defecto (server-side); el usuario
		// puede reordenar desde la grid. Ver Docs/17-orden-por-codigo.md.
		DxDefaults.EnsureDefaultSort(loadOptions, "code");
		loadOptions.RequireTotalCount = true;
		var result = await DataSourceLoader.LoadAsync(projected, loadOptions);
		return Ok(result);
	}

	/// <summary>
	/// Simple lookup endpoint for product dropdowns (no DevExtreme overhead)
	/// GET /api/v1/admin/products/lookup?search=&take=50
	/// </summary>
	[HttpGet("lookup")]
	public async Task<IActionResult> Lookup([FromQuery] string? search = null, [FromQuery] int take = 50) {
		var query = _db.Products.AsNoTracking().Where(p => !p.IsDeleted && p.IsActive);

		if (!string.IsNullOrWhiteSpace(search)) {
			var s = search.ToLower();
			query = query.Where(p => p.Name.ToLower().Contains(s) || p.Code.ToLower().Contains(s));
		}

		var items = await query
			// B1: listados ordenados por código de registro
			.OrderBy(p => p.Code)
			.Take(take)
			.Select(p => new {
				id = p.Id,
				name = p.Name,
				brandId = p.BrandId,
				brandName = p.Brand != null ? p.Brand.Name : null
			})
			.ToListAsync();

		return Ok(items);
	}

	/// <summary>
	/// Frente 3 — buscador único para cotizaciones: cada fila es un Producto + Presentación
	/// (ProductPresentation) ya lista para agregar a una línea, sin pasar por la cascada
	/// Marca→Grupo→Subgrupo. Busca en código, nombre, marca, referencia de fabricante,
	/// código de proveedor (por presentación) y nombre de presentación.
	/// GET /api/v1/admin/products/search-presentations?q=&amp;limit=20
	/// </summary>
	[HttpGet("search-presentations")]
	public async Task<IActionResult> SearchPresentations([FromQuery] string? q = null, [FromQuery] int limit = 20, [FromQuery] bool includeStock = false, [FromQuery] bool includeCost = false) {
		if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2) return Ok(Array.Empty<object>());
		var term = q.Trim().ToLower();
		limit = Math.Clamp(limit, 1, 50);

		var query = _db.ProductPresentations.AsNoTracking()
			.Where(pp => !pp.IsDeleted && pp.IsActive && !pp.Product.IsDeleted && pp.Product.IsActive)
			.Where(pp =>
				pp.Product.Code.ToLower().Contains(term) ||
				pp.Product.Name.ToLower().Contains(term) ||
				(pp.Product.Brand != null && pp.Product.Brand.Name.ToLower().Contains(term)) ||
				(pp.Product.ManufacturerRef != null && pp.Product.ManufacturerRef.ToLower().Contains(term)) ||
				(pp.SupplierCode != null && pp.SupplierCode.ToLower().Contains(term)) ||
				pp.BrandPresentation.DisplayName.ToLower().Contains(term) ||
				(pp.Sku != null && pp.Sku.ToLower().Contains(term)));

		var results = await query
			.OrderBy(pp => pp.Product.Code)
			.Take(limit)
			.Select(pp => new {
				productId = pp.ProductId,
				productPresentationId = pp.Id,
				code = pp.Product.Code,
				sku = pp.Sku,
				name = pp.Product.Name,
				brandName = pp.Product.Brand != null ? pp.Product.Brand.Name : null,
				presentationDisplayName = pp.BrandPresentation.DisplayName
			})
			.ToListAsync();

		// includeStock (Compras/OC): existencia actual por presentación, con desglose
		// por bodega para mostrarla al seleccionar el producto.
		var stockByPresentation = new Dictionary<Guid, (decimal Total, string Detail)>();
		if (includeStock && results.Count > 0) {
			var ids = results.Select(r => r.productPresentationId).ToList();
			var stockRows = await _db.InventoryItems.AsNoTracking()
				.Where(i => ids.Contains(i.ProductPresentationId) && i.Quantity != 0)
				.Select(i => new { i.ProductPresentationId, i.Quantity, WarehouseName = i.Warehouse.Name })
				.ToListAsync();
			stockByPresentation = stockRows
				.GroupBy(s => s.ProductPresentationId)
				.ToDictionary(
					g => g.Key,
					g => (g.Sum(x => x.Quantity),
						string.Join(", ", g.Where(x => x.Quantity != 0)
							.OrderBy(x => x.WarehouseName)
							.Select(x => $"{x.Quantity:0.##} en {x.WarehouseName}"))));
		}

		// includeCost (Compras/OC, Bloque 2 2026-09-01): costo conocido de la presentación
		// —último costo de compra y costo estándar VIGENTES— vía ICostResolutionService
		// (punto único de costo). El front pre-llena el costo unitario con
		// último > estándar > 0 y lo deja editable.
		var costByPresentation = new Dictionary<Guid, (decimal? Last, decimal Std)>();
		if (includeCost && results.Count > 0) {
			var ids = results.Select(r => r.productPresentationId).ToList();
			costByPresentation = await _costs.Current.AsNoTracking()
				.Where(c => ids.Contains(c.ProductPresentationId))
				.Select(c => new { c.ProductPresentationId, c.LastPurchaseCost, c.StandardCost })
				.ToDictionaryAsync(c => c.ProductPresentationId, c => (c.LastPurchaseCost, c.StandardCost));
		}

		var payload = results.Select(r => new {
			r.productId,
			r.productPresentationId,
			r.code,
			r.sku,
			r.name,
			r.brandName,
			r.presentationDisplayName,
			displayText = $"{(string.IsNullOrWhiteSpace(r.sku) ? r.code : r.sku)} | {r.name} | {r.presentationDisplayName}",
			stock = includeStock ? stockByPresentation.GetValueOrDefault(r.productPresentationId).Total : (decimal?)null,
			stockDetail = includeStock ? (stockByPresentation.TryGetValue(r.productPresentationId, out var s) ? s.Detail : "") : null,
			lastPurchaseCost = includeCost ? (costByPresentation.TryGetValue(r.productPresentationId, out var c1) ? c1.Last : null) : null,
			standardCost = includeCost ? (costByPresentation.TryGetValue(r.productPresentationId, out var c2) ? (decimal?)c2.Std : null) : null
		});

		return Ok(payload);
	}

	// Simple create
	/// <summary>
	/// Ítem de captura: una presentación de marca con sus precios (contrato funcional §3.2).
	/// PresentationId = BrandPresentationId. Pvp nulo → se sugiere desde la política de la marca.
	/// </summary>
	public record ProductItemRequest(Guid PresentationId, decimal Pc, decimal? Pvp, string? SupplierCode = null);

	public record UpsertProductRequest(
		string Code,
		string Name,
		string? Description,
		Guid? BrandId,
		Guid? ProductGroupId,
		Guid? ProductSubgroupId,
		Guid? UnitOfMeasureId,
		PricingMode? PricingModeOverride = null,
		decimal? CustomDiscountPct = null,
		decimal? CustomMarginPct = null,
		bool IsActive = true,
		string? ManufacturerRef = null,
		List<ProductItemRequest>? Items = null
	);

	/// <summary>
	/// Valida la parametrización de la marca (spec funcional §3.3): grupo ∈ BrandGroups,
	/// subgrupo ∈ BrandSubgroups, presentaciones de items ∈ BrandPresentations de la marca.
	/// Devuelve mensaje de error o null si todo es válido.
	/// </summary>
	private async Task<string?> ValidateBrandParametrizationAsync(Guid brandId, UpsertProductRequest req) {
		if (req.ProductGroupId.HasValue) {
			if (!await _db.ProductGroups.AnyAsync(g => g.Id == req.ProductGroupId.Value)) return "ProductGroup not found";
			if (!await _db.BrandGroups.AnyAsync(bg => bg.BrandId == brandId && bg.ProductGroupId == req.ProductGroupId.Value && !bg.IsDeleted))
				return "ProductGroup is not associated with the selected Brand";
		}

		if (req.ProductSubgroupId.HasValue) {
			if (!req.ProductGroupId.HasValue) return "ProductGroupId is required when ProductSubgroupId is provided";
			var subgroup = await _db.ProductSubgroups.FirstOrDefaultAsync(s => s.Id == req.ProductSubgroupId.Value);
			if (subgroup == null) return "ProductSubgroup not found";
			if (subgroup.ProductGroupId != req.ProductGroupId.Value) return "ProductSubgroup does not belong to the selected ProductGroup";
			if (!await _db.BrandSubgroups.AnyAsync(bs => bs.BrandId == brandId && bs.ProductSubgroupId == req.ProductSubgroupId.Value && !bs.IsDeleted))
				return "ProductSubgroup is not associated with the selected Brand";
		}

		if (req.UnitOfMeasureId.HasValue) {
			if (!await _db.UnitOfMeasures.AnyAsync(u => u.Id == req.UnitOfMeasureId.Value)) return "UnitOfMeasure not found";
		}

		if (req.Items is { Count: > 0 }) {
			var bpIds = req.Items.Select(i => i.PresentationId).Distinct().ToList();
			if (bpIds.Count != req.Items.Count) return "Duplicate presentation in items";
			var validCount = await _db.BrandPresentations.CountAsync(bp => bpIds.Contains(bp.Id) && bp.BrandId == brandId && !bp.IsDeleted);
			if (validCount != bpIds.Count) return "One or more presentations are not enabled for the selected Brand";
			if (req.Items.Any(i => i.Pc < 0 || i.Pvp < 0)) return "PC/PVP cannot be negative";
		}

		return null;
	}

	/// <summary>
	/// Genera el SKU de una ProductPresentation. Si faltan códigos cortos en los maestros
	/// (tenants anteriores a F1), devuelve null y reporta la causa en warnings —
	/// el SKU nunca se genera en frontend ni se recalcula sobre uno existente.
	/// </summary>
	private string? TryBuildSku(Brand brand, ProductGroup? group, ProductSubgroup? subgroup, int? brandConsecutive, string? presentationShortCode, List<string> warnings) {
		if (brandConsecutive == null) { warnings.Add("Producto sin consecutivo de marca — SKU no generado"); return null; }
		try {
			return _sku.BuildSku(brand.ShortCode, group?.ShortCode, subgroup?.ShortCode, brandConsecutive.Value, presentationShortCode);
		} catch (ArgumentException ex) {
			warnings.Add(ex.Message);
			return null;
		}
	}

	[HttpPost]
	public async Task<IActionResult> Create([FromBody] UpsertProductRequest req) {
		if (string.IsNullOrWhiteSpace(req.Code) || string.IsNullOrWhiteSpace(req.Name)) return BadRequest(new { error = "Code & Name required" });
		var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
		if (string.IsNullOrWhiteSpace(tenantId)) return BadRequest(new { error = "TenantId required" });

		// Margen sobre venta (2026-07-21): debe ser < 100% (precio = costo ÷ (1 − margen))
		if (req.CustomMarginPct is decimal mPct && (mPct < 0 || mPct >= 100))
			return BadRequest(new { error = "El margen sobre venta debe ser mayor o igual a 0 y menor a 100%." });

		// BrandId is required
		if (req.BrandId == null || req.BrandId == Guid.Empty) return BadRequest(new { error = "BrandId is required" });
		var brand = await _db.Brands.AsNoTracking().FirstOrDefaultAsync(b => b.Id == req.BrandId.Value);
		if (brand == null) return BadRequest(new { error = "Brand not found" });

		var validationError = await ValidateBrandParametrizationAsync(brand.Id, req);
		if (validationError != null) return BadRequest(new { error = validationError });

		// Anti-duplicado: mismo nombre (normalizado) en la MISMA marca, entre
		// productos activos. Espeja el chequeo del import por plantilla (BrandTemplate).
		var normalizedName = req.Name.Trim().ToUpper();
		if (await _db.Products.AnyAsync(p => !p.IsDeleted && p.BrandId == req.BrandId && p.Name.ToUpper() == normalizedName))
			return Conflict(new { error = $"Ya existe un producto '{req.Name.Trim()}' para la marca {brand.Name}." });

		var normalizedCode = req.Code.Trim().ToUpperInvariant();
		if (await _db.Products.AnyAsync(p => p.Code == normalizedCode)) return Conflict(new { error = "Code already exists" });
		var userName = GetUserName();

		var isRelational = _db.Database.IsRelational();
		await using var tx = isRelational ? await _db.Database.BeginTransactionAsync() : null;

		var brandConsecutive = await _sku.NextBrandConsecutiveAsync(tenantId, brand.Id);

		var entity = new Product {
			TenantId = tenantId,
			Code = normalizedCode,
			Name = req.Name.Trim(),
			Description = req.Description?.Trim() ?? string.Empty,
			ManufacturerRef = req.ManufacturerRef?.Trim(),
			BrandConsecutive = brandConsecutive,
			BrandId = req.BrandId,
			ProductGroupId = req.ProductGroupId,
			ProductSubgroupId = req.ProductSubgroupId,
			UnitOfMeasureId = req.UnitOfMeasureId,
			PricingModeOverride = req.PricingModeOverride,
			CustomDiscountPct = req.CustomDiscountPct,
			CustomMarginPct = req.CustomMarginPct,
			IsActive = req.IsActive,
			CreatedBy = userName
		};
		_db.Products.Add(entity);

		var warnings = new List<string>();
		var itemsResponse = new List<object>();
		if (req.Items is { Count: > 0 }) {
			if (!req.ProductGroupId.HasValue) return BadRequest(new { error = "ProductGroupId is required to create items (SKU)" });
			var group = await _db.ProductGroups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == req.ProductGroupId.Value);
			var subgroup = req.ProductSubgroupId.HasValue
				? await _db.ProductSubgroups.AsNoTracking().FirstOrDefaultAsync(s => s.Id == req.ProductSubgroupId.Value)
				: null;

			var bpIds = req.Items.Select(i => i.PresentationId).ToList();
			var brandPresentations = await _db.BrandPresentations.AsNoTracking()
				.Include(bp => bp.Presentation)
				.Where(bp => bpIds.Contains(bp.Id))
				.ToDictionaryAsync(bp => bp.Id);

			foreach (var item in req.Items) {
				var bp = brandPresentations[item.PresentationId];
				if (item.Pvp == null && _costs.SuggestPvp(brand, entity, item.Pc) == null)
					return BadRequest(new { error = $"PVP es requerido para '{bp.DisplayName}': la marca no tiene margen de pricing parametrizado (captura manual)." });
				var sku = TryBuildSku(brand, group, subgroup, brandConsecutive, bp.Presentation?.ShortCode, warnings);
				var pp = new ProductPresentation {
					TenantId = tenantId,
					ProductId = entity.Id,
					BrandPresentationId = bp.Id,
					Sku = sku,
					SupplierCode = string.IsNullOrWhiteSpace(item.SupplierCode) ? null : item.SupplierCode.Trim(),
					IsActive = true,
					CreatedBy = userName
				};
				_db.ProductPresentations.Add(pp);

				var cost = await _costs.UpsertCaptureAsync(tenantId, entity.Id, pp.Id, item.Pc, item.Pvp, brand, entity, userName);
				itemsResponse.Add(new {
					presentationId = bp.Id,
					productPresentationId = pp.Id,
					sku,
					pc = cost.StandardCost,
					pvp = cost.SuggestedRetailPrice,
					pvpSource = cost.PvpSource,
					displayName = bp.DisplayName
				});
			}
		}

		await _db.SaveChangesAsync();
		if (tx != null) await tx.CommitAsync();

		return CreatedAtAction(nameof(GetById), new { id = entity.Id },
			new { id = entity.Id, brandConsecutive, items = itemsResponse, warnings });
	}

	[HttpGet("{id:guid}")]
	public async Task<IActionResult> GetById(Guid id) {
		var p = await _db.Products.AsNoTracking()
			.Include(x => x.Brand)
			.Include(x => x.ProductGroup)
			.Include(x => x.ProductSubgroup)
			.Include(x => x.UnitOfMeasure)
			.FirstOrDefaultAsync(x => x.Id == id);
		if (p == null) return NotFound();
		var presentationCount = await _db.ProductPresentations.CountAsync(pp => pp.ProductId == id && !pp.IsDeleted);

		// Items con contrato funcional: presentación + sku + pc + pvp vigentes
		var currentCosts = await _costs.Current.Where(c => c.ProductId == id).ToListAsync();
		var pps = await _db.ProductPresentations.AsNoTracking()
			.Include(pp => pp.BrandPresentation)
			.Where(pp => pp.ProductId == id && !pp.IsDeleted)
			.ToListAsync();
		var items = pps.Select(pp => {
			var cost = currentCosts.FirstOrDefault(c => c.ProductPresentationId == pp.Id);
			return new {
				presentationId = pp.BrandPresentationId,
				productPresentationId = pp.Id,
				sku = pp.Sku,
				pc = cost?.StandardCost,
				pvp = cost?.SuggestedRetailPrice,
				pvpSource = cost?.PvpSource,
				pvpStale = cost?.PvpStale ?? false,
				displayName = pp.BrandPresentation?.DisplayName
			};
		}).ToList();

		return Ok(new {
			id = p.Id,
			tenantId = p.TenantId,
			code = p.Code,
			name = p.Name,
			description = p.Description,
			manufacturerRef = p.ManufacturerRef,
			brandConsecutive = p.BrandConsecutive,
			items,
			brandId = p.BrandId,
			brandName = p.Brand?.Name,
			productGroupId = p.ProductGroupId,
			productGroupName = p.ProductGroup?.Name,
			productSubgroupId = p.ProductSubgroupId,
			productSubgroupName = p.ProductSubgroup?.Name,
			unitOfMeasureId = p.UnitOfMeasureId,
			unitOfMeasureName = p.UnitOfMeasure?.Name,
			unitOfMeasureAbbreviation = p.UnitOfMeasure?.Abbreviation,
			pricingModeOverride = p.PricingModeOverride,
			customDiscountPct = p.CustomDiscountPct,
			customMarginPct = p.CustomMarginPct,
			isActive = p.IsActive,
			presentationCount,
			createdAt = p.CreatedAt,
			updatedAt = p.UpdatedAt,
			createdBy = p.CreatedBy,
			updatedBy = p.UpdatedBy
		});
	}

	[HttpPut("{id:guid}")]
	public async Task<IActionResult> Update(Guid id, [FromBody] UpsertProductRequest req) {
		var p = await _db.Products.FirstOrDefaultAsync(x => x.Id == id);
		if (p == null) return NotFound();
		var tenantId = User.FindFirst("tenant_id")?.Value ?? p.TenantId;

		// Margen sobre venta (2026-07-21): debe ser < 100% (precio = costo ÷ (1 − margen))
		if (req.CustomMarginPct is decimal mPct && (mPct < 0 || mPct >= 100))
			return BadRequest(new { error = "El margen sobre venta debe ser mayor o igual a 0 y menor a 100%." });

		// BrandId is required
		if (req.BrandId == null || req.BrandId == Guid.Empty) return BadRequest(new { error = "BrandId is required" });
		var brand = await _db.Brands.AsNoTracking().FirstOrDefaultAsync(b => b.Id == req.BrandId.Value);
		if (brand == null) return BadRequest(new { error = "Brand not found" });

		var validationError = await ValidateBrandParametrizationAsync(brand.Id, req);
		if (validationError != null) return BadRequest(new { error = validationError });

		// Anti-duplicado: mismo nombre en la misma marca, excluyéndose a sí mismo.
		if (!string.IsNullOrWhiteSpace(req.Name)) {
			var normalizedName = req.Name.Trim().ToUpper();
			if (await _db.Products.AnyAsync(x => !x.IsDeleted && x.BrandId == req.BrandId && x.Id != id && x.Name.ToUpper() == normalizedName))
				return Conflict(new { error = $"Ya existe un producto '{req.Name.Trim()}' para la marca {brand.Name}." });
		}

		var normalizedCode = req.Code.Trim().ToUpperInvariant();
		if (await _db.Products.AnyAsync(x => x.Code == normalizedCode && x.Id != id)) return Conflict(new { error = "Code already exists" });
		var userName = GetUserName();

		var isRelational = _db.Database.IsRelational();
		await using var tx = isRelational ? await _db.Database.BeginTransactionAsync() : null;

		p.Code = normalizedCode;
		p.Name = req.Name.Trim();
		p.Description = req.Description?.Trim() ?? string.Empty;
		p.ManufacturerRef = req.ManufacturerRef?.Trim();
		p.BrandId = req.BrandId;
		p.ProductGroupId = req.ProductGroupId;
		p.ProductSubgroupId = req.ProductSubgroupId;
		p.UnitOfMeasureId = req.UnitOfMeasureId;
		p.PricingModeOverride = req.PricingModeOverride;
		p.CustomDiscountPct = req.CustomDiscountPct;
		p.CustomMarginPct = req.CustomMarginPct;
		p.IsActive = req.IsActive;
		p.UpdatedAt = DateTime.UtcNow;
		p.UpdatedBy = userName;

		var warnings = new List<string>();
		var itemsResponse = new List<object>();
		if (req.Items != null) {
			// Sincronización de items: upsert de precios en los existentes, alta con SKU
			// de los nuevos, soft-delete de los removidos. Los SKU existentes son inmutables.
			if (req.Items.Count > 0 && !req.ProductGroupId.HasValue)
				return BadRequest(new { error = "ProductGroupId is required to manage items (SKU)" });

			if (p.BrandConsecutive == null && req.Items.Count > 0)
				p.BrandConsecutive = await _sku.NextBrandConsecutiveAsync(tenantId, brand.Id);

			var group = req.ProductGroupId.HasValue
				? await _db.ProductGroups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == req.ProductGroupId.Value) : null;
			var subgroup = req.ProductSubgroupId.HasValue
				? await _db.ProductSubgroups.AsNoTracking().FirstOrDefaultAsync(s => s.Id == req.ProductSubgroupId.Value) : null;

			var existing = await _db.ProductPresentations
				.Include(pp => pp.BrandPresentation).ThenInclude(bp => bp.Presentation)
				.Where(pp => pp.ProductId == p.Id)
				.ToListAsync();
			var requestedBpIds = req.Items.Select(i => i.PresentationId).ToHashSet();

			// Soft-delete de presentaciones removidas
			foreach (var pp in existing.Where(pp => !requestedBpIds.Contains(pp.BrandPresentationId))) {
				pp.IsDeleted = true;
				pp.IsActive = false;
				pp.UpdatedAt = DateTime.UtcNow;
				pp.UpdatedBy = userName;
			}

			var bpIds = req.Items.Select(i => i.PresentationId).ToList();
			var brandPresentations = await _db.BrandPresentations.AsNoTracking()
				.Include(bp => bp.Presentation)
				.Where(bp => bpIds.Contains(bp.Id))
				.ToDictionaryAsync(bp => bp.Id);

			foreach (var item in req.Items) {
				var bp = brandPresentations[item.PresentationId];
				if (item.Pvp == null && _costs.SuggestPvp(brand, p, item.Pc) == null)
					return BadRequest(new { error = $"PVP es requerido para '{bp.DisplayName}': la marca no tiene margen de pricing parametrizado (captura manual)." });
				var pp = existing.FirstOrDefault(x => x.BrandPresentationId == item.PresentationId);
				if (pp == null) {
					pp = new ProductPresentation {
						TenantId = tenantId,
						ProductId = p.Id,
						BrandPresentationId = bp.Id,
						Sku = TryBuildSku(brand, group, subgroup, p.BrandConsecutive, bp.Presentation?.ShortCode, warnings),
						IsActive = true,
						CreatedBy = userName
					};
					_db.ProductPresentations.Add(pp);
				} else {
					if (pp.IsDeleted) { pp.IsDeleted = false; pp.IsActive = true; }
					// SKU inmutable: si nunca se generó (legacy pre-F1), se intenta ahora
					pp.Sku ??= TryBuildSku(brand, group, subgroup, p.BrandConsecutive, bp.Presentation?.ShortCode, warnings);
					pp.UpdatedAt = DateTime.UtcNow;
					pp.UpdatedBy = userName;
				}

				var cost = await _costs.UpsertCaptureAsync(tenantId, p.Id, pp.Id, item.Pc, item.Pvp, brand, p, userName);
				itemsResponse.Add(new {
					presentationId = bp.Id,
					productPresentationId = pp.Id,
					sku = pp.Sku,
					pc = cost.StandardCost,
					pvp = cost.SuggestedRetailPrice,
					pvpSource = cost.PvpSource,
					displayName = bp.DisplayName
				});
			}
		}

		await _db.SaveChangesAsync();
		if (tx != null) await tx.CommitAsync();

		return Ok(new { id = p.Id, brandConsecutive = p.BrandConsecutive, items = itemsResponse, warnings });
	}

	[HttpPost("{id:guid}/activate")]
	public async Task<IActionResult> Activate(Guid id) {
		var p = await _db.Products.FirstOrDefaultAsync(x => x.Id == id);
		if (p == null) return NotFound();
		p.IsActive = true;
		p.UpdatedAt = DateTime.UtcNow;
		p.UpdatedBy = GetUserName();
		await _db.SaveChangesAsync();
		return Ok();
	}

	[HttpPost("{id:guid}/deactivate")]
	public async Task<IActionResult> Deactivate(Guid id) {
		var p = await _db.Products.FirstOrDefaultAsync(x => x.Id == id);
		if (p == null) return NotFound();
		p.IsActive = false;
		p.UpdatedAt = DateTime.UtcNow;
		p.UpdatedBy = GetUserName();
		await _db.SaveChangesAsync();
		return Ok();
	}

	/// <summary>
	/// Describe las existencias vivas de un producto (o de una sola presentación suya) para
	/// negarse a borrarlo. Devuelve null si no tiene nada en bodega.
	///
	/// Por qué (oct 2026): borrar un producto con existencias no las borraba — las
	/// ESCONDÍA. El stock seguía en la bodega pero desaparecía de Existencias, del
	/// Valorizado y del Kardex, porque esas consultas unen con el producto y el filtro de
	/// borrados lo descarta. El contador seguía contándolo y la lista no lo mostraba.
	/// Se corta en el origen: primero se ajusta el inventario, después se borra.
	/// </summary>
	private async Task<string?> ExistenciasQueImpidenBorrarAsync(Guid productId, Guid? presentationId = null) {
		var conStock = await _db.InventoryItems
			.Where(i => i.ProductId == productId && i.Quantity != 0)
			.Where(i => presentationId == null || i.ProductPresentationId == presentationId)
			.Select(i => new { i.Quantity, Bodega = i.Warehouse.Name })
			.ToListAsync();

		if (conStock.Count == 0) return null;

		// "3 unidades en PRINCIPAL" / "3 unidades en PRINCIPAL y 2 en SECUNDARIA".
		// Se agrupa por bodega: un producto con varias presentaciones tenía una fila por
		// cada una y el mensaje repetía la misma bodega dos veces.
		var detalle = conStock
			.GroupBy(x => x.Bodega)
			.Select(g => $"{g.Sum(x => x.Quantity):0.##} unidades en {g.Key}")
			.ToList();
		var texto = detalle.Count == 1
			? detalle[0]
			: string.Join(", ", detalle.Take(detalle.Count - 1)) + " y " + detalle[^1];

		var que = presentationId == null ? "Este producto tiene" : "Esta presentación tiene";
		return $"{que} {texto}. Ajuste el inventario a cero antes de eliminarlo; " +
			   "si se borra con existencias, ese stock desaparece de los reportes pero sigue en la bodega.";
	}

	[HttpDelete("{id:guid}")]
	public async Task<IActionResult> Delete(Guid id) {
		var p = await _db.Products.FirstOrDefaultAsync(x => x.Id == id);
		if (p == null) return NotFound();
		var conExistencias = await ExistenciasQueImpidenBorrarAsync(id);
		if (conExistencias != null) return Conflict(new { error = conExistencias });
		var userName = GetUserName();
		var now = DateTime.UtcNow;
		p.IsDeleted = true;
		p.IsActive = false;
		p.UpdatedAt = now;
		p.UpdatedBy = userName;
		// HOTFIX 23/07: cascada de soft-delete a las presentaciones del producto.
		// Antes quedaban activas (invisibles pero "en uso"): bloqueaban con 409
		// el borrado de la BrandPresentation y ocupaban el SKU en el índice único.
		var pps = await _db.ProductPresentations.Where(pp => pp.ProductId == id).ToListAsync();
		foreach (var pp in pps) {
			pp.IsDeleted = true;
			pp.IsActive = false;
			pp.UpdatedAt = now;
			pp.UpdatedBy = userName;
		}
		await _db.SaveChangesAsync();
		return Ok(new { id = p.Id, deleted = true, presentationsDeleted = pps.Count });
	}

	// ============================================
	// ProductPresentation sub-resource endpoints
	// ============================================

	/// <summary>
	/// GET /api/v1/admin/Products/{productId}/presentations
	/// Returns ProductPresentations with BrandPresentation details.
	/// </summary>
	[HttpGet("{productId:guid}/presentations")]
	public async Task<IActionResult> GetPresentations(Guid productId) {
		var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId);
		if (product == null) return NotFound(new { error = "Product not found" });

		var costs = await _costs.Current.Where(c => c.ProductId == productId).ToListAsync();
		var raw = await _db.ProductPresentations.AsNoTracking()
			.Where(pp => pp.ProductId == productId && !pp.IsDeleted)
			// B1: ordenado por código de registro de la presentación
			.OrderBy(pp => pp.BrandPresentation.Presentation.ShortCode == null)
			.ThenBy(pp => pp.BrandPresentation.Presentation.ShortCode)
			.ThenBy(pp => pp.BrandPresentation.DisplayName)
			.Select(pp => new {
				id = pp.Id,
				productId = pp.ProductId,
				brandPresentationId = pp.BrandPresentationId,
				sku = pp.Sku,
				displayName = pp.BrandPresentation.DisplayName,
				content = pp.BrandPresentation.Content,
				unitAbbreviation = pp.BrandPresentation.UnitOfMeasure.Abbreviation,
				supplierCode = pp.SupplierCode,
				isActive = pp.IsActive,
				createdAt = pp.CreatedAt
			})
			.ToListAsync();

		var items = raw.Select(pp => {
			var cost = costs.FirstOrDefault(c => c.ProductPresentationId == pp.id);
			return new {
				pp.id, pp.productId, pp.brandPresentationId, pp.sku, pp.displayName,
				pp.content, pp.unitAbbreviation, pp.supplierCode, pp.isActive, pp.createdAt,
				pc = cost?.StandardCost,
				pvp = cost?.SuggestedRetailPrice,
				pvpSource = cost?.PvpSource,
				pvpStale = cost?.PvpStale ?? false
			};
		}).ToList();

		return Ok(new { items });
	}

	/// <summary>
	/// GET /api/v1/admin/Products/{productId}/presentations/lookup
	/// Lookup liviano para dropdowns (Nuevo Precio, etc.). Antes NO existía y el
	/// front ya lo llamaba: el path caía en la plantilla del DELETE y respondía
	/// 405 Method Not Allowed en producción y local.
	/// </summary>
	[HttpGet("{productId:guid}/presentations/lookup")]
	public async Task<IActionResult> LookupPresentations(Guid productId) {
		var items = await _db.ProductPresentations.AsNoTracking()
			.Where(pp => pp.ProductId == productId && !pp.IsDeleted && pp.IsActive)
			.Select(pp => new {
				id = pp.Id,
				name = pp.BrandPresentation.DisplayName,
				sku = pp.Sku,
				supplierCode = pp.SupplierCode,
				shortCode = pp.BrandPresentation.Presentation != null ? pp.BrandPresentation.Presentation.ShortCode : null
			})
			.ToListAsync();
		// Orden por código de registro (criterio único del sistema; ver Docs/17)
		return Ok(items.OrderBy(i => i.shortCode ?? "￿").ThenBy(i => i.name).ToList());
	}

	/// <summary>
	/// POST /api/v1/admin/Products/{productId}/presentations/dx
	/// Grid DevExtreme server-side de presentaciones del producto con PC/PVP
	/// vigentes. Pendiente desde Sprint 1 (el store _productPresentations.loadDx
	/// ya lo llamaba); lo estrena el módulo de precios (Sprint 2).
	/// </summary>
	[HttpPost("{productId:guid}/presentations/dx")]
	public async Task<IActionResult> DxPresentations(Guid productId, [FromBody] DataSourceLoadOptionsBase loadOptions) {
		var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId);
		if (product == null) return NotFound(new { error = "Product not found" });

		var costs = _costs.Current;
		var projected = _db.ProductPresentations.AsNoTracking()
			.Where(pp => pp.ProductId == productId && !pp.IsDeleted)
			.Select(pp => new {
				id = pp.Id,
				productId = pp.ProductId,
				brandPresentationId = pp.BrandPresentationId,
				sku = pp.Sku,
				displayName = pp.BrandPresentation.DisplayName,
				content = pp.BrandPresentation.Content,
				unitAbbreviation = pp.BrandPresentation.UnitOfMeasure.Abbreviation,
				isActive = pp.IsActive,
				pc = costs.Where(c => c.ProductPresentationId == pp.Id).Select(c => (decimal?)c.StandardCost).FirstOrDefault(),
				pvp = costs.Where(c => c.ProductPresentationId == pp.Id).Select(c => c.SuggestedRetailPrice).FirstOrDefault(),
				pvpSource = costs.Where(c => c.ProductPresentationId == pp.Id).Select(c => c.PvpSource).FirstOrDefault(),
				// Orden por código de registro de la presentación (Docs/17)
				codeSort = pp.BrandPresentation.Presentation != null && pp.BrandPresentation.Presentation.ShortCode != null
					? pp.BrandPresentation.Presentation.ShortCode
					: "ZZZ"
			});

		DxDefaults.EnsureDefaultSort(loadOptions, "codeSort");
		loadOptions.RequireTotalCount = true;
		var result = await DataSourceLoader.LoadAsync(projected, loadOptions);
		return Ok(result);
	}

	/// <summary>
	/// POST /api/v1/admin/Products/{productId}/presentations
	/// Adds a BrandPresentation to the product.
	/// </summary>
	public record AddProductPresentationRequest(Guid BrandPresentationId, decimal? Pc = null, decimal? Pvp = null, string? SupplierCode = null);

	[HttpPost("{productId:guid}/presentations")]
	public async Task<IActionResult> AddPresentation(Guid productId, [FromBody] AddProductPresentationRequest req) {
		var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
		if (string.IsNullOrWhiteSpace(tenantId)) return BadRequest(new { error = "TenantId required" });

		var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId);
		if (product == null) return NotFound(new { error = "Product not found" });
		if (product.BrandId == null) return BadRequest(new { error = "Product has no Brand assigned" });

		var brandPresentation = await _db.BrandPresentations.AsNoTracking().FirstOrDefaultAsync(bp => bp.Id == req.BrandPresentationId);
		if (brandPresentation == null) return BadRequest(new { error = "BrandPresentation not found" });
		if (brandPresentation.BrandId != product.BrandId) return BadRequest(new { error = "BrandPresentation does not belong to the product's Brand" });

		var alreadyAssigned = await _db.ProductPresentations.AnyAsync(pp => pp.ProductId == productId && pp.BrandPresentationId == req.BrandPresentationId && !pp.IsDeleted);
		if (alreadyAssigned) return Conflict(new { error = "This presentation is already assigned to the product" });

		var userName = GetUserName();
		var isRelational = _db.Database.IsRelational();
		await using var tx = isRelational ? await _db.Database.BeginTransactionAsync() : null;

		// SKU server-side: requiere consecutivo de marca (se asigna aquí si el producto es pre-F1)
		if (product.BrandConsecutive == null) {
			var tracked = await _db.Products.FirstAsync(p => p.Id == productId);
			tracked.BrandConsecutive = await _sku.NextBrandConsecutiveAsync(tenantId, product.BrandId.Value);
			product = tracked;
		}

		var brandEntity = await _db.Brands.AsNoTracking().FirstAsync(b => b.Id == product.BrandId!.Value);
		var groupEntity = product.ProductGroupId.HasValue
			? await _db.ProductGroups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == product.ProductGroupId.Value) : null;
		var subgroupEntity = product.ProductSubgroupId.HasValue
			? await _db.ProductSubgroups.AsNoTracking().FirstOrDefaultAsync(s => s.Id == product.ProductSubgroupId.Value) : null;
		var presShortCode = await _db.Presentations.AsNoTracking()
			.Where(pr => pr.Id == brandPresentation.PresentationId)
			.Select(pr => pr.ShortCode)
			.FirstOrDefaultAsync();

		var warnings = new List<string>();
		var entity = new ProductPresentation {
			TenantId = tenantId,
			ProductId = productId,
			BrandPresentationId = req.BrandPresentationId,
			Sku = TryBuildSku(brandEntity, groupEntity, subgroupEntity, product.BrandConsecutive, presShortCode, warnings),
			SupplierCode = string.IsNullOrWhiteSpace(req.SupplierCode) ? null : req.SupplierCode.Trim(),
			IsActive = true,
			CreatedBy = userName
		};
		_db.ProductPresentations.Add(entity);

		// Captura de PC/PVP en el mismo flujo (spec funcional §3.2)
		object? costOut = null;
		if (req.Pc.HasValue) {
			if (req.Pc < 0 || req.Pvp < 0) return BadRequest(new { error = "PC/PVP no pueden ser negativos" });
			if (req.Pvp == null && _costs.SuggestPvp(brandEntity, product, req.Pc.Value) == null)
				return BadRequest(new { error = "PVP es requerido: la marca no tiene margen de pricing parametrizado (captura manual)." });
			var cost = await _costs.UpsertCaptureAsync(tenantId, productId, entity.Id, req.Pc.Value, req.Pvp, brandEntity, product, userName);
			costOut = new { pc = cost.StandardCost, pvp = cost.SuggestedRetailPrice, pvpSource = cost.PvpSource };
		}

		await _db.SaveChangesAsync();
		if (tx != null) await tx.CommitAsync();

		return CreatedAtAction(nameof(GetPresentations), new { productId }, new { id = entity.Id, sku = entity.Sku, cost = costOut, warnings });
	}

	public record UpdateSupplierCodeRequest(string? SupplierCode);

	/// <summary>
	/// PUT /api/v1/admin/Products/{productId}/presentations/{ppId}/supplier-code
	/// Actualiza el "código proveedor" de una presentación (edición inline de la grid).
	/// </summary>
	[HttpPut("{productId:guid}/presentations/{ppId:guid}/supplier-code")]
	public async Task<IActionResult> UpdateSupplierCode(Guid productId, Guid ppId, [FromBody] UpdateSupplierCodeRequest req) {
		var pp = await _db.ProductPresentations.FirstOrDefaultAsync(p => p.Id == ppId && p.ProductId == productId && !p.IsDeleted);
		if (pp == null) return NotFound(new { error = "Presentación no encontrada." });
		pp.SupplierCode = string.IsNullOrWhiteSpace(req.SupplierCode) ? null : req.SupplierCode.Trim();
		pp.UpdatedAt = DateTime.UtcNow;
		pp.UpdatedBy = GetUserName();
		await _db.SaveChangesAsync();
		return Ok(new { id = pp.Id, supplierCode = pp.SupplierCode });
	}

	/// <summary>
	/// DELETE /api/v1/admin/Products/{productId}/presentations/{ppId}
	/// Soft-deletes a ProductPresentation.
	/// </summary>
	[HttpDelete("{productId:guid}/presentations/{ppId:guid}")]
	public async Task<IActionResult> DeletePresentation(Guid productId, Guid ppId) {
		var pp = await _db.ProductPresentations.FirstOrDefaultAsync(p => p.Id == ppId && p.ProductId == productId);
		if (pp == null) return NotFound(new { error = "ProductPresentation not found" });

		var conExistencias = await ExistenciasQueImpidenBorrarAsync(productId, ppId);
		if (conExistencias != null) return Conflict(new { error = conExistencias });

		pp.IsDeleted = true;
		pp.IsActive = false;
		pp.UpdatedAt = DateTime.UtcNow;
		pp.UpdatedBy = GetUserName();
		await _db.SaveChangesAsync();

		return Ok(new { id = pp.Id, deleted = true });
	}

	/// <summary>
	/// GET /api/v1/admin/Products/{productId}/available-presentations
	/// Returns BrandPresentations of the product's brand that are NOT yet assigned.
	/// </summary>
	[HttpGet("{productId:guid}/available-presentations")]
	public async Task<IActionResult> GetAvailablePresentations(Guid productId) {
		var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId);
		if (product == null) return NotFound(new { error = "Product not found" });
		if (product.BrandId == null) return BadRequest(new { error = "Product has no Brand assigned" });

		var assignedIds = _db.ProductPresentations
			.Where(pp => pp.ProductId == productId && !pp.IsDeleted)
			.Select(pp => pp.BrandPresentationId);

		var available = await _db.BrandPresentations.AsNoTracking()
			.Where(bp => bp.BrandId == product.BrandId && !bp.IsDeleted && !assignedIds.Contains(bp.Id))
			// B1: ordenado por código de registro de la presentación
			.OrderBy(bp => bp.Presentation.ShortCode == null).ThenBy(bp => bp.Presentation.ShortCode).ThenBy(bp => bp.DisplayName)
			.Select(bp => new {
				id = bp.Id,
				displayName = bp.DisplayName,
				content = bp.Content,
				unitAbbreviation = bp.UnitOfMeasure.Abbreviation
			})
			.ToListAsync();

		return Ok(new { items = available });
	}

	// ============================================
	// Template + Import Excel — Nuevo Modelo de Catálogo
	// ============================================

	/// <summary>
	/// Descargar plantilla Excel con 6 hojas para importación masiva.
	/// </summary>
	[HttpGet("template")]
	public async Task<IActionResult> DownloadTemplate() {
		var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
		var userName = GetUserName();

		using var wb = new XLWorkbook();
		var headerColor = XLColor.FromHtml("#2C3E50");
		var refColor = XLColor.FromHtml("#E8F5E9");

		void StyleHeaders(IXLWorksheet ws, int cols) {
			var rng = ws.Range(1, 1, 1, cols);
			rng.Style.Fill.BackgroundColor = headerColor;
			rng.Style.Font.FontColor = XLColor.White;
			rng.Style.Font.Bold = true;
			ws.Columns(1, cols).AdjustToContents(1, 100);
		}

		// Hoja 1: Unidades de Medida
		var ws1 = wb.Worksheets.Add("1. Unidades de Medida");
		ws1.Cell(1, 1).Value = "Nombre"; ws1.Cell(1, 2).Value = "Abreviatura"; ws1.Cell(1, 3).Value = "Activo";
		StyleHeaders(ws1, 3);
		var uoms = await _db.UnitOfMeasures.AsNoTracking().Where(u => u.IsActive).OrderBy(u => u.ShortCode == null).ThenBy(u => u.ShortCode).ThenBy(u => u.Name).ToListAsync();
		for (int i = 0; i < uoms.Count; i++) {
			ws1.Cell(i + 2, 1).Value = uoms[i].Name; ws1.Cell(i + 2, 2).Value = uoms[i].Abbreviation; ws1.Cell(i + 2, 3).Value = "Sí";
			ws1.Range(i + 2, 1, i + 2, 3).Style.Fill.BackgroundColor = refColor;
		}

		// Hoja 2: Grupos
		var ws2 = wb.Worksheets.Add("2. Grupos");
		ws2.Cell(1, 1).Value = "Nombre del Grupo"; ws2.Cell(1, 2).Value = "Descripción"; ws2.Cell(1, 3).Value = "Activo";
		StyleHeaders(ws2, 3);
		var groups = await _db.ProductGroups.AsNoTracking().Where(g => g.IsActive).OrderBy(g => g.ShortCode == null).ThenBy(g => g.ShortCode).ThenBy(g => g.Name).ToListAsync();
		for (int i = 0; i < groups.Count; i++) {
			ws2.Cell(i + 2, 1).Value = groups[i].Name; ws2.Cell(i + 2, 2).Value = groups[i].Description ?? ""; ws2.Cell(i + 2, 3).Value = "Sí";
			ws2.Range(i + 2, 1, i + 2, 3).Style.Fill.BackgroundColor = refColor;
		}

		// Hoja 3: Subgrupos
		var ws3 = wb.Worksheets.Add("3. Subgrupos");
		ws3.Cell(1, 1).Value = "Grupo (nombre exacto)"; ws3.Cell(1, 2).Value = "Nombre del Subgrupo"; ws3.Cell(1, 3).Value = "Descripción"; ws3.Cell(1, 4).Value = "Activo";
		StyleHeaders(ws3, 4);
		var subs = await _db.ProductSubgroups.AsNoTracking().Include(s => s.ProductGroup).Where(s => s.IsActive).OrderBy(s => s.ProductGroup.ShortCode).ThenBy(s => s.ShortCode == null).ThenBy(s => s.ShortCode).ThenBy(s => s.Name).ToListAsync();
		for (int i = 0; i < subs.Count; i++) {
			ws3.Cell(i + 2, 1).Value = subs[i].ProductGroup.Name; ws3.Cell(i + 2, 2).Value = subs[i].Name; ws3.Cell(i + 2, 3).Value = subs[i].Description ?? ""; ws3.Cell(i + 2, 4).Value = "Sí";
			ws3.Range(i + 2, 1, i + 2, 4).Style.Fill.BackgroundColor = refColor;
		}

		// Hoja 4: Presentaciones (Envases)
		var ws4 = wb.Worksheets.Add("4. Presentaciones");
		ws4.Cell(1, 1).Value = "Nombre del Envase"; ws4.Cell(1, 2).Value = "Descripción"; ws4.Cell(1, 3).Value = "Activo";
		StyleHeaders(ws4, 3);
		var pres = await _db.Presentations.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.ShortCode == null).ThenBy(p => p.ShortCode).ThenBy(p => p.Name).ToListAsync();
		for (int i = 0; i < pres.Count; i++) {
			ws4.Cell(i + 2, 1).Value = pres[i].Name; ws4.Cell(i + 2, 2).Value = pres[i].Description ?? ""; ws4.Cell(i + 2, 3).Value = "Sí";
			ws4.Range(i + 2, 1, i + 2, 3).Style.Fill.BackgroundColor = refColor;
		}

		// Hoja 5: Marcas (3 secciones)
		var ws5 = wb.Worksheets.Add("5. Marcas");
		// Sección A
		ws5.Cell(1, 1).Value = "═══ SECCIÓN A: Datos de Marca ═══"; ws5.Range(1, 1, 1, 7).Merge().Style.Font.Bold = true;
		ws5.Cell(2, 1).Value = "Nombre de Marca"; ws5.Cell(2, 2).Value = "Código"; ws5.Cell(2, 3).Value = "Descripción";
		ws5.Cell(2, 4).Value = "Política de Precios"; ws5.Cell(2, 5).Value = "% Descuento"; ws5.Cell(2, 6).Value = "% Margen"; ws5.Cell(2, 7).Value = "Activo";
		ws5.Range(2, 1, 2, 7).Style.Fill.BackgroundColor = headerColor; ws5.Range(2, 1, 2, 7).Style.Font.FontColor = XLColor.White; ws5.Range(2, 1, 2, 7).Style.Font.Bold = true;

		int r5 = 15; // Leave space for brand data + gap
		ws5.Cell(r5, 1).Value = "═══ SECCIÓN B: Grupos por Marca ═══"; ws5.Range(r5, 1, r5, 2).Merge().Style.Font.Bold = true;
		ws5.Cell(r5 + 1, 1).Value = "Nombre de Marca (exacto)"; ws5.Cell(r5 + 1, 2).Value = "Nombre de Grupo (exacto)";
		ws5.Range(r5 + 1, 1, r5 + 1, 2).Style.Fill.BackgroundColor = headerColor; ws5.Range(r5 + 1, 1, r5 + 1, 2).Style.Font.FontColor = XLColor.White; ws5.Range(r5 + 1, 1, r5 + 1, 2).Style.Font.Bold = true;

		int r5c = 30; // Leave space
		ws5.Cell(r5c, 1).Value = "═══ SECCIÓN C: Presentaciones por Marca ═══"; ws5.Range(r5c, 1, r5c, 5).Merge().Style.Font.Bold = true;
		ws5.Cell(r5c + 1, 1).Value = "Nombre de Marca (exacto)"; ws5.Cell(r5c + 1, 2).Value = "Nombre del Envase (exacto)";
		ws5.Cell(r5c + 1, 3).Value = "Contenido"; ws5.Cell(r5c + 1, 4).Value = "Unidad de Medida (abreviatura)"; ws5.Cell(r5c + 1, 5).Value = "Activo";
		ws5.Range(r5c + 1, 1, r5c + 1, 5).Style.Fill.BackgroundColor = headerColor; ws5.Range(r5c + 1, 1, r5c + 1, 5).Style.Font.FontColor = XLColor.White; ws5.Range(r5c + 1, 1, r5c + 1, 5).Style.Font.Bold = true;

		ws5.Columns(1, 7).AdjustToContents(1, 50);

		// Hoja 6: Productos
		var ws6 = wb.Worksheets.Add("6. Productos");
		ws6.Cell(1, 1).Value = "Código"; ws6.Cell(1, 2).Value = "Nombre"; ws6.Cell(1, 3).Value = "Marca (nombre exacto)";
		ws6.Cell(1, 4).Value = "Grupo (nombre)"; ws6.Cell(1, 5).Value = "Subgrupo (nombre)";
		ws6.Cell(1, 6).Value = "Unidad de Medida (abreviatura)"; ws6.Cell(1, 7).Value = "Descripción"; ws6.Cell(1, 8).Value = "Activo";
		StyleHeaders(ws6, 8);

		using var ms = new MemoryStream();
		wb.SaveAs(ms);
		ms.Position = 0;
		return File(ms.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "plantilla_catalogo.xlsx");
	}

	/// <summary>
	/// Importar datos desde Excel (6 hojas: UoMs, Grupos, Subgrupos, Presentaciones, Marcas, Productos).
	/// ?preview=true → solo valida. ?format=excel → retorna errores en Excel.
	/// </summary>
	[HttpPost("import")]
	[RequestSizeLimit(10_000_000)]
	public async Task<IActionResult> Import(IFormFile file, [FromQuery] bool preview = false, [FromQuery] string? format = null) {
		if (file == null || file.Length == 0)
			return BadRequest(new { error = "Archivo requerido" });

		var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
		if (string.IsNullOrWhiteSpace(tenantId))
			return Unauthorized(new { error = "Tenant no encontrado" });

		var userName = GetUserName();

		// Preload existing data
		var exUoMs = await _db.UnitOfMeasures.Where(u => !u.IsDeleted).ToListAsync();
		var exGroups = await _db.ProductGroups.Where(g => !g.IsDeleted).ToListAsync();
		var exSubgroups = await _db.ProductSubgroups.Include(s => s.ProductGroup).Where(s => !s.IsDeleted).ToListAsync();
		var exPres = await _db.Presentations.Where(p => !p.IsDeleted).ToListAsync();
		var exBrands = await _db.Brands.Where(b => !b.IsDeleted).ToListAsync();
		var exProducts = await _db.Products.Where(p => !p.IsDeleted).ToListAsync();
		var exBrandGroups = await _db.BrandGroups.Where(bg => !bg.IsDeleted).ToListAsync();
		var exBrandPres = await _db.BrandPresentations.Where(bp => !bp.IsDeleted).ToListAsync();

		var errors = new List<ImportError>();
		var summary = new Dictionary<string, int[]>(); // key → [new, skipped, errors]
		string[] keys = { "unitsOfMeasure", "productGroups", "productSubgroups", "presentations", "brands", "brandGroups", "brandPresentations", "products" };
		foreach (var k in keys) summary[k] = new[] { 0, 0, 0 };

		using var stream = new MemoryStream();
		await file.CopyToAsync(stream);
		stream.Position = 0;
		using var wb = Nemedi.CRM.Api.Infrastructure.Excel.ExcelUpload.TryOpen(stream);
		if (wb == null) return BadRequest(new { error = Nemedi.CRM.Api.Infrastructure.Excel.ExcelUpload.InvalidFileMessage });

		// C2: formato "plantilla por marca" (hojas Productos + Listas con BrandId)
		// — se procesa con validación fila a fila contra la parametrización de la
		// marca; el formato de 6 hojas del catálogo sigue el flujo de abajo.
		if (IsBrandTemplateWorkbook(wb))
			return await ImportBrandProductsAsync(wb, tenantId, userName, preview, format);

		// Helper: find cell value as trimmed string
		string CellStr(IXLRow row, int col) => row.Cell(col).GetString().Trim();
		bool IsActiveVal(string val) => string.IsNullOrWhiteSpace(val) || val.Equals("Sí", StringComparison.OrdinalIgnoreCase) || val.Equals("Si", StringComparison.OrdinalIgnoreCase) || val.Equals("1") || val.Equals("true", StringComparison.OrdinalIgnoreCase);

		// ── Hoja 1: Unidades de Medida ──
		if (wb.TryGetWorksheet("1. Unidades de Medida", out var sh1)) {
			foreach (var row in sh1.RowsUsed().Skip(1)) {
				var name = CellStr(row, 1); var abbr = CellStr(row, 2);
				if (string.IsNullOrWhiteSpace(name)) continue;
				if (string.IsNullOrWhiteSpace(abbr)) { errors.Add(new ImportError { Sheet = "1. Unidades de Medida", Row = row.RowNumber(), Message = $"Abreviatura requerida para '{name}'" }); summary["unitsOfMeasure"][2]++; continue; }
				if (exUoMs.Any(u => u.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || u.Abbreviation.Equals(abbr, StringComparison.OrdinalIgnoreCase))) { summary["unitsOfMeasure"][1]++; continue; }
				var entity = new UnitOfMeasure { TenantId = tenantId, Name = name, Abbreviation = abbr, IsActive = IsActiveVal(CellStr(row, 3)), CreatedBy = userName };
				_db.UnitOfMeasures.Add(entity); exUoMs.Add(entity); summary["unitsOfMeasure"][0]++;
			}
		}

		// ── Hoja 2: Grupos ──
		if (wb.TryGetWorksheet("2. Grupos", out var sh2)) {
			foreach (var row in sh2.RowsUsed().Skip(1)) {
				var name = CellStr(row, 1);
				if (string.IsNullOrWhiteSpace(name)) continue;
				if (exGroups.Any(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { summary["productGroups"][1]++; continue; }
				var entity = new ProductGroup { TenantId = tenantId, Name = name, Description = CellStr(row, 2), IsActive = IsActiveVal(CellStr(row, 3)), CreatedBy = userName };
				_db.ProductGroups.Add(entity); exGroups.Add(entity); summary["productGroups"][0]++;
			}
		}

		// ── Hoja 3: Subgrupos ──
		if (wb.TryGetWorksheet("3. Subgrupos", out var sh3)) {
			foreach (var row in sh3.RowsUsed().Skip(1)) {
				var groupName = CellStr(row, 1); var name = CellStr(row, 2);
				if (string.IsNullOrWhiteSpace(name)) continue;
				if (string.IsNullOrWhiteSpace(groupName)) { errors.Add(new ImportError { Sheet = "3. Subgrupos", Row = row.RowNumber(), Message = $"Grupo requerido para subgrupo '{name}'" }); summary["productSubgroups"][2]++; continue; }
				var group = exGroups.FirstOrDefault(g => g.Name.Equals(groupName, StringComparison.OrdinalIgnoreCase));
				if (group == null) { errors.Add(new ImportError { Sheet = "3. Subgrupos", Row = row.RowNumber(), Message = $"Grupo '{groupName}' no existe" }); summary["productSubgroups"][2]++; continue; }
				if (exSubgroups.Any(s => s.ProductGroupId == group.Id && s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { summary["productSubgroups"][1]++; continue; }
				var entity = new ProductSubgroup { TenantId = tenantId, ProductGroupId = group.Id, Name = name, Description = CellStr(row, 3), IsActive = IsActiveVal(CellStr(row, 4)), CreatedBy = userName };
				_db.ProductSubgroups.Add(entity); exSubgroups.Add(entity); summary["productSubgroups"][0]++;
			}
		}

		// ── Hoja 4: Presentaciones ──
		if (wb.TryGetWorksheet("4. Presentaciones", out var sh4)) {
			foreach (var row in sh4.RowsUsed().Skip(1)) {
				var name = CellStr(row, 1);
				if (string.IsNullOrWhiteSpace(name)) continue;
				if (exPres.Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { summary["presentations"][1]++; continue; }
				var entity = new Presentation { TenantId = tenantId, Name = name, Description = CellStr(row, 2), IsActive = IsActiveVal(CellStr(row, 3)), CreatedBy = userName };
				_db.Presentations.Add(entity); exPres.Add(entity); summary["presentations"][0]++;
			}
		}

		// ── Hoja 5: Marcas (3 secciones) ──
		if (wb.TryGetWorksheet("5. Marcas", out var sh5)) {
			// Find section headers by scanning rows
			int secAHeader = -1, secBHeader = -1, secCHeader = -1;
			foreach (var row in sh5.RowsUsed()) {
				var c1 = CellStr(row, 1).ToLowerInvariant(); var c2 = CellStr(row, 2).ToLowerInvariant();
				if (c1.Contains("nombre de marca") && c2.Contains("código")) secAHeader = row.RowNumber();
				else if (c1.Contains("nombre de marca") && c2.Contains("nombre de grupo")) secBHeader = row.RowNumber();
				else if (c1.Contains("nombre de marca") && c2.Contains("nombre del envase")) secCHeader = row.RowNumber();
			}

			// Section A: Brands
			if (secAHeader > 0) {
				int endA = secBHeader > 0 ? secBHeader - 2 : sh5.LastRowUsed()?.RowNumber() ?? secAHeader;
				for (int r = secAHeader + 1; r <= endA; r++) {
					var row = sh5.Row(r);
					var name = CellStr(row, 1);
					if (string.IsNullOrWhiteSpace(name)) continue;
					if (exBrands.Any(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) { summary["brands"][1]++; continue; }
					var code = CellStr(row, 2); if (string.IsNullOrWhiteSpace(code)) code = name.ToUpperInvariant().Replace(" ", "_");
					var policyStr = CellStr(row, 4).ToUpperInvariant();
					var mode = policyStr.Contains("PVP") || policyStr.Contains("DESCUENTO") ? PricingMode.PVP_DISCOUNT : PricingMode.COST_MARGIN;
					decimal.TryParse(CellStr(row, 5), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var disc);
					decimal.TryParse(CellStr(row, 6), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var margin);
					// Margen sobre venta (2026-07-21): debe ser < 100%
					if (margin >= 100) { errors.Add(new ImportError { Sheet = "5. Marcas", Row = r, Message = $"Marca '{name}': el margen sobre venta debe ser menor a 100% (valor: {margin})" }); summary["brands"][2]++; continue; }
					// Celda vacía o 0 = pricing no parametrizado (NULL), no "margen 0%"
					var entity = new Brand { TenantId = tenantId, Code = code.Trim().ToUpperInvariant(), Name = name, Description = CellStr(row, 3), PricingMode = mode, DefaultDiscountPct = disc > 0 ? disc : null, DefaultMarginPct = margin > 0 ? margin : null, IsActive = IsActiveVal(CellStr(row, 7)), CreatedBy = userName };
					_db.Brands.Add(entity); exBrands.Add(entity); summary["brands"][0]++;
				}
			}

			// Section B: Brand Groups
			if (secBHeader > 0) {
				int endB = secCHeader > 0 ? secCHeader - 2 : sh5.LastRowUsed()?.RowNumber() ?? secBHeader;
				for (int r = secBHeader + 1; r <= endB; r++) {
					var row = sh5.Row(r);
					var brandName = CellStr(row, 1); var groupName = CellStr(row, 2);
					if (string.IsNullOrWhiteSpace(brandName) || string.IsNullOrWhiteSpace(groupName)) continue;
					var brand = exBrands.FirstOrDefault(b => b.Name.Equals(brandName, StringComparison.OrdinalIgnoreCase));
					if (brand == null) { errors.Add(new ImportError { Sheet = "5. Marcas (Grupos)", Row = r, Message = $"Marca '{brandName}' no existe" }); summary["brandGroups"][2]++; continue; }
					var group = exGroups.FirstOrDefault(g => g.Name.Equals(groupName, StringComparison.OrdinalIgnoreCase));
					if (group == null) { errors.Add(new ImportError { Sheet = "5. Marcas (Grupos)", Row = r, Message = $"Grupo '{groupName}' no existe" }); summary["brandGroups"][2]++; continue; }
					if (exBrandGroups.Any(bg => bg.BrandId == brand.Id && bg.ProductGroupId == group.Id)) { summary["brandGroups"][1]++; continue; }
					var entity = new BrandGroup { TenantId = tenantId, BrandId = brand.Id, ProductGroupId = group.Id, CreatedBy = userName };
					_db.BrandGroups.Add(entity); exBrandGroups.Add(entity); summary["brandGroups"][0]++;
				}
			}

			// Section C: Brand Presentations
			if (secCHeader > 0) {
				int endC = sh5.LastRowUsed()?.RowNumber() ?? secCHeader;
				for (int r = secCHeader + 1; r <= endC; r++) {
					var row = sh5.Row(r);
					var brandName = CellStr(row, 1); var envase = CellStr(row, 2);
					if (string.IsNullOrWhiteSpace(brandName) || string.IsNullOrWhiteSpace(envase)) continue;
					var contentStr = CellStr(row, 3); var uomAbbr = CellStr(row, 4);
					if (!decimal.TryParse(contentStr, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var content) || content <= 0) {
						errors.Add(new ImportError { Sheet = "5. Marcas (Presentaciones)", Row = r, Message = $"Contenido inválido: '{contentStr}'" }); summary["brandPresentations"][2]++; continue;
					}
					var brand = exBrands.FirstOrDefault(b => b.Name.Equals(brandName, StringComparison.OrdinalIgnoreCase));
					if (brand == null) { errors.Add(new ImportError { Sheet = "5. Marcas (Presentaciones)", Row = r, Message = $"Marca '{brandName}' no existe" }); summary["brandPresentations"][2]++; continue; }
					var presEntity = exPres.FirstOrDefault(p => p.Name.Equals(envase, StringComparison.OrdinalIgnoreCase));
					if (presEntity == null) { errors.Add(new ImportError { Sheet = "5. Marcas (Presentaciones)", Row = r, Message = $"Envase '{envase}' no existe" }); summary["brandPresentations"][2]++; continue; }
					var uom = exUoMs.FirstOrDefault(u => u.Abbreviation.Equals(uomAbbr, StringComparison.OrdinalIgnoreCase));
					if (uom == null) { errors.Add(new ImportError { Sheet = "5. Marcas (Presentaciones)", Row = r, Message = $"Unidad '{uomAbbr}' no existe" }); summary["brandPresentations"][2]++; continue; }
					if (exBrandPres.Any(bp => bp.BrandId == brand.Id && bp.PresentationId == presEntity.Id && bp.Content == content)) { summary["brandPresentations"][1]++; continue; }
					var displayName = $"{presEntity.Name} {content.ToString(System.Globalization.CultureInfo.InvariantCulture)}{uom.Abbreviation}";
					var entity = new BrandPresentation { TenantId = tenantId, BrandId = brand.Id, PresentationId = presEntity.Id, UnitOfMeasureId = uom.Id, Content = content, DisplayName = displayName, IsActive = IsActiveVal(CellStr(row, 5)), CreatedBy = userName };
					_db.BrandPresentations.Add(entity); exBrandPres.Add(entity); summary["brandPresentations"][0]++;
				}
			}
		}

		// ── Hoja 6: Productos ──
		var codesInFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		if (wb.TryGetWorksheet("6. Productos", out var sh6)) {
			foreach (var row in sh6.RowsUsed().Skip(1)) {
				var code = CellStr(row, 1).ToUpperInvariant(); var name = CellStr(row, 2);
				if (string.IsNullOrWhiteSpace(code) && string.IsNullOrWhiteSpace(name)) continue;
				var rowNum = row.RowNumber();
				if (string.IsNullOrWhiteSpace(code)) { errors.Add(new ImportError { Sheet = "6. Productos", Row = rowNum, Message = "Código requerido" }); summary["products"][2]++; continue; }
				if (string.IsNullOrWhiteSpace(name)) { errors.Add(new ImportError { Sheet = "6. Productos", Row = rowNum, Message = "Nombre requerido" }); summary["products"][2]++; continue; }
				if (!codesInFile.Add(code)) { errors.Add(new ImportError { Sheet = "6. Productos", Row = rowNum, Message = $"Código '{code}' duplicado en el archivo" }); summary["products"][2]++; continue; }
				if (exProducts.Any(p => p.Code.Equals(code, StringComparison.OrdinalIgnoreCase))) { errors.Add(new ImportError { Sheet = "6. Productos", Row = rowNum, Message = $"Código '{code}' ya existe en la BD" }); summary["products"][2]++; continue; }

				var brandName = CellStr(row, 3);
				Brand? brand = null;
				if (!string.IsNullOrWhiteSpace(brandName)) {
					brand = exBrands.FirstOrDefault(b => b.Name.Equals(brandName, StringComparison.OrdinalIgnoreCase));
					if (brand == null) { errors.Add(new ImportError { Sheet = "6. Productos", Row = rowNum, Message = $"Marca '{brandName}' no existe" }); summary["products"][2]++; continue; }
				}

				Guid? groupId = null; var groupName = CellStr(row, 4);
				if (!string.IsNullOrWhiteSpace(groupName)) {
					var group = exGroups.FirstOrDefault(g => g.Name.Equals(groupName, StringComparison.OrdinalIgnoreCase));
					if (group == null) { errors.Add(new ImportError { Sheet = "6. Productos", Row = rowNum, Message = $"Grupo '{groupName}' no existe" }); summary["products"][2]++; continue; }
					if (brand != null && !exBrandGroups.Any(bg => bg.BrandId == brand.Id && bg.ProductGroupId == group.Id)) {
						errors.Add(new ImportError { Sheet = "6. Productos", Row = rowNum, Message = $"Grupo '{groupName}' no está asociado a marca '{brandName}'" }); summary["products"][2]++; continue;
					}
					groupId = group.Id;
				}

				Guid? subgroupId = null; var subName = CellStr(row, 5);
				if (!string.IsNullOrWhiteSpace(subName)) {
					var sub = exSubgroups.FirstOrDefault(s => s.Name.Equals(subName, StringComparison.OrdinalIgnoreCase) && (groupId == null || s.ProductGroupId == groupId));
					if (sub == null) { errors.Add(new ImportError { Sheet = "6. Productos", Row = rowNum, Message = $"Subgrupo '{subName}' no existe o no pertenece al grupo" }); summary["products"][2]++; continue; }
					subgroupId = sub.Id;
				}

				Guid? uomId = null; var uomAbbr = CellStr(row, 6);
				if (!string.IsNullOrWhiteSpace(uomAbbr)) {
					var uom = exUoMs.FirstOrDefault(u => u.Abbreviation.Equals(uomAbbr, StringComparison.OrdinalIgnoreCase));
					if (uom == null) { errors.Add(new ImportError { Sheet = "6. Productos", Row = rowNum, Message = $"Unidad '{uomAbbr}' no existe" }); summary["products"][2]++; continue; }
					uomId = uom.Id;
				}

				var product = new Product { TenantId = tenantId, Code = code, Name = name, Description = CellStr(row, 7), BrandId = brand?.Id, ProductGroupId = groupId, ProductSubgroupId = subgroupId, UnitOfMeasureId = uomId, IsActive = IsActiveVal(CellStr(row, 8)), CreatedBy = userName };
				_db.Products.Add(product); exProducts.Add(product); summary["products"][0]++;
			}
		}

		// Build response
		var summaryObj = new Dictionary<string, object>();
		foreach (var (k, v) in summary) summaryObj[k] = new { @new = v[0], skipped = v[1], errors = v[2] };
		var totalNew = summary.Values.Sum(v => v[0]);

		if (preview) {
			// Rollback changes (don't save)
			foreach (var entry in _db.ChangeTracker.Entries().Where(e => e.State == EntityState.Added))
				entry.State = EntityState.Detached;

			if (format == "excel") {
				using var ewb = new XLWorkbook();
				var ews = ewb.Worksheets.Add("Errores");
				ews.Cell(1, 1).Value = "Hoja"; ews.Cell(1, 2).Value = "Fila"; ews.Cell(1, 3).Value = "Error";
				ews.Range(1, 1, 1, 3).Style.Font.Bold = true;
				for (int i = 0; i < errors.Count; i++) {
					ews.Cell(i + 2, 1).Value = errors[i].Sheet;
					ews.Cell(i + 2, 2).Value = errors[i].Row;
					ews.Cell(i + 2, 3).Value = errors[i].Message;
					ews.Range(i + 2, 1, i + 2, 3).Style.Fill.BackgroundColor = XLColor.FromHtml("#FDECEA");
				}
				ews.Columns().AdjustToContents();
				using var ems = new MemoryStream();
				ewb.SaveAs(ems);
				return File(ems.ToArray(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "errores_importacion.xlsx");
			}

			return Ok(new { mode = "preview", summary = summaryObj, errors, totalNew });
		}

		// Save
		using var tx = await _db.Database.BeginTransactionAsync();
		try {
			await _db.SaveChangesAsync();
			await tx.CommitAsync();
			return Ok(new { mode = "import", summary = summaryObj, errors, totalNew });
		} catch (Exception ex) {
			await tx.RollbackAsync();
			// Sin el mensaje de la excepción (texto de SQL Server): va al log con el código de seguimiento
			return ServerErrors.Result(this, ex, "No se pudo guardar el catálogo importado.");
		}
	}

	// ============================================
	// Helpers
	// ============================================

	public class ImportError {
		public string Sheet { get; set; } = "";
		public int Row { get; set; }
		public string Message { get; set; } = "";
	}

	private string GetUserName() => User.GetUserName();

}
