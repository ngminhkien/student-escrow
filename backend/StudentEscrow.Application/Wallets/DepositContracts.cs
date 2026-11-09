using System.ComponentModel.DataAnnotations;

namespace StudentEscrow.Application.Wallets;

public static class DepositLimits
{
    // frontend/src/domain/money.ts repeats these for the form; the server's check is the one that counts.
    public const long MinVnd = 1_000;
    public const long MaxVnd = 500_000;
    public const int MaxOpenRequests = 5;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);
}

public sealed class CreateDepositRequest
{
    public long AmountVnd { get; init; }
    public Guid Reference { get; init; }
}

public sealed class MockPaymentRequest
{
    [Required, RegularExpression("^(Succeeded|Failed)$")]
    public string Outcome { get; init; } = string.Empty;
}

// The body a gateway posts back. Timestamp is Unix seconds and is covered by the signature.
public sealed class PaymentWebhookRequest
{
    public Guid DepositId { get; init; }
    public long AmountVnd { get; init; }
    [Required, RegularExpression("^(Succeeded|Failed)$")]
    public string Status { get; init; } = string.Empty;
    [Required, RegularExpression("^[A-Za-z0-9_-]{1,64}$")]
    public string GatewayTransactionId { get; init; } = string.Empty;
    public long Timestamp { get; init; }
    [Required, RegularExpression("^[0-9a-f]{64}$")]
    public string Signature { get; init; } = string.Empty;
}

public sealed record DepositResponse(Guid Id, long AmountVnd, string AmountWei, string Status, string Gateway, string? GatewayTransactionId,
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? CompletedAt,
    string? PayoutAddress = null, string? PayoutStatus = null, string? PayoutTransactionHash = null, PaymentInstructions? Payment = null);

// How to pay a bank deposit. Present only while the request is still open.
public sealed record PaymentInstructions(string BankName, string AccountNumber, string AccountName, string Code, string QrUrl);

// SePay's webhook body. transferAmount is a number in VND.
public sealed class SepayWebhookPayload
{
    public long Id { get; init; }
    public string? Gateway { get; init; }
    public string? TransactionDate { get; init; }
    public string? AccountNumber { get; init; }
    public string? SubAccount { get; init; }
    public string? Code { get; init; }
    public string? Content { get; init; }
    public string? TransferType { get; init; }
    public string? Description { get; init; }
    public decimal TransferAmount { get; init; }
    public decimal Accumulated { get; init; }
    public string? ReferenceCode { get; init; }
}

public sealed record BankTransactionResponse(Guid Id, long SepayId, string TransferType, decimal Amount, string? Code, string? Content,
    string? TransactionDate, DateTimeOffset ReceivedAt, string Status, string? Reason, Guid? DepositRequestId, DateTimeOffset? ResolvedAt, string? Note);

public sealed class ResolveBankTransactionRequest
{
    // "credit" adds the amount to the account with Email; "dismiss" records that it was settled outside the app.
    [Required, RegularExpression("^(credit|dismiss)$")]
    public string Action { get; init; } = string.Empty;
    public string? Email { get; init; }
    public string? Note { get; init; }
}

public sealed record PaymentWebhookResponse(string Status);
