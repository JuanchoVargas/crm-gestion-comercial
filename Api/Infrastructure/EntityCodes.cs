using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;

namespace Nemedi.CRM.Api.Infrastructure;

/// <summary>
/// HOTFIX 2026-07-23 — consecutivos de MAESTROS (clientes, proveedores) por
/// tenant, decisión del cliente en la reunión del 21/07: el código lo asigna
/// el SERVIDOR al guardar; el usuario no lo digita. Reutiliza DocumentSequences
/// con Year=0 (los maestros no reinician por año, a diferencia de DocNumbers).
/// Formato: {kind}-{consecutivo:D6} (ej. CLI-000002). Los registros existentes
/// conservan su código; el contador arranca después del mayor consecutivo
/// existente (seedMax, lo aporta el caller). Llamar dentro de una transacción;
/// el caller hace SaveChanges. Guard in-memory para tests.
/// </summary>
public static class EntityCodes {
	public const string Customers = "CLI";
	public const string Suppliers = "PRV";
	public const string Sellers = "VEN";

	public static async Task<string> NextAsync(ApplicationDbContext db, string tenantId, string kind, Func<Task<int>> seedMaxAsync) {
		const int year = 0; // sentinela: contador de maestro, sin reinicio anual
		DocumentSequence? sequence;
		if (db.Database.IsRelational()) {
			sequence = await db.DocumentSequences
				.FromSqlRaw("SELECT * FROM DocumentSequences WITH (UPDLOCK) WHERE TenantId = {0} AND DocType = {1} AND [Year] = {2}", tenantId, kind, year)
				.FirstOrDefaultAsync();
			if (sequence == null) {
				db.DocumentSequences.Add(new DocumentSequence { TenantId = tenantId, DocType = kind, Year = year, LastNumber = await seedMaxAsync() });
				await db.SaveChangesAsync();
				sequence = await db.DocumentSequences
					.FromSqlRaw("SELECT * FROM DocumentSequences WITH (UPDLOCK) WHERE TenantId = {0} AND DocType = {1} AND [Year] = {2}", tenantId, kind, year)
					.FirstOrDefaultAsync();
			}
		} else {
			sequence = await db.DocumentSequences.FirstOrDefaultAsync(s => s.TenantId == tenantId && s.DocType == kind && s.Year == year);
			if (sequence == null) {
				sequence = new DocumentSequence { TenantId = tenantId, DocType = kind, Year = year, LastNumber = await seedMaxAsync() };
				db.DocumentSequences.Add(sequence);
			}
		}
		sequence!.LastNumber++;
		return $"{kind}-{sequence.LastNumber:D6}";
	}

	/// <summary>
	/// Siguiente ShortCode numérico de ancho fijo para maestros (unidades/grupos/
	/// presentaciones = 2, subgrupos = 3): el mayor existente + 1, con cero-padding.
	/// Con <paramref name="fillGaps"/> = true, si el mayor ya está en el tope (99 / 999)
	/// devuelve el MENOR código libre desde 1 (nunca 0: "000" significa "sin subgrupo"
	/// en el SKU). Devuelve null si no queda ninguno — el caller responde 409.
	/// </summary>
	public static string? NextShortCode(IEnumerable<string?> existing, int width, bool fillGaps = false) {
		var used = existing
			.Where(c => c != null && c.Length == width && c.All(char.IsAsciiDigit))
			.Select(c => int.Parse(c!))
			.ToHashSet();
		var cap = (int)Math.Pow(10, width) - 1;
		var max = used.Count == 0 ? 0 : used.Max();
		if (max < cap) return (max + 1).ToString("D" + width);
		if (!fillGaps) return null;
		for (var n = 1; n <= cap; n++)
			if (!used.Contains(n)) return n.ToString("D" + width);
		return null;
	}

	/// <summary>
	/// Mayor consecutivo entre códigos existentes: números puros ("1") o el
	/// formato del servidor ("CLI-000002"). Códigos libres tipo NIT
	/// ("999000004-1") se ignoran — no son consecutivos.
	/// </summary>
	public static int MaxExistingConsecutive(IEnumerable<string> codes, string kind) {
		var max = 0;
		foreach (var raw in codes) {
			var code = (raw ?? string.Empty).Trim();
			if (code.StartsWith(kind + "-", StringComparison.OrdinalIgnoreCase))
				code = code[(kind.Length + 1)..];
			if (code.Length > 0 && code.All(char.IsAsciiDigit) && int.TryParse(code, out var n) && n > max)
				max = n;
		}
		return max;
	}
}
