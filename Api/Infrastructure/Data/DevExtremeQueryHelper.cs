using DevExtreme.AspNet.Data;
using DevExtreme.AspNet.Data.ResponseModel;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace Nemedi.CRM.Api.Infrastructure.Data;

public static class DevExtremeQueryHelper {
	public static async Task<LoadResult> LoadAsync<T>(IQueryable<T> source, DataSourceLoadOptionsBase loadOptions, ClaimsPrincipal user, bool includeDeleted = false) {
		loadOptions.RequireTotalCount = true;
		return await DataSourceLoader.LoadAsync(source, loadOptions);
	}
}
