using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.Logging.Abstractions;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Domain.Services;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Infrastructure.Data.Services;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// 2026-10-22 — Incidente PO-2026-000009: recibir una orden con el MISMO producto+presentación en dos
/// líneas reventaba con SqlException 2601 sobre IX_InventoryItems_SKU y la recepción entera fallaba.
/// El servicio buscaba la fila de existencias en la BD por línea: la segunda línea no veía la que la
/// primera acababa de agregar (sin guardar todavía) e insertaba una segunda con la misma clave.
///
/// Se usa SQLite (no InMemory) porque InMemory NO aplica índices únicos y el fallo no se reproduce.
/// El esquema se genera DESDE EL MODELO de EF, así que el índice único es el mismo de producción
/// (sin filtro de IsDeleted, como en la rama de producción).
/// Dos ajustes solo del banco de pruebas: decimal→double (EF Core 8 no traduce SUM sobre decimal en
/// SQLite, y el servicio lo usa) y un default para RowVersion (rowversion es de SQL Server).
/// </summary>
public class InventoryMovementSkuDuplicadoTests : IDisposable {
	private const string Tenant = "T-SKU";
	private static readonly Guid Bodega = Guid.NewGuid();
	private static readonly Guid Producto = Guid.NewGuid();
	private static readonly Guid Presentacion = Guid.NewGuid();

	private readonly SqliteConnection _conn;

