using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using StudentEscrow.Application.Common;
using StudentEscrow.Application.Wallets;
using StudentEscrow.Domain.Ledger;
using StudentEscrow.Infrastructure.Orders;
using StudentEscrow.Infrastructure.Persistence;
using StudentEscrow.Infrastructure.Wallets;

namespace StudentEscrow.Infrastructure.Payments;

public enum SepayReceipt { Disabled, Unauthorized, Invalid, Accepted }

public sealed class SepayService(StudentEscrowDbContext db, DepositService deposits, SepaySettings settings, TimeProvider clock, ILogger<SepayService> logger)
{
    public const string Gateway = "sepay";
    public const string ManualGateway = "sepay-manual";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // SePay counts anything but a 2xx with {"success": true} as a failure and retries, so once the key is right and the body
    // is readable, every transfer is stored and accepted, whether it credits anyone or not. Only the ledger write is in here;
    // the ETH for a matched deposit is sent afterwards by DepositPayoutWorker, so this always answers well inside 30 seconds.
    public async Task<SepayReceipt> ReceiveAsync(string rawBody, string? authorization, CancellationToken ct)
    {
        if (!settings.Enabled) return SepayReceipt.Disabled;
        if (!SepayCodes.KeyMatches(settings.ApiKey, authorization)) return SepayReceipt.Unauthorized;
        SepayWebhookPayload? payload;
        try { payload = JsonSerializer.Deserialize<SepayWebhookPayload>(rawBody, Json); }
        catch (JsonException) { return SepayReceipt.Invalid; }
        if (payload is null || payload.Id <= 0) return SepayReceipt.Invalid;

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "sepay:" + payload.Id, ct);
        if (await db.BankTransactions.AnyAsync(item => item.SepayId == payload.Id, ct))
        {
            logger.LogInformation("SePay transaction {SepayId} was already recorded.", payload.Id);
            return SepayReceipt.Accepted;
        }
        var now = clock.GetUtcNow();
        var record = new BankTransaction
        {
            Id = Guid.NewGuid(), SepayId = payload.Id, Gateway = Clip(payload.Gateway, 64), AccountNumber = Clip(payload.AccountNumber, 64),
            TransactionDate = Clip(payload.TransactionDate, 32), TransferType = Clip(payload.TransferType, 8) ?? "", Amount = payload.TransferAmount,
            Code = Clip(payload.Code, 64), Content = Clip(payload.Content, 1000), ReferenceCode = Clip(payload.ReferenceCode, 64),
            RawPayload = rawBody, ReceivedAt = now
        };
        db.Add(record);
        await MatchAsync(record, payload, now, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        logger.LogInformation("SePay transaction {SepayId} for {Amount} VND recorded as {Status}.", payload.Id, payload.TransferAmount, record.Status);
        return SepayReceipt.Accepted;
    }

    private async Task MatchAsync(BankTransaction record, SepayWebhookPayload payload, DateTimeOffset now, CancellationToken ct)
    {
        void Unmatched(string reason) { record.Status = BankTransactionStatus.Unmatched; record.Reason = reason; }
        if (!string.Equals(payload.TransferType, "in", StringComparison.OrdinalIgnoreCase))
        {
            record.Status = BankTransactionStatus.Ignored;
            record.Reason = "Không phải tiền vào.";
            return;
        }
        if (payload.TransferAmount <= 0 || payload.TransferAmount != decimal.Truncate(payload.TransferAmount) || payload.TransferAmount > long.MaxValue)
        {
            Unmatched("Số tiền không hợp lệ.");
            return;
        }
        var candidates = SepayCodes.Candidates(settings.CodePrefix, payload.Code, payload.Content, payload.Description);
        if (candidates.Count == 0) { Unmatched("Nội dung chuyển khoản không có mã nạp."); return; }
        var found = await db.DepositRequests.Where(item => item.PaymentCode != null && candidates.Contains(item.PaymentCode))
            .Select(item => item.Id).ToListAsync(ct);
        if (found.Count == 0) { Unmatched("Mã nạp không tồn tại."); return; }
        if (found.Count > 1) { Unmatched("Nội dung có nhiều mã nạp."); return; }
        await SqlLocks.AcquireAsync(db, "deposit:" + found[0], ct);
        var deposit = await db.DepositRequests.SingleAsync(item => item.Id == found[0], ct);
        record.DepositRequestId = deposit.Id;
        if (deposit.Status != DepositStatus.Pending) { Unmatched($"Yêu cầu nạp đã ở trạng thái {deposit.Status}."); return; }
        if (now > deposit.ExpiresAt.AddMinutes(settings.LateMinutes)) { Unmatched("Yêu cầu nạp đã hết hạn."); return; }
        if ((long)payload.TransferAmount != deposit.AmountVnd)
        {
            Unmatched($"Số tiền chuyển {(long)payload.TransferAmount:N0} ₫ khác số tiền yêu cầu {deposit.AmountVnd:N0} ₫.");
            return;
        }
        await deposits.CreditAsync(deposit, payload.Id.ToString(), now, ct);
        record.Status = BankTransactionStatus.Matched;
    }

