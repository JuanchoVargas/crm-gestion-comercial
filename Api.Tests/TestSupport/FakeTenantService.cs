using Nemedi.CRM.Domain.Services;

namespace Nemedi.CRM.Api.Tests.TestSupport;

internal class FakeTenantService : ITenantService {
	private readonly string _tenantId;
	public FakeTenantService(string tenantId) => _tenantId = tenantId;
	public string GetTenantId() => _tenantId;
}
