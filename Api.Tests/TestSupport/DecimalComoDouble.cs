using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Nemedi.CRM.Api.Tests.TestSupport;

/// <summary>
/// SQLite + EF Core 8 no traducen SUM sobre decimal; para las pruebas se mapean a double.
///
/// Hace falta en los bancos de pruebas que corren sobre SQLite en vez de InMemory, que son los
/// que verifican cosas que InMemory no puede: índices únicos y traducción real a SQL.
/// Compartido para que el apaño esté en un solo sitio.
/// </summary>
public sealed class DecimalComoDouble : RelationalModelCustomizer {
	public DecimalComoDouble(ModelCustomizerDependencies dependencies) : base(dependencies) { }

	public override void Customize(ModelBuilder modelBuilder, DbContext context) {
		base.Customize(modelBuilder, context);
		foreach (var entidad in modelBuilder.Model.GetEntityTypes()) {
			foreach (var prop in entidad.GetProperties()) {
				if (prop.ClrType == typeof(decimal))
					prop.SetValueConverter(new ValueConverter<decimal, double>(v => (double)v, v => (decimal)v));
				else if (prop.ClrType == typeof(decimal?))
					prop.SetValueConverter(new ValueConverter<decimal?, double?>(
						v => v == null ? null : (double?)v.Value, v => v == null ? null : (decimal?)v.Value));
			}
		}
	}
}
