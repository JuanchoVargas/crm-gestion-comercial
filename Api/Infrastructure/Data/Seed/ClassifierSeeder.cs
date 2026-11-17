using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;

namespace Nemedi.CRM.Infrastructure.Data.Seed;

public class ClassifierSeeder {
	private readonly ApplicationDbContext _db;
	private readonly ILogger<ClassifierSeeder> _logger;
	private readonly IWebHostEnvironment _env;
	private readonly IConfiguration _config;

	public ClassifierSeeder(ApplicationDbContext db, ILogger<ClassifierSeeder> logger, IWebHostEnvironment env, IConfiguration config) {
		_db = db; _logger = logger; _env = env; _config = config;
	}

	public async Task SeedAsync(CancellationToken ct = default) {
		var enabled = _config.GetValue("Seed:Classifiers:Enabled", _env.IsDevelopment());
		if (!enabled) {
			_logger.LogInformation("Classifier seeding disabled by configuration.");
			return;
		}

		var baseDir = Path.Combine(AppContext.BaseDirectory, "Infrastructure", "Data", "Seed", "Classifiers");
		if (!Directory.Exists(baseDir)) {
			_logger.LogWarning("Seed directory not found: {Dir}", baseDir);
			return;
		}

		// 1) Types
		var typesPath = Path.Combine(baseDir, "types.json");
		if (File.Exists(typesPath)) {
			var json = await File.ReadAllTextAsync(typesPath, ct);
			var types = JsonSerializer.Deserialize<List<TypeSeed>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
			foreach (var t in types) {
				var exists = await _db.ClassifierTypes.FirstOrDefaultAsync(x => x.Code == t.Code, ct);
				if (exists == null) {
					_db.ClassifierTypes.Add(new ClassifierType {
						Code = t.Code,
						Name = t.Name,
						IsActive = true,
						IsHierarchical = t.IsHierarchical,
						Scope = t.Scope
					});
				} else if (exists.Name != t.Name) {
					exists.Name = t.Name;
				}

				// Additional lookup types (flat lists): load additional types
				var lookupTypesPath = Path.Combine(baseDir, "lookups.json");
				if (File.Exists(lookupTypesPath)) {
					var jsonLookup = await File.ReadAllTextAsync(lookupTypesPath, ct);
					var lookupTypes = JsonSerializer.Deserialize<List<TypeSeed>>(jsonLookup, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
					foreach (var lt in lookupTypes) {
						var existingType = await _db.ClassifierTypes.FirstOrDefaultAsync(x => x.Code == lt.Code, ct);
						if (existingType == null) {
							_db.ClassifierTypes.Add(new ClassifierType {
								Code = lt.Code,
								Name = lt.Name,
								IsActive = true,
								IsHierarchical = lt.IsHierarchical,
								Scope = lt.Scope
							});
						} else if (existingType.Name != lt.Name) {
							existingType.Name = lt.Name;
						}
					}
					await _db.SaveChangesAsync(ct);
				}
			}
			await _db.SaveChangesAsync(ct);
		}

		async Task EnsureCountriesAsync() {
			var ctType = await _db.ClassifierTypes.FirstAsync(x => x.Code == "country", ct);
			var path = Path.Combine(baseDir, "countries.json");
			if (!File.Exists(path)) return;
			var json = await File.ReadAllTextAsync(path, ct);
			var items = JsonSerializer.Deserialize<List<ClassifierSeed>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
			foreach (var i in items) {
				var exists = await _db.Classifiers.FirstOrDefaultAsync(x => x.TypeId == ctType.Id && x.Code == i.Code, ct);
				if (exists == null) {
					_db.Classifiers.Add(new Classifier { TypeId = ctType.Id, TenantId = null, Code = i.Code, Name = i.Name, IsActive = true });
				} else if (exists.Name != i.Name) {
					exists.Name = i.Name;
				}
			}
			await _db.SaveChangesAsync(ct);
		}

		async Task EnsureStatesAsync(string countryCode, string file) {
			var countryType = await _db.ClassifierTypes.FirstAsync(x => x.Code == "country", ct);
			var stateType = await _db.ClassifierTypes.FirstAsync(x => x.Code == "state", ct);
			var path = Path.Combine(baseDir, file);
			if (!File.Exists(path)) return;
			var json = await File.ReadAllTextAsync(path, ct);
			var items = JsonSerializer.Deserialize<List<StateSeed>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
			foreach (var s in items) {
				// Resolve parent country by code
				var parent = await _db.Classifiers.FirstOrDefaultAsync(x => x.TypeId == countryType.Id && x.Code == s.ParentCode, ct);
				if (parent == null) {
					_logger.LogWarning("Parent country not found for state {Code}", s.Code);
					continue;
				}
				var exists = await _db.Classifiers.FirstOrDefaultAsync(x => x.TypeId == stateType.Id && x.Code == s.Code, ct);
				if (exists == null) {
					_db.Classifiers.Add(new Classifier { TypeId = stateType.Id, TenantId = null, Code = s.Code, Name = s.Name, ParentId = parent.Id, IsActive = true });
				} else {
					if (exists.Name != s.Name) exists.Name = s.Name;
					if (exists.ParentId != parent.Id) exists.ParentId = parent.Id;
				}
			}
			await _db.SaveChangesAsync(ct);
		}

		async Task EnsureCitiesAsync(string file) {
			var stateType = await _db.ClassifierTypes.FirstAsync(x => x.Code == "state", ct);
			var cityType = await _db.ClassifierTypes.FirstAsync(x => x.Code == "city", ct);
			var path = Path.Combine(baseDir, file);
			if (!File.Exists(path)) return;
			var json = await File.ReadAllTextAsync(path, ct);
			var items = JsonSerializer.Deserialize<List<CitySeed>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
			foreach (var s in items) {
				var parent = await _db.Classifiers.FirstOrDefaultAsync(x => x.TypeId == stateType.Id && x.Code == s.ParentCode, ct);
				if (parent == null) {
					_logger.LogWarning("Parent state not found for city {Name} (parentCode={ParentCode})", s.Name, s.ParentCode);
					continue;
				}
				// Cities may lack code in some datasets
				Classifier? exists = null;
				if (!string.IsNullOrWhiteSpace(s.Code)) {
					exists = await _db.Classifiers.FirstOrDefaultAsync(x => x.TypeId == cityType.Id && x.Code == s.Code, ct);
				}
				if (exists == null) {
					exists = await _db.Classifiers.FirstOrDefaultAsync(x => x.TypeId == cityType.Id && x.ParentId == parent.Id && x.Name == s.Name, ct);
				}
				if (exists == null) {
					_db.Classifiers.Add(new Classifier { TypeId = cityType.Id, TenantId = null, Code = s.Code, Name = s.Name, ParentId = parent.Id, IsActive = true });
				} else {
					if (s.Code != null && exists.Code != s.Code) exists.Code = s.Code;
					if (exists.Name != s.Name) exists.Name = s.Name;
					if (exists.ParentId != parent.Id) exists.ParentId = parent.Id;
				}
			}
			await _db.SaveChangesAsync(ct);
		}

		// Products: brand, group, subgroup, presentation
		async Task EnsureBrandsAsync() {
			var type = await _db.ClassifierTypes.FirstOrDefaultAsync(x => x.Code == "brand", ct);
			if (type == null) return;
			var path = Path.Combine(baseDir, "products", "brands.json");
			if (!File.Exists(path)) return;
			var json = await File.ReadAllTextAsync(path, ct);
			var items = JsonSerializer.Deserialize<List<ClassifierSeed>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
			foreach (var i in items) {
				var exists = await _db.Classifiers.FirstOrDefaultAsync(x => x.TypeId == type.Id && x.Code == i.Code, ct);
				if (exists == null) {
					_db.Classifiers.Add(new Classifier { TypeId = type.Id, TenantId = null, Code = i.Code, Name = i.Name, IsActive = true });
				} else if (exists.Name != i.Name) {
					exists.Name = i.Name;
				}
			}
			await _db.SaveChangesAsync(ct);
		}

		async Task EnsureGroupsAsync() {
			var type = await _db.ClassifierTypes.FirstOrDefaultAsync(x => x.Code == "group", ct);
			if (type == null) return;
			var path = Path.Combine(baseDir, "products", "groups.json");
			if (!File.Exists(path)) return;
			var json = await File.ReadAllTextAsync(path, ct);
			var items = JsonSerializer.Deserialize<List<ClassifierSeed>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
			foreach (var i in items) {
				var exists = await _db.Classifiers.FirstOrDefaultAsync(x => x.TypeId == type.Id && x.Code == i.Code, ct);
				if (exists == null) {
					_db.Classifiers.Add(new Classifier { TypeId = type.Id, TenantId = null, Code = i.Code, Name = i.Name, IsActive = true });
				} else if (exists.Name != i.Name) {
					exists.Name = i.Name;
				}
			}
			await _db.SaveChangesAsync(ct);
		}

		async Task EnsureSubgroupsAsync() {
			var groupType = await _db.ClassifierTypes.FirstOrDefaultAsync(x => x.Code == "group", ct);
			var subType = await _db.ClassifierTypes.FirstOrDefaultAsync(x => x.Code == "subgroup", ct);
			if (groupType == null || subType == null) return;
			var path = Path.Combine(baseDir, "products", "subgroups.json");
			if (!File.Exists(path)) return;
			var json = await File.ReadAllTextAsync(path, ct);
			var items = JsonSerializer.Deserialize<List<SubSeed>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
			foreach (var i in items) {
				var parent = await _db.Classifiers.FirstOrDefaultAsync(x => x.TypeId == groupType.Id && (x.Code == i.ParentCode || x.Name == i.ParentCode), ct);
				if (parent == null) { _logger.LogWarning("Parent group not found for subgroup {Name}", i.Name); continue; }
				var exists = await _db.Classifiers.FirstOrDefaultAsync(x => x.TypeId == subType.Id && x.ParentId == parent.Id && x.Name == i.Name, ct);
				if (exists == null) {
					_db.Classifiers.Add(new Classifier { TypeId = subType.Id, TenantId = null, Code = null, Name = i.Name, ParentId = parent.Id, IsActive = true });
				}
			}
			await _db.SaveChangesAsync(ct);
		}

		async Task EnsurePresentationsAsync() {
			var type = await _db.ClassifierTypes.FirstOrDefaultAsync(x => x.Code == "presentation", ct);
			if (type == null) return;
			var path = Path.Combine(baseDir, "products", "presentations.json");
			if (!File.Exists(path)) return;
			var json = await File.ReadAllTextAsync(path, ct);
			var items = JsonSerializer.Deserialize<List<PresentationSeed>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
			foreach (var i in items) {
				var exists = await _db.Classifiers.FirstOrDefaultAsync(x => x.TypeId == type.Id && x.Name == i.Name, ct);
				if (exists == null) {
					_db.Classifiers.Add(new Classifier { TypeId = type.Id, TenantId = null, Code = null, Name = i.Name, IsActive = true });
				}
			}
			await _db.SaveChangesAsync(ct);
		}

		await EnsureCountriesAsync();
		await EnsureStatesAsync("CO", "states-CO.json");
		await EnsureStatesAsync("US", "states-US.json");
		await EnsureCitiesAsync("cities-CO.json");
		await EnsureCitiesAsync("cities-US.json");

		// Products
		await EnsureBrandsAsync();
		await EnsureGroupsAsync();
		await EnsureSubgroupsAsync();
		await EnsurePresentationsAsync();

		// Lookups flat lists
		async Task EnsureLookupAsync(string typeCode, string file) {
			var type = await _db.ClassifierTypes.FirstOrDefaultAsync(x => x.Code == typeCode, ct);
			if (type == null) return;
			var path = Path.Combine(baseDir, "lookups", file);
			if (!File.Exists(path)) return;
			var json = await File.ReadAllTextAsync(path, ct);
			var items = JsonSerializer.Deserialize<List<ClassifierSeed>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
			foreach (var i in items) {
				var exists = await _db.Classifiers.FirstOrDefaultAsync(x => x.TypeId == type.Id && x.Code == i.Code, ct);
				if (exists == null) _db.Classifiers.Add(new Classifier { TypeId = type.Id, TenantId = null, Code = i.Code, Name = i.Name, IsActive = true });
				else if (exists.Name != i.Name) exists.Name = i.Name;
			}
			await _db.SaveChangesAsync(ct);
		}

		await EnsureLookupAsync("person_type", "person_type.json");
		await EnsureLookupAsync("identification_type", "identification_type.json");
		await EnsureLookupAsync("tax_regime", "tax_regime.json");
		await EnsureLookupAsync("bank_account_type", "bank_account_type.json");
		await EnsureLookupAsync("time_zone", "time_zone.json");
		await EnsureLookupAsync("language", "language.json");
		await EnsureLookupAsync("currency", "currency.json");
		await EnsureLookupAsync("tenant_status", "tenant_status.json");
	}

	private record TypeSeed(string Code, string Name, bool IsHierarchical, byte Scope);
	private record ClassifierSeed(string Code, string Name);
	private record StateSeed(string Code, string Name, string ParentCode);
	private record CitySeed(string? Code, string Name, string ParentCode);
	private record SubSeed(string Name, string ParentCode);
	private record PresentationSeed(string Name);
}
