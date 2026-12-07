using Microsoft.EntityFrameworkCore;
using StudentEscrow.Domain.Jobs;
using StudentEscrow.Domain.Orders;
using StudentEscrow.Infrastructure.Orders;
using StudentEscrow.Infrastructure.Persistence;

namespace StudentEscrow.Infrastructure.Demo;

public sealed record DemoResetResult(string BackupFile, IReadOnlyList<string> VerifiedWallets);

// A new local chain makes everything derived from the old one false. Accounts, wallets, keys and KYC do not depend on it and stay.
public static class DemoReset
{
    public static async Task<DemoResetResult> RunAsync(StudentEscrowDbContext db, CancellationToken ct)
    {
        var backup = await BackupAsync(db, ct);
        var onChain = await LastVerificationsAsync(db, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.LedgerEntries.ExecuteDeleteAsync(ct);
        await db.LedgerAccounts.ExecuteUpdateAsync(set => set.SetProperty(account => account.BalanceWei, 0m), ct);
        await db.BankTransactions.ExecuteDeleteAsync(ct);
        await db.WithdrawalRequests.ExecuteDeleteAsync(ct);
        await db.DepositRequests.ExecuteDeleteAsync(ct);
        await db.Set<ChatReadState>().ExecuteDeleteAsync(ct);
        await db.Set<ChatMessage>().ExecuteDeleteAsync(ct);
        await db.Set<RiskAssessment>().ExecuteDeleteAsync(ct);
        // Requests and offers point at drafts, and a request picked on the old chain has no order left to follow.
        await db.Set<JobOffer>().ExecuteDeleteAsync(ct);
        await db.Set<JobPost>().ExecuteDeleteAsync(ct);
        await db.Set<OrderAddendum>().ExecuteDeleteAsync(ct);
        await db.Set<DisputeCase>().ExecuteDeleteAsync(ct);
        await db.Set<FileDownloadLog>().ExecuteDeleteAsync(ct);
        await db.Set<OrderFile>().ExecuteDeleteAsync(ct);
        await db.Set<OrderDraft>().ExecuteDeleteAsync(ct);
        await db.Set<ChainEvent>().ExecuteDeleteAsync(ct);
        await db.Set<ChainBlock>().ExecuteDeleteAsync(ct);
        await db.Set<ChainArbiter>().ExecuteDeleteAsync(ct);
        await db.Set<ChainOrder>().ExecuteDeleteAsync(ct);
        await db.Set<ChainDeployment>().ExecuteDeleteAsync(ct);
        await transaction.CommitAsync(ct);
        var kycWallets = await (from kyc in db.KycSubmissions.AsNoTracking()
                                join link in db.WalletLinks.AsNoTracking() on kyc.WalletLinkId equals link.Id
                                where kyc.Status == "VERIFIED"
                                select link.Address).ToListAsync(ct);
        // An Admin's decision on the old chain outranks mock KYC, so a revoked wallet stays revoked.
        var wallets = kycWallets.Where(address => onChain.GetValueOrDefault(address, true))
            .Concat(onChain.Where(item => item.Value).Select(item => item.Key))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new DemoResetResult(backup, wallets);
    }

    // Read from SQL because the old chain is already gone by the time the reset runs.
    private static async Task<Dictionary<string, bool>> LastVerificationsAsync(StudentEscrowDbContext db, CancellationToken ct)
    {
        var latest = await db.Set<ChainDeployment>().AsNoTracking().OrderByDescending(item => item.CheckedAt).Select(item => (Guid?)item.Id).FirstOrDefaultAsync(ct);
        var events = await db.Set<ChainEvent>().AsNoTracking().Where(item => item.DeploymentId == latest && item.Name == EscrowProjector.WalletVerificationEvent)
            .OrderBy(item => item.BlockNumber).ThenBy(item => item.LogIndex).ToListAsync(ct);
        var result = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in events)
        {
            var (address, verified) = EscrowProjector.WalletVerificationChange(item);
            result[address] = verified;
        }
        return result;
    }

    // A relative name lands in SQL Server's backup folder. Only the latest is kept, so repeated runs do not fill the disk.
    private static async Task<string> BackupAsync(StudentEscrowDbContext db, CancellationToken ct)
    {
        var name = db.Database.GetDbConnection().Database;
        var file = name + "_before_demo_run.bak";
        var previousTimeout = db.Database.GetCommandTimeout();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        await db.Database.ExecuteSqlAsync($"BACKUP DATABASE {name} TO DISK = {file} WITH INIT, CHECKSUM", ct);
        db.Database.SetCommandTimeout(previousTimeout);
        return file;
    }
}
