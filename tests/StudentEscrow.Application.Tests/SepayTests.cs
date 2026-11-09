using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Wallets;
using StudentEscrow.Domain.Ledger;
using StudentEscrow.Domain.Users;
using StudentEscrow.Domain.Wallets;
using StudentEscrow.Infrastructure.Ledger;
using StudentEscrow.Infrastructure.Payments;
using StudentEscrow.Infrastructure.Persistence;
using StudentEscrow.Infrastructure.Wallets;
using Xunit;

namespace StudentEscrow.Application.Tests;

public sealed class SepayCodeTests
{
    [Fact]
    public void NewCodesUseThePrefixAndAnUnambiguousAlphabet()
    {
        var codes = Enumerable.Range(0, 200).Select(_ => SepayCodes.New("SE")).ToList();
        Assert.All(codes, code => Assert.Matches("^SE[A-HJ-NP-Z2-9]{8}$", code));
        Assert.Equal(codes.Count, codes.Distinct().Count());
    }

    [Fact]
    public void CodesAreFoundInsideWhateverTheBankWrapsAroundThem()
    {
        Assert.Equal(["SEABCD2345"], SepayCodes.Candidates("SE", null, "MBVCB.123456.seabcd2345.CT tu 0123 NGUYEN VAN A"));
        Assert.Equal(["SEABCD2345"], SepayCodes.Candidates("SE", "SEABCD2345", "SEABCD2345 nap tien"));
        // A prefix that also occurs inside the text must not hide the real code behind it.
        Assert.Contains("SEABCD2345", SepayCodes.Candidates("SE", "XSESEABCD2345"));
        Assert.Empty(SepayCodes.Candidates("SE", "chuyen tien an trua", null, ""));
    }

    [Fact]
    public void OnlyTheExactApiKeyIsAccepted()
    {
        const string key = "0123456789abcdef-secret";
        Assert.True(SepayCodes.KeyMatches(key, "Apikey " + key));
        Assert.True(SepayCodes.KeyMatches(key, "apikey  " + key + " "));
        Assert.False(SepayCodes.KeyMatches(key, key));
        Assert.False(SepayCodes.KeyMatches(key, "Bearer " + key));
        Assert.False(SepayCodes.KeyMatches(key, "Apikey " + key + "x"));
        Assert.False(SepayCodes.KeyMatches(key, "Apikey " + key[..^1]));
        Assert.False(SepayCodes.KeyMatches(key, null));
    }

    [Fact]
    public void SettingsRefuseUnsafeCombinations()
    {
        var good = new SepaySettings { Enabled = true, ApiKey = "0123456789abcdef", BankCode = "MB", AccountNumber = "0001", AccountName = "NGUYEN VAN A" };
        good.Validate(mockEnabled: false);
        Assert.Throws<InvalidOperationException>(() => good.Validate(mockEnabled: true));
        Assert.Throws<InvalidOperationException>(() => new SepaySettings { Enabled = true, ApiKey = "short", BankCode = "MB", AccountNumber = "1", AccountName = "A" }.Validate(false));
        Assert.Throws<InvalidOperationException>(() => new SepaySettings { Enabled = true, ApiKey = good.ApiKey, AccountNumber = "1", AccountName = "A" }.Validate(false));
        Assert.Throws<InvalidOperationException>(() => new SepaySettings { Enabled = true, ApiKey = good.ApiKey, BankCode = "MB", AccountNumber = "1", AccountName = "A", CodePrefix = "se" }.Validate(false));
        new SepaySettings().Validate(mockEnabled: true);
    }

    [Fact]
    public void TheQrCarriesTheExactAmountAndCode()
    {
        var settings = new SepaySettings { BankCode = "MB", AccountNumber = "0001234", AccountName = "NGUYEN VAN A" };
        Assert.Equal("https://img.vietqr.io/image/MB-0001234-compact2.png?amount=200000&addInfo=SEABCD2345&accountName=NGUYEN%20VAN%20A",
            SepayCodes.QrUrl(settings, 200_000, "SEABCD2345"));
    }
}

[Collection("Sql")]
public sealed class SepaySqlTests
{
    private const string Key = "test-sepay-key-0123456789";
    private static readonly PaymentSigner Signer = new(RandomNumberGenerator.GetBytes(32));
    private static readonly SepaySettings Settings = new()
    {
        Enabled = true, ApiKey = Key, BankCode = "MB", BankName = "MB Bank", AccountNumber = "0001234", AccountName = "NGUYEN VAN A"
    };
    private static long nextSepayId = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000;

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class RecordingChain : IChainGateway
    {
        public List<(string From, string To, BigInteger Value)> Sent { get; } = [];
        public Task<BigInteger> BalanceAsync(string address, CancellationToken ct) => Task.FromResult(BigInteger.Zero);
        public Task<string> CallAsync(string to, string data, CancellationToken ct) => Task.FromResult("0x");
        public Task<string> SendAsync(byte[] privateKey, string from, string to, BigInteger value, string data, CancellationToken ct)
        {
            lock (Sent) Sent.Add((from, to, value));
            return Task.FromResult("0x" + new string('b', 64));
        }
    }

