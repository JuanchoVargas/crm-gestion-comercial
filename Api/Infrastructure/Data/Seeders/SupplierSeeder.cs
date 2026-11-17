using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;

namespace Nemedi.CRM.Infrastructure.Data.Seeders;

public class SupplierSeeder {
	private readonly ApplicationDbContext _db;
	private readonly ILogger<SupplierSeeder> _logger;
	public SupplierSeeder(ApplicationDbContext db, ILogger<SupplierSeeder> logger) {
		_db = db;
		_logger = logger;
	}

	private record SupplierImport(
		string code,
		string name,
		string documentType,
		string documentNumber,
		string department,
		string city,
		string? contactName,
		string address,
		string? phone,
		string? phone2,
		string email,
		bool isActive
	);

	public async Task SeedAsync(Guid demoTenantId) {
		// If suppliers already seeded for DEMO (heuristic: at least 10) skip.
		var existingCount = await _db.Suppliers.CountAsync(s => s.TenantId == demoTenantId.ToString());
		if (existingCount >= 10) {
			_logger.LogInformation("SupplierSeeder: skipping, existing suppliers for DEMO = {count}", existingCount);
			return;
		}
		var path = Path.Combine(AppContext.BaseDirectory, "Infrastructure", "Data", "Seeders", "demo-suppliers.json");
		if (!File.Exists(path)) {
			_logger.LogWarning("SupplierSeeder: file not found {path}", path);
			return;
		}
		var json = await File.ReadAllTextAsync(path);
		var items = JsonSerializer.Deserialize<List<SupplierImport>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
		if (items.Count == 0) {
			_logger.LogWarning("SupplierSeeder: no items parsed from {path}", path);
			return;
		}
		var codes = items.Select(i => i.code.Trim().ToUpperInvariant()).ToHashSet();
		var existingCodes = await _db.Suppliers.Where(s => s.TenantId == demoTenantId.ToString() && codes.Contains(s.Code)).Select(s => s.Code).ToListAsync();
		var now = DateTime.UtcNow;
		var toAdd = new List<Supplier>();
		foreach (var i in items) {
			var normCode = i.code.Trim().ToUpperInvariant();
			if (existingCodes.Contains(normCode)) continue;
			toAdd.Add(new Supplier {
				TenantId = demoTenantId.ToString(),
				Code = normCode,
				Name = i.name.Trim(),
				DocumentType = i.documentType?.Trim().ToUpperInvariant() ?? string.Empty,
				DocumentNumber = i.documentNumber?.Trim() ?? string.Empty,
				Department = i.department?.Trim().ToUpperInvariant() ?? string.Empty,
				City = i.city?.Trim().ToUpperInvariant() ?? string.Empty,
				ContactName = i.contactName?.Trim() ?? string.Empty,
				Address = i.address?.Trim() ?? string.Empty,
				Phone = i.phone?.Trim() ?? string.Empty,
				Phone2 = string.IsNullOrWhiteSpace(i.phone2) ? null : i.phone2.Trim(),
				Email = i.email?.Trim() ?? string.Empty,
				IsActive = i.isActive,
				CreatedAt = now,
				CreatedBy = "Seeder"
			});
		}
		if (toAdd.Count == 0) {
			_logger.LogInformation("SupplierSeeder: nothing new to add");
			return;
		}
		_db.Suppliers.AddRange(toAdd);
		await _db.SaveChangesAsync();
		_logger.LogInformation("SupplierSeeder: added {count} suppliers for DEMO", toAdd.Count);
	}
}
