namespace Kestrel.Bank;

public enum AccountKind { PrivateBank, Savings, CreditCard, HomeLoan, Business }

public enum PaymentStatus { Submitted, PendingApproval, Approved, Rejected }

/// <summary>A client of the bank.</summary>
public class Client
{
    public int Id { get; set; }
    /// <summary>The client's contact id in Dynamics 365.</summary>
    public Guid CrmContactId { get; set; }
    public required string FullName { get; set; }
    public required string Email { get; set; }
    /// <summary>South African ID number. Personal information: never log it, never return it.</summary>
    public required string IdNumber { get; set; }
    public string Segment { get; set; } = "Private";
    public DateTime CreatedAt { get; set; }
}

public class Account
{
    public int Id { get; set; }
    public int ClientId { get; set; }
    public required string Number { get; set; }
    public required string Name { get; set; }
    public AccountKind Kind { get; set; }
    public string Currency { get; set; } = "ZAR";
    public decimal Balance { get; set; }
    /// <summary>How far below zero the balance may go.</summary>
    public decimal OverdraftLimit { get; set; }
}

public class Transaction
{
    public long Id { get; set; }
    public int AccountId { get; set; }
    public DateTime PostedAt { get; set; }
    /// <summary>Negative for money out, positive for money in.</summary>
    public decimal Amount { get; set; }
    public required string Description { get; set; }
    public string Category { get; set; } = "Other";
    public string Reference { get; set; } = "";
}

public class Beneficiary
{
    public int Id { get; set; }
    public int ClientId { get; set; }
    public required string Name { get; set; }
    public required string BankName { get; set; }
    public required string BranchCode { get; set; }
    public required string AccountNumber { get; set; }
}

public class Payment
{
    public Guid Id { get; set; }
    public int ClientId { get; set; }
    public int FromAccountId { get; set; }
    public int BeneficiaryId { get; set; }
    public decimal Amount { get; set; }
    public string Reference { get; set; } = "";
    public string Rail { get; set; } = "eft";
    public PaymentStatus Status { get; set; }
    public string? IdempotencyKey { get; set; }
    /// <summary>The instruction id returned by the payments hub.</summary>
    public string? HubInstructionId { get; set; }
    /// <summary>The user who captured the payment (the maker).</summary>
    public string CreatedBy { get; set; } = "";
    /// <summary>The user who approved or rejected it (the checker).</summary>
    public string? DecidedBy { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class Card
{
    public int Id { get; set; }
    public int ClientId { get; set; }
    public int AccountId { get; set; }
    public required string Nickname { get; set; }
    public required string Last4 { get; set; }
    public string Kind { get; set; } = "Physical";
    public bool IsFrozen { get; set; }
    public decimal DailyLimit { get; set; }
}

public class Holding
{
    public int Id { get; set; }
    public int ClientId { get; set; }
    public required string Symbol { get; set; }
    public required string Name { get; set; }
    public decimal Units { get; set; }
    /// <summary>Average price paid per unit.</summary>
    public decimal CostPrice { get; set; }
}

public class RewardEntry
{
    public int Id { get; set; }
    public int ClientId { get; set; }
    public int Points { get; set; }
    public required string Reason { get; set; }
    /// <summary>The id of the event that earned the points.</summary>
    public required string EventId { get; set; }
    public DateTime EarnedAt { get; set; }
}
