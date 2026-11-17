using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nemedi.CRM.Api.Infrastructure;

/// <summary>
/// 2026-09-18 (auditoría H6 / Bloque 4) — el API serializa TODO DateTime como
/// instante UTC con sufijo "Z".
///
/// Problema que corrige: EF Core devuelve datetime2 con Kind=Unspecified y
/// System.Text.Json lo escribía sin zona ("2026-09-18T00:13:56"); el navegador
/// lo interpretaba como hora local y, después de las 7 pm en Colombia, todo
/// documento aparecía con la fecha del día siguiente (cotizaciones, OC, kardex,
/// cuentas, exportaciones a Excel).
///
/// Escritura: Unspecified se asume UTC (así se guarda), Local se convierte.
/// Lectura: ISO con "Z"/offset → se respeta; sin zona → se asume UTC (mismo
/// comportamiento que antes, para no romper clientes que ya mandaban "Z").
/// </summary>
public sealed class UtcDateTimeJsonConverter : JsonConverter<DateTime> {
	private const string Format = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

	public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
		var s = reader.GetString();
		if (string.IsNullOrWhiteSpace(s)) throw new JsonException("Fecha vacía.");
		var dt = DateTime.Parse(s, CultureInfo.InvariantCulture,
			DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
		return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
	}

	public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) {
		var utc = value.Kind switch {
			DateTimeKind.Utc => value,
			DateTimeKind.Local => value.ToUniversalTime(),
			_ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
		};
		writer.WriteStringValue(utc.ToString(Format, CultureInfo.InvariantCulture));
	}
}

public sealed class UtcNullableDateTimeJsonConverter : JsonConverter<DateTime?> {
	private static readonly UtcDateTimeJsonConverter Inner = new();

	public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
		if (reader.TokenType == JsonTokenType.Null) return null;
		var s = reader.GetString();
		if (string.IsNullOrWhiteSpace(s)) return null;
		return Inner.Read(ref reader, typeof(DateTime), options);
	}

	public override void Write(Utf8JsonWriter writer, DateTime? value, JsonSerializerOptions options) {
		if (value is null) { writer.WriteNullValue(); return; }
		Inner.Write(writer, value.Value, options);
	}
}
