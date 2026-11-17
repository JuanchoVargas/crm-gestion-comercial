using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Infrastructure.Data;
using DevExtreme.AspNet.Data;
using DevExtreme.AspNet.Data.ResponseModel;

using Nemedi.CRM.Api.Infrastructure;

namespace Nemedi.CRM.Api.Controllers;

[ApiController]
[Route("producto")]
[Authorize(Policy = "AdminOnly")]
public class LegacyProductsController : ControllerBase {
	private readonly ApplicationDbContext _db;
	public LegacyProductsController(ApplicationDbContext db) { _db = db; }

	[HttpPost("dx")]
	public async Task<IActionResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions, [FromQuery] string? search = null) {
		try {
			var q = _db.Products
				.Include(p => p.ProductGroup)
				.Include(p => p.ProductSubgroup)
				.Include(p => p.UnitOfMeasure)
				.Include(p => p.ProductPresentations)
				.Where(p => !p.IsDeleted)
				.AsNoTracking();

			// Buscador general de la grid (sep 2026): código, nombre, descripción, ref.
			// fabricante, marca, grupo, subgrupo y presentaciones; sin tildes. Va antes de
			// DataSourceLoader → se combina (AND) con los filtros por columna.
			q = ProductSearch.Apply(q, search, _db);

			// Proyectar con nombres en español e incluir nombres de catálogo
			var projected = q.Select(p => new {
				id = p.Id,
				nombre = p.Name ?? "",
				codigo = p.Code ?? "",
				descripcion = p.Description ?? "",
				referencia = p.ManufacturerRef,
				brandId = p.BrandId,
				// Nombre de la marca como texto (oct 2026): la columna Marca filtra y ordena en
				// el servidor igual que Grupo/Subgrupo, y sale con nombre en la exportación.
				marca = p.Brand != null ? p.Brand.Name : "",
				productGroupId = p.ProductGroupId,
				productSubgroupId = p.ProductSubgroupId,
				unitOfMeasureId = p.UnitOfMeasureId,
				// Nombres del catálogo
				groupName = p.ProductGroup != null ? p.ProductGroup.Name : "",
				subgroupName = p.ProductSubgroup != null ? p.ProductSubgroup.Name : "",
				unitName = p.UnitOfMeasure != null ? p.UnitOfMeasure.Name : "",
				activo = p.IsActive,
				tenantId = p.TenantId ?? "",
				// Sin "!= null": en LINQ to Entities una colección nunca es null, y esa comparación
				// obligaba a EF a traer la colección entera (producto cartesiano con presentaciones).
				presentationCount = p.ProductPresentations.Count(pp => !pp.IsDeleted && pp.IsActive),
				// Presentaciones vigentes en orden alfabético (como la plantilla de existencias):
				// columna oculta de la grid que sí sale en la exportación del catálogo. Separadas
				// por "; " y no por coma: los nombres ya llevan coma decimal ("GALÓN 3,785 lt").
				// No se ordena por el código del envase: ese join es obligatorio y una
				// presentación con el envase borrado desaparecería de la lista.
				presentaciones = string.Join("; ", p.ProductPresentations
					.Where(pp => !pp.IsDeleted && pp.IsActive)
					.OrderBy(pp => pp.BrandPresentation.DisplayName)
					.Select(pp => pp.BrandPresentation.DisplayName))
			});

			// B1: orden por código de registro por defecto (server-side); el usuario
			// puede reordenar desde la grid. Ver Docs/17-orden-por-codigo.md.
			DxDefaults.EnsureDefaultSort(loadOptions, "codigo");
			loadOptions.RequireTotalCount = true;
			var result = await DataSourceLoader.LoadAsync(projected, loadOptions);
			return Ok(result);
		} catch (Exception ex) {
			// Sin ex.Message ni traza en la respuesta: van solo al log con el código de seguimiento
			return ServerErrors.Result(this, ex, "No se pudo cargar la lista de productos.");
		}
	}
}
