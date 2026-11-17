using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Nemedi.CRM.Domain.Services;

namespace Nemedi.CRM.Infrastructure.Data;

// Design-time factory. Historically used by `dotnet ef` to create the DbContext without full DI wiring.
// Note: The project no longer relies on EF Core migrations for deployment. Schema is managed with SQL scripts (not included in this copy).
public class ApplicationDbContextFactory : IDesignTimeDbContextFactory<ApplicationDbContext> {
	private class DesignTimeTenantService : ITenantService {
		public string GetTenantId() => string.Empty; // No tenant scoping at design time
	}

	public ApplicationDbContext CreateDbContext(string[] args) {
		var basePath = Directory.GetCurrentDirectory();
		var config = new ConfigurationBuilder()
				.SetBasePath(basePath)
				.AddJsonFile("appsettings.json", optional: true)
				.AddJsonFile("appsettings.Development.json", optional: true)
				.AddEnvironmentVariables()
				.Build();

		var connectionString = config.GetConnectionString("DefaultConnection")
				?? "Server=(localdb)\\MSSQLLocalDB;Database=NemediCRM;Trusted_Connection=True;MultipleActiveResultSets=true";

		var optionsBuilder = new DbContextOptionsBuilder<ApplicationDbContext>();
		optionsBuilder.UseSqlServer(connectionString);

		return new ApplicationDbContext(optionsBuilder.Options, new DesignTimeTenantService());
	}
}