    public async Task<IReadOnlyList<BankTransactionResponse>> ListAsync(string? status, CancellationToken ct)
    {
        var query = db.BankTransactions.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(item => item.Status == status);
        var rows = await query.OrderByDescending(item => item.ReceivedAt).Take(100).ToListAsync(ct);
        return rows.ConvertAll(ToResponse);
    }

    // For money that arrived without a usable code: the Accountant either credits it to an account, or records how it was settled outside the app.
    public async Task<BankTransactionResponse> ResolveAsync(Guid accountantId, Guid id, ResolveBankTransactionRequest request, CancellationToken ct)
    {
        var note = request.Note?.Trim() ?? "";
        if (note.Length is 0 or > 500) throw new ApplicationError("VALIDATION_ERROR", "Ghi chú xử lý phải có từ 1 đến 500 ký tự.", 400);
        var sepayId = await db.BankTransactions.AsNoTracking().Where(item => item.Id == id).Select(item => (long?)item.SepayId).SingleOrDefaultAsync(ct)
            ?? throw new ApplicationError("BANK_TRANSACTION_NOT_FOUND", "Không tìm thấy giao dịch ngân hàng.", 404);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await SqlLocks.AcquireAsync(db, "sepay:" + sepayId, ct);
        var record = await db.BankTransactions.SingleAsync(item => item.Id == id, ct);
        if (record.Status != BankTransactionStatus.Unmatched)
            throw new ApplicationError("BANK_TRANSACTION_FINAL", "Chỉ xử lý được giao dịch đang chờ.", 409);
        var now = clock.GetUtcNow();
        if (request.Action == "credit")
        {
            if (record.Amount <= 0 || record.Amount != decimal.Truncate(record.Amount))
                throw new ApplicationError("VALIDATION_ERROR", "Giao dịch này không có số tiền hợp lệ để ghi có.", 400);
            var email = request.Email?.Trim().ToUpperInvariant() ?? "";
            var target = await (from user in db.Users.AsNoTracking()
                                join link in db.WalletLinks.AsNoTracking() on user.Id equals link.UserId
                                where user.NormalizedEmail == email
                                select new { user.Id, link.Address, link.IsCustodial, link.ChainId }).SingleOrDefaultAsync(ct)
                ?? throw new ApplicationError("PARTY_NOT_FOUND", "Không tìm thấy tài khoản có ví với email này.", 404);
            if (!target.IsCustodial && target.ChainId != CustodialWalletProvisioner.LocalChainId)
                throw new ApplicationError("WALLET_CHAIN_UNSUPPORTED", "Chỉ nạp được vào ví liên kết trên mạng local.", 409);
            var deposit = new DepositRequest(Guid.NewGuid(), target.Id, (long)record.Amount, Guid.NewGuid(), ManualGateway, now, now, target.Address, target.IsCustodial);
            db.Add(deposit);
            await deposits.CreditAsync(deposit, record.SepayId.ToString(), now, ct);
            record.DepositRequestId = deposit.Id;
        }
        else if (request.Action != "dismiss")
            throw new ApplicationError("VALIDATION_ERROR", "Thao tác phải là credit hoặc dismiss.", 400);
        record.Status = BankTransactionStatus.Resolved;
        record.ResolvedBy = accountantId;
        record.ResolvedAt = now;
        record.Note = note;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ToResponse(record);
    }

    private static string? Clip(string? value, int length) => value is null ? null : value.Length <= length ? value : value[..length];

    private static BankTransactionResponse ToResponse(BankTransaction item) => new(item.Id, item.SepayId, item.TransferType, item.Amount, item.Code,
        item.Content, item.TransactionDate, item.ReceivedAt, item.Status, item.Reason, item.DepositRequestId, item.ResolvedAt, item.Note);
}
