using System.Numerics;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Wallets;
using StudentEscrow.Domain.Kyc;
using StudentEscrow.Domain.Ledger;
using StudentEscrow.Domain.Users;
using StudentEscrow.Domain.Wallets;
using StudentEscrow.Infrastructure.Ledger;
using StudentEscrow.Infrastructure.Payments;
using StudentEscrow.Infrastructure.Persistence;
using StudentEscrow.Infrastructure.Wallets;
using Xunit;

namespace StudentEscrow.Application.Tests;

[Collection("Sql")]
public sealed class WithdrawalSqlTests
{
    private const string AccountantEmail = "ketoan.test@example.test";
    private static readonly RoleSettings Roles = new() { AccountantEmail = AccountantEmail };

    private static StudentEscrowDbContext Database() => new(new DbContextOptionsBuilder<StudentEscrowDbContext>()
        .UseSqlServer(Environment.GetEnvironmentVariable("STUDENT_ESCROW_SQL_TEST_CONNECTION")).Options);

    // The Admin path of AccountingAccess reads the chain; these tests only ever act as the Accountant or as plain users.
    private static AccountingAccess Access(StudentEscrowDbContext db) => new(db, Roles, null!);
    private static WithdrawalService Service(StudentEscrowDbContext db) => new(db, new LedgerService(db, TimeProvider.System), Access(db), TimeProvider.System);

    private sealed class SilentChain : IChainGateway
    {
        private int Sends;
        public Task<BigInteger> BalanceAsync(string address, CancellationToken ct) => Task.FromResult(BigInteger.Zero);
        public Task<string> CallAsync(string to, string data, CancellationToken ct) => Task.FromResult("0x");
        public Task<string> SendAsync(byte[] privateKey, string from, string to, BigInteger value, string data, CancellationToken ct)
        {
            Interlocked.Increment(ref Sends);
            return Task.FromResult("0x" + new string('c', 64));
        }
    }

    private static async Task<Guid> NewUser(bool custodial = true, bool kyc = true, long balanceVnd = 0, string? email = null)
    {
        var id = Guid.NewGuid();
        await using var db = Database();
        db.Add(new User(id, email ?? $"withdraw.{id:N}@example.test", "Withdraw Test", "x", DateTimeOffset.UtcNow));
        var link = new WalletLink(Guid.NewGuid(), id, "0x" + Convert.ToHexStringLower(id.ToByteArray()) + "00000000", 31337, DateTimeOffset.UtcNow, isCustodial: custodial);
        db.Add(link);
        if (kyc)
        {
            var submission = new KycSubmission(Guid.NewGuid(), id, link.Id, "Withdraw Test", "SV001", "doc", "selfie", DateTimeOffset.UtcNow);
            submission.ApplyMockDecision(true, true, DateTimeOffset.UtcNow);
            db.Add(submission);
        }
        await db.SaveChangesAsync();
        if (balanceVnd > 0)
            await new LedgerService(db, TimeProvider.System).PostAsync(new LedgerPosting(id, LedgerEntryType.AdminCredit, ExchangeRate.VndToWei(balanceVnd), $"test-credit:{id:N}"), default);
        return id;
    }

    private static async Task<Guid> Accountant()
    {
        await using var db = Database();
        var existing = await db.Users.AsNoTracking().Where(user => user.NormalizedEmail == AccountantEmail.ToUpperInvariant()).Select(user => (Guid?)user.Id).SingleOrDefaultAsync();
        return existing ?? await NewUser(email: AccountantEmail);
    }

    private static CreateWithdrawalRequest Request(long amount, Guid? reference = null) => new()
    {
        AmountVnd = amount, Reference = reference ?? Guid.NewGuid(), BankName = "MB Bank", AccountNumber = "0001234567", AccountName = "nguyen van a"
    };

    private static async Task<WithdrawalResponse> Create(Guid user, long amount, Guid? reference = null)
    {
        await using var db = Database();
        return await Service(db).CreateAsync(user, Request(amount, reference), default);
    }

    private static async Task<long> Balance(Guid user)
    {
        await using var db = Database();
        var wei = await db.LedgerAccounts.Where(item => item.UserId == user).Select(item => (decimal?)item.BalanceWei).SingleOrDefaultAsync() ?? 0;
        return (long)(wei / ExchangeRate.WeiPerVnd);
    }

    private static async Task<string> Rejected(Func<Task> action) => (await Assert.ThrowsAsync<ApplicationError>(action)).Code;

    private static async Task<ReconciliationResponse> Reconcile(Guid accountant)
    {
        await using var db = Database();
        return await new ReconciliationService(db, Access(db)).RunAsync(accountant, default);
    }

    [SqlFact]
    public async Task ARequestDebitsTheBalanceOnceAndARepeatReturnsTheSameRequest()
    {
        var user = await NewUser(balanceVnd: 100_000);
        var reference = Guid.NewGuid();
        var first = await Create(user, 40_000, reference);
        var again = await Create(user, 40_000, reference);
        Assert.Equal(first.Id, again.Id);
        Assert.Equal(WithdrawalStatus.Pending, first.Status);
        Assert.Equal("NGUYEN VAN A", first.AccountName);
        Assert.Equal(60_000, await Balance(user));
        Assert.Equal("WITHDRAWAL_REFERENCE_REUSED", await Rejected(() => Create(user, 30_000, reference)));
    }