    private static StudentEscrowDbContext Database() => new(new DbContextOptionsBuilder<StudentEscrowDbContext>()
        .UseSqlServer(Environment.GetEnvironmentVariable("STUDENT_ESCROW_SQL_TEST_CONNECTION")).Options);

    private static DepositService Deposits(StudentEscrowDbContext db, TimeProvider time, IChainGateway? chain = null, bool mock = false) =>
        new(db, new LedgerService(db, time), chain ?? new RecordingChain(), new PaymentSettings { MockEnabled = mock }, Settings, Signer, time, NullLogger<DepositService>.Instance);

    private static SepayService Sepay(StudentEscrowDbContext db, TimeProvider? clock = null, IChainGateway? chain = null)
    {
        var time = clock ?? TimeProvider.System;
        return new SepayService(db, Deposits(db, time, chain), Settings, time, NullLogger<SepayService>.Instance);
    }

    private static async Task<(Guid Id, string Email)> NewUser()
    {
        var id = Guid.NewGuid();
        var email = $"sepay.{id:N}@example.test";
        await using var db = Database();
        db.Add(new User(id, email, "Sepay Test", "x", DateTimeOffset.UtcNow));
        db.Add(new WalletLink(Guid.NewGuid(), id, "0x" + Convert.ToHexStringLower(id.ToByteArray()) + "00000000", 31337, DateTimeOffset.UtcNow, isCustodial: true));
        await db.SaveChangesAsync();
        return (id, email);
    }

    private static async Task<DepositResponse> Create(Guid user, long amount = 200_000, TimeProvider? clock = null)
    {
        await using var db = Database();
        return await Deposits(db, clock ?? TimeProvider.System).CreateAsync(user, new CreateDepositRequest { AmountVnd = amount, Reference = Guid.NewGuid() }, default);
    }

    private static string Body(long id, decimal amount, string? code, string? content = null, string type = "in") => JsonSerializer.Serialize(new
    {
        id, gateway = "MBBank", transactionDate = "2026-11-06 10:00:00", accountNumber = "0001234", subAccount = (string?)null, code,
        content = content ?? code ?? "", transferType = type, description = "BankAPINotify " + (content ?? code), transferAmount = amount,
        accumulated = 1_000_000, referenceCode = "FT" + id
    });

    private static async Task<SepayReceipt> Deliver(string body, string? authorization = "Apikey " + Key, TimeProvider? clock = null)
    {
        await using var db = Database();
        return await Sepay(db, clock).ReceiveAsync(body, authorization, default);
    }

    private static async Task<BankTransaction> Record(long sepayId)
    {
        await using var db = Database();
        return await db.BankTransactions.AsNoTracking().SingleAsync(item => item.SepayId == sepayId);
    }

    private static async Task<decimal> Balance(Guid user)
    {
        await using var db = Database();
        return await db.LedgerAccounts.Where(item => item.UserId == user).Select(item => (decimal?)item.BalanceWei).SingleOrDefaultAsync() ?? 0;
    }

    private static async Task<string> DepositStatusOf(Guid id)
    {
        await using var db = Database();
        return (await db.DepositRequests.AsNoTracking().SingleAsync(item => item.Id == id)).Status;
    }

    private static long NewSepayId() => Interlocked.Increment(ref nextSepayId);

