using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Nemedi.CRM.Api.Controllers.Admin;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Nemedi.CRM.Api.Tests.TestSupport;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

/// <summary>
/// 2026-09-18 (auditoría H3 / Bloque 3) — transferencias entre cuentas.
/// Usa SQLite en memoria (proveedor RELACIONAL) a propósito: el bug era que EF
/// no podía ordenar los INSERT de dos AccountMovement que se referenciaban
/// mutuamente por RelatedMovementId ("circular dependency was detected"), y el
/// proveedor InMemory no ejecuta esa ordenación, así que con él el test pasaba
/// con el código roto. Con SQLite el código anterior falla y el nuevo pasa.
/// </summary>
public class AccountTransferTests : IDisposable {
	private const string Tenant = "T-TRANSFER";
	private readonly SqliteConnection _conn;
	private bool _tablesCreated;

	public AccountTransferTests() {
		_conn = new SqliteConnection("DataSource=:memory:");
		_conn.Open();
	}
	public void Dispose() => _conn.Dispose();

	private sealed class FakeEnv : IWebHostEnvironment {
		public string ApplicationName { get; set; } = "Api.Tests";
		public string ContentRootPath { get; set; } = ".";
		public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
		public string EnvironmentName { get; set; } = "Development";
		public string WebRootPath { get; set; } = ".";
		public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
	}

	private ApplicationDbContext CreateContext() {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
			.UseSqlite(_conn)
			.Options;
		var ctx = new ApplicationDbContext(options, new FakeTenantService(Tenant));
		// EnsureCreated no sirve: el modelo tiene un HasDefaultValueSql("NEWID()") de SQL
		// Server. Se crean solo las dos tablas del caso (Accounts + AccountMovements, con
		// su FK autorreferenciada) a partir del script del modelo.
		if (!_tablesCreated) {
			var script = ctx.Database.GenerateCreateScript();
			foreach (var stmt in script.Split(';', StringSplitOptions.RemoveEmptyEntries)) {
				var s = stmt.Trim();
				if (s.Length == 0) continue;
				if (s.Contains("\"Accounts\"") || s.Contains("\"AccountMovements\""))
					// rowversion es de SQL Server: en SQLite se emula con un default + trigger (patrón de la doc de EF)
					ctx.Database.ExecuteSqlRaw(s.Replace("\"RowVersion\" BLOB NOT NULL", "\"RowVersion\" BLOB NOT NULL DEFAULT (randomblob(8))"));
			}
			ctx.Database.ExecuteSqlRaw("CREATE TRIGGER trg_accounts_rowversion AFTER UPDATE ON \"Accounts\" BEGIN UPDATE \"Accounts\" SET \"RowVersion\" = randomblob(8) WHERE rowid = NEW.rowid; END");
			_tablesCreated = true;
		}
		return ctx;
	}

