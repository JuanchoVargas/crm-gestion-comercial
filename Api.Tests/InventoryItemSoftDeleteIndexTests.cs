using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// Oct 2026 — IX_InventoryItems_SKU contra el borrado lógico. Con una existencia borrada
/// lógicamente, el siguiente movimiento del mismo producto/presentación/bodega no la ve
/// (filtro global) y crea otra (InventoryMovementService.UpdateSingleWarehouseStock); con el
/// índice sin filtro eso era un 500 (SQL Server 2601). SQLite en memoria porque aplica índices
/// únicos parciales, con la tabla generada DESDE EL MODELO de EF: sin el
/// .HasFilter("[IsDeleted] = 0") el primer test falla con «UNIQUE constraint failed».
/// No se llama a CreateMovementAsync: ComputeStockStatus hace SumAsync sobre decimal y EF Core 8
/// no lo traduce en SQLite (NotSupportedException con y sin el arreglo). El script SQL se
/// prueba aparte, en una copia desechable de la BD.
/// </summary>
public class InventoryItemSoftDeleteIndexTests : IDisposable {
	private const string Tenant = "T-IDX";
	private readonly SqliteConnection _conn;

	public InventoryItemSoftDeleteIndexTests() {
		_conn = new SqliteConnection("DataSource=:memory:");
		_conn.Open();
		// Solo se crea InventoryItems: sin sus tablas padre las FK no se pueden comprobar.
		using (var pragma = _conn.CreateCommand()) { pragma.CommandText = "PRAGMA foreign_keys = OFF;"; pragma.ExecuteNonQuery(); }
		using var ctx = Ctx();
		foreach (var stmt in ctx.Database.GenerateCreateScript().Split(';', StringSplitOptions.RemoveEmptyEntries)) {
			var s = stmt.Trim();
			bool esDeLaTabla = s.StartsWith("CREATE TABLE \"InventoryItems\" ", StringComparison.Ordinal)
				|| Regex.IsMatch(s, "^CREATE (UNIQUE )?INDEX \"[^\"]+\" ON \"InventoryItems\" ");
			if (!esDeLaTabla) continue;
			// rowversion es de SQL Server: en SQLite se emula con un default (igual que AccountTransferTests)
			ctx.Database.ExecuteSqlRaw(s.Replace("\"RowVersion\" BLOB NOT NULL", "\"RowVersion\" BLOB NOT NULL DEFAULT (randomblob(8))"));
		}
	}

	public void Dispose() => _conn.Dispose();

	private ApplicationDbContext Ctx() => new(
		new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(_conn).Options, new FakeTenantService(Tenant));

	private static InventoryItem Existencia(Guid wh, Guid prod, Guid pp, decimal cantidad, bool borrada = false) => new() {
		TenantId = Tenant, WarehouseId = wh, ProductId = prod, ProductPresentationId = pp,
		Quantity = cantidad, IsDeleted = borrada, CreatedBy = "test", RowVersion = new byte[8]
	};

	[Fact]
	public async Task Existencia_borrada_logicamente_no_impide_crear_la_nueva_vigente_con_la_misma_clave() {
		Guid wh = Guid.NewGuid(), prod = Guid.NewGuid(), pp = Guid.NewGuid();
		using (var ctx = Ctx()) {
			ctx.InventoryItems.Add(Existencia(wh, prod, pp, 50m, borrada: true));
			await ctx.SaveChangesAsync();
		}
		using (var ctx = Ctx()) {
			// Lo que hace UpdateSingleWarehouseStock (InventoryMovementService): busca la vigente (el
			// filtro global oculta la borrada) y, si no la encuentra, crea una nueva.
			var vigente = await ctx.InventoryItems.FirstOrDefaultAsync(i =>
				i.TenantId == Tenant && i.WarehouseId == wh && i.ProductId == prod && i.ProductPresentationId == pp);
			Assert.Null(vigente);
			ctx.InventoryItems.Add(Existencia(wh, prod, pp, 7m));
			await ctx.SaveChangesAsync(); // sin el arreglo: DbUpdateException «UNIQUE constraint failed: InventoryItems.TenantId, ...»
		}
		using (var ctx = Ctx()) {
			var filas = await ctx.InventoryItems.IgnoreQueryFilters()
				.Where(i => i.ProductPresentationId == pp).OrderBy(i => i.IsDeleted).ToListAsync();
			Assert.Equal(2, filas.Count);
			Assert.False(filas[0].IsDeleted);
			Assert.Equal(7m, filas[0].Quantity);   // la nueva
			Assert.True(filas[1].IsDeleted);
			Assert.Equal(50m, filas[1].Quantity);  // la borrada queda como estaba
		}
	}

	[Fact] // guarda: entre existencias vigentes la clave sigue siendo única (pasa con y sin el arreglo)
	public async Task Dos_existencias_vigentes_con_la_misma_clave_siguen_prohibidas() {
		Guid wh = Guid.NewGuid(), prod = Guid.NewGuid(), pp = Guid.NewGuid();
		using (var ctx = Ctx()) {
			ctx.InventoryItems.Add(Existencia(wh, prod, pp, 1m));
			await ctx.SaveChangesAsync();
		}
		using (var ctx = Ctx()) {
			ctx.InventoryItems.Add(Existencia(wh, prod, pp, 2m));
			await Assert.ThrowsAsync<DbUpdateException>(() => ctx.SaveChangesAsync());
		}
	}
}
