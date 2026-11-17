using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Ningún archivo del repositorio (API, pruebas ni front, incluidas las librerías JS propias
/// de Front/public) puede traer claves de servicios externos ni llaves privadas. El mensaje de
/// fallo indica archivo y línea, nunca el valor encontrado.
/// </summary>
public class SinSecretosVersionadosTests {
	private static readonly (string Nombre, Regex Patron)[] Patrones = {
		("API key de Google", new Regex(@"AIza[0-9A-Za-z_\-]{35}", RegexOptions.CultureInvariant)),
		("ID de Universal Analytics", new Regex(@"\bUA-\d{4,}-\d+\b", RegexOptions.CultureInvariant)),
		("ID de medición de Analytics", new Regex(@"\bG-[A-Z0-9]{6,}\b", RegexOptions.CultureInvariant)),
		("llave privada", new Regex(@"-----BEGIN (RSA |EC |OPENSSH )?PRIVATE KEY-----", RegexOptions.CultureInvariant)),
	};

	private static readonly HashSet<string> CarpetasIgnoradas = new(StringComparer.OrdinalIgnoreCase) {
		"bin", "obj", "node_modules", "dist", ".git", ".vs", "TestResults",
	};

	private static readonly HashSet<string> ExtensionesBinarias = new(StringComparer.OrdinalIgnoreCase) {
		".png", ".jpg", ".jpeg", ".gif", ".ico", ".svg", ".woff", ".woff2", ".ttf", ".eot", ".otf",
		".pdf", ".xlsx", ".dll", ".exe", ".pdb", ".zip",
	};

	/// <summary>
	/// Cada patrón detecta una muestra con la forma real. Las muestras se arman en tiempo de
	/// ejecución para que este archivo no contenga literales que el propio escaneo encuentre.
	/// </summary>
	[Theory]
	[InlineData("API key de Google")]
	[InlineData("ID de Universal Analytics")]
	[InlineData("ID de medición de Analytics")]
	[InlineData("llave privada")]
	public void CadaPatronDetectaSuMuestra(string nombre) {
		var muestra = nombre switch {
			"API key de Google" => "AI" + "za" + new string('x', 35),
			"ID de Universal Analytics" => "U" + "A-" + "1234567-1",
			"ID de medición de Analytics" => "G" + "-" + "AB12CD34EF",
			"llave privada" => "-----BEGIN " + "PRIVATE KEY-----",
			_ => throw new ArgumentOutOfRangeException(nameof(nombre)),
		};
		var patron = Patrones.SingleOrDefault(p => p.Nombre == nombre).Patron;
		Assert.True(patron != null, $"No hay patrón para «{nombre}».");
		Assert.Matches(patron!, muestra);
	}

	[Fact]
	public void ElRepositorioNoTraeClavesDeServiciosNiLlavesPrivadas() {
		var raiz = RepoRoot();
		var hallazgos = new List<string>();
		foreach (var archivo in ArchivosDeTexto(raiz)) {
			var lineas = File.ReadAllLines(archivo);
			for (var i = 0; i < lineas.Length; i++) {
				foreach (var (nombre, patron) in Patrones) {
					if (patron.IsMatch(lineas[i]))
						hallazgos.Add($"{Path.GetRelativePath(raiz, archivo).Replace('\\', '/')}:{i + 1} ({nombre})");
				}
			}
		}
		Assert.True(hallazgos.Count == 0,
			"Hay claves o llaves versionadas (se omite el valor):\n" + string.Join("\n", hallazgos));
	}

	private static IEnumerable<string> ArchivosDeTexto(string dir) {
		foreach (var f in Directory.EnumerateFiles(dir)) {
			if (ExtensionesBinarias.Contains(Path.GetExtension(f))) continue;
			yield return f;
		}
		foreach (var sub in Directory.EnumerateDirectories(dir)) {
			if (CarpetasIgnoradas.Contains(Path.GetFileName(sub))) continue;
			foreach (var f in ArchivosDeTexto(sub)) yield return f;
		}
	}

	private static string RepoRoot() {
		var d = new DirectoryInfo(AppContext.BaseDirectory);
		while (d != null && !(Directory.Exists(Path.Combine(d.FullName, "Api")) && Directory.Exists(Path.Combine(d.FullName, "Front"))))
			d = d.Parent;
		return d?.FullName ?? throw new InvalidOperationException("No se encontró la raíz del repo desde " + AppContext.BaseDirectory);
	}
}
