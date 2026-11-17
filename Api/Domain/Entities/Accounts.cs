namespace Nemedi.CRM.Domain.Entities;

public enum AccountType
{
    CASH = 0,
    DIGITAL_WALLET = 1,
    BANK = 2
}

public enum AccountMovementType
{
    INCOME = 0,
    EXPENSE = 1,
    TRANSFER_IN = 2,
    TRANSFER_OUT = 3,
    ADJUSTMENT_UP = 4,
    ADJUSTMENT_DOWN = 5
}

public class Account
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TenantId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public AccountType AccountType { get; set; } = AccountType.CASH;
    public string? PaymentMethod { get; set; }
    public bool IsDefaultForPaymentMethod { get; set; } = false;
    public string Currency { get; set; } = "COP";
    public decimal InitialBalance { get; set; }
    public decimal CurrentBalance { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; } = false;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = null!;

    // Navigation
    public ICollection<AccountMovement> Movements { get; set; } = new List<AccountMovement>();
}

public class AccountMovement
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TenantId { get; set; } = string.Empty;
    public Guid AccountId { get; set; }
    public AccountMovementType MovementType { get; set; }
    public decimal Amount { get; set; }
    public decimal BalanceAfter { get; set; }
    public DateTime MovementDate { get; set; } = DateTime.UtcNow;
    public string Description { get; set; } = string.Empty;
    public string? Reference { get; set; }
    public string? SourceEntityType { get; set; }
    public Guid? SourceEntityId { get; set; }
    public Guid? RelatedMovementId { get; set; }
    public bool IsDeleted { get; set; } = false;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public string? UpdatedBy { get; set; }

    // Navigation
    public Account Account { get; set; } = null!;
    public AccountMovement? RelatedMovement { get; set; }
}
