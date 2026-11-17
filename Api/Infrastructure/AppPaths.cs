namespace Nemedi.CRM.Api.Infrastructure {
	// Physical root directory (one level above the Api content root) and other shared paths
	public class AppPaths {
		public string PhysicalRootDir { get; set; } = string.Empty;
		// Base URL for frontend resources (e.g. used to build links inside emails)
		public string FrontBaseUrl { get; set; } = "http://localhost:3000/";
	}
}
