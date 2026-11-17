using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;

namespace Nemedi.CRM.Api.Tests.TestSupport;

/// <summary>
/// H4 (Bloque 6, 2026-09-18): departamento/ciudad del cliente son FK a clasificadores, así que
/// cualquier test que cree clientes con departamento/ciudad necesita los tipos y un mínimo de valores
/// (mismos nombres que 202607231000_seed_departamentos_ciudades.sql).
/// </summary>
internal static class GeoSeed {
	public static void Seed(ApplicationDbContext ctx) {
		var td = new ClassifierType { Code = "departamento", Name = "Departamento", IsHierarchical = true, CreatedBy = "seed" };
		var tc = new ClassifierType { Code = "ciudad", Name = "Ciudad", IsHierarchical = true, CreatedBy = "seed" };
		ctx.AddRange(td, tc); ctx.SaveChanges();
		var dc = new Classifier { TypeId = td.Id, Code = "CO-DC", Name = "Bogotá D.C.", CreatedBy = "seed" };
		var cun = new Classifier { TypeId = td.Id, Code = "CO-CUN", Name = "Cundinamarca", CreatedBy = "seed" };
		ctx.AddRange(dc, cun); ctx.SaveChanges();
		ctx.AddRange(
			new Classifier { TypeId = tc.Id, Code = "11001", Name = "Bogotá D.C.", ParentId = dc.Id, CreatedBy = "seed" },
			new Classifier { TypeId = tc.Id, Code = "25754", Name = "Soacha", ParentId = cun.Id, CreatedBy = "seed" },
			new Classifier { TypeId = tc.Id, Code = "25175", Name = "Chía", ParentId = cun.Id, CreatedBy = "seed" });
		ctx.SaveChanges();
	}
}
