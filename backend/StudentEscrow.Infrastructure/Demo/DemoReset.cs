using Microsoft.EntityFrameworkCore;
using StudentEscrow.Domain.Jobs;
using StudentEscrow.Domain.Orders;
using StudentEscrow.Infrastructure.Orders;
using StudentEscrow.Infrastructure.Persistence;

namespace StudentEscrow.Infrastructure.Demo;

public sealed record DemoResetResult(string BackupFile, IReadOnlyList<string> VerifiedWallets, IReadOnlyList<Guid> RemovedKycSubmissions);

// A new local chain makes everything derived from the old one false, and every demo starts from sign-up: all accounts go
// with their wallets and KYC, except the Admin's (the account linked to the deployer wallet, Hardhat #0), whose role lives
// on the contract and would otherwise need its key imported into MetaMask again. The Admin's thresholds and decisions stay.
public static class DemoReset
{
    public const string HardhatAdmin = "0xf39fd6e51aad88f6f4ce6ab8827279cfffb92266";

    public static async Task<DemoResetResult> RunAsync(StudentEscrowDbContext db, CancellationToken ct, string adminAddress = HardhatAdmin)
    {
        var backup = await BackupAsync(db, ct);
        var onChain = await LastVerificationsAsync(db, ct);
        var admin = adminAddress.ToLowerInvariant();
        var keep = await db.WalletLinks.AsNoTracking().Where(link => link.Address.ToLower() == admin).Select(link => link.UserId).Distinct().ToListAsync(ct);
        var removedKyc = await db.KycSubmissions.AsNoTracking().Where(kyc => !keep.Contains(kyc.UserId)).Select(kyc => kyc.Id).ToListAsync(ct);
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
        await db.Set<ContractAmendment>().ExecuteDeleteAsync(ct);
        await db.Set<PreviewRound>().ExecuteDeleteAsync(ct);
        await db.Set<DisputeCase>().ExecuteDeleteAsync(ct);
        await db.Set<FileDownloadLog>().ExecuteDeleteAsync(ct);
        await db.Set<OrderFile>().ExecuteDeleteAsync(ct);
        await db.Set<OrderDraft>().ExecuteDeleteAsync(ct);
        await db.Set<ChainEvent>().ExecuteDeleteAsync(ct);
        await db.Set<ChainBlock>().ExecuteDeleteAsync(ct);
        await db.Set<ChainArbiter>().ExecuteDeleteAsync(ct);
        await db.Set<ChainOrder>().ExecuteDeleteAsync(ct);
        await db.Set<ChainDeployment>().ExecuteDeleteAsync(ct);
        // The accounts themselves. Review logs go with their submission (cascade).
        await db.KycThresholdChanges.Where(change => !keep.Contains(change.AdminUserId)).ExecuteDeleteAsync(ct);
        await db.KycSubmissions.Where(kyc => !keep.Contains(kyc.UserId)).ExecuteDeleteAsync(ct);
        await db.KycReviewLogs.Where(log => log.AdminUserId != null && !keep.Contains(log.AdminUserId.Value)).ExecuteDeleteAsync(ct);
        await db.KycSubmissions.Where(kyc => kyc.ReviewedByUserId != null && !keep.Contains(kyc.ReviewedByUserId.Value))
            .ExecuteUpdateAsync(set => set.SetProperty(kyc => kyc.ReviewedByUserId, (Guid?)null), ct);
        await db.WalletChallenges.Where(challenge => !keep.Contains(challenge.UserId)).ExecuteDeleteAsync(ct);
        await db.CustodialWallets.Where(wallet => !keep.Contains(wallet.UserId)).ExecuteDeleteAsync(ct);
        await db.WalletLinks.Where(link => !keep.Contains(link.UserId)).ExecuteDeleteAsync(ct);
        await db.LedgerAccounts.Where(account => !keep.Contains(account.UserId)).ExecuteDeleteAsync(ct);
        await db.Users.Where(user => !keep.Contains(user.Id)).ExecuteDeleteAsync(ct);
        await transaction.CommitAsync(ct);
        var kycWallets = await (from kyc in db.KycSubmissions.AsNoTracking()
                                join link in db.WalletLinks.AsNoTracking() on kyc.UserId equals link.UserId
                                where kyc.Status == "VERIFIED"
                                select link.Address).ToListAsync(ct);
        // An Admin's decision on the old chain outranks mock KYC, so a revoked wallet stays revoked.
        // Only wallets that still belong to an account are verified again.
        var linked = (await db.WalletLinks.AsNoTracking().Select(link => link.Address).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var wallets = kycWallets.Where(address => onChain.GetValueOrDefault(address, true))
            .Concat(onChain.Where(item => item.Value && linked.Contains(item.Key)).Select(item => item.Key))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return new DemoResetResult(backup, wallets, removedKyc);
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
