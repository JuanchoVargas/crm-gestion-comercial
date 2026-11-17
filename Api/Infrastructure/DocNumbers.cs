using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;

namespace Nemedi.CRM.Api.Infrastructure;

/// <summary>
/// Sprint 4 — punto único de numeración de documentos comerciales sobre
/// DocumentSequences: {docType}-{año}-{consecutivo:6} con lock pesimista
/// (UPDLOCK) dentro de la transacción del caller; guard in-memory para tests.
/// DocTypes en uso: SAL (salidas/ventas), PO (OC), COT (cotizaciones),
/// PED (pedidos), ENT (documento soporte de entrada / recepción contra OC,
/// Bloque 5/6). Llamar SIEMPRE dentro de una transacción; el caller hace
/// SaveChanges.
/// </summary>
public static class DocNumbers {
	public static async Task<string> NextAsync(ApplicationDbContext db, string tenantId, string docType) {
		var year = DateTime.UtcNow.Year;
		DocumentSequence? sequence;
		if (db.Database.IsRelational()) {
			sequence = await db.DocumentSequences
				.FromSqlRaw("SELECT * FROM DocumentSequences WITH (UPDLOCK) WHERE TenantId = {0} AND DocType = {1} AND [Year] = {2}", tenantId, docType, year)
				.FirstOrDefaultAsync();
			if (sequence == null) {
				db.DocumentSequences.Add(new DocumentSequence { TenantId = tenantId, DocType = docType, Year = year, LastNumber = 0 });
				await db.SaveChangesAsync();
				sequence = await db.DocumentSequences
					.FromSqlRaw("SELECT * FROM DocumentSequences WITH (UPDLOCK) WHERE TenantId = {0} AND DocType = {1} AND [Year] = {2}", tenantId, docType, year)
					.FirstOrDefaultAsync();
			}
		} else {
			sequence = await db.DocumentSequences.FirstOrDefaultAsync(s => s.TenantId == tenantId && s.DocType == docType && s.Year == year);
			if (sequence == null) {
				sequence = new DocumentSequence { TenantId = tenantId, DocType = docType, Year = year, LastNumber = 0 };
				db.DocumentSequences.Add(sequence);
			}
		}
		sequence!.LastNumber++;
		return $"{docType}-{year}-{sequence.LastNumber:D6}";
	}
}
