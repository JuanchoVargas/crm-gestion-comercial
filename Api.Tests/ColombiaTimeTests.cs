using System;
using System.Text.Json;
using Nemedi.CRM.Api.Infrastructure;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>2026-09-18 (auditoría H6 / Bloque 4) — contrato de fechas: UTC con "Z" en el API, rangos en hora Colombia.</summary>
public class ColombiaTimeTests {
	private static readonly JsonSerializerOptions Opts = new() {
		Converters = { new UtcDateTimeJsonConverter(), new UtcNullableDateTimeJsonConverter() },
	};

	private sealed record Doc(DateTime Date, DateTime? Maybe);

	[Fact]
	public void Converter_EscribeSiempreConZ_YAsumeUtcParaUnspecified() {
		// EF devuelve Kind=Unspecified con el reloj UTC guardado
		var unspecified = new DateTime(2026, 9, 18, 0, 13, 56, DateTimeKind.Unspecified);
		var json = JsonSerializer.Serialize(new Doc(unspecified, null), Opts);
		Assert.Contains("\"Date\":\"2026-09-18T00:13:56.0000000Z\"", json);
		Assert.Contains("\"Maybe\":null", json);

		var local = new DateTime(2026, 9, 18, 0, 13, 56, DateTimeKind.Local);
		var jsonLocal = JsonSerializer.Serialize(new Doc(local, local), Opts);
		Assert.Contains(local.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'"), jsonLocal);
	}

	[Fact]
	public void Converter_LeeZ_YOffset_YSinZona_ComoUtc() {
		var z = JsonSerializer.Deserialize<Doc>("{\"Date\":\"2026-09-18T01:00:00Z\",\"Maybe\":\"2026-09-17T20:00:00-05:00\"}", Opts)!;
		Assert.Equal(DateTimeKind.Utc, z.Date.Kind);
		Assert.Equal(new DateTime(2026, 9, 18, 1, 0, 0), z.Date);
		Assert.Equal(new DateTime(2026, 9, 18, 1, 0, 0), z.Maybe!.Value); // -05:00 → mismo instante
		var sinZona = JsonSerializer.Deserialize<Doc>("{\"Date\":\"2026-09-18T01:00:00\",\"Maybe\":null}", Opts)!;
		Assert.Equal(DateTimeKind.Utc, sinZona.Date.Kind);
		Assert.Equal(new DateTime(2026, 9, 18, 1, 0, 0), sinZona.Date);
		Assert.Null(sinZona.Maybe);
	}

	[Fact]
	public void ParseRangeBound_FechaSola_EsDiaEnColombia() {
		// 18/09 en Colombia = [18/09 05:00Z, 19/09 05:00Z)
		Assert.Equal(new DateTime(2026, 9, 18, 5, 0, 0), ColombiaTime.ParseRangeBound("2026-09-18", isUpperBound: false));
		Assert.Equal(new DateTime(2026, 9, 19, 5, 0, 0), ColombiaTime.ParseRangeBound("2026-09-18", isUpperBound: true));
	}

	[Fact]
	public void ParseRangeBound_Instante_SeRespeta() {
		var a = ColombiaTime.ParseRangeBound("2026-09-18T05:00:00.000Z", false)!.Value;
		var b = ColombiaTime.ParseRangeBound("2026-09-18T00:00:00-05:00", false)!.Value;
		Assert.Equal(a, b);
		Assert.Equal(DateTimeKind.Utc, a.Kind);
		Assert.Null(ColombiaTime.ParseRangeBound(null, false));
		Assert.Null(ColombiaTime.ParseRangeBound("  ", true));
		Assert.Throws<FormatException>(() => ColombiaTime.ParseRangeBound("ayer", false));
	}

	[Fact]
	public void VentaDeLas8pm_CaeEnElDiaColombia_NoEnElSiguienteUtc() {
		// 17/09 8:00 pm Colombia = 18/09 01:00Z. Debe caer en el rango del 17/09 y NO en el del 18/09.
		var venta = new DateTime(2026, 9, 18, 1, 0, 0, DateTimeKind.Utc);
		var (from17, to17) = ColombiaTime.ResolveRange("2026-09-17", "2026-09-17", ColombiaTime.Today, ColombiaTime.Today);
		var (from18, to18) = ColombiaTime.ResolveRange("2026-09-18", "2026-09-18", ColombiaTime.Today, ColombiaTime.Today);
		Assert.True(venta >= from17 && venta < to17);
		Assert.False(venta >= from18 && venta < to18);
		Assert.Equal(new DateTime(2026, 9, 17), ColombiaTime.LocalDate(venta));
		// La agrupación por día que usa EF (AddHours(-5).Date) coincide con LocalDate
		Assert.Equal(ColombiaTime.LocalDate(venta), venta.AddHours(ColombiaTime.OffsetHours).Date);
	}
}
