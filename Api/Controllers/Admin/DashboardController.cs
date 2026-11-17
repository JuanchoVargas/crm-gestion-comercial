using Microsoft.AspNetCore.Authorization;
using Nemedi.CRM.Api.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;

namespace Nemedi.CRM.Api.Controllers.Admin;

[Authorize(Roles = "SuperAdmin,Admin")]
[ApiController]
[Route("api/v1/admin/dashboard")]
public class DashboardController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly Nemedi.CRM.Domain.Services.ICostResolutionService _costs;

    public DashboardController(ApplicationDbContext db, Nemedi.CRM.Domain.Services.ICostResolutionService costs)
    {
        _db = db;
        _costs = costs;
    }

    // Colombia timezone for correct default date calculation
    private static readonly TimeZoneInfo _colombiaTz = GetColombiaTimeZone();
    private static DateTime TodayColombia => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, _colombiaTz).Date;

    private static TimeZoneInfo GetColombiaTimeZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("SA Pacific Standard Time"); }
        catch (TimeZoneNotFoundException) { }
        try { return TimeZoneInfo.FindSystemTimeZoneById("America/Bogota"); }
        catch (TimeZoneNotFoundException) { }
        return TimeZoneInfo.CreateCustomTimeZone("COT", TimeSpan.FromHours(-5), "Colombia Time", "Colombia Time");
    }

    private static readonly Dictionary<string, string> MethodLabels = new()
    {
        ["CASH"] = "Efectivo",
        ["NEQUI"] = "Nequi",
        ["DAVIPLATA"] = "Daviplata",
        ["BANK_TRANSFER"] = "Transferencia"
    };

    /// <summary>Commercial dashboard — single endpoint for all KPIs, charts and rankings.</summary>
    [HttpGet("commercial")]
    public async Task<IActionResult> Commercial(
        // 2026-09-18 (H6): rango como INSTANTE ISO con "Z" (inicio/fin de día en Colombia
        // calculados por el front); fecha sola "YYYY-MM-DD" se acepta como día en Colombia.
        [FromQuery] string? dateFrom,
        [FromQuery] string? dateTo,
        [FromQuery] Guid? sellerId,
        [FromQuery] Guid? warehouseId,
        [FromQuery] Guid? brandId)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var (from, to) = ColombiaTime.ResolveRange(dateFrom, dateTo, TodayColombia.AddDays(-29), TodayColombia); // [from, to) en UTC

        // ── Base sales query (CONFIRMED only) ──
        var salesQuery = _db.SalesDocuments
            .AsNoTracking()
            .Where(sd => sd.Status == SalesDocumentStatus.CONFIRMED)
            .Where(sd => sd.Date >= from && sd.Date < to);

        if (sellerId.HasValue)
            salesQuery = salesQuery.Where(sd => sd.SellerId == sellerId);
        if (warehouseId.HasValue)
            salesQuery = salesQuery.Where(sd => sd.WarehouseId == warehouseId.Value);

        // Brand filter: requires join through lines → product (cached subquery, used for both sales and payments)
        IQueryable<Guid>? docIdsWithBrandQuery = null;
        IQueryable<SalesDocument> brandFilteredSalesQuery = salesQuery;
        if (brandId.HasValue)
        {
            docIdsWithBrandQuery = _db.SalesDocumentLines
                .AsNoTracking()
                .Where(l => !l.IsDeleted && l.Product.BrandId == brandId.Value)
                .Select(l => l.SalesDocumentId)
                .Distinct();
            brandFilteredSalesQuery = salesQuery.Where(sd => docIdsWithBrandQuery.Contains(sd.Id));
        }

        // ── 1. KPI aggregates ──
        var salesAgg = await brandFilteredSalesQuery
            .GroupBy(_ => 1)
            .Select(g => new
            {
                count = g.Count(),
                totalSold = g.Sum(sd => sd.Total)
            })
            .FirstOrDefaultAsync();

        var salesCount = salesAgg?.count ?? 0;
        var totalSold = salesAgg?.totalSold ?? 0m;
        var averageTicket = salesCount > 0 ? totalSold / salesCount : 0m;

        // Payments query scoped to same filters
        var paymentsQuery = _db.SalesPayments
            .AsNoTracking()
            .Where(p => p.PaymentDate >= from && p.PaymentDate < to)
            .Where(p => p.SalesDocument.Status == SalesDocumentStatus.CONFIRMED);

        if (sellerId.HasValue)
            paymentsQuery = paymentsQuery.Where(p => p.SalesDocument.SellerId == sellerId);
        if (warehouseId.HasValue)
            paymentsQuery = paymentsQuery.Where(p => p.SalesDocument.WarehouseId == warehouseId.Value);
        if (brandId.HasValue && docIdsWithBrandQuery != null)
        {
            paymentsQuery = paymentsQuery.Where(p => docIdsWithBrandQuery.Contains(p.SalesDocumentId));
        }

        var totalCollected = await paymentsQuery.SumAsync(p => p.Amount);
        var totalPending = totalSold - totalCollected;

        // ── 2. Daily trend ──
        var dailyTrend = await brandFilteredSalesQuery
            .GroupBy(sd => sd.Date.AddHours(ColombiaTime.OffsetHours).Date) // día en Colombia (H6)
            .Select(g => new
            {
                date = g.Key,
                totalSold = g.Sum(sd => sd.Total),
                salesCount = g.Count()
            })
            .OrderBy(d => d.date)
            .ToListAsync();

        // Daily collected (separate query to avoid complex join)
        var dailyCollected = await paymentsQuery
            .GroupBy(p => p.PaymentDate.AddHours(ColombiaTime.OffsetHours).Date) // día en Colombia (H6)
            .Select(g => new
            {
                date = g.Key,
                totalCollected = g.Sum(p => p.Amount)
            })
            .ToListAsync();

        var dailyCollectedDict = dailyCollected.ToDictionary(d => d.date, d => d.totalCollected);
        var dailyTrendDict = dailyTrend.ToDictionary(d => d.date);

        // Fill all dates in range (including zeros) — O(1) lookups via dictionaries
        var allDates = new List<object>();
        // H6: los buckets son días CALENDARIO en Colombia (claves de los diccionarios); el
        // rango [from,to) es UTC → se itera sobre los días locales que cubre.
        var primerDia = ColombiaTime.LocalDate(from);
        var ultimoDiaExcl = ColombiaTime.LocalDate(to.AddTicks(-1)).AddDays(1);
        for (var d = primerDia; d < ultimoDiaExcl; d = d.AddDays(1))
        {
            dailyTrendDict.TryGetValue(d, out var sold);
            allDates.Add(new
            {
                date = ColombiaTime.StartOfDayUtc(d), // instante "Z" de la medianoche Colombia: el chart lo muestra en el día correcto
                totalSold = sold?.totalSold ?? 0m,
                totalCollected = dailyCollectedDict.GetValueOrDefault(d, 0m),
                salesCount = sold?.salesCount ?? 0
            });
        }

        // ── 3. By payment method ──
        var byMethodRaw = await paymentsQuery
            .GroupBy(p => p.Method)
            .Select(g => new { method = g.Key, total = g.Sum(p => p.Amount), count = g.Count() })
            .ToListAsync();

        var byPaymentMethod = byMethodRaw
            .Select(m => new
            {
                method = m.method.ToString(),
                label = MethodLabels.GetValueOrDefault(m.method.ToString(), m.method.ToString()),
                total = m.total,
                count = m.count
            })
            .OrderByDescending(m => m.total)
            .ToList();

        // ── 4. By seller ──
        var sellerSalesAgg = await brandFilteredSalesQuery
            .GroupBy(sd => new { sd.SellerId, sd.SellerName })
            .Select(g => new
            {
                sellerId = g.Key.SellerId,
                sellerName = g.Key.SellerName,
                totalSold = g.Sum(sd => sd.Total),
                salesCount = g.Count()
            })
            .OrderByDescending(s => s.totalSold)
            .ToListAsync();

        // Seller targets for current month
        var currentMonth = TodayColombia.Month;
        var currentYear = TodayColombia.Year;
        var sellerTargets = await _db.Set<SellerTarget>()
            .AsNoTracking()
            .Where(st => st.Month == currentMonth && st.Year == currentYear)
            .ToListAsync();

        // Bloque 2 — SellerTarget.SellerId sigue siendo string (legacy = User.Id);
        // SalesDocument.SellerId ahora es Seller.Id (Guid). La reconciliación
        // meta↔venta se resolverá cuando el módulo de Presupuesto migre SellerTarget
        // a Seller.Id. Por ahora se compara por texto (rinde 0 si no coincide).
        var sellerTargetDict = sellerTargets.ToDictionary(st => st.SellerId, st => st.TargetAmount);

        var bySeller = sellerSalesAgg.Select(s =>
        {
            var target = s.sellerId.HasValue
                ? sellerTargetDict.GetValueOrDefault(s.sellerId.Value.ToString(), 0m)
                : 0m;
            return new
            {
                s.sellerId,
                s.sellerName,
                s.totalSold,
                s.salesCount,
                targetAmount = target,
                completionPct = target > 0 ? Math.Round(s.totalSold / target * 100, 1) : 0m
            };
        }).ToList();

        // ── 5. Top 10 products ──
        var topProductsQuery = _db.SalesDocumentLines
            .AsNoTracking()
            .Where(l => !l.IsDeleted)
            .Where(l => l.SalesDocument.Status == SalesDocumentStatus.CONFIRMED)
            .Where(l => l.SalesDocument.Date >= from && l.SalesDocument.Date < to);

        if (sellerId.HasValue)
            topProductsQuery = topProductsQuery.Where(l => l.SalesDocument.SellerId == sellerId);
        if (warehouseId.HasValue)
            topProductsQuery = topProductsQuery.Where(l => l.SalesDocument.WarehouseId == warehouseId.Value);
        if (brandId.HasValue)
            topProductsQuery = topProductsQuery.Where(l => l.Product.BrandId == brandId.Value);

        var topProducts = await topProductsQuery
            .GroupBy(l => new { l.ProductId, l.Product.Name, BrandName = l.Product.Brand!.Name })
            .Select(g => new
            {
                productId = g.Key.ProductId,
                name = g.Key.Name,
                brandName = g.Key.BrandName ?? "",
                unitsSold = g.Sum(l => l.Quantity),
                total = g.Sum(l => l.LineTotal)
            })
            .OrderByDescending(p => p.total)
            .Take(10)
            .ToListAsync();

        // ── 6. Top 10 customers ──
        var topCustomers = await brandFilteredSalesQuery
            .GroupBy(sd => new { sd.CustomerId, sd.Customer.Name })
            .Select(g => new
            {
                customerId = g.Key.CustomerId,
                name = g.Key.Name,
                total = g.Sum(sd => sd.Total),
                salesCount = g.Count()
            })
            .OrderByDescending(c => c.total)
            .Take(10)
            .ToListAsync();

        return Ok(new
        {
            dateFrom = from,           // instante UTC (inicio del rango)
            dateTo = to,               // instante UTC, EXCLUSIVO (inicio del día siguiente en Colombia)
            salesCount,
            totalSold,
            totalCollected,
            totalPending,
            averageTicket,
            dailyTrend = allDates,
            byPaymentMethod,
            bySeller,
            topProducts,
            topCustomers
        });
    }

    /// <summary>Historical profitability analysis using persisted UnitCost snapshots.</summary>
    [HttpGet("profitability")]
    public async Task<IActionResult> Profitability(
        // 2026-09-18 (H6): rango como INSTANTE ISO con "Z" (inicio/fin de día en Colombia
        // calculados por el front); fecha sola "YYYY-MM-DD" se acepta como día en Colombia.
        [FromQuery] string? dateFrom,
        [FromQuery] string? dateTo,
        [FromQuery] Guid? sellerId,
        [FromQuery] Guid? warehouseId,
        [FromQuery] Guid? brandId,
        [FromQuery] Guid? productId)
    {
        var (from, to) = ColombiaTime.ResolveRange(dateFrom, dateTo, TodayColombia.AddDays(-29), TodayColombia); // [from, to) en UTC

        // ── Base query: confirmed sale lines, not deleted ──
        var linesQuery = _db.SalesDocumentLines
            .AsNoTracking()
            .Where(l => !l.IsDeleted)
            .Where(l => l.SalesDocument.Status == SalesDocumentStatus.CONFIRMED)
            .Where(l => l.SalesDocument.Date >= from && l.SalesDocument.Date < to);

        if (sellerId.HasValue)
            linesQuery = linesQuery.Where(l => l.SalesDocument.SellerId == sellerId);
        if (warehouseId.HasValue)
            linesQuery = linesQuery.Where(l => l.SalesDocument.WarehouseId == warehouseId.Value);
        if (brandId.HasValue)
            linesQuery = linesQuery.Where(l => l.Product.BrandId == brandId.Value);
        if (productId.HasValue)
            linesQuery = linesQuery.Where(l => l.ProductId == productId.Value);

        // ── 1. KPI aggregates ──
        var kpis = await linesQuery
            .GroupBy(_ => 1)
            .Select(g => new
            {
                totalRevenue = g.Sum(l => l.LineTotal),
                totalCost = g.Sum(l => l.UnitCost * l.Quantity),
                linesWithCost = g.Count(l => l.UnitCost > 0),
                linesWithoutCost = g.Count(l => l.UnitCost == 0)
            })
            .FirstOrDefaultAsync();

        var totalRevenue = kpis?.totalRevenue ?? 0m;
        var totalCost = kpis?.totalCost ?? 0m;
        var totalGrossProfit = totalRevenue - totalCost;
        var grossMarginPct = totalRevenue > 0 ? Math.Round(totalGrossProfit / totalRevenue * 100, 2) : 0m;

        // ── 2. By brand ──
        var byBrand = await linesQuery
            .GroupBy(l => new { l.Product.BrandId, BrandName = l.Product.Brand!.Name })
            .Select(g => new
            {
                brandId = g.Key.BrandId,
                brandName = g.Key.BrandName ?? "",
                revenue = g.Sum(l => l.LineTotal),
                cost = g.Sum(l => l.UnitCost * l.Quantity)
            })
            .OrderByDescending(b => b.revenue)
            .ToListAsync();

        var byBrandResult = byBrand.Select(b => new
        {
            b.brandId,
            b.brandName,
            b.revenue,
            b.cost,
            grossProfit = b.revenue - b.cost,
            grossMarginPct = b.revenue > 0 ? Math.Round((b.revenue - b.cost) / b.revenue * 100, 2) : 0m
        }).ToList();

        // ── 3. By seller ──
        var bySeller = await linesQuery
            .GroupBy(l => new { l.SalesDocument.SellerId, l.SalesDocument.SellerName })
            .Select(g => new
            {
                sellerId = g.Key.SellerId,
                sellerName = g.Key.SellerName,
                revenue = g.Sum(l => l.LineTotal),
                cost = g.Sum(l => l.UnitCost * l.Quantity)
            })
            .OrderByDescending(s => s.revenue)
            .ToListAsync();

        var bySellerResult = bySeller.Select(s => new
        {
            s.sellerId,
            s.sellerName,
            s.revenue,
            s.cost,
            grossProfit = s.revenue - s.cost,
            grossMarginPct = s.revenue > 0 ? Math.Round((s.revenue - s.cost) / s.revenue * 100, 2) : 0m
        }).ToList();

        // ── 4. Top 10 most profitable products ──
        var productAgg = await linesQuery
            .GroupBy(l => new { l.ProductId, l.Product.Name, BrandName = l.Product.Brand!.Name })
            .Select(g => new
            {
                productId = g.Key.ProductId,
                productName = g.Key.Name,
                brandName = g.Key.BrandName ?? "",
                unitsSold = g.Sum(l => l.Quantity),
                revenue = g.Sum(l => l.LineTotal),
                cost = g.Sum(l => l.UnitCost * l.Quantity)
            })
            .ToListAsync();

        var productRanked = productAgg
            .Select(p => new
            {
                p.productId,
                p.productName,
                p.brandName,
                p.unitsSold,
                p.revenue,
                p.cost,
                grossProfit = p.revenue - p.cost,
                grossMarginPct = p.revenue > 0 ? Math.Round((p.revenue - p.cost) / p.revenue * 100, 2) : 0m
            })
            .OrderByDescending(p => p.grossProfit)
            .ToList();

        var topProfitableProducts = productRanked.Take(10).ToList();
        var bottomProfitableProducts = productRanked.OrderBy(p => p.grossProfit).Take(10).ToList();

        // ── 5. Daily profit trend ──
        var dailyRaw = await linesQuery
            .GroupBy(l => l.SalesDocument.Date.AddHours(ColombiaTime.OffsetHours).Date) // día en Colombia (H6)
            .Select(g => new
            {
                date = g.Key,
                revenue = g.Sum(l => l.LineTotal),
                cost = g.Sum(l => l.UnitCost * l.Quantity)
            })
            .OrderBy(d => d.date)
            .ToListAsync();

        var dailyDict = dailyRaw.ToDictionary(d => d.date);
        var dailyProfitTrend = new List<object>();
        // H6: los buckets son días CALENDARIO en Colombia (claves de los diccionarios); el
        // rango [from,to) es UTC → se itera sobre los días locales que cubre.
        var primerDia = ColombiaTime.LocalDate(from);
        var ultimoDiaExcl = ColombiaTime.LocalDate(to.AddTicks(-1)).AddDays(1);
        for (var d = primerDia; d < ultimoDiaExcl; d = d.AddDays(1))
        {
            dailyDict.TryGetValue(d, out var day);
            var rev = day?.revenue ?? 0m;
            var cst = day?.cost ?? 0m;
            dailyProfitTrend.Add(new
            {
                date = ColombiaTime.StartOfDayUtc(d), // instante "Z" de la medianoche Colombia: el chart lo muestra en el día correcto
                revenue = rev,
                cost = cst,
                grossProfit = rev - cst
            });
        }

        return Ok(new
        {
            dateFrom = from,           // instante UTC (inicio del rango)
            dateTo = to,               // instante UTC, EXCLUSIVO (inicio del día siguiente en Colombia)
            totalRevenue,
            totalCost,
            totalGrossProfit,
            grossMarginPct,
            linesWithCost = kpis?.linesWithCost ?? 0,
            linesWithoutCost = kpis?.linesWithoutCost ?? 0,
            byBrand = byBrandResult,
            bySeller = bySellerResult,
            topProfitableProducts,
            bottomProfitableProducts,
            dailyProfitTrend
        });
    }

    /// <summary>
    /// Inventory valuation KPI. Sep 2026: delega en IInventoryValuationService (el mismo
    /// cálculo del tablero Inventario Valorizado): ítems con cantidad ≠ 0 y precedencia
    /// LastPurchaseCost &gt; StandardCost (antes: solo cantidad &gt; 0 y StandardCost primero).
    /// </summary>
    [HttpGet("inventory-valuation")]
    public async Task<IActionResult> InventoryValuation([FromServices] Nemedi.CRM.Domain.Services.IInventoryValuationService valuation)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var r = await valuation.ComputeAsync(tenantId, new Nemedi.CRM.Domain.Services.ValuationQuery {
            Level = Nemedi.CRM.Domain.Services.ValuationLevel.Brand
        });

        return Ok(new
        {
            totalValue = r.TotalValue,
            totalItems = r.ItemCount,
            itemsWithCost = r.ItemsWithCost,
            itemsWithoutCost = r.ItemsWithoutCost
        });
    }

    /// <summary>Distinct sellers from confirmed sales (for filter dropdown).</summary>
    [HttpGet("sellers")]
    public async Task<IActionResult> Sellers()
    {
        var sellers = await _db.SalesDocuments
            .AsNoTracking()
            .Where(sd => sd.Status == SalesDocumentStatus.CONFIRMED)
            .Select(sd => new { sd.SellerId, sd.SellerName })
            .Distinct()
            .OrderBy(s => s.SellerName)
            .ToListAsync();

        return Ok(sellers.Select(s => new { id = s.SellerId, name = s.SellerName }));
    }
}
