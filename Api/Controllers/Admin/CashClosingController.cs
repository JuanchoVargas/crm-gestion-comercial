using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using DevExtreme.AspNet.Data;
using DevExtreme.AspNet.Data.ResponseModel;

namespace Nemedi.CRM.Api.Controllers.Admin;

[Authorize(Roles = "SuperAdmin,Admin")]
[ApiController]
[Route("api/v1/admin/cash-closing")]
public class CashClosingController : ControllerBase
{
    private readonly ApplicationDbContext _db;

    public CashClosingController(ApplicationDbContext db)
    {
        _db = db;
    }

    // Colombia timezone for correct default date calculation (cross-platform)
    private static readonly TimeZoneInfo _colombiaTz = GetColombiaTimeZone();
    private static DateTime TodayColombia => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, _colombiaTz).Date;

    private static TimeZoneInfo GetColombiaTimeZone()
    {
        // Windows uses "SA Pacific Standard Time", Linux/macOS use "America/Bogota"
        try { return TimeZoneInfo.FindSystemTimeZoneById("SA Pacific Standard Time"); }
        catch (TimeZoneNotFoundException) { }
        try { return TimeZoneInfo.FindSystemTimeZoneById("America/Bogota"); }
        catch (TimeZoneNotFoundException) { }
        // Fallback: UTC-5 fixed offset
        return TimeZoneInfo.CreateCustomTimeZone("COT", TimeSpan.FromHours(-5), "Colombia Time", "Colombia Time");
    }

    // Los timestamps (SalesDocument.Date, SalesPayment.PaymentDate) se guardan en
    // UTC, pero el "día" del cierre es el día calendario de Colombia (UTC-5): una
    // venta de las 8pm hora local queda a la 1am UTC del día siguiente y sin esta
    // conversión se contaba en el cierre del día equivocado.
    private static (DateTime FromUtc, DateTime ToUtc) ToUtcRange(DateTime fromLocal, DateTime toLocalExclusive) =>
        (TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(fromLocal, DateTimeKind.Unspecified), _colombiaTz),
         TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(toLocalExclusive, DateTimeKind.Unspecified), _colombiaTz));

    // ── DTOs ──

    public record MethodSummary(string Method, string Label, decimal Total, int Count);
    // Resumen Diario: costo/utilidad/participación por vendedor
    public record SellerSummary(Guid? SellerId, string SellerName, decimal TotalSold, decimal TotalCollected, int SalesCount, decimal TotalCost, decimal Utilidad, decimal Participacion);
    // Resumen Diario: desglose por marca
    public record BrandSummary(Guid? BrandId, string BrandName, decimal TotalSold, decimal TotalCost, decimal Utilidad, decimal Participacion);

    // ── Bloque 5 (H5): caja real del período desde AccountMovements, por cuenta ──
    public record CajaCuenta(Guid AccountId, string AccountName, string? PaymentMethod, bool IsActive,
        decimal Ingresos, decimal Egresos, decimal TransferenciasEntrada, decimal TransferenciasSalida,
        decimal AjustesArriba, decimal AjustesAbajo, decimal Neto, int Movimientos);
    public record PagoSinMovimiento(Guid PaymentId, string DocNumber, string Method, decimal Amount, DateTime PaymentDate, string? Motivo);
    public record MovimientoSinPago(Guid MovementId, string AccountName, string MovementType, decimal Amount, DateTime MovementDate, string? Reference, string Motivo);
    public record SaldoCuenta(Guid AccountId, string AccountName, bool IsActive, decimal InitialBalance, decimal CurrentBalance, decimal Calculado, decimal Diferencia);
    public record Inconsistencias(List<PagoSinMovimiento> PagosSinMovimiento, List<MovimientoSinPago> MovimientosSinPago, List<SaldoCuenta> SaldosDescuadrados, int Total);

    public record CashClosingSummaryResponse(
        DateTime DateFrom,
        DateTime DateTo,
        int SalesCount,
        decimal TotalSold,
        decimal TotalCollected,
        decimal TotalPending,
        // Resumen Diario (rentabilidad del día): costo, utilidad, margen SOBRE VENTA
        decimal TotalCost,
        decimal Utilidad,
        decimal Margen,
        List<MethodSummary> ByMethod,
        List<SellerSummary> BySeller,
        List<BrandSummary> ByBrand,
        // Bloque 5 (H5): antes el cierre solo leía ventas y pagos (nunca cuadraba caja).
        // CollectedForPeriodSales = pagos (de cualquier fecha) aplicados a las ventas del período;
        // TotalPending = TotalSold − CollectedForPeriodSales (misma población, ya no puede dar negativo
        // por pagos de ventas viejas). TotalCollected sigue siendo el recaudo del período (pagos por fecha).
        decimal CollectedForPeriodSales,
        List<CajaCuenta> Caja,
        decimal CajaIngresosPorVentas,   // Σ INCOME con origen SalesPayment en el período (debe igualar TotalCollected)
        decimal CajaDiferenciaRecaudo,   // TotalCollected − CajaIngresosPorVentas (≠ 0 ⇒ pagos huérfanos o reversas sin pago)
        Inconsistencias Inconsistencias
    );

    private static readonly Dictionary<string, string> MethodLabels = new()
    {
        ["CASH"] = "Efectivo",
        ["NEQUI"] = "Nequi",
        ["DAVIPLATA"] = "Daviplata",
        ["BANK_TRANSFER"] = "Transferencia"
    };

    // ── Summary ──

    [HttpGet("summary")]
    public async Task<IActionResult> Summary(
        [FromQuery] DateTime? dateFrom,
        [FromQuery] DateTime? dateTo,
        [FromQuery] Guid? sellerId,
        [FromQuery] string? method)
    {
        var fromLocal = (dateFrom ?? TodayColombia).Date;
        var toLocal = (dateTo ?? TodayColombia).Date.AddDays(1); // exclusive upper bound
        var (from, to) = ToUtcRange(fromLocal, toLocal);

        // ── Sales in period (CONFIRMED only) ──
        var salesQuery = _db.SalesDocuments
            .AsNoTracking()
            .Where(sd => sd.Status == SalesDocumentStatus.CONFIRMED)
            .Where(sd => sd.Date >= from && sd.Date < to);

        if (sellerId.HasValue)
            salesQuery = salesQuery.Where(sd => sd.SellerId == sellerId);

        // salesCount and totalSold are NOT filtered by payment method
        var salesAgg = await salesQuery
            .GroupBy(_ => 1)
            .Select(g => new
            {
                count = g.Count(),
                totalSold = g.Sum(sd => sd.Total)
            })
            .FirstOrDefaultAsync();

        var salesCount = salesAgg?.count ?? 0;
        var totalSold = salesAgg?.totalSold ?? 0m;

        // ── Payments in period ──
        var paymentsQuery = _db.SalesPayments
            .AsNoTracking()
            .Where(p => !p.IsDeleted) // explícito; redundante con el filtro global de SalesPayment (2026-09-24)
            .Where(p => p.PaymentDate >= from && p.PaymentDate < to)
            .Where(p => p.SalesDocument.Status == SalesDocumentStatus.CONFIRMED); // Bloque 5: mismo filtro que bySeller y detail/dx

        // Seller filter: filter payments by the seller of the parent sale
        if (sellerId.HasValue)
            paymentsQuery = paymentsQuery.Where(p => p.SalesDocument.SellerId == sellerId);

        // totalCollected: sum of ALL payment methods in period (method filter does NOT affect this)
        var totalCollected = await paymentsQuery.SumAsync(p => p.Amount);

        // ── byMethod: method filter DOES apply here ──
        var byMethodQuery = paymentsQuery;
        if (!string.IsNullOrEmpty(method) && Enum.TryParse<PaymentMethod>(method, true, out var methodEnum))
            byMethodQuery = byMethodQuery.Where(p => p.Method == methodEnum);

        var byMethodRaw = await byMethodQuery
            .GroupBy(p => p.Method)
            .Select(g => new { method = g.Key, total = g.Sum(p => p.Amount), count = g.Count() })
            .ToListAsync();

        var byMethod = byMethodRaw
            .Select(m => new MethodSummary(
                m.method.ToString(),
                MethodLabels.GetValueOrDefault(m.method.ToString(), m.method.ToString()),
                m.total,
                m.count
            ))
            .OrderBy(m => m.Method)
            .ToList();

        // If method filter is active, recalculate totalCollected to reflect only that method
        if (!string.IsNullOrEmpty(method) && Enum.TryParse<PaymentMethod>(method, true, out _))
            totalCollected = byMethod.Sum(m => m.Total);

        // ── bySeller: two separate queries joined in memory ──
        // (EF Core cannot translate Sum-over-navigation inside GroupBy)
        var sellerSalesQuery = _db.SalesDocuments
            .AsNoTracking()
            .Where(sd => sd.Status == SalesDocumentStatus.CONFIRMED)
            .Where(sd => sd.Date >= from && sd.Date < to);

        if (sellerId.HasValue)
            sellerSalesQuery = sellerSalesQuery.Where(sd => sd.SellerId == sellerId);

        var sellerSalesAgg = await sellerSalesQuery
            .GroupBy(sd => new { sd.SellerId, sd.SellerName })
            .Select(g => new { g.Key.SellerId, g.Key.SellerName, TotalSold = g.Sum(sd => sd.Total), SalesCount = g.Count() })
            .ToListAsync();

        // Payments grouped by seller of the parent sale
        var sellerPaymentsQuery = _db.SalesPayments
            .AsNoTracking()
            .Where(p => !p.IsDeleted) // explícito; redundante con el filtro global de SalesPayment (2026-09-24)
            .Where(p => p.PaymentDate >= from && p.PaymentDate < to)
            .Where(p => p.SalesDocument.Status == SalesDocumentStatus.CONFIRMED);

        if (sellerId.HasValue)
            sellerPaymentsQuery = sellerPaymentsQuery.Where(p => p.SalesDocument.SellerId == sellerId);

        var sellerPaymentsAgg = await sellerPaymentsQuery
            .GroupBy(p => p.SalesDocument.SellerId)
            .Select(g => new { SellerId = g.Key, TotalCollected = g.Sum(p => p.Amount) })
            .ToListAsync();

        var sellerPaymentsDict = sellerPaymentsAgg
            .Where(x => x.SellerId.HasValue)
            .ToDictionary(x => x.SellerId!.Value, x => x.TotalCollected);

        // ── Resumen Diario: costo/utilidad desde las LÍNEAS de las salidas ──
        var linesQ = _db.SalesDocumentLines.AsNoTracking()
            .Where(l => !l.IsDeleted)
            .Where(l => l.SalesDocument.Status == SalesDocumentStatus.CONFIRMED)
            .Where(l => l.SalesDocument.Date >= from && l.SalesDocument.Date < to);
        if (sellerId.HasValue)
            linesQ = linesQ.Where(l => l.SalesDocument.SellerId == sellerId);

        var costTotalAgg = await linesQ
            .GroupBy(_ => 1)
            .Select(g => new { Costo = g.Sum(l => l.UnitCost * l.Quantity) })
            .FirstOrDefaultAsync();
        var totalCost = costTotalAgg?.Costo ?? 0m;
        var utilidad = totalSold - totalCost;
        var margen = totalSold != 0 ? Math.Round(utilidad / totalSold * 100, 2) : 0m;

        // Costo por vendedor (para utilidad/participación por vendedor)
        var costBySellerAgg = await linesQ
            .GroupBy(l => l.SalesDocument.SellerId)
            .Select(g => new { SellerId = g.Key, Costo = g.Sum(l => l.UnitCost * l.Quantity) })
            .ToListAsync();
        var costBySeller = costBySellerAgg
            .Where(x => x.SellerId.HasValue)
            .ToDictionary(x => x.SellerId!.Value, x => x.Costo);

        // Desglose por marca (vendido/costo/utilidad/participación %)
        var byBrandAgg = await linesQ
            .GroupBy(l => new { l.Product.BrandId, BrandName = l.Product.Brand != null ? l.Product.Brand.Name : "(Sin marca)" })
            .Select(g => new { g.Key.BrandId, g.Key.BrandName, Venta = g.Sum(l => l.LineTotal), Costo = g.Sum(l => l.UnitCost * l.Quantity) })
            .ToListAsync();
        var byBrand = byBrandAgg
            .Select(b => new BrandSummary(
                b.BrandId, b.BrandName, b.Venta, b.Costo, b.Venta - b.Costo,
                totalSold != 0 ? Math.Round(b.Venta / totalSold * 100, 2) : 0m))
            .OrderByDescending(b => b.TotalSold)
            .ToList();

        var bySeller = sellerSalesAgg
            .Select(s => {
                var costo = s.SellerId.HasValue ? costBySeller.GetValueOrDefault(s.SellerId.Value, 0m) : 0m;
                return new SellerSummary(
                    s.SellerId,
                    s.SellerName,
                    s.TotalSold,
                    s.SellerId.HasValue ? sellerPaymentsDict.GetValueOrDefault(s.SellerId.Value, 0m) : 0m,
                    s.SalesCount,
                    costo,
                    s.TotalSold - costo,
                    totalSold != 0 ? Math.Round(s.TotalSold / totalSold * 100, 2) : 0m
                );
            })
            .OrderByDescending(s => s.TotalSold)
            .ToList();

        // ── Bloque 5 (H5): pendiente de las VENTAS del período (pagos de cualquier fecha aplicados a ellas) ──
        var periodSaleIds = salesQuery.Select(sd => sd.Id);
        var collectedForPeriodSales = await _db.SalesPayments.AsNoTracking()
            .Where(p => !p.IsDeleted && periodSaleIds.Contains(p.SalesDocumentId))
            .SumAsync(p => (decimal?)p.Amount) ?? 0m;
        var totalPending = totalSold - collectedForPeriodSales;

        // ── Bloque 5 (H5): caja real del período — TODO AccountMovements por cuenta (incluye cuentas
        // inactivas; las borradas quedan fuera por el filtro global). Transferencias entre cuentas
        // propias se muestran pero NO cuentan como ingreso/egreso del día. ──
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var movs = await _db.AccountMovements.AsNoTracking()
            .Where(m => m.TenantId == tenantId && m.MovementDate >= from && m.MovementDate < to)
            .Select(m => new { m.Id, m.AccountId, m.MovementType, m.Amount, m.MovementDate, m.Reference, m.SourceEntityType, m.SourceEntityId, m.RelatedMovementId })
            .ToListAsync();
        var cuentas = await _db.Accounts.AsNoTracking().Where(a => a.TenantId == tenantId)
            .Select(a => new { a.Id, a.Name, a.PaymentMethod, a.IsActive, a.InitialBalance, a.CurrentBalance })
            .ToListAsync();
        var caja = cuentas
            .Select(a => {
                var mm = movs.Where(m => m.AccountId == a.Id).ToList();
                decimal S(AccountMovementType t) => mm.Where(m => m.MovementType == t).Sum(m => m.Amount);
                var ing = S(AccountMovementType.INCOME); var egr = S(AccountMovementType.EXPENSE);
                var tin = S(AccountMovementType.TRANSFER_IN); var tout = S(AccountMovementType.TRANSFER_OUT);
                var aup = S(AccountMovementType.ADJUSTMENT_UP); var adn = S(AccountMovementType.ADJUSTMENT_DOWN);
                return new CajaCuenta(a.Id, a.Name, a.PaymentMethod, a.IsActive, ing, egr, tin, tout, aup, adn,
                    ing - egr + tin - tout + aup - adn, mm.Count);
            })
            .Where(c => c.Movimientos > 0 || c.IsActive)
            .OrderBy(c => c.AccountName)
            .ToList();
        var cajaIngresosPorVentas = movs.Where(m => m.MovementType == AccountMovementType.INCOME && m.SourceEntityType == "SalesPayment").Sum(m => m.Amount)
                                  - movs.Where(m => m.MovementType == AccountMovementType.EXPENSE && m.SourceEntityType == "SalesPayment").Sum(m => m.Amount);

        // ── Bloque 5 (H2/H5): inconsistencias — que el cierre no cuadre y lo DIGA ──
        // Un pago ANULADO sin movimiento no es una inconsistencia (nunca entró a caja y la anulación ya lo
        // neutralizó). El filtro global de SalesPayment (!IsDeleted) ya lo excluye; el Where es explícito.
        var pagosPeriodo = await _db.SalesPayments.AsNoTracking()
            .Where(p => !p.IsDeleted && p.PaymentDate >= from && p.PaymentDate < to)
            .Select(p => new { p.Id, p.Method, p.Amount, p.PaymentDate, DocNumber = p.SalesDocument.DocNumber, Status = p.SalesDocument.Status })
            .ToListAsync();
        var pagoIds = pagosPeriodo.Select(p => p.Id).ToList();
        var movsDePagos = await _db.AccountMovements.AsNoTracking()
            .Where(m => m.SourceEntityType == "SalesPayment" && m.SourceEntityId != null && pagoIds.Contains(m.SourceEntityId.Value))
            .Select(m => new { m.SourceEntityId, m.MovementType })
            .ToListAsync();
        var conMovimiento = movsDePagos.Where(m => m.MovementType == AccountMovementType.INCOME).Select(m => m.SourceEntityId!.Value).ToHashSet();
        var pagosSinMovimiento = pagosPeriodo
            .Where(p => !conMovimiento.Contains(p.Id))
            .Select(p => new PagoSinMovimiento(p.Id, p.DocNumber, p.Method.ToString(), p.Amount, p.PaymentDate,
                "El pago no generó movimiento de cuenta (no había cuenta activa para el método al registrarlo)."))
            .OrderBy(p => p.PaymentDate).ToList();

        // INCOME de pago en el período cuyo pago ya no existe (borrado/anulado) y sin reversa EXPENSE
        var incomeDePago = movs.Where(m => m.MovementType == AccountMovementType.INCOME && m.SourceEntityType == "SalesPayment" && m.SourceEntityId != null).ToList();
        var idsPagosVivos = await _db.SalesPayments.AsNoTracking()
            .Where(p => !p.IsDeleted && incomeDePago.Select(m => m.SourceEntityId!.Value).Contains(p.Id))
            .Select(p => p.Id).ToListAsync();
        var idsConReversa = await _db.AccountMovements.AsNoTracking()
            .Where(m => m.SourceEntityType == "SalesPayment" && m.MovementType == AccountMovementType.EXPENSE && m.SourceEntityId != null
                        && incomeDePago.Select(x => x.SourceEntityId!.Value).Contains(m.SourceEntityId.Value))
            .Select(m => m.SourceEntityId!.Value).ToListAsync();
        var nombreCuenta = cuentas.ToDictionary(a => a.Id, a => a.Name);
        var movimientosSinPago = incomeDePago
            .Where(m => !idsPagosVivos.Contains(m.SourceEntityId!.Value) && !idsConReversa.Contains(m.SourceEntityId!.Value))
            .Select(m => new MovimientoSinPago(m.Id, nombreCuenta.GetValueOrDefault(m.AccountId, "?"), m.MovementType.ToString(), m.Amount, m.MovementDate, m.Reference,
                "Ingreso de un pago que ya no existe (anulado/borrado) y sin movimiento de reversa."))
            .OrderBy(m => m.MovementDate).ToList();

        // Saldo materializado vs suma real de movimientos (todas las cuentas del tenant)
        var sumas = await _db.AccountMovements.AsNoTracking()
            .Where(m => m.TenantId == tenantId)
            .GroupBy(m => m.AccountId)
            .Select(g => new { AccountId = g.Key, Neto = g.Sum(m =>
                m.MovementType == AccountMovementType.INCOME || m.MovementType == AccountMovementType.TRANSFER_IN || m.MovementType == AccountMovementType.ADJUSTMENT_UP
                    ? m.Amount : -m.Amount) })
            .ToDictionaryAsync(x => x.AccountId, x => x.Neto);
        var saldosDescuadrados = cuentas
            .Select(a => { var calc = a.InitialBalance + sumas.GetValueOrDefault(a.Id, 0m); return new SaldoCuenta(a.Id, a.Name, a.IsActive, a.InitialBalance, a.CurrentBalance, calc, a.CurrentBalance - calc); })
            .Where(x => x.Diferencia != 0m)
            .OrderBy(x => x.AccountName).ToList();
        var inconsistencias = new Inconsistencias(pagosSinMovimiento, movimientosSinPago, saldosDescuadrados,
            pagosSinMovimiento.Count + movimientosSinPago.Count + saldosDescuadrados.Count);

        return Ok(new CashClosingSummaryResponse(
            fromLocal, toLocal.AddDays(-1), // return inclusive dateTo (día Colombia)
            salesCount, totalSold, totalCollected, totalPending,
            totalCost, utilidad, margen,
            byMethod, bySeller, byBrand,
            collectedForPeriodSales, caja, cajaIngresosPorVentas, totalCollected - cajaIngresosPorVentas, inconsistencias
        ));
    }

    // ── Detail (DxDataGrid) ──

    [HttpPost("detail/dx")]
    public async Task<LoadResult> DetailDx(
        [FromBody] DataSourceLoadOptionsBase loadOptions,
        [FromQuery] DateTime? dateFrom,
        [FromQuery] DateTime? dateTo,
        [FromQuery] Guid? sellerId,
        [FromQuery] string? method)
    {
        var (from, to) = ToUtcRange(
            (dateFrom ?? TodayColombia).Date,
            (dateTo ?? TodayColombia).Date.AddDays(1));

        var query = _db.SalesPayments
            .AsNoTracking()
            .Where(p => !p.IsDeleted) // explícito; redundante con el filtro global de SalesPayment (2026-09-24)
            .Where(p => p.PaymentDate >= from && p.PaymentDate < to)
            .Where(p => p.SalesDocument.Status == SalesDocumentStatus.CONFIRMED);

        // Seller filter: by the seller of the parent sale
        if (sellerId.HasValue)
            query = query.Where(p => p.SalesDocument.SellerId == sellerId);

        // Method filter
        if (!string.IsNullOrEmpty(method) && Enum.TryParse<PaymentMethod>(method, true, out var methodEnum))
            query = query.Where(p => p.Method == methodEnum);

        var projected = query.Select(p => new
        {
            id = p.Id,
            paymentDate = p.PaymentDate,
            amount = p.Amount,
            method = p.Method,
            reference = p.Reference,
            notes = p.Notes,
            docNumber = p.SalesDocument.DocNumber,
            saleDate = p.SalesDocument.Date,
            saleTotal = p.SalesDocument.Total,
            customerName = p.SalesDocument.Customer.Name,
            sellerId = p.SalesDocument.SellerId,
            sellerName = p.SalesDocument.SellerName,
            createdBy = p.CreatedBy
        });

        loadOptions.RequireTotalCount = true;
        return await DataSourceLoader.LoadAsync(projected, loadOptions);
    }
}