    [SqlFact]
    public async Task AShortBalanceLeavesNoRequestBehind()
    {
        var user = await NewUser(balanceVnd: 20_000);
        Assert.Equal("INSUFFICIENT_BALANCE", await Rejected(() => Create(user, 20_001)));
        await using var db = Database();
        Assert.False(await db.WithdrawalRequests.AnyAsync(item => item.UserId == user));
        Assert.Equal(20_000, await Balance(user));
    }

    [SqlFact]
    public async Task ConcurrentRequestsNeverOverdraw()
    {
        var user = await NewUser(balanceVnd: 50_000);
        var results = await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
        {
            try { await Create(user, 30_000); return "ok"; }
            catch (ApplicationError error) { return error.Code; }
        }));
        Assert.Equal(1, results.Count(result => result == "ok"));
        Assert.All(results.Where(result => result != "ok"), code => Assert.Equal("INSUFFICIENT_BALANCE", code));
        Assert.Equal(20_000, await Balance(user));
    }

    [SqlFact]
    public async Task RejectingOrCancellingReturnsTheMoneyAndPayingKeepsItOut()
    {
        var accountant = await Accountant();
        var user = await NewUser(balanceVnd: 90_000);
        var paid = await Create(user, 30_000);
        var rejected = await Create(user, 30_000);
        var cancelled = await Create(user, 30_000);
        Assert.Equal(0, await Balance(user));
        await using (var db = Database())
        {
            var service = Service(db);
            var done = await service.PayAsync(accountant, paid.Id, new PayWithdrawalRequest { BankReference = "FT26310001" }, default);
            Assert.Equal(WithdrawalStatus.Paid, done.Status);
            Assert.Equal("FT26310001", done.BankReference);
            await service.RejectAsync(accountant, rejected.Id, new RejectWithdrawalRequest { Reason = "Sai tên chủ tài khoản" }, default);
            await service.CancelAsync(user, cancelled.Id, default);
            // Cancelling twice is harmless; acting on a finished request is refused.
            Assert.Equal(WithdrawalStatus.Cancelled, (await service.CancelAsync(user, cancelled.Id, default)).Status);
            Assert.Equal("WITHDRAWAL_ALREADY_FINAL", await Rejected(() => service.CancelAsync(user, paid.Id, default)));
            Assert.Equal("WITHDRAWAL_ALREADY_FINAL", await Rejected(() => service.RejectAsync(accountant, paid.Id, new RejectWithdrawalRequest { Reason = "x" }, default)));
        }
        Assert.Equal(60_000, await Balance(user));
        await using var check = Database();
        var types = await check.LedgerEntries.Where(item => item.UserId == user).Select(item => item.Type).ToListAsync();
        Assert.Equal(3, types.Count(type => type == LedgerEntryType.Withdrawal));
        Assert.Equal(2, types.Count(type => type == LedgerEntryType.WithdrawalReturn));
    }

    [SqlFact]
    public async Task PayAndCancelRacingLetExactlyOneWin()
    {
        var accountant = await Accountant();
        var user = await NewUser(balanceVnd: 30_000);
        var request = await Create(user, 30_000);
        async Task<string> Try(Func<WithdrawalService, Task> action)
        {
            await using var db = Database();
            try { await action(Service(db)); return "ok"; }
            catch (ApplicationError error) { return error.Code; }
        }
        var results = await Task.WhenAll(
            Try(service => service.PayAsync(accountant, request.Id, new PayWithdrawalRequest { BankReference = "FT26310002" }, default)),
            Try(service => service.CancelAsync(user, request.Id, default)));
        Assert.Equal(1, results.Count(result => result == "ok"));
        await using var db = Database();
        var status = await db.WithdrawalRequests.Where(item => item.Id == request.Id).Select(item => item.Status).SingleAsync();
        Assert.Equal(status == WithdrawalStatus.Paid ? 0 : 30_000, await Balance(user));
    }

    [SqlFact]
    public async Task OnlyCustodialAccountsWithdrawAndOnlyTheAccountantPays()
    {
        Assert.Equal("CUSTODIAL_WALLET_REQUIRED", await Rejected(async () => await Create(await NewUser(custodial: false), 10_000)));
        await Create(await NewUser(kyc: false, balanceVnd: 50_000), 10_000);
        var user = await NewUser(balanceVnd: 50_000);
        Assert.Equal("WITHDRAWAL_AMOUNT_OUT_OF_RANGE", await Rejected(() => Create(user, WithdrawalLimits.MinVnd - 1)));
        Assert.Equal("WITHDRAWAL_AMOUNT_OUT_OF_RANGE", await Rejected(() => Create(user, WithdrawalLimits.MaxVnd + 1)));
        var accountant = await Accountant();
        Assert.Equal("ACCOUNTANT_CANNOT_WITHDRAW", await Rejected(() => Create(accountant, 10_000)));
        var request = await Create(user, 10_000);
        await using var db = Database();
        Assert.Equal("ACCOUNTANT_REQUIRED", await Rejected(() => Service(db).PayAsync(user, request.Id, new PayWithdrawalRequest { BankReference = "FT1234" }, default)));
        var stranger = await NewUser();
        Assert.Equal("WITHDRAWAL_NOT_FOUND", await Rejected(() => Service(db).CancelAsync(stranger, request.Id, default)));
    }

    [SqlFact]
    public async Task ReconciliationExplainsEveryMovementOfARound()
    {
        var accountant = await Accountant();
        var before = await Reconcile(accountant);
        // A bank transfer credited by hand, an Admin credit, then a withdrawal paid out and one still pending.
        var user = await NewUser(balanceVnd: 5_000);
        await using (var db = Database())
        {
            var deposits = new DepositService(db, new LedgerService(db, TimeProvider.System), new SilentChain(), new PaymentSettings(),
                new SepaySettings(), new PaymentSigner(RandomNumberGenerator.GetBytes(32)), TimeProvider.System, NullLogger<DepositService>.Instance);
            var deposit = new DepositRequest(Guid.NewGuid(), user, 100_000, Guid.NewGuid(), SepayService.ManualGateway, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, true);
            db.Add(deposit);
            await deposits.CreditAsync(deposit, "test-" + deposit.Id.ToString("N"), DateTimeOffset.UtcNow, default);
            await db.SaveChangesAsync();
        }
        var paid = await Create(user, 60_000);
        await Create(user, 20_000);
        await using (var db = Database())
            await Service(db).PayAsync(accountant, paid.Id, new PayWithdrawalRequest { BankReference = "FT26310004" }, default);
        var after = await Reconcile(accountant);
        Assert.Equal(100_000, after.BankIn - before.BankIn);
        Assert.Equal(60_000, after.WithdrawalsPaid - before.WithdrawalsPaid);
        Assert.Equal(20_000, after.WithdrawalsPending - before.WithdrawalsPending);
        Assert.Equal(25_000, after.LedgerBalances - before.LedgerBalances);
        Assert.Equal(40_000, after.BankHeld - before.BankHeld);
        Assert.Equal(45_000, after.Owed - before.Owed);
        // The 5.000 ₫ gap is exactly the Admin credit, which never passed through the bank.
        Assert.Equal(-5_000, after.Gap - before.Gap);
        Assert.Equal(5_000, after.NonBankCredits - before.NonBankCredits);
        Assert.Equal(before.Unexplained, after.Unexplained);
    }

    // The Accountant's balance is ETH the platform bought from MetaMask users: shown apart, never counted as owed.
    [SqlFact]
    public async Task TheAccountantsBalanceIsPlatformMoneyNotADebt()
    {
        var accountant = await Accountant();
        var before = await Reconcile(accountant);
        await using (var db = Database())
            await new LedgerService(db, TimeProvider.System).PostAsync(new LedgerPosting(accountant, LedgerEntryType.EscrowPayout,
                ExchangeRate.VndToWei(7_000), $"test-payout:{Guid.NewGuid():N}"), default);
        var after = await Reconcile(accountant);
        Assert.Equal(7_000, after.AccountantHolds - before.AccountantHolds);
        Assert.Equal(before.LedgerBalances, after.LedgerBalances);
        Assert.Equal(before.Owed, after.Owed);
        Assert.Equal(before.LeftThroughOrders, after.LeftThroughOrders);
        Assert.Equal(before.Unexplained, after.Unexplained);
    }
}

