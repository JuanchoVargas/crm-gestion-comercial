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
[Route("api/v1/admin/account-movements")]
public class AccountMovementsController : ControllerBase
{
    private readonly ApplicationDbContext _db;
    private readonly ILogger<AccountMovementsController> _logger;
    private readonly IWebHostEnvironment _env;

    public AccountMovementsController(
        ApplicationDbContext db,
        ILogger<AccountMovementsController> logger,
        IWebHostEnvironment env)
    {
        _db = db;
        _logger = logger;
        _env = env;
    }

    // ── DTOs ──

    public record CreateMovementRequest(
        Guid AccountId,
        AccountMovementType MovementType,
        decimal Amount,
        DateTime? MovementDate,
        string Description,
        string? Reference = null
    );

    // ── Endpoints ──

    /// <summary>DevExtreme DataGrid loader for movements of a specific account.</summary>
    [HttpPost("dx")]
    public async Task<IActionResult> Dx(
        [FromBody] DataSourceLoadOptionsBase loadOptions,
        [FromQuery] Guid accountId,
        [FromQuery] string? dateFrom = null, [FromQuery] string? dateTo = null)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        // Verify account belongs to tenant
        var accountExists = await _db.Accounts.AnyAsync(a => a.Id == accountId && a.TenantId == tenantId);
        if (!accountExists)
            return NotFound(new { error = "Cuenta no encontrada." });

        // 4B (H6): rango opcional desde/hasta — instante ISO "Z" o fecha sola = día en Colombia (ColombiaTime)
        var fromUtc = ColombiaTime.ParseRangeBound(dateFrom, isUpperBound: false);
        var toUtc = ColombiaTime.ParseRangeBound(dateTo, isUpperBound: true);
        var baseQuery = _db.AccountMovements
            .Where(m => m.AccountId == accountId && m.TenantId == tenantId)
            .AsNoTracking();
        if (fromUtc.HasValue) baseQuery = baseQuery.Where(m => m.MovementDate >= fromUtc.Value);
        if (toUtc.HasValue) baseQuery = baseQuery.Where(m => m.MovementDate < toUtc.Value);
        var query = baseQuery
            .Select(m => new
            {
                id = m.Id,
                movementType = m.MovementType,
                amount = m.Amount,
                balanceAfter = m.BalanceAfter,
                movementDate = m.MovementDate,
                description = m.Description,
                reference = m.Reference,
                sourceEntityType = m.SourceEntityType,
                sourceEntityId = m.SourceEntityId,
                relatedMovementId = m.RelatedMovementId,
                createdAt = m.CreatedAt,
                createdBy = m.CreatedBy
            });

