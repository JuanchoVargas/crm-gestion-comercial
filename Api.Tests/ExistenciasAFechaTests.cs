using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using DevExtreme.AspNet.Data;
using DevExtreme.AspNet.Data.ResponseModel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using Nemedi.CRM.Api.Controllers.Admin;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Infrastructure.Data.Services;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// R14 (oct 2026) — Existencias a una FECHA DE CORTE.
///
/// El saldo histórico se reconstruye sumando el libro de movimientos hacia adelante, con la
/// MISMA regla de signos que usa el servicio que lleva el stock vivo (<c>StockDelta</c>).
/// Estas pruebas cubren las tres cosas que pueden salir mal:
///   1. que el saldo a una fecha no sea el que dice el libro (incluido el caso de ADJUST con
///      cantidad negativa, que es como el import registra las bajas);
///   2. que una fila SIN movimientos antes del corte se muestre como 0 en vez de "sin registro"
///      — sin esa distinción, casi todo el catálogo parecería en cero para fechas anteriores a
///      su carga inicial y el reporte se vería roto;
///   3. que se acepten fechas anteriores al primer movimiento, para las que no hay respuesta.
///
/// Se usa SQLite y no InMemory a propósito: la consulta se traduce a SQL de verdad (agregados
/// condicionales y un IN sobre el enum convertido a texto). Con InMemory todo "funciona" en
/// memoria y no se probaría la traducción, que es justo donde esto se puede romper.
/// </summary>
public class ExistenciasAFechaTests : IDisposable {
	private const string Tenant = "T-ASOF";
	private static readonly Guid Bodega = Guid.NewGuid();
	private static readonly Guid BodegaDos = Guid.NewGuid();
	private static readonly Guid Marca = Guid.NewGuid();
	private static readonly Guid Unidad = Guid.NewGuid();

	private readonly SqliteConnection _conn;

	public ExistenciasAFechaTests() {
		_conn = new SqliteConnection("DataSource=:memory:");
		_conn.Open();
		using (var cmd = _conn.CreateCommand()) { cmd.CommandText = "PRAGMA foreign_keys = OFF;"; cmd.ExecuteNonQuery(); }
		using var ctx = Ctx();
		foreach (var stmt in ctx.Database.GenerateCreateScript().Split(';', StringSplitOptions.RemoveEmptyEntries)) {
			var sql = stmt.Trim();
			if (sql.Length == 0) continue;
			if (sql.StartsWith("INSERT", StringComparison.OrdinalIgnoreCase)) continue;
			sql = Regex.Replace(sql, "\"RowVersion\" BLOB NOT NULL", "\"RowVersion\" BLOB NOT NULL DEFAULT (randomblob(8))");
			sql = Regex.Replace(sql, @"DEFAULT\s*\(?\s*NEWID\(\)\s*\)?", "", RegexOptions.IgnoreCase);
			sql = Regex.Replace(sql, @"DEFAULT\s*\(?\s*(GETUTCDATE|SYSUTCDATETIME|GETDATE)\(\)\s*\)?",
				"DEFAULT CURRENT_TIMESTAMP", RegexOptions.IgnoreCase);
			ctx.Database.ExecuteSqlRaw(sql);
		}
	}

	public void Dispose() => _conn.Dispose();

	private ApplicationDbContext Ctx() => new(
		new DbContextOptionsBuilder<ApplicationDbContext>()
			.UseSqlite(_conn)
			.ReplaceService<IModelCustomizer, DecimalComoDouble>()
			.Options,
		new FakeTenantService(Tenant));

