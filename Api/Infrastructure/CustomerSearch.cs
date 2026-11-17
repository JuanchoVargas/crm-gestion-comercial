using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;

namespace Nemedi.CRM.Api.Infrastructure;

/// <summary>
/// Buscador de la grilla de Ventas › Clientes (?search=): código, nombre, documento,
/// ciudad, barrio, localidad, contacto y email. Sin distinguir mayúsculas ni tildes
/// ("bogota" encuentra "Bogotá"; ver TextSearch). Menos de 2 caracteres = sin filtro.
/// Se aplica ANTES de DataSourceLoader → AND con los filtros por columna.
/// </summary>
public static class CustomerSearch {
	public static IQueryable<Customer> Apply(IQueryable<Customer> query, string? search, DbContext db) {
		var term = TextSearch.Term(search);
		if (term == null) return query;

		if (db.Database.IsSqlServer()) {
			const string ci = TextSearch.AccentInsensitiveCollation;
			return query.Where(c =>
				EF.Functions.Collate(c.Code, ci).Contains(term) ||
				EF.Functions.Collate(c.Name, ci).Contains(term) ||
				EF.Functions.Collate(c.DocumentNumber, ci).Contains(term) ||
				EF.Functions.Collate(c.City, ci).Contains(term) ||
				(c.Neighborhood != null && EF.Functions.Collate(c.Neighborhood, ci).Contains(term)) ||
				(c.Locality != null && EF.Functions.Collate(c.Locality, ci).Contains(term)) ||
				EF.Functions.Collate(c.ContactName, ci).Contains(term) ||
				EF.Functions.Collate(c.Email, ci).Contains(term));
		}

		var f = TextSearch.Fold(term);
		return query.Where(c =>
			TextSearch.Fold(c.Code).Contains(f) ||
			TextSearch.Fold(c.Name).Contains(f) ||
			TextSearch.Fold(c.DocumentNumber).Contains(f) ||
			TextSearch.Fold(c.City).Contains(f) ||
			TextSearch.Fold(c.Neighborhood).Contains(f) ||
			TextSearch.Fold(c.Locality).Contains(f) ||
			TextSearch.Fold(c.ContactName).Contains(f) ||
			TextSearch.Fold(c.Email).Contains(f));
	}
}
