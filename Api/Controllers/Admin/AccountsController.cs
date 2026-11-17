using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using DevExtreme.AspNet.Data;
using DevExtreme.AspNet.Data.ResponseModel;

using Nemedi.CRM.Api.Infrastructure;

namespace Nemedi.CRM.Api.Controllers.Admin;

[Authorize(Roles = "SuperAdmin,Admin")]
[ApiController]
[Route("api/v1/admin/accounts")]
public class AccountsController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly ILogger<AccountsController> _logger;
    private readonly IWebHostEnvironment _env;

    public AccountsController(ApplicationDbContext db, ILogger<AccountsController> logger, IWebHostEnvironment env)
    {
        _db = db;
        _logger = logger;
        _env = env;
    }

    // ── DTOs ──

    public record UpsertAccountRequest(
        string Name,
        AccountType AccountType,
        string? PaymentMethod = null,
        bool IsDefaultForPaymentMethod = false,
        string Currency = "COP",
        decimal InitialBalance = 0,
        bool IsActive = true
    );

    public record TransferRequest(
        Guid FromAccountId,
        Guid ToAccountId,
        decimal Amount,
        string Description,
        string? Reference = null,
        DateTime? MovementDate = null
    );

    // ── Endpoints ──

    /// <summary>DevExtreme DataGrid loader.</summary>
    [HttpPost("dx")]
    public async Task<IActionResult> Dx([FromBody] DataSourceLoadOptionsBase loadOptions,
        [FromQuery] string? dateFrom = null, [FromQuery] string? dateTo = null)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        // 4B (H6): rango opcional = cuentas con algún movimiento en el periodo (instante "Z" o fecha sola = día Colombia)
        var fromUtc = ColombiaTime.ParseRangeBound(dateFrom, isUpperBound: false);
        var toUtc = ColombiaTime.ParseRangeBound(dateTo, isUpperBound: true);
        var baseQuery = _db.Accounts.Where(a => a.TenantId == tenantId).AsNoTracking();
        if (fromUtc.HasValue || toUtc.HasValue)
            baseQuery = baseQuery.Where(a => a.Movements.Any(m => !m.IsDeleted
                && (!fromUtc.HasValue || m.MovementDate >= fromUtc.Value)
                && (!toUtc.HasValue || m.MovementDate < toUtc.Value)));

        var query = baseQuery
            .Select(a => new
            {
                id = a.Id,
                name = a.Name,
                accountType = a.AccountType,
                paymentMethod = a.PaymentMethod,
                isDefaultForPaymentMethod = a.IsDefaultForPaymentMethod,
                currency = a.Currency,
                initialBalance = a.InitialBalance,
                currentBalance = a.CurrentBalance,
                isActive = a.IsActive,
                createdAt = a.CreatedAt,
                createdBy = a.CreatedBy,
                updatedAt = a.UpdatedAt,
                lastMovementDate = a.Movements
                    .Where(m => !m.IsDeleted)
                    .OrderByDescending(m => m.MovementDate)
                    .Select(m => (DateTime?)m.MovementDate)
                    .FirstOrDefault()
            });

        loadOptions.RequireTotalCount = true;
        var result = await DataSourceLoader.LoadAsync(query, loadOptions);
        return Ok(result);
    }

    /// <summary>List all accounts (simple, for dropdowns).</summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool? activeOnly = null)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var query = _db.Accounts.Where(a => a.TenantId == tenantId);

        if (activeOnly == true)
            query = query.Where(a => a.IsActive);

        var accounts = await query.AsNoTracking()
            .OrderBy(a => a.Name)
            .Select(a => new
            {
                id = a.Id,
                name = a.Name,
                accountType = a.AccountType,
                paymentMethod = a.PaymentMethod,
                currentBalance = a.CurrentBalance,
                isActive = a.IsActive
            })
            .ToListAsync();

        return Ok(accounts);
    }

    /// <summary>Get account by ID.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var account = await _db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (account == null)
            return NotFound(new { error = "Cuenta no encontrada." });

        return Ok(new
        {
            id = account.Id,
            name = account.Name,
            accountType = account.AccountType,
            paymentMethod = account.PaymentMethod,
            isDefaultForPaymentMethod = account.IsDefaultForPaymentMethod,
            currency = account.Currency,
            initialBalance = account.InitialBalance,
            currentBalance = account.CurrentBalance,
            isActive = account.IsActive,
            createdAt = account.CreatedAt,
            createdBy = account.CreatedBy,
            updatedAt = account.UpdatedAt,
            updatedBy = account.UpdatedBy
        });
    }

    /// <summary>Create new account.</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] UpsertAccountRequest req)
    {
        if (req is null)
            return BadRequest(new { error = "Body requerido." });

        if (string.IsNullOrWhiteSpace(req.Name))
            return BadRequest(new { error = "El nombre es requerido." });

        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(tenantId))
            return Unauthorized(new { error = "Tenant no encontrado en el token." });

        var userName = GetUserName();
        var paymentMethod = string.IsNullOrWhiteSpace(req.PaymentMethod) ? null : req.PaymentMethod.Trim();

        // Enforce uniqueness: only one default per PaymentMethod per tenant
        if (req.IsDefaultForPaymentMethod && paymentMethod != null)
        {
            var existing = await _db.Accounts.AnyAsync(a =>
                a.TenantId == tenantId
                && a.PaymentMethod == paymentMethod
                && a.IsDefaultForPaymentMethod);
            if (existing)
                return BadRequest(new { error = $"Ya existe una cuenta predeterminada para el método de pago '{paymentMethod}'." });
        }

        var account = new Account
        {
            TenantId = tenantId,
            Name = req.Name.Trim(),
            AccountType = req.AccountType,
            PaymentMethod = paymentMethod,
            IsDefaultForPaymentMethod = req.IsDefaultForPaymentMethod && paymentMethod != null,
            Currency = string.IsNullOrWhiteSpace(req.Currency) ? "COP" : req.Currency.Trim().ToUpperInvariant(),
            InitialBalance = req.InitialBalance,
            CurrentBalance = req.InitialBalance,
            IsActive = req.IsActive,
            CreatedBy = userName
        };

        _db.Accounts.Add(account);
        await _db.SaveChangesAsync();

        return CreatedAtAction(nameof(GetById), new { id = account.Id }, new
        {
            id = account.Id,
            name = account.Name,
            currentBalance = account.CurrentBalance
        });
    }

    /// <summary>Update account.</summary>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpsertAccountRequest req)
    {
        var account = await _db.Accounts.FirstOrDefaultAsync(a => a.Id == id);
        if (account == null)
            return NotFound(new { error = "Cuenta no encontrada." });

        if (string.IsNullOrWhiteSpace(req.Name))
            return BadRequest(new { error = "El nombre es requerido." });

        var paymentMethod = string.IsNullOrWhiteSpace(req.PaymentMethod) ? null : req.PaymentMethod.Trim();

        // Enforce uniqueness: only one default per PaymentMethod per tenant
        if (req.IsDefaultForPaymentMethod && paymentMethod != null)
        {
            var existing = await _db.Accounts.AnyAsync(a =>
                a.TenantId == account.TenantId
                && a.PaymentMethod == paymentMethod
                && a.IsDefaultForPaymentMethod
                && a.Id != id);
            if (existing)
                return BadRequest(new { error = $"Ya existe otra cuenta predeterminada para el método de pago '{paymentMethod}'." });
        }

        account.Name = req.Name.Trim();
        account.AccountType = req.AccountType;
        account.PaymentMethod = paymentMethod;
        account.IsDefaultForPaymentMethod = req.IsDefaultForPaymentMethod && paymentMethod != null;
        account.Currency = string.IsNullOrWhiteSpace(req.Currency) ? "COP" : req.Currency.Trim().ToUpperInvariant();
        account.IsActive = req.IsActive;
        account.UpdatedAt = DateTime.UtcNow;
        account.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();

        return Ok(new { id = account.Id, message = "Cuenta actualizada exitosamente." });
    }

    /// <summary>Soft delete account.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var account = await _db.Accounts.FirstOrDefaultAsync(a => a.Id == id);
        if (account == null)
            return NotFound(new { error = "Cuenta no encontrada." });

        // Check if account has movements
        var hasMovements = await _db.AccountMovements.AnyAsync(m => m.AccountId == id);
        if (hasMovements)
            return BadRequest(new { error = "No se puede eliminar una cuenta con movimientos. Desactívela en su lugar." });

        account.IsDeleted = true;
        account.IsActive = false;
        account.UpdatedAt = DateTime.UtcNow;
        account.UpdatedBy = GetUserName();

        await _db.SaveChangesAsync();

        return Ok(new { message = "Cuenta eliminada." });
    }

    /// <summary>Transfer funds between two accounts.</summary>
    [HttpPost("transfer")]
    public async Task<IActionResult> Transfer([FromBody] TransferRequest req)
    {
        if (req is null)
            return BadRequest(new { error = "Body requerido." });

        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(tenantId))
            return Unauthorized(new { error = "Tenant no encontrado en el token." });

        // Validate IDs
        if (req.FromAccountId == req.ToAccountId)
            return BadRequest(new { error = "La cuenta origen y destino no pueden ser iguales." });

        if (req.Amount <= 0)
            return BadRequest(new { error = "El monto debe ser mayor a cero." });

        if (string.IsNullOrWhiteSpace(req.Description))
            return BadRequest(new { error = "La descripción es obligatoria." });

        // Load both accounts with tracking
        var fromAccount = await _db.Accounts.FirstOrDefaultAsync(a => a.Id == req.FromAccountId && a.TenantId == tenantId);
        if (fromAccount == null)
            return NotFound(new { error = "Cuenta origen no encontrada." });

        var toAccount = await _db.Accounts.FirstOrDefaultAsync(a => a.Id == req.ToAccountId && a.TenantId == tenantId);
        if (toAccount == null)
            return NotFound(new { error = "Cuenta destino no encontrada." });

        if (!fromAccount.IsActive)
            return BadRequest(new { error = "La cuenta origen está inactiva." });

        if (!toAccount.IsActive)
            return BadRequest(new { error = "La cuenta destino está inactiva." });

        // Check sufficient balance
        if (fromAccount.CurrentBalance < req.Amount)
            return BadRequest(new { error = $"Saldo insuficiente en \"{fromAccount.Name}\". Saldo actual: {fromAccount.CurrentBalance:N2}, monto solicitado: {req.Amount:N2}." });

        // ── Idempotency: detect duplicate transfer (same from/to/amount within 60s) ──
        var recentCutoff = DateTime.UtcNow.AddSeconds(-60);
        var duplicateTransfer = await _db.AccountMovements
            .FirstOrDefaultAsync(m =>
                m.AccountId == req.FromAccountId
                && m.MovementType == AccountMovementType.TRANSFER_OUT
                && m.Amount == req.Amount
                && !m.IsDeleted
                && m.CreatedAt >= recentCutoff
                && m.RelatedMovementId != null);
        if (duplicateTransfer != null)
        {
            // Verify the related movement goes to the same target account
            var relatedIn = await _db.AccountMovements
                .FirstOrDefaultAsync(m => m.Id == duplicateTransfer.RelatedMovementId && m.AccountId == req.ToAccountId);
            if (relatedIn != null)
            {
                _logger.LogWarning("Duplicate transfer detected: from={From}, to={To}, amount={Amount}",
                    req.FromAccountId, req.ToAccountId, req.Amount);
                return Ok(new { duplicate = true, outMovementId = duplicateTransfer.Id, inMovementId = relatedIn.Id,
                    message = "Transferencia duplicada detectada (misma operación en los últimos 60 segundos)." });
            }
        }

        var userName = GetUserName();
        var movementDate = req.MovementDate ?? DateTime.UtcNow;
        var description = req.Description.Trim();
        var reference = string.IsNullOrWhiteSpace(req.Reference) ? null : req.Reference.Trim();

        const int maxRetries = 3;
        for (int attempt = 0; attempt < maxRetries; attempt++)
        {
            using var transaction = await _db.Database.BeginTransactionAsync();
            try
            {
                if (attempt > 0)
                {
                    // Re-read accounts on retry (previous entities were detached)
                    _db.Entry(fromAccount).State = EntityState.Detached;
                    _db.Entry(toAccount).State = EntityState.Detached;
                    fromAccount = await _db.Accounts.FirstOrDefaultAsync(a => a.Id == req.FromAccountId && a.TenantId == tenantId);
                    toAccount = await _db.Accounts.FirstOrDefaultAsync(a => a.Id == req.ToAccountId && a.TenantId == tenantId);
                    if (fromAccount == null || toAccount == null)
                        return NotFound(new { error = "Cuenta no encontrada." });
                    if (fromAccount.CurrentBalance < req.Amount)
                        return BadRequest(new { error = $"Saldo insuficiente en \"{fromAccount.Name}\". Saldo actual: {fromAccount.CurrentBalance:N2}." });
                }

                // Calculate new balances
                var newFromBalance = fromAccount.CurrentBalance - req.Amount;
                var newToBalance = toAccount.CurrentBalance + req.Amount;

                // Create TRANSFER_OUT movement
                var outMovement = new AccountMovement
                {
                    TenantId = tenantId,
                    AccountId = fromAccount.Id,
                    MovementType = AccountMovementType.TRANSFER_OUT,
                    Amount = req.Amount,
                    BalanceAfter = newFromBalance,
                    MovementDate = movementDate,
                    Description = $"{description} → {toAccount.Name}",
                    Reference = reference,
                    CreatedBy = userName
                };

                // Create TRANSFER_IN movement
                var inMovement = new AccountMovement
                {
                    TenantId = tenantId,
                    AccountId = toAccount.Id,
                    MovementType = AccountMovementType.TRANSFER_IN,
                    Amount = req.Amount,
                    BalanceAfter = newToBalance,
                    MovementDate = movementDate,
                    Description = $"{description} ← {fromAccount.Name}",
                    Reference = reference,
                    CreatedBy = userName
                };

                // 2026-09-18 (auditoría H3 / Bloque 3): los dos movimientos se referencian
                // mutuamente por RelatedMovementId (FK a la misma tabla). Enlazarlos ANTES
                // del primer SaveChanges hacía que EF no pudiera ordenar los INSERT
                // ("circular dependency was detected") → la transferencia fallaba SIEMPRE
                // con 500. Se insertan primero sin vínculo y se cruzan en un segundo
                // SaveChanges, dentro de la misma transacción (todo o nada).
                _db.AccountMovements.Add(outMovement);
                _db.AccountMovements.Add(inMovement);

                // Update balances
                fromAccount.CurrentBalance = newFromBalance;
                fromAccount.UpdatedAt = DateTime.UtcNow;
                fromAccount.UpdatedBy = userName;

                toAccount.CurrentBalance = newToBalance;
                toAccount.UpdatedAt = DateTime.UtcNow;
                toAccount.UpdatedBy = userName;

                await _db.SaveChangesAsync();

                // Link movements to each other (ya tienen fila; el segundo save solo actualiza la FK)
                outMovement.RelatedMovementId = inMovement.Id;
                inMovement.RelatedMovementId = outMovement.Id;
                await _db.SaveChangesAsync();

                await transaction.CommitAsync();

                return Ok(new
                {
                    outMovementId = outMovement.Id,
                    inMovementId = inMovement.Id,
                    fromAccount = new { id = fromAccount.Id, name = fromAccount.Name, currentBalance = fromAccount.CurrentBalance },
                    toAccount = new { id = toAccount.Id, name = toAccount.Name, currentBalance = toAccount.CurrentBalance },
                    amount = req.Amount
                });
            }
            catch (DbUpdateConcurrencyException) when (attempt < maxRetries - 1)
            {
                await transaction.RollbackAsync();
                // Los movimientos del intento fallido seguían rastreados como Added: un
                // reintento exitoso los habría insertado por duplicado (auditoría 4.4).
                foreach (var entry in _db.ChangeTracker.Entries<AccountMovement>().Where(e => e.State == EntityState.Added).ToList())
                    entry.State = EntityState.Detached;
                _logger.LogWarning("Concurrency conflict on Transfer (from={From}, to={To}), retry {Attempt}",
                    req.FromAccountId, req.ToAccountId, attempt + 1);
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                _logger.LogError(ex, "Error al procesar transferencia entre cuentas");

                if (_env.IsDevelopment())
                    return StatusCode(500, new
                    {
                        error = "Error interno al procesar la transferencia.",
                        detail = ex.Message,
                        inner = ex.InnerException?.Message
                    });

                return StatusCode(500, new { error = "Error interno al procesar la transferencia." });
            }
        }
        return StatusCode(409, new { error = "Conflicto de concurrencia en transferencia. Intente de nuevo." });
    }

    /// <summary>Get account balance with consistency check.</summary>
    [HttpGet("{id:guid}/balance")]
    public async Task<IActionResult> GetBalance(Guid id)
    {
        var account = await _db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
        if (account == null)
            return NotFound(new { error = "Cuenta no encontrada." });

        // Recalculate from movements (exclude soft-deleted)
        var movementSum = await _db.AccountMovements
            .Where(m => m.AccountId == id && !m.IsDeleted)
            .SumAsync(m =>
                m.MovementType == AccountMovementType.INCOME ? m.Amount :
                m.MovementType == AccountMovementType.TRANSFER_IN ? m.Amount :
                m.MovementType == AccountMovementType.ADJUSTMENT_UP ? m.Amount :
                m.MovementType == AccountMovementType.EXPENSE ? -m.Amount :
                m.MovementType == AccountMovementType.TRANSFER_OUT ? -m.Amount :
                m.MovementType == AccountMovementType.ADJUSTMENT_DOWN ? -m.Amount :
                0m
            );

        var calculatedBalance = account.InitialBalance + movementSum;

        return Ok(new
        {
            currentBalance = account.CurrentBalance,
            calculatedBalance,
            initialBalance = account.InitialBalance,
            isConsistent = Math.Abs(account.CurrentBalance - calculatedBalance) < 0.01m,
            lastMovementDate = await _db.AccountMovements
                .Where(m => m.AccountId == id)
                .OrderByDescending(m => m.MovementDate)
                .Select(m => (DateTime?)m.MovementDate)
                .FirstOrDefaultAsync()
        });
    }

    // ── Reconciliation: compare cash-closing payments vs account movements ──

    // Colombia timezone for correct default date calculation (cross-platform)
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

    /// <summary>Reconciliation summary: compares SalesPayments (cash-closing) vs AccountMovements with SourceEntityType='SalesPayment'.</summary>
    [HttpGet("reconciliation-summary")]
    public async Task<IActionResult> ReconciliationSummary(
        // 2026-09-18 (H6): instante ISO "Z" o fecha sola (día en Colombia) — ver ColombiaTime
        [FromQuery] string? dateFrom,
        [FromQuery] string? dateTo)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        var (from, to) = ColombiaTime.ResolveRange(dateFrom, dateTo, TodayColombia, TodayColombia); // [from, to) en UTC (antes comparaba fechas Colombia crudas contra UTC: corrido 5 h)

        // ── SalesPayments by method (source of truth from cash closing) ──
        var salesPaymentsByMethod = await _db.SalesPayments
            .AsNoTracking()
            .Where(p => p.PaymentDate >= from && p.PaymentDate < to)
            .Where(p => p.SalesDocument.Status == SalesDocumentStatus.CONFIRMED)
            .GroupBy(p => p.Method)
            .Select(g => new { method = g.Key.ToString(), total = g.Sum(p => p.Amount), count = g.Count() })
            .ToListAsync();

        // ── AccountMovements with SourceEntityType='SalesPayment' in same period ──
        var accountMovementsByMethod = await _db.AccountMovements
            .AsNoTracking()
            .Where(am => am.SourceEntityType == "SalesPayment")
            .Where(am => am.MovementDate >= from && am.MovementDate < to)
            // Bloque 5 (H5): las reversas de pagos anulados son EXPENSE con el mismo
            // SourceEntityType — antes se sumaban como positivas y toda anulación
            // producía una diferencia falsa. Ahora INCOME suma y EXPENSE resta.
            .Where(am => am.MovementType == AccountMovementType.INCOME || am.MovementType == AccountMovementType.EXPENSE)
            .Join(
                _db.Accounts.AsNoTracking().Where(a => a.TenantId == tenantId),
                am => am.AccountId,
                a => a.Id,
                (am, a) => new { a.PaymentMethod, Amount = am.MovementType == AccountMovementType.INCOME ? am.Amount : -am.Amount, IsIncome = am.MovementType == AccountMovementType.INCOME }
            )
            .GroupBy(x => x.PaymentMethod)
            .Select(g => new { method = g.Key, total = g.Sum(x => x.Amount), count = g.Count(x => x.IsIncome) })
            .ToListAsync();

        // ── Build comparison per method ──
        var allMethods = salesPaymentsByMethod.Select(s => s.method)
            .Union(accountMovementsByMethod.Where(a => a.method != null).Select(a => a.method!))
            .Distinct()
            .OrderBy(m => m)
            .ToList();

        var comparison = allMethods.Select(m =>
        {
            var sp = salesPaymentsByMethod.FirstOrDefault(s => s.method == m);
            var am = accountMovementsByMethod.FirstOrDefault(a => a.method == m);
            var salesTotal = sp?.total ?? 0m;
            var accountTotal = am?.total ?? 0m;
            return new
            {
                method = m,
                label = MethodLabels.GetValueOrDefault(m, m),
                salesPaymentsTotal = salesTotal,
                salesPaymentsCount = sp?.count ?? 0,
                accountMovementsTotal = accountTotal,
                accountMovementsCount = am?.count ?? 0,
                difference = salesTotal - accountTotal,
                isReconciled = Math.Abs(salesTotal - accountTotal) < 0.01m
            };
        }).ToList();

        return Ok(new
        {
            dateFrom = from,
            dateTo = to.AddDays(-1), // inclusive
            methods = comparison,
            totalSalesPayments = comparison.Sum(c => c.salesPaymentsTotal),
            totalAccountMovements = comparison.Sum(c => c.accountMovementsTotal),
            totalDifference = comparison.Sum(c => c.difference),
            isFullyReconciled = comparison.All(c => c.isReconciled)
        });
    }

    private string GetUserName() => User.GetUserName();
}