	private InventoryMovementsController Controlador(ApplicationDbContext ctx) {
		var c = new InventoryMovementsController(
			ctx,
			new InventoryMovementService(ctx, NullLogger<InventoryMovementService>.Instance),
			null!, // ICostResolutionService: la consulta a una fecha no registra costos
			NullLogger<InventoryMovementsController>.Instance,
			null!); // IWebHostEnvironment: solo lo usan los endpoints de diagnóstico
		var usuario = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("tenant_id", Tenant) }, "prueba"));
		c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = usuario } };
		return c;
	}

	// ── Siembra ──

	/// <summary>Un producto con su presentación; devuelve (productoId, presentacionId).</summary>
	private async Task<(Guid Producto, Guid Presentacion)> SembrarProductoAsync(string codigo, string nombre) {
		var producto = Guid.NewGuid();
		var presentacionMarca = Guid.NewGuid();
		var presentacion = Guid.NewGuid();
		await using var ctx = Ctx();
		ctx.Products.Add(new Product { Id = producto, TenantId = Tenant, Code = codigo, Name = nombre, BrandId = Marca, CreatedBy = "seed" });
		// PresentationId distinto por producto: BrandPresentations es única por
		// (TenantId, BrandId, PresentationId, Content) y si no todas chocarían entre sí.
		ctx.BrandPresentations.Add(new BrandPresentation {
			Id = presentacionMarca, TenantId = Tenant, BrandId = Marca, PresentationId = Guid.NewGuid(),
			DisplayName = $"GALÓN {codigo}", UnitOfMeasureId = Unidad, Content = 1, CreatedBy = "seed",
		});
		ctx.ProductPresentations.Add(new ProductPresentation {
			Id = presentacion, TenantId = Tenant, ProductId = producto, BrandPresentationId = presentacionMarca, CreatedBy = "seed",
		});
		await ctx.SaveChangesAsync();
		return (producto, presentacion);
	}

	private async Task SembrarMaestrosAsync() {
		await using var ctx = Ctx();
		ctx.Warehouses.Add(new Warehouse { Id = Bodega, TenantId = Tenant, Code = "PRI", Name = "PRINCIPAL", IsActive = true, CreatedBy = "seed" });
		ctx.Warehouses.Add(new Warehouse { Id = BodegaDos, TenantId = Tenant, Code = "SEC", Name = "SECUNDARIA", IsActive = true, CreatedBy = "seed" });
		ctx.Brands.Add(new Brand { Id = Marca, TenantId = Tenant, Name = "PRUEBA", CreatedBy = "seed" });
		ctx.UnitOfMeasures.Add(new UnitOfMeasure { Id = Unidad, TenantId = Tenant, Abbreviation = "UN", Name = "UNIDAD", CreatedBy = "seed" });
		await ctx.SaveChangesAsync();
	}

	/// <summary>Registra un movimiento por el servicio real (así el stock vivo también se actualiza).</summary>
	private async Task MoverAsync(InventoryMovementType tipo, DateTime fechaUtc, Guid producto, Guid presentacion,
		decimal cantidad, Guid? bodega = null, Guid? bodegaDestino = null) {
		await using var ctx = Ctx();
		var svc = new InventoryMovementService(ctx, NullLogger<InventoryMovementService>.Instance);
		await svc.CreateMovementAsync(new CreateMovementCommand {
			TenantId = Tenant, UserName = "prueba", Date = fechaUtc, Type = tipo,
			WarehouseId = bodega ?? Bodega, WarehouseToId = bodegaDestino,
			Reason = "prueba", SkipCostUpdate = true,
			Lines = new List<CreateMovementLineCommand> {
				new() { ProductId = producto, ProductPresentationId = presentacion, Quantity = cantidad },
			},
		});
		await ctx.SaveChangesAsync();
	}

	private async Task<List<StockAsOfDto>> AFechaAsync(string fecha) {
		await using var ctx = Ctx();
		var r = await Controlador(ctx).GetStockAsOfDx(new DataSourceLoadOptionsBase(), date: fecha);
		var ok = Assert.IsType<OkObjectResult>(r.Result);
		var carga = Assert.IsType<LoadResult>(ok.Value);
		return carga.data.Cast<StockAsOfDto>().ToList();
	}

	private async Task<string> ErrorAFechaAsync(string? fecha) {
		await using var ctx = Ctx();
		var r = await Controlador(ctx).GetStockAsOfDx(new DataSourceLoadOptionsBase(), date: fecha);
		var malo = Assert.IsType<BadRequestObjectResult>(r.Result);
		return malo.Value!.GetType().GetProperty("error")!.GetValue(malo.Value)!.ToString()!;
	}

	// Fechas: el corte es fin del día en Colombia (UTC-5), así que un movimiento de las 12:00 UTC
	// del día D cae dentro del corte "D" y fuera del corte "D-1".
	private static DateTime Dia(int mes, int dia) => new(2026, mes, dia, 12, 0, 0, DateTimeKind.Utc);

	// ── Pruebas ──

	[Fact] // El saldo a una fecha es el del libro a esa fecha, no el de hoy
	public async Task SaldoALaFecha_SumaSoloLoAnteriorAlCorte() {
		await SembrarMaestrosAsync();
		var (p, pres) = await SembrarProductoAsync("P-001", "Producto uno");
		await MoverAsync(InventoryMovementType.IN, Dia(9, 1), p, pres, 100);
		await MoverAsync(InventoryMovementType.OUT, Dia(9, 10), p, pres, 30);
		await MoverAsync(InventoryMovementType.IN, Dia(10, 5), p, pres, 50);

		Assert.Equal(100m, (await AFechaAsync("2026-09-01")).Single().Quantity);
		Assert.Equal(100m, (await AFechaAsync("2026-09-09")).Single().Quantity);  // antes de la salida
		Assert.Equal(70m, (await AFechaAsync("2026-09-10")).Single().Quantity);   // ya con la salida
		Assert.Equal(70m, (await AFechaAsync("2026-10-04")).Single().Quantity);
		Assert.Equal(120m, (await AFechaAsync("2026-10-05")).Single().Quantity);

		// Y el cálculo sin recortar coincide con el stock vivo: si esto falla, el histórico
		// y las existencias de hoy se habrían desviado.
		var hoy = (await AFechaAsync("2026-12-31")).Single();
		Assert.Equal(hoy.CurrentQuantity, hoy.Quantity);
	}

	[Fact] // El import registra las bajas como ADJUST con cantidad NEGATIVA
	public async Task AjusteNegativo_Resta() {
		await SembrarMaestrosAsync();
		var (p, pres) = await SembrarProductoAsync("P-002", "Producto dos");
		await MoverAsync(InventoryMovementType.IN, Dia(9, 1), p, pres, 40);
		await MoverAsync(InventoryMovementType.ADJUST, Dia(9, 15), p, pres, -15);

		Assert.Equal(40m, (await AFechaAsync("2026-09-14")).Single().Quantity);
		Assert.Equal(25m, (await AFechaAsync("2026-09-15")).Single().Quantity);
		var hoy = (await AFechaAsync("2026-12-31")).Single();
		Assert.Equal(hoy.CurrentQuantity, hoy.Quantity);
	}

	[Fact] // Una transferencia mueve las dos bodegas con una sola línea
	public async Task Transferencia_RestaEnOrigenYSumaEnDestino() {
		await SembrarMaestrosAsync();
		var (p, pres) = await SembrarProductoAsync("P-003", "Producto tres");
		await MoverAsync(InventoryMovementType.IN, Dia(9, 1), p, pres, 60);
		await MoverAsync(InventoryMovementType.TRANSFER, Dia(9, 20), p, pres, 25, bodega: Bodega, bodegaDestino: BodegaDos);

		var antes = await AFechaAsync("2026-09-19");
		Assert.Equal(60m, antes.Single(f => f.WarehouseId == Bodega).Quantity);
		Assert.DoesNotContain(antes, f => f.WarehouseId == BodegaDos && !f.SinRegistro);

		var despues = await AFechaAsync("2026-09-20");
		Assert.Equal(35m, despues.Single(f => f.WarehouseId == Bodega).Quantity);
		Assert.Equal(25m, despues.Single(f => f.WarehouseId == BodegaDos).Quantity);
	}

	[Fact] // EL CASO QUE PIDIÓ JD: primer movimiento posterior al corte → "sin registro", no 0
	public async Task PrimerMovimientoPosteriorAlCorte_EsSinRegistro_NoCero() {
		await SembrarMaestrosAsync();
		var (viejo, presViejo) = await SembrarProductoAsync("P-004", "Cargado en septiembre");
		var (nuevo, presNuevo) = await SembrarProductoAsync("P-005", "Cargado en octubre");
		await MoverAsync(InventoryMovementType.IN, Dia(9, 1), viejo, presViejo, 10);
		await MoverAsync(InventoryMovementType.IN, Dia(10, 14), nuevo, presNuevo, 7);

		var alCorte = await AFechaAsync("2026-09-30");

		var filaVieja = alCorte.Single(f => f.ProductId == viejo);
		Assert.False(filaVieja.SinRegistro);
		Assert.Equal(10m, filaVieja.Quantity);

		var filaNueva = alCorte.Single(f => f.ProductId == nuevo);
		Assert.True(filaNueva.SinRegistro);                                  // no estaba en el libro
		Assert.Equal(Dia(10, 14), filaNueva.FirstMovementDate);              // "cargado el 14/10/2026"
		Assert.Equal(0m, filaNueva.Quantity);                                // el 0 no se muestra: manda SinRegistro

		// Y después de su carga ya no es "sin registro"
		var despues = (await AFechaAsync("2026-10-14")).Single(f => f.ProductId == nuevo);
		Assert.False(despues.SinRegistro);
		Assert.Equal(7m, despues.Quantity);
	}

	[Fact] // Un cero DE VERDAD (tuvo movimientos y quedó en cero) no es "sin registro"
	public async Task SaldoCeroConMovimientos_NoEsSinRegistro() {
		await SembrarMaestrosAsync();
		var (p, pres) = await SembrarProductoAsync("P-006", "Entró y salió todo");
		await MoverAsync(InventoryMovementType.IN, Dia(9, 1), p, pres, 12);
		await MoverAsync(InventoryMovementType.OUT, Dia(9, 2), p, pres, 12);

		var fila = (await AFechaAsync("2026-09-30")).Single();
		Assert.False(fila.SinRegistro);   // sí hay libro: el cero es real
		Assert.Equal(0m, fila.Quantity);
	}

	[Fact] // Antes del primer movimiento no hay respuesta posible: se bloquea con el motivo
	public async Task FechaAnteriorAlPrimerMovimiento_SeBloquea() {
		await SembrarMaestrosAsync();
		var (p, pres) = await SembrarProductoAsync("P-007", "Producto siete");
		await MoverAsync(InventoryMovementType.IN, Dia(9, 1), p, pres, 5);

		var error = await ErrorAFechaAsync("2026-08-31");
		Assert.Contains("01/09/2026", error);
		Assert.Contains("libro", error, StringComparison.OrdinalIgnoreCase);

		// El propio día del primer movimiento sí se puede consultar
		Assert.Equal(5m, (await AFechaAsync("2026-09-01")).Single().Quantity);
	}

	[Fact] // Sin fecha, con fecha inválida o sin libro: mensajes claros, nunca una lista en cero
	public async Task SinFecha_FechaInvalida_OSinLibro_Avisan() {
		await SembrarMaestrosAsync();
		await SembrarProductoAsync("P-008", "Producto ocho");

		Assert.Contains("fecha de corte", await ErrorAFechaAsync(null));
		Assert.Contains("no hay movimientos", await ErrorAFechaAsync("2026-09-30"));   // todavía sin libro

		var (p, pres) = await SembrarProductoAsync("P-009", "Producto nueve");
		await MoverAsync(InventoryMovementType.IN, Dia(9, 1), p, pres, 1);
		Assert.Contains("AAAA-MM-DD", await ErrorAFechaAsync("30 de septiembre"));
	}
}
