using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Infrastructure.Data;

namespace Nemedi.CRM.Api.Infrastructure;

/// <summary>Departamento y ciudad resueltos contra clasificadores: id + nombre CANÓNICO (el que se guarda en el texto).</summary>
public sealed record GeoResolved(int? DepartmentId, string DepartmentName, int? CityId, string CityName) {
	public static readonly GeoResolved Empty = new(null, string.Empty, null, string.Empty);
}

/// <summary>
/// H4 (Bloques 6 y 9, 2026-09-18): departamento/ciudad de Clientes y Proveedores son FK a
/// clasificadores (ClassifierTypes.Code = departamento / ciudad). Un único resolvedor para las dos
/// tablas, para que no vuelvan a existir dos formas de guardar lo mismo.
/// - Por id si viene (UI); si no, por nombre (import Excel / API vieja) sin distinguir mayúsculas ni tildes.
/// - La ciudad debe colgar del departamento; si solo viene ciudad, el departamento se deriva del padre.
/// </summary>
public static class GeoClassifierResolver {
	public const string DepartmentTypeCode = "departamento";
	public const string CityTypeCode = "ciudad";

	/// <summary>Mayúsculas, sin tildes, espacios colapsados: 'Chía' == 'CHIA' == ' chia '.</summary>
	public static string Normalize(string? s) {
		if (string.IsNullOrWhiteSpace(s)) return string.Empty;
		var d = s.Trim().Normalize(System.Text.NormalizationForm.FormD);
		var sb = new System.Text.StringBuilder(d.Length);
		foreach (var ch in d)
			if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark) sb.Append(ch);
		return System.Text.RegularExpressions.Regex.Replace(sb.ToString().Normalize(System.Text.NormalizationForm.FormC), @"\s+", " ").ToUpperInvariant();
	}

	public static async Task<(GeoResolved? Geo, string? Error)> ResolveAsync(ApplicationDbContext db, int? deptId, string? deptName, int? cityId, string? cityName) {
		var hayDept = deptId.HasValue || !string.IsNullOrWhiteSpace(deptName);
		var hayCity = cityId.HasValue || !string.IsNullOrWhiteSpace(cityName);
		if (!hayDept && !hayCity) return (GeoResolved.Empty, null);

		var tipos = await db.ClassifierTypes.AsNoTracking()
			.Where(t => t.Code == DepartmentTypeCode || t.Code == CityTypeCode)
			.Select(t => new { t.Code, t.Id }).ToListAsync();
		var td = tipos.FirstOrDefault(t => t.Code == DepartmentTypeCode)?.Id;
		var tc = tipos.FirstOrDefault(t => t.Code == CityTypeCode)?.Id;
		if (td == null || tc == null)
			return (null, "No están configurados los clasificadores de departamento y ciudad (Configuración » Clasificadores).");

		var deptos = await db.Classifiers.AsNoTracking().Where(c => c.TypeId == td && c.IsActive)
			.Select(c => new { c.Id, c.Name }).ToListAsync();

		int? dId = null; string dName = string.Empty;
		if (deptId is int did) {
			var d = deptos.FirstOrDefault(x => x.Id == did);
			if (d == null) return (null, "El departamento seleccionado no existe o está inactivo.");
			dId = d.Id; dName = d.Name;
		} else if (!string.IsNullOrWhiteSpace(deptName)) {
			var n = Normalize(deptName);
			var d = deptos.FirstOrDefault(x => Normalize(x.Name) == n);
			if (d == null) return (null, $"Departamento '{deptName.Trim()}' no existe en la lista de departamentos.");
			dId = d.Id; dName = d.Name;
		}

		int? cId = null; string cName = string.Empty;
		if (hayCity) {
			var ciudadesQ = db.Classifiers.AsNoTracking().Where(c => c.TypeId == tc && c.IsActive);
			if (dId is int) ciudadesQ = ciudadesQ.Where(c => c.ParentId == dId);
			var ciudades = await ciudadesQ.Select(c => new { c.Id, c.Name, c.ParentId }).ToListAsync();
			if (cityId is int cid) {
				var c = ciudades.FirstOrDefault(x => x.Id == cid);
				if (c == null)
					return (null, dId is int
						? $"La ciudad seleccionada no pertenece al departamento {dName}."
						: "La ciudad seleccionada no existe o está inactiva.");
				cId = c.Id; cName = c.Name;
				if (dId == null) { var p = deptos.FirstOrDefault(x => x.Id == c.ParentId); dId = p?.Id; dName = p?.Name ?? string.Empty; }
			} else {
				var n = Normalize(cityName);
				var matches = ciudades.Where(x => Normalize(x.Name) == n).ToList();
				if (matches.Count == 0)
					return (null, dId is int
						? $"Ciudad '{cityName!.Trim()}' no existe en el departamento {dName}."
						: $"Ciudad '{cityName!.Trim()}' no existe en la lista de ciudades.");
				if (matches.Count > 1)
					return (null, $"Ciudad '{cityName!.Trim()}' existe en varios departamentos: indique el departamento.");
				cId = matches[0].Id; cName = matches[0].Name;
				if (dId == null) { var p = deptos.FirstOrDefault(x => x.Id == matches[0].ParentId); dId = p?.Id; dName = p?.Name ?? string.Empty; }
			}
		}
		return (new GeoResolved(dId, dName, cId, cName), null);
	}
}
