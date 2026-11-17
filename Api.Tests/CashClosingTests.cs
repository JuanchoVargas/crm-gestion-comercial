using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Nemedi.CRM.Api.Controllers.Admin;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Infrastructure.Data.Services;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>2026-09-18 (auditoría H2 + H5 / Bloque 5): pago sin cuenta activa se rechaza; el cierre lee caja e informa inconsistencias.</summary>
public class CashClosingTests {
	private const string Tenant = "T-CIERRE";

	private sealed class FakeEnv : IWebHostEnvironment {
		public string ApplicationName { get; set; } = "Api.Tests";
		public string ContentRootPath { get; set; } = ".";
		public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
		public string EnvironmentName { get; set; } = "Development";
		public string WebRootPath { get; set; } = ".";
		public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
	}

	private static ApplicationDbContext Ctx() =>
		new(new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning)).Options, new FakeTenantService(Tenant));

	private static T WithUser<T>(T c) where T : ControllerBase {
		var id = new ClaimsIdentity(new[] { new Claim("tenant_id", Tenant), new Claim(ClaimTypes.Email, "caja@test.local"), new Claim(ClaimTypes.GivenName, "Caja"), new Claim(ClaimTypes.Surname, "Test"), new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()) }, "Test");
		c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(id) } };
		return c;
	}
	private static SalesDocumentsController Sales(ApplicationDbContext ctx) => WithUser(new SalesDocumentsController(ctx,
		new InventoryMovementService(ctx, NullLogger<InventoryMovementService>.Instance), NullLogger<SalesDocumentsController>.Instance, new FakeEnv(),
		new CostResolutionService(ctx), new PriceResolutionService(ctx, new CostResolutionService(ctx))));
	private static CashClosingController Cierre(ApplicationDbContext ctx) => WithUser(new CashClosingController(ctx));

	private static SalesDocument VentaConfirmada(ApplicationDbContext ctx, decimal total, DateTime? date = null) {
		var sd = new SalesDocument { TenantId = Tenant, DocNumber = $"SAL-T-{Guid.NewGuid().ToString("N")[..6]}", CustomerId = Guid.NewGuid(), WarehouseId = Guid.NewGuid(),
			SellerId = Guid.NewGuid(), SellerName = "Vendedor", Status = SalesDocumentStatus.CONFIRMED, Date = date ?? DateTime.UtcNow, Subtotal = total, Total = total, CreatedBy = "t" };
		ctx.SalesDocuments.Add(sd); ctx.SaveChanges(); return sd;
	}
	private static Account Cuenta(ApplicationDbContext ctx, string method, bool active = true) {
		var a = new Account { TenantId = Tenant, Name = $"CTA {method}", AccountType = AccountType.CASH, PaymentMethod = method, IsActive = active, IsDefaultForPaymentMethod = true, CreatedBy = "t", RowVersion = new byte[8] };
		ctx.Accounts.Add(a); ctx.SaveChanges(); return a;
	}

	[Fact]
	public async Task Pago_SinCuentaActivaParaElMetodo_SeRechaza400_YNoDejaPagoHuerfano() {
		using var ctx = Ctx();
		var venta = VentaConfirmada(ctx, 50_000m);
		Cuenta(ctx, "NEQUI", active: false); // existe pero inactiva
		var res = await Sales(ctx).CreatePayment(venta.Id, new SalesDocumentsController.CreatePaymentRequest(DateTime.UtcNow, 50_000m, "NEQUI", null, null));
		var bad = Assert.IsType<BadRequestObjectResult>(res);
		Assert.Contains("no tiene una cuenta activa", System.Text.Json.JsonSerializer.Serialize(bad.Value));
		Assert.Equal(0, await ctx.SalesPayments.CountAsync());
		Assert.Equal(PaymentStatus.PENDING, (await ctx.SalesDocuments.SingleAsync()).PaymentStatus);
	}

	[Fact]
	public async Task Pago_ConCuentaActiva_CreaMovimiento_YElCierreCuadra() {
		using var ctx = Ctx();
		var venta = VentaConfirmada(ctx, 50_000m);
		var caja = Cuenta(ctx, "CASH");
		var res = await Sales(ctx).CreatePayment(venta.Id, new SalesDocumentsController.CreatePaymentRequest(DateTime.UtcNow, 50_000m, "CASH", null, null));
		Assert.IsAssignableFrom<ObjectResult>(res); Assert.Equal(201, ((ObjectResult)res).StatusCode);
		Assert.Equal(1, await ctx.AccountMovements.CountAsync(m => m.AccountId == caja.Id && m.MovementType == AccountMovementType.INCOME));

		var ok = Assert.IsType<OkObjectResult>(await Cierre(ctx).Summary(null, null, null, null));
		var r = Assert.IsType<CashClosingController.CashClosingSummaryResponse>(ok.Value);
		Assert.Equal(50_000m, r.TotalSold);
		Assert.Equal(50_000m, r.TotalCollected);
		Assert.Equal(50_000m, r.CajaIngresosPorVentas);
		Assert.Equal(0m, r.CajaDiferenciaRecaudo);
		Assert.Equal(0m, r.TotalPending);
		Assert.Equal(0, r.Inconsistencias.Total);
		Assert.Contains(r.Caja, c => c.AccountId == caja.Id && c.Ingresos == 50_000m);
	}

	[Fact]
	public async Task Cierre_ReportaPagoHuerfano_YSaldoDescuadrado_YPendienteDeLasVentasDelPeriodo() {
		using var ctx = Ctx();
		var caja = Cuenta(ctx, "CASH");
		// Venta de HOY con un pago huérfano (sin AccountMovement) — el caso de SAL-2026-000004 en prod
		var hoy = VentaConfirmada(ctx, 80_000m);
		ctx.SalesPayments.Add(new SalesPayment { TenantId = Tenant, SalesDocumentId = hoy.Id, PaymentDate = DateTime.UtcNow, Amount = 30_000m, Method = PaymentMethod.CASH, CreatedBy = "t" });
		// Venta de hace 10 días, pagada HOY: entra al recaudo del período pero NO al pendiente del período
		var vieja = VentaConfirmada(ctx, 20_000m, DateTime.UtcNow.AddDays(-10));
		ctx.SalesPayments.Add(new SalesPayment { TenantId = Tenant, SalesDocumentId = vieja.Id, PaymentDate = DateTime.UtcNow, Amount = 20_000m, Method = PaymentMethod.CASH, CreatedBy = "t" });
		// Saldo materializado manipulado (como dejó la limpieza de agosto en prod)
		caja.CurrentBalance = 999m; ctx.SaveChanges();

		var ok = Assert.IsType<OkObjectResult>(await Cierre(ctx).Summary(null, null, null, null));
		var r = Assert.IsType<CashClosingController.CashClosingSummaryResponse>(ok.Value);
		Assert.Equal(80_000m, r.TotalSold);                 // solo la venta de hoy
		Assert.Equal(50_000m, r.TotalCollected);            // los dos pagos de hoy
		Assert.Equal(30_000m, r.CollectedForPeriodSales);   // solo lo abonado a la venta de hoy
		Assert.Equal(50_000m, r.TotalPending);              // 80.000 − 30.000 (antes: 80.000 − 50.000 = 30.000, población mezclada)
		Assert.Equal(0m, r.CajaIngresosPorVentas);
		Assert.Equal(50_000m, r.CajaDiferenciaRecaudo);      // recaudo sin respaldo en caja
		Assert.Equal(2, r.Inconsistencias.PagosSinMovimiento.Count);
		Assert.Single(r.Inconsistencias.SaldosDescuadrados);
		Assert.Equal(999m, r.Inconsistencias.SaldosDescuadrados[0].Diferencia); // 999 materializado vs 0 calculado
		Assert.Equal(3, r.Inconsistencias.Total);
	}
	[Fact]
	public async Task Cierre_PagoAnuladoSinMovimiento_NoEsRecaudoNiInconsistencia() {
		// Caso real prod 2026-09-24: SAL-2026-000004 se anuló (VoidSale) y su pago huérfano quedó IsDeleted=1
		// sin EXPENSE compensatorio (nunca hubo INCOME). El cierre NO debe contarlo ni listarlo.
		// Regresión: pasa también SIN los Where(!IsDeleted) del controlador — el filtro global de
		// SalesPayment (ApplicationDbContext) ya lo garantiza. Se conserva para que nadie lo quite.
		using var ctx = Ctx();
		var caja = Cuenta(ctx, "CASH");
		var venta = VentaConfirmada(ctx, 480_000m);
		ctx.SalesPayments.Add(new SalesPayment { TenantId = Tenant, SalesDocumentId = venta.Id, PaymentDate = DateTime.UtcNow, Amount = 480_000m, Method = PaymentMethod.CASH, CreatedBy = "t", IsDeleted = true });
		venta.Status = SalesDocumentStatus.VOIDED; ctx.SaveChanges();
		// y una venta viva pagada de verdad, para que el período no esté vacío
		var viva = VentaConfirmada(ctx, 10_000m);
		await Sales(ctx).CreatePayment(viva.Id, new SalesDocumentsController.CreatePaymentRequest(DateTime.UtcNow, 10_000m, "CASH", null, null));

		var r = Assert.IsType<CashClosingController.CashClosingSummaryResponse>(Assert.IsType<OkObjectResult>(await Cierre(ctx).Summary(null, null, null, null)).Value);
		Assert.Equal(10_000m, r.TotalSold);
		Assert.Equal(10_000m, r.TotalCollected);
		Assert.Equal(0m, r.CajaDiferenciaRecaudo);
		Assert.Empty(r.Inconsistencias.PagosSinMovimiento);
		Assert.Equal(0, r.Inconsistencias.Total);
	}
}
