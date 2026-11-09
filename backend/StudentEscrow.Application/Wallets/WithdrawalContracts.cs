using System.ComponentModel.DataAnnotations;

namespace StudentEscrow.Application.Wallets;

public static class WithdrawalLimits
{
    // frontend/src/domain/money.ts repeats these for the form; the server's check is the one that counts.
    public const long MinVnd = 10_000;
    public const long MaxVnd = 5_000_000;
    public const int MaxOpenRequests = 3;
    // MetaMask withdrawals sell ETH in whole steps of 100 VND.
    public const long WalletStepVnd = 100;
    // How long the Accountant has to transfer once the order is created, and the user to confirm afterwards. Short for testing.
    public const long WalletWindowSeconds = 15 * 60;
}

public sealed class CreateWithdrawalRequest
{
    public long AmountVnd { get; init; }
    public Guid Reference { get; init; }
    [Required, StringLength(100, MinimumLength = 2)] public string BankName { get; init; } = "";
    [Required, RegularExpression("^[0-9]{6,20}$")] public string AccountNumber { get; init; } = "";
    [Required, StringLength(100, MinimumLength = 2)] public string AccountName { get; init; } = "";
    // MetaMask only: the sell order is an escrow order, so the user accepts the standard terms as a Buyer would.
    [StringLength(32)] public string? AcceptedTermsVersion { get; init; }
}

public sealed class PayWithdrawalRequest
{
    // The reference the bank shows for the outgoing transfer.
    [Required, RegularExpression("^[A-Za-z0-9._-]{4,64}$")] public string BankReference { get; init; } = "";
}

public sealed class RejectWithdrawalRequest
{
    [Required, StringLength(500, MinimumLength = 1)] public string Reason { get; init; } = "";
}

// Owner and staff see the same fields; the owner's own list simply omits the email.
// DraftId is set for a MetaMask withdrawal: the escrow order selling the ETH, with its state and deadlines from the chain (Unix seconds).
public sealed record WithdrawalResponse(Guid Id, long AmountVnd, string AmountWei, string Status, string BankName, string AccountNumber,
    string AccountName, DateTimeOffset CreatedAt, DateTimeOffset? ProcessedAt, string? BankReference, string? Reason,
    string? Email = null, string? FullName = null, Guid? DraftId = null, string? ChainState = null,
    long? DeliveryDeadline = null, long? ReviewDeadline = null);

public sealed record AccountingRoleResponse(bool Accountant, bool Admin);

// Real money against what the app owes. Every figure is whole VND.
// BankHeld = BankIn − BankInToWallets − Paid is what should still sit in the bank account for ledger users.
// Owed = Balances + Locked + Pending is what users can claim. Both leave out MetaMask withdrawals and the Accountant's own balance:
// there the platform paid VND for ETH it now holds (WithdrawalsToWallets, AccountantHolds), and nobody is owed anything.
// Gap = BankHeld − Owed. It is explained by money that never came through the bank (Admin and simulated credits, shown negative)
// and by money that left the ledger through orders: the platform fee and payments to MetaMask wallets.
// Unexplained must be zero; anything else is a bug or a transfer handled outside the app.
public sealed record ReconciliationResponse(
    long BankIn, long BankInToWallets, long BankUnresolved, long WithdrawalsPaid, long WithdrawalsPending,
    long LedgerBalances, long LockedInOrders, long BankHeld, long Owed, long Gap,
    long NonBankCredits, long LeftThroughOrders, long Unexplained, long WithdrawalsToWallets = 0, long AccountantHolds = 0);
