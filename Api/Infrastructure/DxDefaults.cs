using DevExtreme.AspNet.Data;

namespace Nemedi.CRM.Api.Infrastructure;

/// <summary>
/// Criterio único de ordenamiento (cliente, reunión 16/07): TODOS los listados
/// del sistema se ordenan por el código de registro (ShortCode del maestro,
/// Code del producto) de forma server-side, salvo que el usuario pida otro
/// orden desde la grid. Ver Docs/17-orden-por-codigo.md.
/// </summary>
public static class DxDefaults {
	/// <summary>
	/// Si el cliente no pidió un orden explícito, ordena por el selector dado
	/// (ascendente). Se aplica sobre las DataSourceLoadOptions ANTES de
	/// DataSourceLoader.LoadAsync para que pase al SQL (server-side).
	/// </summary>
	public static void EnsureDefaultSort(DataSourceLoadOptionsBase loadOptions, string selector) {
		if (loadOptions.Sort == null || loadOptions.Sort.Length == 0) {
			loadOptions.Sort = new[] { new SortingInfo { Selector = selector, Desc = false } };
		}
	}
}
