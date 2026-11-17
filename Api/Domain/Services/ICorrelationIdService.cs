using Microsoft.AspNetCore.Http;

namespace Nemedi.CRM.Domain.Services;

public interface ICorrelationIdService {
	string GetCorrelationId();
}

public class CorrelationIdService : ICorrelationIdService {
	private readonly IHttpContextAccessor _httpContextAccessor;

	public CorrelationIdService(IHttpContextAccessor httpContextAccessor) {
		_httpContextAccessor = httpContextAccessor;
	}

	public string GetCorrelationId() {
		var correlationId = _httpContextAccessor.HttpContext?.Request.Headers["x-correlation-id"].ToString();
		if (string.IsNullOrEmpty(correlationId)) {
			correlationId = Guid.NewGuid().ToString();
			// El header se agrega en el middleware, no aquí
		}
		return correlationId;
	}
}