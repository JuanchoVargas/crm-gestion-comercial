using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;

namespace Nemedi.CRM.Infrastructure.Data.Services;

public class SkuGeneratorService : ISkuGeneratorService {
	private readonly ApplicationDbContext _db;

	public SkuGeneratorService(ApplicationDbContext db) {
		_db = db;
	}

	public async Task<int> NextBrandConsecutiveAsync(string tenantId, Guid brandId, CancellationToken ct = default) {
		if (string.IsNullOrWhiteSpace(tenantId)) throw new ArgumentException("tenantId requerido", nameof(tenantId));

		if (!_db.Database.IsRelational()) {
			// Proveedor in-memory (tests unitarios): incremento simple, sin concurrencia real.
			var counter = await _db.BrandProductCounters
				.FirstOrDefaultAsync(c => c.TenantId == tenantId && c.BrandId == brandId, ct);
			if (counter == null) {
				counter = new BrandProductCounter { TenantId = tenantId, BrandId = brandId, LastConsecutive = 0 };
				_db.BrandProductCounters.Add(counter);
			}
			counter.LastConsecutive++;
			await _db.SaveChangesAsync(ct);
			return counter.LastConsecutive;
		}

		// MERGE atómico con HOLDLOCK: una sola sentencia, seguro bajo concurrencia,
		// y participa de la transacción ambiente si el caller abrió una.
		var result = await _db.Database.SqlQueryRaw<int>(
			@"MERGE dbo.BrandProductCounters WITH (HOLDLOCK) AS t
			  USING (VALUES ({0}, {1})) AS s (TenantId, BrandId)
			      ON t.TenantId = s.TenantId AND t.BrandId = s.BrandId
			  WHEN MATCHED THEN UPDATE SET LastConsecutive = t.LastConsecutive + 1
			  WHEN NOT MATCHED THEN INSERT (TenantId, BrandId, LastConsecutive) VALUES (s.TenantId, s.BrandId, 1)
			  OUTPUT inserted.LastConsecutive AS Value;",
			tenantId, brandId).ToListAsync(ct);

		return result.Single();
	}

	public string BuildSku(string? brandShortCode, string? groupShortCode, string? subgroupShortCode, int brandConsecutive, string? presentationShortCode) {
		var mm = RequireNumeric(brandShortCode, 2, "la marca");
		var gg = RequireNumeric(groupShortCode, 2, "el grupo");
		var sss = string.IsNullOrWhiteSpace(subgroupShortCode) ? "000" : RequireNumeric(subgroupShortCode, 3, "el subgrupo");
		var ee = RequireNumeric(presentationShortCode, 2, "la presentación");
		if (brandConsecutive is < 1 or > 9999) throw new ArgumentException($"Consecutivo de marca fuera de rango (1-9999): {brandConsecutive}");

		return $"{mm}{gg}{sss}-{brandConsecutive:D4}-{ee}";
	}

	private static string RequireNumeric(string? value, int width, string owner) {
		if (string.IsNullOrWhiteSpace(value))
			throw new ArgumentException($"Falta el código corto de {owner} (requerido para generar el SKU)");
		var v = value.Trim();
		if (v.Length != width || !v.All(char.IsAsciiDigit))
			throw new ArgumentException($"El código corto de {owner} debe ser numérico de {width} dígitos (recibido: '{value}')");
		return v;
	}
}
