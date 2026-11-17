using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Nemedi.CRM.Api.Infrastructure.Swagger {
	// Ensures the generated OpenAPI document contains a valid version in info.version
	public class EnsureOpenApiVersionDocumentFilter : IDocumentFilter {
		public void Apply(OpenApiDocument swaggerDoc, DocumentFilterContext context) {
			if (swaggerDoc == null) return;

			if (swaggerDoc.Info == null) {
				swaggerDoc.Info = new OpenApiInfo { Title = "NemediCRM API", Version = "v1" };
				return;
			}

			if (string.IsNullOrWhiteSpace(swaggerDoc.Info.Version)) {
				// Set a sensible default if Version is missing
				swaggerDoc.Info.Version = "v1";
			}
		}
	}
}