    [SqlFact]
    public async Task ATransferCarryingTheCodeCreditsTheRequestOnceAndQueuesThePayout()
    {
        var (user, _) = await NewUser();
        var deposit = await Create(user);
        Assert.Equal(SepayService.Gateway, deposit.Gateway);
        Assert.NotNull(deposit.Payment);
        var code = deposit.Payment!.Code;
        Assert.Contains("addInfo=" + code, deposit.Payment.QrUrl);

        var sepayId = NewSepayId();
        var body = Body(sepayId, 200_000, null, $"MBVCB.9988.{code.ToLowerInvariant()}.CT tu 0123");
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(() => Deliver(body))));
        Assert.All(results, result => Assert.Equal(SepayReceipt.Accepted, result));
        Assert.Equal(SepayReceipt.Accepted, await Deliver(body));

        Assert.Equal(ExchangeRate.VndToWei(200_000), await Balance(user));
        var record = await Record(sepayId);
        Assert.Equal(BankTransactionStatus.Matched, record.Status);
        Assert.Equal(deposit.Id, record.DepositRequestId);
        await using var db = Database();
        Assert.Equal(1, await db.BankTransactions.CountAsync(item => item.SepayId == sepayId));
        var stored = await db.DepositRequests.AsNoTracking().SingleAsync(item => item.Id == deposit.Id);
        Assert.Equal(DepositStatus.Succeeded, stored.Status);
        Assert.Equal(sepayId.ToString(), stored.GatewayTransactionId);
        Assert.Equal(DepositPayoutStatus.Queued, stored.PayoutStatus);
        Assert.Equal($"sepay:{sepayId}", (await db.LedgerEntries.SingleAsync(item => item.UserId == user)).Note);

        // The worker's job: send the ETH after the webhook has answered.
        var chain = new RecordingChain();
        await Deposits(db, TimeProvider.System, chain).SendPayoutAsync(deposit.Id);
        Assert.Single(chain.Sent);
        Assert.Equal(new BigInteger(ExchangeRate.VndToWei(200_000)), chain.Sent[0].Value);
    }

    [SqlFact]
    public async Task AWrongKeyOrUnreadableBodyIsRefusedAndStoresNothing()
    {
        var sepayId = NewSepayId();
        var body = Body(sepayId, 200_000, "SEAAAAAAAA");
        Assert.Equal(SepayReceipt.Unauthorized, await Deliver(body, null));
        Assert.Equal(SepayReceipt.Unauthorized, await Deliver(body, "Apikey wrong-key-0123456789"));
        Assert.Equal(SepayReceipt.Unauthorized, await Deliver(body, Key));
        Assert.Equal(SepayReceipt.Invalid, await Deliver("{not json"));
        Assert.Equal(SepayReceipt.Invalid, await Deliver("{\"id\":0}"));
        await using var db = Database();
        Assert.False(await db.BankTransactions.AnyAsync(item => item.SepayId == sepayId));
    }

    [SqlFact]
    public async Task AWrongAmountIsKeptForTheAdminAndCanBeCreditedByEmail()
    {
        var (user, email) = await NewUser();
        var deposit = await Create(user);
        var sepayId = NewSepayId();
        Assert.Equal(SepayReceipt.Accepted, await Deliver(Body(sepayId, 150_000, deposit.Payment!.Code)));
        var record = await Record(sepayId);
        Assert.Equal(BankTransactionStatus.Unmatched, record.Status);
        Assert.Contains("khác số tiền", record.Reason);
        Assert.Equal(DepositStatus.Pending, await DepositStatusOf(deposit.Id));
        Assert.Equal(0m, await Balance(user));

        await using (var db = Database())
        {
            var service = Sepay(db);
            Assert.Contains(await service.ListAsync(BankTransactionStatus.Unmatched, default), item => item.SepayId == sepayId);
            Assert.Equal("VALIDATION_ERROR", (await Assert.ThrowsAsync<ApplicationError>(() =>
                service.ResolveAsync(user, record.Id, new ResolveBankTransactionRequest { Action = "credit", Email = email, Note = " " }, default))).Code);
            Assert.Equal("PARTY_NOT_FOUND", (await Assert.ThrowsAsync<ApplicationError>(() =>
                service.ResolveAsync(user, record.Id, new ResolveBankTransactionRequest { Action = "credit", Email = "nobody@example.test", Note = "x" }, default))).Code);
        }
        await using (var db = Database())
        {
            var resolved = await Sepay(db).ResolveAsync(user, record.Id, new ResolveBankTransactionRequest { Action = "credit", Email = email.ToUpperInvariant(), Note = "Chuyển thiếu, ghi có đúng số đã nhận" }, default);
            Assert.Equal(BankTransactionStatus.Resolved, resolved.Status);
        }
        Assert.Equal(ExchangeRate.VndToWei(150_000), await Balance(user));
        await using (var db = Database())
        {
            var manualId = (await Record(sepayId)).DepositRequestId!.Value;
            var manual = await db.DepositRequests.AsNoTracking().SingleAsync(item => item.Id == manualId);
            Assert.Equal(SepayService.ManualGateway, manual.Gateway);
            Assert.Equal(DepositPayoutStatus.Queued, manual.PayoutStatus);
            Assert.Equal("BANK_TRANSACTION_FINAL", (await Assert.ThrowsAsync<ApplicationError>(() =>
                Sepay(db).ResolveAsync(user, record.Id, new ResolveBankTransactionRequest { Action = "credit", Email = email, Note = "lần hai" }, default))).Code);
        }
        Assert.Equal(ExchangeRate.VndToWei(150_000), await Balance(user));
    }

    [SqlFact]
    public async Task TransfersWithoutAUsableCodeOrOutgoingAreNeverCredited()
    {
        var (user, _) = await NewUser();
        var deposit = await Create(user);
        var noCode = NewSepayId();
        var unknown = NewSepayId();
        var outgoing = NewSepayId();
        Assert.Equal(SepayReceipt.Accepted, await Deliver(Body(noCode, 200_000, null, "chuyen tien an trua")));
        Assert.Equal(SepayReceipt.Accepted, await Deliver(Body(unknown, 200_000, "SEZZZZZZZZ")));
        Assert.Equal(SepayReceipt.Accepted, await Deliver(Body(outgoing, 200_000, deposit.Payment!.Code, type: "out")));
        Assert.Equal(BankTransactionStatus.Unmatched, (await Record(noCode)).Status);
        Assert.Equal(BankTransactionStatus.Unmatched, (await Record(unknown)).Status);
        Assert.Equal(BankTransactionStatus.Ignored, (await Record(outgoing)).Status);
        Assert.Equal(DepositStatus.Pending, await DepositStatusOf(deposit.Id));
        Assert.Equal(0m, await Balance(user));

        await using var db = Database();
        var dismissed = await Sepay(db).ResolveAsync(user, (await Record(noCode)).Id, new ResolveBankTransactionRequest { Action = "dismiss", Note = "Đã hoàn tiền qua ngân hàng" }, default);
        Assert.Equal(BankTransactionStatus.Resolved, dismissed.Status);
        Assert.Null(dismissed.DepositRequestId);
        Assert.Equal(0m, await Balance(user));
    }

    [SqlFact]
    public async Task MoneyThatArrivesLongAfterExpiryOrForAClosedRequestWaitsForTheAdmin()
    {
        var (user, _) = await NewUser();
        var clock = new Clock(DateTimeOffset.UtcNow);
        var late = await Create(user, clock: clock);
        var cancelled = await Create(user, clock: clock);
        await using (var db = Database()) await Deposits(db, clock).CancelAsync(user, cancelled.Id, default);

        // Inside the grace period a late bank report still counts.
        var onTime = await Create(user, clock: clock);
        clock.Now = clock.Now.Add(DepositLimits.Lifetime).AddMinutes(Settings.LateMinutes - 1);
        var graceId = NewSepayId();
        Assert.Equal(SepayReceipt.Accepted, await Deliver(Body(graceId, 200_000, onTime.Payment!.Code), clock: clock));
        Assert.Equal(BankTransactionStatus.Matched, (await Record(graceId)).Status);

        clock.Now = clock.Now.AddMinutes(2);
        var lateId = NewSepayId();
        var cancelledId = NewSepayId();
        Assert.Equal(SepayReceipt.Accepted, await Deliver(Body(lateId, 200_000, late.Payment!.Code), clock: clock));
        Assert.Equal(SepayReceipt.Accepted, await Deliver(Body(cancelledId, 200_000, cancelled.Payment!.Code), clock: clock));
        Assert.Equal(BankTransactionStatus.Unmatched, (await Record(lateId)).Status);
        Assert.Equal(BankTransactionStatus.Unmatched, (await Record(cancelledId)).Status);
        Assert.Equal(ExchangeRate.VndToWei(200_000), await Balance(user));
    }

    [SqlFact]
    public async Task TheSimulatorCannotSettleABankDeposit()
    {
        var (user, _) = await NewUser();
        var deposit = await Create(user);
        await using var db = Database();
        var mock = Deposits(db, TimeProvider.System, mock: true);
        Assert.Equal("DEPOSIT_GATEWAY_MISMATCH", (await Assert.ThrowsAsync<ApplicationError>(() => mock.PayWithMockAsync(user, deposit.Id, "success", default))).Code);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var webhook = new PaymentWebhookRequest
        {
            DepositId = deposit.Id, AmountVnd = 200_000, Status = "Succeeded", GatewayTransactionId = "TX-FAKE", Timestamp = now,
            Signature = Signer.Sign(deposit.Id, 200_000, "Succeeded", "TX-FAKE", now)
        };
        Assert.Equal("DEPOSIT_GATEWAY_MISMATCH", (await Assert.ThrowsAsync<ApplicationError>(() => mock.ApplyWebhookAsync(webhook, default))).Code);
        Assert.Equal(0m, await Balance(user));
    }
}
