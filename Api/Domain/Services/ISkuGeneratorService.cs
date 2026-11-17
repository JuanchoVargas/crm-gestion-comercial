namespace Nemedi.CRM.Domain.Services;

/// <summary>
/// Generación de SKU de presentaciones de producto (spec funcional §3.1).
/// Formato: {MarcaShort2}{GrupoShort2}{SubgrupoShort3|'000'}-{Consecutivo:D4}-{PresentaciónShort2}
/// Ej: 0101001-0005-02. El SKU se genera SIEMPRE en servidor y es inmutable tras creación.
/// </summary>
public interface ISkuGeneratorService {
	/// <summary>
	/// Reserva atómicamente el siguiente consecutivo de producto para la marca
	/// (segmento PPPP). Usa un contador con bloqueo en BD — nunca MAX()+1.
	/// </summary>
	Task<int> NextBrandConsecutiveAsync(string tenantId, Guid brandId, CancellationToken ct = default);

	/// <summary>
	/// Construye el SKU. <paramref name="subgroupShortCode"/> nulo o vacío → segmento '000'.
	/// Lanza ArgumentException si algún código corto requerido falta o no es numérico
	/// del ancho esperado (marca/grupo/presentación 2 dígitos, subgrupo 3).
	/// </summary>
	string BuildSku(string? brandShortCode, string? groupShortCode, string? subgroupShortCode, int brandConsecutive, string? presentationShortCode);
}