        loadOptions.RequireTotalCount = true;
        var result = await DataSourceLoader.LoadAsync(query, loadOptions);
        return Ok(result);
    }

    /// <summary>Create a manual account movement (INCOME, EXPENSE, ADJUSTMENT_UP, ADJUSTMENT_DOWN).</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateMovementRequest req)
    {
        if (req is null)
            return BadRequest(new { error = "Body requerido." });

        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(tenantId))
            return Unauthorized(new { error = "Tenant no encontrado en el token." });

        // Validate movement type: only manual types allowed in Phase 1
        var allowedTypes = new[]
        {
            AccountMovementType.INCOME,
            AccountMovementType.EXPENSE,
            AccountMovementType.ADJUSTMENT_UP,
            AccountMovementType.ADJUSTMENT_DOWN
        };
        if (!allowedTypes.Contains(req.MovementType))
            return BadRequest(new { error = "Tipo de movimiento no permitido. Use: INCOME, EXPENSE, ADJUSTMENT_UP o ADJUSTMENT_DOWN." });

        // Validate amount
        if (req.Amount <= 0)
            return BadRequest(new { error = "El monto debe ser mayor a cero." });

        // Validate description required for adjustments
        if ((req.MovementType == AccountMovementType.ADJUSTMENT_UP || req.MovementType == AccountMovementType.ADJUSTMENT_DOWN)
            && string.IsNullOrWhiteSpace(req.Description))
            return BadRequest(new { error = "La descripción es obligatoria para ajustes." });

        if (string.IsNullOrWhiteSpace(req.Description))
            return BadRequest(new { error = "La descripción es obligatoria." });

        // Load account with tracking
        var account = await _db.Accounts.FirstOrDefaultAsync(a => a.Id == req.AccountId && a.TenantId == tenantId);
        if (account == null)
            return NotFound(new { error = "Cuenta no encontrada." });

        if (!account.IsActive)
            return BadRequest(new { error = "No se pueden registrar movimientos en una cuenta inactiva." });

        var userName = GetUserName();
        var movementDate = req.MovementDate ?? DateTime.UtcNow;

        const int maxRetries = 3;
        for (int attempt = 0; attempt < maxRetries; attempt++)
        {
            using var transaction = await _db.Database.BeginTransactionAsync();
            try
            {
                if (attempt > 0)
                {
                    // Re-read account on retry (previous entity was detached)
                    account = await _db.Accounts.FirstOrDefaultAsync(a => a.Id == req.AccountId && a.TenantId == tenantId);
                    if (account == null) return NotFound(new { error = "Cuenta no encontrada." });
                }

                // Calculate new balance
                var isCredit = req.MovementType == AccountMovementType.INCOME
                            || req.MovementType == AccountMovementType.ADJUSTMENT_UP;
                var newBalance = isCredit
                    ? account.CurrentBalance + req.Amount
                    : account.CurrentBalance - req.Amount;

                // Create movement
                var movement = new AccountMovement
                {
                    TenantId = tenantId,
                    AccountId = account.Id,
                    MovementType = req.MovementType,
                    Amount = req.Amount,
                    BalanceAfter = newBalance,
                    MovementDate = movementDate,
                    Description = req.Description.Trim(),
                    Reference = string.IsNullOrWhiteSpace(req.Reference) ? null : req.Reference.Trim(),
                    CreatedBy = userName
                };

                _db.AccountMovements.Add(movement);

                // Update account balance
                account.CurrentBalance = newBalance;
                account.UpdatedAt = DateTime.UtcNow;
                account.UpdatedBy = userName;

                await _db.SaveChangesAsync();
                await transaction.CommitAsync();

                return Ok(new
                {
                    id = movement.Id,
                    balanceAfter = movement.BalanceAfter,
                    currentBalance = account.CurrentBalance,
                    movementDate = movement.MovementDate
                });
            }
            catch (DbUpdateConcurrencyException) when (attempt < maxRetries - 1)
            {
                await transaction.RollbackAsync();
                _logger.LogWarning("Concurrency conflict on Account {AccountId}, retry {Attempt}", req.AccountId, attempt + 1);
                // Detach stale entity for re-read
                _db.Entry(account).State = EntityState.Detached;
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                _logger.LogError(ex, "Error al crear movimiento de cuenta");

                if (_env.IsDevelopment())
                    return StatusCode(500, new
                    {
                        error = "Error interno al procesar el movimiento.",
                        detail = ex.Message,
                        inner = ex.InnerException?.Message
                    });

                return StatusCode(500, new { error = "Error interno al procesar el movimiento." });
            }
        }
        return StatusCode(409, new { error = "Conflicto de concurrencia. Otro usuario modificó el saldo simultáneamente. Intente de nuevo." });
    }

    /// <summary>Get a single movement by ID.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var tenantId = User.FindFirst("tenant_id")?.Value ?? string.Empty;

        var movement = await _db.AccountMovements
            .Where(m => m.Id == id && m.TenantId == tenantId)
            .AsNoTracking()
            .Select(m => new
            {
                id = m.Id,
                accountId = m.AccountId,
                accountName = m.Account.Name,
                movementType = m.MovementType,
                amount = m.Amount,
                balanceAfter = m.BalanceAfter,
                movementDate = m.MovementDate,
                description = m.Description,
                reference = m.Reference,
                sourceEntityType = m.SourceEntityType,
                sourceEntityId = m.SourceEntityId,
                relatedMovementId = m.RelatedMovementId,
                createdAt = m.CreatedAt,
                createdBy = m.CreatedBy
            })
            .FirstOrDefaultAsync();

        if (movement == null)
            return NotFound(new { error = "Movimiento no encontrado." });

        return Ok(movement);
    }

    private string GetUserName() => User.GetUserName();
}
