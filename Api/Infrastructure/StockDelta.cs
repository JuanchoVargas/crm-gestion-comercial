using Nemedi.CRM.Domain.Entities;

namespace Nemedi.CRM.Api.Infrastructure;

/// <summary>
/// El signo con el que cada tipo de movimiento afecta al saldo de una bodega.
///
/// Por qué existe (oct 2026, R14 — existencias a una fecha de corte): el saldo histórico se
/// reconstruye sumando el libro de movimientos, así que ese cálculo y el que lleva el stock
/// vivo (<c>InventoryMovementService</c>) TIENEN que usar la misma regla. Estaban a punto de
/// quedar escritos en dos sitios: el día que se agregue un tipo de movimiento, uno de los dos
/// se quedaría atrás y el histórico empezaría a desviarse del stock actual sin que nadie se
/// entere. Aquí está una sola vez.
///
/// Ninguna cantidad guardada es un valor absoluto: TODAS son deltas con signo. Un ADJUST puede
/// traer <c>Quantity</c> negativa — así registra el import de existencias las bajas contra el
/// stock actual — y por eso ADJUST suma tal cual en vez de restar.
///
/// Comprobado contra la base en operación (oct 2026): las filas de <c>InventoryItems</c> coinciden
/// exactamente con la suma del libro aplicando estas reglas (diferencia 0, sin filas huérfanas
/// en ninguna de las dos direcciones). Un script SQL de verificación repite esa prueba.
/// </summary>
public static class StockDelta
{
    /// <summary>Tipos que SUMAN en la bodega del encabezado del movimiento.</summary>
    public static readonly InventoryMovementType[] Suman =
    {
        InventoryMovementType.IN,
        InventoryMovementType.RETURN,
        InventoryMovementType.ADJUST, // delta: la cantidad ya viene con su signo
    };

    /// <summary>
    /// Tipos que RESTAN en la bodega del encabezado. En una transferencia esa bodega es la de
    /// ORIGEN; la contrapartida que entra en la de destino se cuenta aparte
    /// (ver <see cref="SumaEnBodegaDestino"/>), porque la línea es una sola y mueve las dos.
    /// </summary>
    public static readonly InventoryMovementType[] Restan =
    {
        InventoryMovementType.OUT,
        InventoryMovementType.TRANSFER,
    };

    /// <summary>
    /// Delta sobre la bodega del encabezado. Un tipo desconocido devuelve 0 a propósito: si
    /// mañana alguien agrega un tipo y olvida clasificarlo aquí, el saldo no se mueve en vez
    /// de moverse hacia el lado equivocado — y la prueba de conciliación lo delata.
    /// </summary>
    public static decimal EnBodegaDelEncabezado(InventoryMovementType tipo, decimal cantidad) =>
        Suman.Contains(tipo) ? cantidad
        : Restan.Contains(tipo) ? -cantidad
        : 0m;

    /// <summary>Lo que ENTRA en la bodega destino: solo las transferencias.</summary>
    public static decimal SumaEnBodegaDestino(InventoryMovementType tipo, decimal cantidad) =>
        tipo == InventoryMovementType.TRANSFER ? cantidad : 0m;

    /// <summary>
    /// Delta visto desde UNA bodega concreta (lo que necesita el Kardex, que se consulta por
    /// bodega). En una transferencia hace falta saber qué punta se está mirando: si es la del
    /// encabezado, sale; si no, entra. Para los demás tipos es el delta de siempre.
    /// Presupone que el movimiento toca la bodega consultada: quien llama ya filtró por ella.
    /// </summary>
    public static decimal ParaBodegaConsultada(
        InventoryMovementType tipo, decimal cantidad, Guid bodegaDelEncabezado, Guid bodegaConsultada) =>
        tipo == InventoryMovementType.TRANSFER
            ? (bodegaDelEncabezado == bodegaConsultada ? -cantidad : cantidad)
            : EnBodegaDelEncabezado(tipo, cantidad);
}