	private static AccountsController Ctl(ApplicationDbContext ctx) {
		var c = new AccountsController(ctx, NullLogger<AccountsController>.Instance, new FakeEnv());
		var identity = new ClaimsIdentity(new[] {
			new Claim("tenant_id", Tenant),
			new Claim(ClaimTypes.Email, "caja@test.local"),
			new Claim(ClaimTypes.GivenName, "Caja"),
			new Claim(ClaimTypes.Surname, "Test"),
			new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
		}, "Test");
		c.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) } };
		return c;
	}

	private static (Account from, Account to) SeedAccounts(ApplicationDbContext ctx, decimal fromBalance = 100_000m) {
		var from = new Account { TenantId = Tenant, Name = "CAJA", AccountType = AccountType.CASH, PaymentMethod = "CASH", InitialBalance = fromBalance, CurrentBalance = fromBalance, CreatedBy = "seed", RowVersion = new byte[8] };
		var to = new Account { TenantId = Tenant, Name = "BANCO", AccountType = AccountType.BANK, PaymentMethod = "BANK_TRANSFER", InitialBalance = 0, CurrentBalance = 0, CreatedBy = "seed", RowVersion = new byte[8] };
		ctx.Accounts.AddRange(from, to);
		ctx.SaveChanges();
		return (from, to);
	}

	[Fact]
	public async Task Transfer_CreaDosMovimientosCruzados_YActualizaSaldos() {
		using var ctx = CreateContext();
		var (from, to) = SeedAccounts(ctx);
		var ctl = Ctl(ctx);

		var res = await ctl.Transfer(new AccountsController.TransferRequest(from.Id, to.Id, 30_000m, "Traslado a banco", "REF-1"));

		var ok = Assert.IsType<OkObjectResult>(res);
		var movs = await ctx.AccountMovements.AsNoTracking().OrderBy(m => m.MovementType).ToListAsync();
		Assert.Equal(2, movs.Count);
		var outM = movs.Single(m => m.MovementType == AccountMovementType.TRANSFER_OUT);
		var inM = movs.Single(m => m.MovementType == AccountMovementType.TRANSFER_IN);
		Assert.Equal(from.Id, outM.AccountId);
		Assert.Equal(to.Id, inM.AccountId);
		Assert.Equal(30_000m, outM.Amount);
		Assert.Equal(30_000m, inM.Amount);
		// Vínculo cruzado persistido (era lo que rompía el INSERT)
		Assert.Equal(inM.Id, outM.RelatedMovementId);
		Assert.Equal(outM.Id, inM.RelatedMovementId);
		// Saldos materializados y BalanceAfter coherentes
		var fromDb = await ctx.Accounts.AsNoTracking().SingleAsync(a => a.Id == from.Id);
		var toDb = await ctx.Accounts.AsNoTracking().SingleAsync(a => a.Id == to.Id);
		Assert.Equal(70_000m, fromDb.CurrentBalance);
		Assert.Equal(30_000m, toDb.CurrentBalance);
		Assert.Equal(70_000m, outM.BalanceAfter);
		Assert.Equal(30_000m, inM.BalanceAfter);
	}

	[Fact]
	public async Task Transfer_Repetida_En60s_EsIdempotente() {
		using var ctx = CreateContext();
		var (from, to) = SeedAccounts(ctx);
		var ctl = Ctl(ctx);

		var first = await ctl.Transfer(new AccountsController.TransferRequest(from.Id, to.Id, 10_000m, "Doble clic"));
		Assert.IsType<OkObjectResult>(first);
		var second = await ctl.Transfer(new AccountsController.TransferRequest(from.Id, to.Id, 10_000m, "Doble clic"));
		var ok = Assert.IsType<OkObjectResult>(second);

		// La segunda no crea movimientos ni mueve saldos: responde duplicate=true
		Assert.Contains("duplicate", System.Text.Json.JsonSerializer.Serialize(ok.Value));
		Assert.Equal(2, await ctx.AccountMovements.CountAsync());
		Assert.Equal(90_000m, (await ctx.Accounts.AsNoTracking().SingleAsync(a => a.Id == from.Id)).CurrentBalance);
		Assert.Equal(10_000m, (await ctx.Accounts.AsNoTracking().SingleAsync(a => a.Id == to.Id)).CurrentBalance);
	}

	[Fact]
	public async Task Transfer_SaldoInsuficiente_MismaCuenta_Inactiva_Rechazan400() {
		using var ctx = CreateContext();
		var (from, to) = SeedAccounts(ctx, fromBalance: 5_000m);
		var ctl = Ctl(ctx);

		Assert.IsType<BadRequestObjectResult>(await ctl.Transfer(new AccountsController.TransferRequest(from.Id, to.Id, 6_000m, "Más que el saldo")));
		Assert.IsType<BadRequestObjectResult>(await ctl.Transfer(new AccountsController.TransferRequest(from.Id, from.Id, 1_000m, "Misma cuenta")));
		to.IsActive = false; ctx.SaveChanges();
		Assert.IsType<BadRequestObjectResult>(await ctl.Transfer(new AccountsController.TransferRequest(from.Id, to.Id, 1_000m, "Destino inactiva")));
		Assert.Equal(0, await ctx.AccountMovements.CountAsync());
	}
}
