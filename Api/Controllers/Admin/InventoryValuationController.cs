using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Nemedi.CRM.Domain.Services;

namespace Nemedi.CRM.Api.Controllers.Admin;

/// <summary>
/// Inventario valorizado con drill-down (sep 2026):
///   GET api/v1/admin/inventory/valuation?level=brand
///   GET api/v1/admin/inventory/valuation?level=group&amp;brandId=
///   GET api/v1/admin/inventory/valuation?level=subgroup&amp;brandId=&amp;groupId=
///   GET api/v1/admin/inventory/valuation?level=product&amp;brandId=&amp;groupId=&amp;subgroupId=
/// Todos aceptan &amp;warehouseId=. Guid.Empty en un filtro = "sin asignar".
/// El cálculo vive en IInventoryValuationService (compartido con el KPI del dashboard).
/// </summary>
[Authorize(Roles = "SuperAdmin,Admin")]
[ApiController]
[Route("api/v1/admin/inventory")]
public class InventoryValuationController : ControllerBase {
	private readonly IInventoryValuationService _valuation;

	public InventoryValuationController(IInventoryValuationService valuation) {
		_valuation = valuation;
	}

	[HttpGet("valuation")]
	public async Task<IActionResult> Valuation(
		[FromQuery] string? level = "brand",
		[FromQuery] Guid? brandId = null,
		[FromQuery] Guid? groupId = null,
		[FromQuery] Guid? subgroupId = null,
		[FromQuery] Guid? warehouseId = null,
		CancellationToken ct = default) {
		var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
		if (string.IsNullOrWhiteSpace(tenantId)) return Unauthorized(new { error = "Tenant no encontrado" });

		ValuationLevel lvl;
		switch ((level ?? "brand").Trim().ToLowerInvariant()) {
			case "brand": lvl = ValuationLevel.Brand; break;
			case "group": lvl = ValuationLevel.Group; break;
			case "subgroup": lvl = ValuationLevel.Subgroup; break;
			case "product": lvl = ValuationLevel.Product; break;
			default: return BadRequest(new { error = $"Nivel inválido: '{level}'. Use brand, group, subgroup o product." });
		}

		var r = await _valuation.ComputeAsync(tenantId, new ValuationQuery {
			Level = lvl, BrandId = brandId, GroupId = groupId, SubgroupId = subgroupId, WarehouseId = warehouseId
		}, ct);

		return Ok(new {
			level = lvl.ToString().ToLowerInvariant(),
			totalValue = r.TotalValue,
			totalUnits = r.TotalUnits,
			itemCount = r.ItemCount,
			itemsWithCost = r.ItemsWithCost,
			itemsWithoutCost = r.ItemsWithoutCost,
			filters = new {
				brandId, brandName = r.BrandName,
				groupId, groupName = r.GroupName,
				subgroupId, subgroupName = r.SubgroupName,
				warehouseId, warehouseName = r.WarehouseName
			},
			rows = r.Rows.Select(row => new {
				id = row.Id,
				name = row.Name,
				code = row.Code,
				itemCount = row.ItemCount,
				totalUnits = row.TotalUnits,
				totalValue = row.TotalValue,
				percentage = row.Percentage,
				itemsWithoutCost = row.ItemsWithoutCost,
				details = row.Details?.Select(d => new {
					productPresentationId = d.ProductPresentationId,
					warehouseId = d.WarehouseId,
					presentation = d.Presentation,
					warehouse = d.Warehouse,
					quantity = d.Quantity,
					unitCost = d.UnitCost,
					costSource = d.CostSource,
					value = d.Value
				}).ToList()
			}).ToList()
		});
	}
}