	public InventoryMovementSkuDuplicadoTests() {
		_conn = new SqliteConnection("DataSource=:memory:");
		_conn.Open();
		using (var cmd = _conn.CreateCommand()) { cmd.CommandText = "PRAGMA foreign_keys = OFF;"; cmd.ExecuteNonQuery(); }
		using var ctx = Ctx();
		foreach (var stmt in ctx.Database.GenerateCreateScript().Split(';', StringSplitOptions.RemoveEmptyEntries)) {
			var sql = stmt.Trim();
			if (sql.Length == 0) continue;
			// Solo el esquema: los datos semilla del modelo (HasData) no hacen falta y chocan entre sí
			if (sql.StartsWith("INSERT", StringComparison.OrdinalIgnoreCase)) continue;
			// rowversion no existe en SQLite: se le da un default para que el INSERT no viole NOT NULL
			sql = Regex.Replace(sql, "\"RowVersion\" BLOB NOT NULL", "\"RowVersion\" BLOB NOT NULL DEFAULT (randomblob(8))");
			// Defaults de SQL Server que el modelo pasa tal cual: el código siempre asigna estos valores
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

	private static InventoryMovementService Servicio(ApplicationDbContext ctx) =>
		new(ctx, NullLogger<InventoryMovementService>.Instance);

	private static CreateMovementLineCommand Linea(decimal cantidad, decimal? costo = null) => new() {
		ProductId = Producto, ProductPresentationId = Presentacion, Quantity = cantidad, UnitCost = costo,
	};

	private static CreateMovementCommand Movimiento(InventoryMovementType tipo, params CreateMovementLineCommand[] lineas) => new() {
		TenantId = Tenant, WarehouseId = Bodega, Type = tipo, Date = new DateTime(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc),
		UserName = "prueba", Reason = "prueba", Lines = lineas.ToList(),
	};

	/// <summary>Siembra la bodega; opcionalmente una existencia (vigente o borrada lógicamente).</summary>
	private async Task SembrarAsync(decimal? cantidadExistente = null, bool borrada = false) {
		await using var ctx = Ctx();
		ctx.Warehouses.Add(new Warehouse { Id = Bodega, TenantId = Tenant, Code = "PRI", Name = "PRINCIPAL", IsActive = true });
		if (cantidadExistente.HasValue) {
			ctx.InventoryItems.Add(new InventoryItem {
				TenantId = Tenant, WarehouseId = Bodega, ProductId = Producto, ProductPresentationId = Presentacion,
				Quantity = cantidadExistente.Value, IsDeleted = borrada, CreatedBy = "seed", RowVersion = new byte[8],
			});
		}
		await ctx.SaveChangesAsync();
	}

	private async Task<List<InventoryItem>> ExistenciasAsync() {
		await using var ctx = Ctx();
		return await ctx.InventoryItems.IgnoreQueryFilters()
			.Where(i => i.ProductId == Producto && i.ProductPresentationId == Presentacion).ToListAsync();
	}

	[Fact] // Caso del incidente: dos líneas del mismo SKU, primera entrada a esa bodega
	public async Task MismoSkuEnDosLineas_PrimeraEntrada_NoFalla_YSuma() {
		await SembrarAsync();
		await using var ctx = Ctx();

		await Servicio(ctx).CreateMovementAsync(Movimiento(InventoryMovementType.IN, Linea(19), Linea(17)));
		await ctx.SaveChangesAsync(); // sin el arreglo: UNIQUE constraint failed (2601 en SQL Server)

		var filas = await ExistenciasAsync();
		var fila = Assert.Single(filas);
		Assert.Equal(36m, fila.Quantity);
		Assert.False(fila.IsDeleted);
	}

	[Fact] // Fila borrada lógicamente: se restaura, no se inserta otra
	public async Task SkuConFilaBorrada_LaRestauraYSuma() {
		await SembrarAsync(cantidadExistente: 50m, borrada: true);
		await using var ctx = Ctx();

		await Servicio(ctx).CreateMovementAsync(Movimiento(InventoryMovementType.IN, Linea(8)));
		await ctx.SaveChangesAsync();

		var filas = await ExistenciasAsync();
		var fila = Assert.Single(filas);
		Assert.False(fila.IsDeleted);          // restaurada
		Assert.Equal(8m, fila.Quantity);       // arranca en 0 y se le aplica el delta
	}

	[Fact] // El servicio es compartido: una SALIDA sobre una fila borrada se comporta igual
	public async Task SalidaConFilaBorrada_LaRestauraYResta() {
		await SembrarAsync(cantidadExistente: 50m, borrada: true);
		await using var ctx = Ctx();

		await Servicio(ctx).CreateMovementAsync(Movimiento(InventoryMovementType.OUT, Linea(3)));
		await ctx.SaveChangesAsync();

		var filas = await ExistenciasAsync();
		var fila = Assert.Single(filas);
		Assert.False(fila.IsDeleted);
		Assert.Equal(-3m, fila.Quantity);      // la fila borrada arranca en 0; queda en negativo y se avisa
	}

	[Fact] // Mismo SKU en dos líneas con COSTOS DISTINTOS → promedio ponderado por cantidad
	public async Task MismoSkuConCostosDistintos_DejaElPromedioPonderado() {
		await SembrarAsync();
		await using var ctx = Ctx();

		// 19 × 60.000 + 17 × 70.000 = 2.330.000 / 36 = 64.722,22…
		await Servicio(ctx).CreateMovementAsync(
			Movimiento(InventoryMovementType.IN, Linea(19, 60000m), Linea(17, 70000m)));
		await ctx.SaveChangesAsync();

		await using var verif = Ctx();
		var costo = await verif.ProductCosts.IgnoreQueryFilters()
			.SingleAsync(c => c.ProductId == Producto && c.ProductPresentationId == Presentacion && c.IsCurrent);
		var esperado = (19m * 60000m + 17m * 70000m) / 36m;
		Assert.Equal(esperado, costo.LastPurchaseCost!.Value, 2);
		// y no es el de la última línea procesada (lo arbitrario de antes)
		Assert.NotEqual(70000m, costo.LastPurchaseCost!.Value);
	}

	/// <summary>
	/// Con el índice único FILTRADO por IsDeleted = 0 (ApplicationDbContext, oct 2026) pueden coexistir
	/// una fila BORRADA y una VIVA del mismo SKU. La búsqueda debe quedarse SIEMPRE con la viva: si
	/// tomara la borrada y la restaurara, quedarían dos vivas y volvería el error de clave duplicada.
	/// </summary>
	[Fact]
	public async Task ConFilaBorradaYFilaViva_UsaLaVivaYNoRestauraLaBorrada() {
		var idBorrada = Guid.NewGuid();
		await using (var seed = Ctx()) {
			seed.Warehouses.Add(new Warehouse { Id = Bodega, TenantId = Tenant, Code = "PRI", Name = "PRINCIPAL", IsActive = true });
			seed.InventoryItems.Add(new InventoryItem {
				Id = idBorrada, TenantId = Tenant, WarehouseId = Bodega, ProductId = Producto,
				ProductPresentationId = Presentacion, Quantity = 99m, IsDeleted = true, CreatedBy = "seed", RowVersion = new byte[8],
			});
			seed.InventoryItems.Add(new InventoryItem {
				TenantId = Tenant, WarehouseId = Bodega, ProductId = Producto,
				ProductPresentationId = Presentacion, Quantity = 10m, IsDeleted = false, CreatedBy = "seed", RowVersion = new byte[8],
			});
			await seed.SaveChangesAsync();
		}

		await using var ctx = Ctx();
		await Servicio(ctx).CreateMovementAsync(Movimiento(InventoryMovementType.IN, Linea(5)));
		await ctx.SaveChangesAsync();

		var filas = await ExistenciasAsync();
		Assert.Equal(2, filas.Count);                                   // siguen siendo dos: no se creó ninguna
		var viva = Assert.Single(filas.Where(f => !f.IsDeleted));
		Assert.Equal(15m, viva.Quantity);                               // 10 + 5 sobre la VIVA
		var borrada = Assert.Single(filas.Where(f => f.IsDeleted));
		Assert.Equal(idBorrada, borrada.Id);
		Assert.Equal(99m, borrada.Quantity);                            // la borrada quedó intacta
	}

	/// <summary>
	/// Variante determinista del caso anterior: la fila BORRADA ya está rastreada en el contexto (algo la
	/// cargó antes) y la VIVA está en la BD. Si la búsqueda en el contexto no descartara las borradas,
	/// restauraría la borrada y quedarían DOS vivas → vuelve el error de clave duplicada.
	/// </summary>
	[Fact]
	public async Task ConLaBorradaYaRastreadaYUnaVivaEnLaBase_UsaLaViva() {
		var idBorrada = Guid.NewGuid();
		await using (var seed = Ctx()) {
			seed.Warehouses.Add(new Warehouse { Id = Bodega, TenantId = Tenant, Code = "PRI", Name = "PRINCIPAL", IsActive = true });
			seed.InventoryItems.Add(new InventoryItem {
				Id = idBorrada, TenantId = Tenant, WarehouseId = Bodega, ProductId = Producto,
				ProductPresentationId = Presentacion, Quantity = 99m, IsDeleted = true, CreatedBy = "seed", RowVersion = new byte[8],
			});
			seed.InventoryItems.Add(new InventoryItem {
				TenantId = Tenant, WarehouseId = Bodega, ProductId = Producto,
				ProductPresentationId = Presentacion, Quantity = 10m, IsDeleted = false, CreatedBy = "seed", RowVersion = new byte[8],
			});
			await seed.SaveChangesAsync();
		}

		await using var ctx = Ctx();
		// La borrada queda rastreada en el contexto ANTES del movimiento
		var rastreada = await ctx.InventoryItems.IgnoreQueryFilters().SingleAsync(i => i.Id == idBorrada);
		Assert.True(rastreada.IsDeleted);

		await Servicio(ctx).CreateMovementAsync(Movimiento(InventoryMovementType.IN, Linea(5)));
		await ctx.SaveChangesAsync();

		var filas = await ExistenciasAsync();
		var viva = Assert.Single(filas.Where(f => !f.IsDeleted));
		Assert.Equal(15m, viva.Quantity);                 // 10 + 5 sobre la viva de la BD
		Assert.NotEqual(idBorrada, viva.Id);
		var borrada = Assert.Single(filas.Where(f => f.IsDeleted));
		Assert.Equal(99m, borrada.Quantity);              // la borrada, intacta
	}

	// DecimalComoDouble vive en TestSupport: lo comparten los bancos que corren sobre SQLite.
}
