namespace StudentEscrow.Domain.Ledger;

public static class WithdrawalStatus
{
    // Custodial: the amount has left the balance and waits for the Accountant to transfer it.
    // MetaMask: the sell order is being signed and funded, or waits for the Accountant to transfer.
    public const string Pending = "Pending";
    // The Accountant transferred the money and recorded the bank reference.
    public const string Paid = "Paid";
    // The Accountant refused it; the amount went back to the balance.
    public const string Rejected = "Rejected";
    // The user withdrew the request while it was still pending; the amount went back to the balance.
    public const string Cancelled = "Cancelled";
}

// A request to receive VND by bank transfer. For a custodial balance the ledger debit is made when the request is created,
// so the same money can never be spent on an order or withdrawn twice while the transfer is pending.
// For a MetaMask wallet there is no ledger: DraftId points at an escrow order selling the ETH to the Accountant,
// and the contract holds the ETH until the user confirms the transfer arrived.
public sealed class WithdrawalRequest
{
    private WithdrawalRequest() { }

    public WithdrawalRequest(Guid id, Guid userId, long amountVnd, Guid reference, string bankName, string accountNumber, string accountName,
        DateTimeOffset createdAt, Guid? draftId = null)
    {
        DraftId = draftId;
        Id = id;
        UserId = userId;
        AmountVnd = amountVnd;
        Reference = reference;
        BankName = bankName;
        AccountNumber = accountNumber;
        AccountName = accountName;
        Status = WithdrawalStatus.Pending;
        CreatedAt = createdAt;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public long AmountVnd { get; private set; }
    // Chosen by the client once per request, so a repeated submit cannot debit twice.
    public Guid Reference { get; private set; }
    public string BankName { get; private set; } = string.Empty;
    public string AccountNumber { get; private set; } = string.Empty;
    public string AccountName { get; private set; } = string.Empty;
    public string Status { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? ProcessedAt { get; private set; }
    public Guid? ProcessedBy { get; private set; }
    // The bank's reference for the outgoing transfer, entered by the Accountant.
    public string? BankReference { get; private set; }
    public string? Reason { get; private set; }
    public Guid? DraftId { get; private set; }

    public void Finish(string status, Guid? processedBy, string? bankReference, string? reason, DateTimeOffset now)
    {
        if (Status != WithdrawalStatus.Pending) throw new InvalidOperationException("A finished withdrawal cannot change.");
        Status = status;
        ProcessedBy = processedBy;
        BankReference = bankReference;
        Reason = reason;
        ProcessedAt = now;
    }
}