public sealed class WalletWithdrawalRuleTests
{
    private static CreateWithdrawalRequest Request(long amountVnd, string? terms) => new()
    {
        AmountVnd = amountVnd, Reference = Guid.NewGuid(), BankName = "MB Bank", AccountNumber = "0001234567", AccountName = "A", AcceptedTermsVersion = terms
    };

    [Fact]
    public void MetaMaskSalesGoInStepsOf100VndUnderTheCurrentTerms()
    {
        WalletWithdrawalFlow.Check(Request(50_000, StudentEscrow.Application.Orders.StandardTerms.Current.Version));
        Assert.Equal("WITHDRAWAL_AMOUNT_STEP", Assert.Throws<ApplicationError>(() => WalletWithdrawalFlow.Check(Request(50_050, StudentEscrow.Application.Orders.StandardTerms.Current.Version))).Code);
        Assert.Equal("TERMS_NOT_ACCEPTED", Assert.Throws<ApplicationError>(() => WalletWithdrawalFlow.Check(Request(50_000, null))).Code);
        Assert.Equal("TERMS_NOT_ACCEPTED", Assert.Throws<ApplicationError>(() => WalletWithdrawalFlow.Check(Request(50_000, "2026-11-v1"))).Code);
    }

    [Fact]
    public void TheDeliveryHashIsTheSha256OfTheBankReference() =>
        Assert.Equal("0x" + Convert.ToHexStringLower(SHA256.HashData("FT26310099"u8)), WalletWithdrawalFlow.DeliveryHash(" FT26310099 "));
}
