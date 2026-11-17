using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;

namespace Nemedi.CRM.Api.Infrastructure;

/// <summary>
/// Buscador general de la grilla de Catálogo › Productos (?search=). Un solo texto
/// busca en código, nombre, descripción, referencia del fabricante, marca, grupo,
/// subgrupo y, por presentación (no borrada), nombre visible, SKU y código de proveedor.
/// Sin distinguir mayúsculas ni tildes (ver TextSearch). Menos de 2 caracteres = sin
/// filtro. Se aplica ANTES de DataSourceLoader, así que se combina (AND) con los
/// filtros por columna de la grid.
/// </summary>
public static class ProductSearch {
	public static IQueryable<Product> Apply(IQueryable<Product> query, string? search, DbContext db) {
		var term = TextSearch.Term(search);
		if (term == null) return query;

		if (db.Database.IsSqlServer()) {
			const string ci = TextSearch.AccentInsensitiveCollation;
			return query.Where(p =>
				EF.Functions.Collate(p.Code, ci).Contains(term) ||
				EF.Functions.Collate(p.Name, ci).Contains(term) ||
				EF.Functions.Collate(p.Description, ci).Contains(term) ||
				(p.ManufacturerRef != null && EF.Functions.Collate(p.ManufacturerRef, ci).Contains(term)) ||
				(p.Brand != null && EF.Functions.Collate(p.Brand.Name, ci).Contains(term)) ||
				(p.ProductGroup != null && EF.Functions.Collate(p.ProductGroup.Name, ci).Contains(term)) ||
				(p.ProductSubgroup != null && EF.Functions.Collate(p.ProductSubgroup.Name, ci).Contains(term)) ||
				p.ProductPresentations.Any(pp => !pp.IsDeleted && (
					EF.Functions.Collate(pp.BrandPresentation.DisplayName, ci).Contains(term) ||
					(pp.Sku != null && EF.Functions.Collate(pp.Sku, ci).Contains(term)) ||
					(pp.SupplierCode != null && EF.Functions.Collate(pp.SupplierCode, ci).Contains(term)))));
		}

		var f = TextSearch.Fold(term);
		return query.Where(p =>
			TextSearch.Fold(p.Code).Contains(f) ||
			TextSearch.Fold(p.Name).Contains(f) ||
			TextSearch.Fold(p.Description).Contains(f) ||
			TextSearch.Fold(p.ManufacturerRef).Contains(f) ||
			(p.Brand != null && TextSearch.Fold(p.Brand.Name).Contains(f)) ||
			(p.ProductGroup != null && TextSearch.Fold(p.ProductGroup.Name).Contains(f)) ||
			(p.ProductSubgroup != null && TextSearch.Fold(p.ProductSubgroup.Name).Contains(f)) ||
			p.ProductPresentations.Any(pp => !pp.IsDeleted && (
				TextSearch.Fold(pp.BrandPresentation.DisplayName).Contains(f) ||
				TextSearch.Fold(pp.Sku).Contains(f) ||
				TextSearch.Fold(pp.SupplierCode).Contains(f))));
	}
}
