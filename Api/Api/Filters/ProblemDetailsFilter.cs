using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Nemedi.CRM.Domain.Services;

namespace Nemedi.CRM.Api.Filters;

public class ProblemDetailsFilter : IActionFilter {
	private readonly ICorrelationIdService _correlationIdService;

	public ProblemDetailsFilter(ICorrelationIdService correlationIdService) {
		_correlationIdService = correlationIdService;
	}

	public void OnActionExecuting(ActionExecutingContext context) {
		// No action needed before execution
	}

	public void OnActionExecuted(ActionExecutedContext context) {
		if (context.Result is ObjectResult objectResult && objectResult.Value is ProblemDetails problemDetails) {
			// Agregar correlationId a ProblemDetails
			problemDetails.Extensions["correlationId"] = _correlationIdService.GetCorrelationId();
		}
	}
}