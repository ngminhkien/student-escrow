namespace StudentEscrow.Domain.Ledger;

public static class BankTransactionStatus
{
    // Credited automatically to the deposit request whose code it carried.
    public const string Matched = "Matched";
    // Money arrived but could not be tied to an open request. Waits for the Accountant.
    public const string Unmatched = "Unmatched";
    // Not money in, so nothing to credit.
    public const string Ignored = "Ignored";
    // The Accountant credited it to a user or settled it outside the app, such as a bank refund.
    public const string Resolved = "Resolved";
}

// Every transfer SePay reports, kept as received. Real money reached the bank, so none is dropped, even when it matches nothing.
public sealed class BankTransaction
{
    public Guid Id { get; set; }
    // SePay's own id. Unique, because SePay retries and every repeat must be recognised.
    public long SepayId { get; set; }
    public string? Gateway { get; set; }
    public string? AccountNumber { get; set; }
    public string? TransactionDate { get; set; }
    public string TransferType { get; set; } = "";
    public decimal Amount { get; set; }
    public string? Code { get; set; }
    public string? Content { get; set; }
    public string? ReferenceCode { get; set; }
    public string RawPayload { get; set; } = "";
    public DateTimeOffset ReceivedAt { get; set; }
    public string Status { get; set; } = "";
    public string? Reason { get; set; }
    public Guid? DepositRequestId { get; set; }
    public Guid? ResolvedBy { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public string? Note { get; set; }
}
