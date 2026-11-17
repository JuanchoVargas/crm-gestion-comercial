using System.Globalization;
using System.Text.RegularExpressions;

namespace Nemedi.CRM.Api.Infrastructure;

/// <summary>
/// 2026-09-18 (auditoría H6 / Bloque 4) — punto único de zona horaria del negocio.
///
/// Contrato de fechas del sistema:
///   - La base guarda instantes UTC (DateTime.UtcNow en las entidades).
///   - El API SIEMPRE serializa DateTime como ISO-8601 con sufijo "Z"
///     (UtcDateTimeJsonConverter). El front convierte a America/Bogota al mostrar.
///   - Los rangos desde/hasta de los reportes llegan por query string como
///     INSTANTE ISO con "Z" (inicio de día y fin de día exclusivo calculados en
///     el front, en hora Colombia). Por compatibilidad también se acepta una
///     fecha sola "YYYY-MM-DD", que se interpreta como día en Colombia.
///   - Colombia no tiene horario de verano (UTC-5 fijo desde 1993), lo que
///     permite agrupar por día en SQL con DATEADD(hour, -5, ...) traducible
///     por EF (ver OffsetHours).
///
/// NOTA: CashClosingController conserva su propio ToUtcRange (fecha sola
/// local + hora Colombia); es el único flujo que ya estaba bien cerrado punta
/// a punta y no se tocó en el Bloque 4.
/// </summary>
public static class ColombiaTime {
	public static readonly TimeZoneInfo Tz = Resolve();

	/// <summary>Desfase fijo de Colombia respecto a UTC (sin DST). Úselo solo para agrupar por día en consultas EF.</summary>
	public const int OffsetHours = -5;

	public static DateTime NowLocal => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Tz);
	public static DateTime Today => NowLocal.Date;

	private static readonly Regex DateOnly = new(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.Compiled);

	private static TimeZoneInfo Resolve() {
		try { return TimeZoneInfo.FindSystemTimeZoneById("SA Pacific Standard Time"); }
		catch (TimeZoneNotFoundException) { }
		try { return TimeZoneInfo.FindSystemTimeZoneById("America/Bogota"); }
		catch (TimeZoneNotFoundException) { }
		return TimeZoneInfo.CreateCustomTimeZone("COT", TimeSpan.FromHours(OffsetHours), "Colombia Time", "Colombia Time");
	}

	/// <summary>Instante UTC del inicio de un día calendario en Colombia.</summary>
	public static DateTime StartOfDayUtc(DateTime localDate) =>
		TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(localDate.Date, DateTimeKind.Unspecified), Tz);

	/// <summary>Instante UTC del inicio del día SIGUIENTE (límite superior exclusivo) en Colombia.</summary>
	public static DateTime EndOfDayExclusiveUtc(DateTime localDate) => StartOfDayUtc(localDate.AddDays(1));

	/// <summary>
	/// Interpreta un parámetro de rango recibido por query string.
	/// "YYYY-MM-DD" → día en Colombia (inicio de día si <paramref name="isUpperBound"/> es false,
	/// inicio del día siguiente si es true). Cualquier otro ISO-8601 → instante; si trae
	/// "Z"/offset se respeta, si no trae zona se asume UTC. Null/vacío → null.
	/// Lanza FormatException si no se puede interpretar.
	/// </summary>
	public static DateTime? ParseRangeBound(string? value, bool isUpperBound) {
		if (string.IsNullOrWhiteSpace(value)) return null;
		var v = value.Trim();
		if (DateOnly.IsMatch(v)) {
			var day = DateTime.ParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None);
			return isUpperBound ? EndOfDayExclusiveUtc(day) : StartOfDayUtc(day);
		}
		var instant = DateTime.Parse(v, CultureInfo.InvariantCulture,
			DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
		return DateTime.SpecifyKind(instant, DateTimeKind.Utc);
	}

	/// <summary>
	/// Resuelve un rango [fromUtc, toUtcExclusive) a partir de los parámetros del query
	/// string y de los días por defecto en Colombia (inclusive ambos).
	/// </summary>
	public static (DateTime FromUtc, DateTime ToUtcExclusive) ResolveRange(
		string? dateFrom, string? dateTo, DateTime defaultFromLocalDay, DateTime defaultToLocalDay) {
		var from = ParseRangeBound(dateFrom, isUpperBound: false) ?? StartOfDayUtc(defaultFromLocalDay);
		var to = ParseRangeBound(dateTo, isUpperBound: true) ?? EndOfDayExclusiveUtc(defaultToLocalDay);
		return (from, to);
	}

	/// <summary>Día calendario en Colombia de un instante UTC (para agrupar en memoria).</summary>
	public static DateTime LocalDate(DateTime utc) =>
		TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Tz).Date;
}
