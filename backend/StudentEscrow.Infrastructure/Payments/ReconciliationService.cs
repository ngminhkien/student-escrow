using Microsoft.EntityFrameworkCore;
using StudentEscrow.Application.Wallets;
using StudentEscrow.Domain.Ledger;
using StudentEscrow.Domain.Orders;
using StudentEscrow.Infrastructure.Persistence;

namespace StudentEscrow.Infrastructure.Payments;

// Compares money that went through the bank with what the ledger owes. See ReconciliationResponse for the identity it checks.
public sealed class ReconciliationService(StudentEscrowDbContext db, AccountingAccess access)
{
    private static readonly string[] Terminal = ["Completed", "Resolved", "Refunded"];
    private static readonly string[] BankGateways = [SepayService.Gateway, SepayService.ManualGateway];

    public async Task<ReconciliationResponse> RunAsync(Guid staffId, CancellationToken ct)
    {
        await access.RequireStaffAsync(staffId, ct);
        var succeeded = db.DepositRequests.AsNoTracking().Where(item => item.Status == DepositStatus.Succeeded);
        var bankIn = await succeeded.Where(item => BankGateways.Contains(item.Gateway)).SumAsync(item => (long?)item.AmountVnd, ct) ?? 0;
        var bankToWallets = await succeeded.Where(item => BankGateways.Contains(item.Gateway) && !item.CreditsLedger).SumAsync(item => (long?)item.AmountVnd, ct) ?? 0;
        var simulated = await succeeded.Where(item => !BankGateways.Contains(item.Gateway) && item.CreditsLedger).SumAsync(item => (long?)item.AmountVnd, ct) ?? 0;
        var unresolved = await db.BankTransactions.AsNoTracking().Where(item => item.Status == BankTransactionStatus.Unmatched)
            .SumAsync(item => (decimal?)item.Amount, ct) ?? 0;
        var withdrawals = db.WithdrawalRequests.AsNoTracking();
        var paid = await withdrawals.Where(item => item.Status == WithdrawalStatus.Paid && item.DraftId == null).SumAsync(item => (long?)item.AmountVnd, ct) ?? 0;
        var pending = await withdrawals.Where(item => item.Status == WithdrawalStatus.Pending && item.DraftId == null).SumAsync(item => (long?)item.AmountVnd, ct) ?? 0;
        // MetaMask withdrawals: the platform paid VND and the ETH went to the Accountant, so nobody is owed anything for them.
        var paidToWallets = await withdrawals.Where(item => item.Status == WithdrawalStatus.Paid && item.DraftId != null).SumAsync(item => (long?)item.AmountVnd, ct) ?? 0;

        // The Accountant's balance is platform money (ETH bought from MetaMask users), not a debt to a user.
        var accountant = await access.AccountantIdAsync(ct) ?? Guid.Empty;
        var entries = db.LedgerEntries.AsNoTracking().Where(item => item.UserId != accountant);
        var accounts = db.LedgerAccounts.AsNoTracking();
        var balances = await accounts.Where(item => item.UserId != accountant).SumAsync(item => (decimal?)item.BalanceWei, ct) ?? 0;
        var accountantHolds = await accounts.Where(item => item.UserId == accountant).SumAsync(item => (decimal?)item.BalanceWei, ct) ?? 0;
        var adminCredits = await entries.Where(item => item.Type == LedgerEntryType.AdminCredit).SumAsync(item => (decimal?)item.AmountWei, ct) ?? 0;
        // Reversed entries and the entries that reverse them cancel out, so both are left out.
        var payouts = await entries.Where(item => item.ReversedAt == null && (item.Type == LedgerEntryType.EscrowPayout || item.Type == LedgerEntryType.EscrowRefund))
            .SumAsync(item => (decimal?)item.AmountWei, ct) ?? 0;
        var holds = await entries.Where(item => item.Type == LedgerEntryType.EscrowHold && item.ReversedAt == null)
            .Select(item => new { item.DeploymentId, item.OrderId, item.AmountWei }).ToListAsync(ct);
        var states = await db.Set<ChainOrder>().AsNoTracking().Select(item => new { item.DeploymentId, item.OrderId, item.State }).ToListAsync(ct);
        var stateOf = states.ToDictionary(item => (item.DeploymentId, item.OrderId), item => item.State);
        decimal locked = 0, settled = 0;
        foreach (var hold in holds)
        {
            // Holds are negative entries.
            var done = hold.DeploymentId is { } deployment && hold.OrderId is { } order && stateOf.TryGetValue((deployment, order), out var state) && Terminal.Contains(state);
            if (done) settled -= hold.AmountWei; else locked -= hold.AmountWei;
        }

        var bankHeldWei = ExchangeRate.VndToWei(bankIn - bankToWallets - paid);
        var owedWei = balances + locked + ExchangeRate.VndToWei(pending);
        var gapWei = bankHeldWei - owedWei;
        var nonBankWei = adminCredits + ExchangeRate.VndToWei(simulated);
        var leftWei = settled - payouts;
        return new ReconciliationResponse(bankIn, bankToWallets, (long)decimal.Truncate(unresolved), paid, pending,
            Vnd(balances), Vnd(locked), Vnd(bankHeldWei), Vnd(owedWei), Vnd(gapWei), Vnd(nonBankWei), Vnd(leftWei), Vnd(gapWei + nonBankWei - leftWei),
            paidToWallets, Vnd(accountantHolds));
    }

    private static long Vnd(decimal wei) => (long)decimal.Truncate(wei / ExchangeRate.WeiPerVnd);
}
